namespace RvMonitor.Server.Sources;

/// <summary>
/// The sources, in the order the System health screen lists them. The first five names and descriptions are
/// the design's copy; the energy monitor came later and contributes nothing but whether it is reachable.
/// </summary>
public static class SourceKeys
{
    public const string Victron = "victron";
    public const string Circulate = "circ";
    public const string TankHeat = "tank";
    public const string FuelPump = "fuel";
    public const string DieselHeater = "heater";
    public const string EnergyMonitor = "energy";

    public static readonly IReadOnlyList<(string Key, string Name, string Detail)> All =
    [
        (Victron, "Victron system", "Battery, solar, inverter, AC and generator control"),
        (Circulate, "Circulation controller", "Water line freeze protection valve"),
        (TankHeat, "Tank heater controller", "Holding tank heater relay"),
        (FuelPump, "Fuel pump controller", "Aux tank transfer pump"),
        (DieselHeater, "Diesel heater manager", "Minimum Temperature, Warm-up Plan and Hold"),
        (EnergyMonitor, "Emporia energy monitor", "Power usage history. Checked by ping only"),
    ];
}
