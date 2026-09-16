using Microsoft.Extensions.Options;
using RvMonitor.Server.Model;
using RvMonitor.Server.Options;
using RvMonitor.Server.Sources;
using RvMonitor.Server.Sources.Controllers;
using RvMonitor.Server.Sources.DieselHeater;
using RvMonitor.Server.Sources.Victron;

namespace RvMonitor.Server.State;

/// <summary>
/// Builds the single <see cref="RvState"/> the UI consumes out of whatever each source last knew. It is
/// pure composition: no source is asked to wait, and a silent source simply contributes null, which the
/// UI renders as its designed empty state.
/// </summary>
public sealed class StateComposer(
    VictronCache victron,
    CirculateSource circulate,
    TankHeatSource tankHeat,
    FuelPumpSource fuelPump,
    DieselHeaterSource dieselHeater,
    SourceStatusTracker tracker,
    IOptions<SourcesOptions> options,
    TimeProvider time)
{
    public RvState Compose()
    {
        var values = victron.Values;
        var generator = VictronProjection.Generator(values);

        return new RvState(
            time.GetUtcNow(),
            tracker.Snapshot(),
            VictronProjection.Battery(values),
            VictronProjection.DcSystem(values),
            VictronProjection.Pv(values),
            VictronProjection.Inverter(values),
            VictronProjection.AcLoads(values),
            VictronProjection.AcInput(values, generator),
            generator,
            VictronProjection.Temperatures(values),
            ControllerProjection.Circulate(circulate.Status, circulate.Config, values),
            ControllerProjection.TankHeat(
                tankHeat.Status,
                tankHeat.Config,
                tankHeat.Events,
                values,
                options.Value.TankHeat.SensorInstance),
            ControllerProjection.FuelPump(fuelPump.Reading, options.Value.FuelPump.ManualRunLimitSecs),
            HeaterProjection.Project(dieselHeater.Status, dieselHeater.Config, dieselHeater.Events));
    }
}
