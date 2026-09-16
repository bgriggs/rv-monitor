using RvMonitor.Server.Model;

namespace RvMonitor.Server.Sources.Victron;

/// <summary>
/// Turns the Cerbo's flat dbus paths into the shapes the dashboard shows. Pure and static so the whole
/// mapping can be tested against the captured topic snapshot.
/// </summary>
public static class VictronProjection
{
    private static readonly IReadOnlyDictionary<int, string> InverterStates = new Dictionary<int, string>
    {
        [0] = "Off", [1] = "Low power", [2] = "Fault", [3] = "Bulk", [4] = "Absorption", [5] = "Float",
        [6] = "Storage", [7] = "Equalize", [8] = "Passthru", [9] = "Inverting", [10] = "Power assist",
        [244] = "Sustain", [252] = "External control",
    };

    private static readonly IReadOnlyDictionary<int, string> InverterModes = new Dictionary<int, string>
    {
        [1] = "Charger only", [2] = "Inverter only", [3] = "On", [4] = "Off",
    };

    private static readonly IReadOnlyDictionary<int, string> ChargerStages = new Dictionary<int, string>
    {
        [0] = "Off", [2] = "Fault", [3] = "Bulk", [4] = "Absorption", [5] = "Float", [6] = "Storage",
        [7] = "Equalize", [245] = "Starting up", [252] = "External control",
    };

    private static readonly IReadOnlyDictionary<int, string> GeneratorStates = new Dictionary<int, string>
    {
        [0] = "Stopped", [1] = "Running", [2] = "Warming up", [3] = "Cooling down", [4] = "Stopping",
        [10] = "Error",
    };

    /// <summary>The design's plain-language reasons; codes are from dbus-generator.</summary>
    private static readonly IReadOnlyDictionary<int, string> GeneratorReasons = new Dictionary<int, string>
    {
        [1] = "Manual",
        [2] = "Test run",
        [3] = "Loss of communication",
        [4] = "Low battery SOC (auto-start)",
        [5] = "AC load (auto-start)",
        [6] = "Battery current (auto-start)",
        [7] = "Battery voltage (auto-start)",
        [8] = "Inverter high temperature (auto-start)",
        [9] = "Inverter overload (auto-start)",
    };

    public static BatteryState? Battery(VictronValues v)
    {
        var soc = v.Number("system/0/Dc/Battery/Soc");
        var voltage = v.Number("system/0/Dc/Battery/Voltage");
        if (soc is null && voltage is null)
        {
            return null;
        }

        var instance = v.FirstInstance("battery");
        var alarms = new List<AlarmState>();
        double? starterVoltage = null;
        var starterAlarm = false;

        if (instance is not null)
        {
            var prefix = $"battery/{instance}/";
            // The shunt's second input is wired as starter-battery voltage; a standing alarm here is real
            // and the design gives it a permanent pill, so it is surfaced separately from the alarm list.
            starterVoltage = v.Number(prefix + "Dc/1/Voltage");
            starterAlarm = (v.Int(prefix + "Alarms/LowStarterVoltage") ?? 0) > 0
                           || (v.Int(prefix + "Alarms/HighStarterVoltage") ?? 0) > 0;

            foreach (var (path, name) in new[]
                     {
                         ("LowVoltage", "Low voltage"), ("HighVoltage", "High voltage"),
                         ("LowSoc", "Low state of charge"), ("LowTemperature", "Low temperature"),
                         ("HighTemperature", "High temperature"),
                     })
            {
                if (Level(v.Int(prefix + "Alarms/" + path)) is { } level)
                {
                    alarms.Add(new AlarmState(path, name, level));
                }
            }
        }

        var current = v.Number("system/0/Dc/Battery/Current");
        var stateCode = v.Int("system/0/Dc/Battery/State");
        var state = stateCode switch
        {
            1 => "Charging",
            2 => "Discharging",
            0 => "Idle",
            // Older firmware leaves /State unset, so fall back to the current, with a deadband that keeps
            // a trickle from reading as a charge.
            _ => current switch { > 0.5 => "Charging", < -0.5 => "Discharging", _ => "Idle" },
        };

        return new BatteryState(
            soc,
            voltage,
            current,
            v.Number("system/0/Dc/Battery/Power"),
            v.Number("system/0/Dc/Battery/ConsumedAmphours"),
            v.Number("system/0/Dc/Battery/Capacity"),
            v.Int("system/0/Dc/Battery/TimeToGo"),
            state,
            starterVoltage,
            starterAlarm,
            alarms);
    }

    public static DcSystemState? DcSystem(VictronValues v)
    {
        var power = v.Number("system/0/Dc/System/Power");
        var current = v.Number("system/0/Dc/System/Current");
        return power is null && current is null ? null : new DcSystemState(power, current);
    }

