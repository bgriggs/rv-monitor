namespace RvMonitor.Server.Sources;

/// <summary>
/// The five sources, in the order the design lists them on the System health screen. The names and
/// descriptions are the design's copy.
/// </summary>
public static class SourceKeys
{
    public const string Victron = "victron";
    public const string Circulate = "circ";
    public const string TankHeat = "tank";
    public const string FuelPump = "fuel";
    public const string DieselHeater = "heater";

    public static readonly IReadOnlyList<(string Key, string Name, string Detail)> All =
    [
        (Victron, "Victron system", "Battery, solar, inverter, AC and generator control"),
        (Circulate, "Circulation controller", "Water line freeze protection valve"),
        (TankHeat, "Tank heater controller", "Holding tank heater relay"),
        (FuelPump, "Fuel pump controller", "Aux tank transfer pump"),
        (DieselHeater, "Diesel heater manager", "Minimum Temperature, Warm-up Plan and Hold"),
    ];
}