    public static PvState? Pv(VictronValues v)
    {
        var chargers = new List<PvChargerState>();
        foreach (var instance in v.Instances("solarcharger"))
        {
            var prefix = $"solarcharger/{instance}/";
            var name = v.Text(prefix + "CustomName");
            if (string.IsNullOrWhiteSpace(name))
            {
                name = v.Text(prefix + "ProductName") ?? $"Charger {instance}";
            }

            chargers.Add(new PvChargerState(
                $"solarcharger/{instance}",
                name,
                v.Number(prefix + "Yield/Power"),
                v.Number(prefix + "Pv/V"),
                v.Number(prefix + "Dc/0/Current"),
                Stage(v.Int(prefix + "State")),
                v.Int(prefix + "ErrorCode"),
                v.Number(prefix + "History/Daily/0/Yield"),
                v.Number(prefix + "History/Daily/0/MaxPower")));
        }

        var total = v.Number("system/0/Dc/Pv/Power");
        if (chargers.Count == 0 && total is null)
        {
            return null;
        }

        // By name, so "Solar Bank 1" leads "Solar Bank 2" however the device instances happen to sort.
        return new PvState(
            total,
            v.Number("system/0/Dc/Pv/Current"),
            [.. chargers.OrderBy(c => c.Name, StringComparer.OrdinalIgnoreCase)]);
    }

    public static InverterState? Inverter(VictronValues v)
    {
        var instance = v.FirstInstance("vebus");
        if (instance is null)
        {
            return null;
        }

        var prefix = $"vebus/{instance}/";
        var alarms = new List<AlarmState>();
        foreach (var (path, name) in new[]
                 {
                     ("Overload", "Overload"), ("LowBattery", "Low battery"),
                     ("HighTemperature", "High temperature"), ("Ripple", "Ripple"),
                 })
        {
            // An alarm the device does not report is left out rather than shown as a green "ok", which
            // would be an all-clear backed by nothing.
            if (Level(v.Int(prefix + "Alarms/" + path)) is { } level)
            {
                alarms.Add(new AlarmState(path, name, level));
            }
        }

        return new InverterState(
            v.Text(prefix + "ProductName"),
            InverterModes.GetValueOrDefault(v.Int(prefix + "Mode") ?? -1),
            InverterStates.GetValueOrDefault(v.Int(prefix + "State") ?? -1),
            v.Number(prefix + "Dc/0/Power"),
            v.Flag(prefix + "Ac/State/SplitPhaseL2Passthru"),
            alarms);
    }

    public static AcLoadsState? AcLoads(VictronValues v)
    {
        var l1 = Leg(v, "system/0/Ac/ConsumptionOnOutput/L1/");
        var l2 = Leg(v, "system/0/Ac/ConsumptionOnOutput/L2/");
        if (l1 is null && l2 is null)
        {
            return null;
        }

        return new AcLoadsState(Total(l1, l2), l1, l2, v.Number("system/0/Ac/Consumption/Frequency"));
    }

    /// <summary>
    /// Shore and the generator come in on the same input through a transfer switch, so the Cerbo reports
    /// both as "shore". The generator's own state is the only thing that tells them apart.
    /// </summary>
    public static AcInputState? AcInput(VictronValues v, GeneratorState? generator)
    {
        var l1 = Leg(v, "system/0/Ac/ActiveIn/L1/");
        var l2 = Leg(v, "system/0/Ac/ActiveIn/L2/");
        var vebus = v.FirstInstance("vebus");
        var connected = vebus is not null && v.Flag($"vebus/{vebus}/Ac/ActiveIn/Connected");
        var sourceCode = v.Int("system/0/Ac/ActiveIn/Source");

        if (l1 is null && l2 is null && sourceCode is null)
        {
            return null;
        }

        var generatorRunning = generator?.State is "Running" or "Warming up" or "Cooling down";
        var source = sourceCode switch
        {
            _ when !connected => "None",
            _ when generatorRunning => "Generator",
            2 => "Generator",
            1 => "Grid",
            3 => "Shore power",
            // 0 is "not available" and 240 is inverting: neither is an input we can name.
            0 or 240 => "None",
            null => "Shore power",
            _ => "AC input",
        };

        return new AcInputState(
            source,
            connected,
            connected ? Total(l1, l2) : null,
            l1,
            l2,
            l1?.Voltage ?? l2?.Voltage,
            v.Number("system/0/Ac/ActiveIn/Frequency"),
            vebus is null ? null : v.Number($"vebus/{vebus}/Ac/In/1/CurrentLimit"));
    }

    public static GeneratorState? Generator(VictronValues v)
    {
        var stateCode = v.Int("generator/0/State");
        if (stateCode is null)
        {
            return null;
        }

        var state = GeneratorStates.GetValueOrDefault(stateCode.Value, "Unknown");
        var reasonCode = v.Int("generator/0/RunningByConditionCode") ?? 0;
        var reason = GeneratorReasons.GetValueOrDefault(reasonCode);
        var runtime = v.Int("generator/0/Runtime");
        var lastStart = v.Number("system/0/Ac/Genset/LastStartTime");

        return new GeneratorState(
            state,
            reason,
            // Anything other than a manual run was started by one of the auto-start conditions, which is
            // what the design warns about before offering Stop.
            StartedByAutoStart: reasonCode is not (0 or 1),
            runtime,
            v.Int("generator/0/TodayRuntime"),
            v.Number("generator/0/AccumulatedRuntime") is { } accumulated ? Math.Round(accumulated / 3600d) : null,
            lastStart is { } epoch and > 0 ? DateTimeOffset.FromUnixTimeSeconds((long)epoch) : null,
            v.Int("generator/0/ManualStartTimer"),
            v.Flag("generator/0/ManualStart"),
            v.Flag("generator/0/AutoStartEnabled"),
            v.Number("settings/0/Settings/Generator0/Soc/StartValue"),
            v.Number("settings/0/Settings/Generator0/Soc/StopValue"),
            v.Flag("generator/0/QuietHours"),
            v.Int("generator/0/Error"),
            CanStart: state is "Stopped" or "Error",
            CanStop: state is "Running" or "Warming up");
    }

    /// <summary>
    /// Every temperature comes from a RuuviTag over BLE. A tag that is paired but silent has no
    /// temperature service at all, so the BLE device list is what reveals it — the design shows those as
    /// "Not reporting" rather than hiding them.
    /// </summary>
    public static IReadOnlyList<TemperatureSensor> Temperatures(VictronValues v)
    {
        var sensors = new List<TemperatureSensor>();
        var named = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var instance in v.Instances("temperature"))
        {
            var prefix = $"temperature/{instance}/";
            var name = v.Text(prefix + "CustomName");
            if (string.IsNullOrWhiteSpace(name))
            {
                name = v.Text(prefix + "DeviceName") ?? $"Sensor {instance}";
            }

            var temperature = v.Fahrenheit(prefix + "Temperature");
            var connected = v.Int(prefix + "Connected") is null or 1;
            named.Add(name);

            sensors.Add(new TemperatureSensor(
                $"temperature/{instance}",
                name,
                temperature,
                v.Number(prefix + "Humidity"),
                v.Number(prefix + "Pressure"),
                v.Number(prefix + "BatteryVoltage"),
                v.Int(prefix + "Alarms/LowBattery") is > 0,
                Reporting: connected && temperature is not null,
                // A tag that drops off BLE keeps its last value in the cache, so the UI needs to be able
                // to say how old that reading is.
                LastReadingAt: v.UpdatedAt(prefix + "Temperature")));
        }

        foreach (var (key, entry) in v.Raw)
        {
            if (!key.StartsWith("ble/0/Devices/", StringComparison.Ordinal)
                || !key.EndsWith("/Name", StringComparison.Ordinal)
                || entry.Value is not { } element)
            {
                continue;
            }

            var name = element.ToString();
            if (string.IsNullOrWhiteSpace(name) || named.Contains(name))
            {
                continue;
            }

            var id = key["ble/0/Devices/".Length..^"/Name".Length];
            sensors.Add(new TemperatureSensor(
                $"ble/{id}", name, null, null, null, null, LowBattery: false, Reporting: false, LastReadingAt: null));
        }

        return sensors;
    }

    /// <summary>
    /// Sums the legs that actually reported. Returning 0 for a missing reading would put "0 W" on screen
    /// while the microwave runs; null is rendered as an empty state instead.
    /// </summary>
    private static double? Total(AcLegState? l1, AcLegState? l2) => (l1?.Power, l2?.Power) switch
    {
        (null, null) => null,
        var (a, b) => (a ?? 0) + (b ?? 0),
    };

    private static AcLegState? Leg(VictronValues v, string prefix)
    {
        var power = v.Number(prefix + "Power");
        var voltage = v.Number(prefix + "Voltage");
        var current = v.Number(prefix + "Current");
        return power is null && voltage is null && current is null
            ? null
            : new AcLegState(power, voltage, current);
    }

    private static string? Stage(int? code) => code is null ? null : ChargerStages.GetValueOrDefault(code.Value, "Unknown");

    /// <summary>Victron alarm scale: 0 ok, 1 warning, 2 alarm. Null means the device does not report it.</summary>
    private static string? Level(int? code) => code switch
    {
        null => null,
        0 => "ok",
        1 => "warning",
        _ => "alarm",
    };
}
