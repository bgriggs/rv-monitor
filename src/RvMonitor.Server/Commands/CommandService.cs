using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Options;
using MQTTnet.Protocol;
using RvMonitor.Server.Model;
using RvMonitor.Server.Options;
using RvMonitor.Server.Sources;
using RvMonitor.Server.Sources.Controllers;
using RvMonitor.Server.Sources.DieselHeater;
using RvMonitor.Server.Sources.Victron;

namespace RvMonitor.Server.Commands;

/// <summary>A manual pump run the dashboard started, and so is responsible for ending.</summary>
public sealed record ManualPumpRun(DateTimeOffset ArmedAt);

/// <summary>
/// Everything the dashboard can ask a device to do. Each command is confirmed by watching for the change
/// it should cause — or by the device's own reply where it sends one — rather than by assuming a publish
/// that left the building was obeyed.
/// </summary>
public sealed class CommandService(
    VictronSource victron,
    VictronCache cache,
    CirculateSource circulate,
    TankHeatSource tankHeat,
    FuelPumpSource fuelPump,
    DieselHeaterSource dieselHeater,
    SourceStatusTracker tracker,
    IOptions<SourcesOptions> options,
    TimeProvider time,
    CommandAuditLog audit,
    ILogger<CommandService> logger)
{
    private static readonly TimeSpan GeneratorTimeout = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan WriteEchoTimeout = TimeSpan.FromSeconds(6);
    private static readonly TimeSpan PumpTimeout = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan SettingsTimeout = TimeSpan.FromSeconds(5);

    /// <summary>After a settings timeout, keep listening this long so a late reply cannot be mistaken for the next edit's.</summary>
    private static readonly TimeSpan LateReplyDrain = TimeSpan.FromSeconds(4);

    /// <summary>The manager may be mid-conversation with the heater; it gives up on one after 30 s.</summary>
    private static readonly TimeSpan HeaterCommandTimeout = TimeSpan.FromSeconds(35);

    /// <summary>
    /// How long a lost reply waits for the broker to resend the retained status. The broker answers a
    /// subscribe at once, so this only runs out when it is not there to answer.
    /// </summary>
    private static readonly TimeSpan RereadWait = TimeSpan.FromSeconds(3);

    // The circulation and tank controllers answer with no correlation id, so only one edit may be in
    // flight at a time or the replies cannot be told apart.
    private readonly SemaphoreSlim _circulateGate = new(1, 1);
    private readonly SemaphoreSlim _tankGate = new(1, 1);

    private ManualPumpRun? _manualRun;

    /// <summary>The manual run the dashboard is bounding, if any. Null when the pump is nobody's business but its own.</summary>
    public ManualPumpRun? ManualRun => Volatile.Read(ref _manualRun);

    /// <summary>Gives up responsibility for a run — only ever called once the pump is seen to be off.</summary>
    public void DisarmManualRun(ManualPumpRun run) => Interlocked.CompareExchange(ref _manualRun, null, run);

    /// <summary>
    /// Sends OFF without any of the usual gates. Used by the run limiter, which must keep trying even
    /// when the pump has gone quiet: the alternative is the controller latching a fail-safe that only a
    /// physical power cycle clears.
    /// </summary>
    public Task<bool> ForcePumpOffAsync(CancellationToken cancellationToken) =>
        fuelPump.PublishAsync(fuelPump.CommandTopic, "OFF", MqttQualityOfServiceLevel.AtMostOnce, cancellationToken);

    // ---------------- generator ----------------

    public async Task<CommandResult> StartGeneratorAsync(int? durationMinutes, string client, CancellationToken ct)
    {
        var detail = durationMinutes is { } m ? $"{m} min" : "until stopped";
        var result = await RecordedAsync("generator.start", detail, client, () => StartGeneratorCoreAsync(durationMinutes, ct));
        return result;
    }

    private async Task<CommandResult> StartGeneratorCoreAsync(int? durationMinutes, CancellationToken ct)
    {
        if (NotLive(SourceKeys.Victron) is { } offline)
        {
            return offline;
        }

        var generator = VictronProjection.Generator(cache.Values);
        if (generator is null)
        {
            return CommandResult.Rejected("The generator service is not reporting.");
        }

        if (!generator.CanStart)
        {
            // Latching the start flag now would start it minutes later, unattended.
            return CommandResult.Rejected(
                $"The generator is {generator.State.ToLowerInvariant()}. Wait until it has stopped before starting it again.");
        }

        var seconds = durationMinutes is { } minutes ? minutes * 60 : 0;
        if (!await victron.WriteAsync("generator/0/ManualStartTimer", seconds, ct))
        {
            return CommandResult.Rejected("Could not reach the Victron system.");
        }

        // The Cerbo echoes what it accepted, so a duration that did not take is caught before the start
        // flag goes out — otherwise a timed run could quietly become an open-ended one.
        if (!await WaitForAsync(() => (cache.Values.Int("generator/0/ManualStartTimer") ?? -1) == seconds, WriteEchoTimeout, ct))
        {
            return CommandResult.Rejected("The Victron system did not accept the run duration, so nothing was started.");
        }

        if (!await victron.WriteAsync("generator/0/ManualStart", 1, ct))
        {
            return CommandResult.Rejected("Could not reach the Victron system.");
        }

        if (!await WaitForAsync(() => cache.Values.Flag("generator/0/ManualStart"), WriteEchoTimeout, ct))
        {
            return CommandResult.Rejected("The Victron system did not accept the start.");
        }

        var running = await WaitForAsync(
            () => GeneratorState() is "Running" or "Warming up",
            GeneratorTimeout,
            ct);

        if (running)
        {
            return CommandResult.Applied(
                durationMinutes is { } m ? $"Generator starting — {m} min" : "Generator starting");
        }

        return GeneratorState() is "Error"
            ? CommandResult.Rejected("The generator reported an error instead of starting.")
            : CommandResult.Unconfirmed(
                "The start was accepted but the generator has not reported running yet. Check it before trying again.");
    }

    public Task<CommandResult> StopGeneratorAsync(string client, CancellationToken ct) =>
        RecordedAsync("generator.stop", null, client, () => StopGeneratorCoreAsync(ct));

    private async Task<CommandResult> StopGeneratorCoreAsync(CancellationToken ct)
    {
        if (NotLive(SourceKeys.Victron) is { } offline)
        {
            return offline;
        }

        if (GeneratorState() is "Stopped")
        {
            return CommandResult.Applied("The generator is already stopped.");
        }

        if (!await victron.WriteAsync("generator/0/ManualStart", 0, ct))
        {
            return CommandResult.Rejected("Could not reach the Victron system.");
        }

        if (!await WaitForAsync(() => !cache.Values.Flag("generator/0/ManualStart"), WriteEchoTimeout, ct))
        {
            return CommandResult.Rejected("The Victron system did not accept the stop.");
        }

        var stopping = await WaitForAsync(
            () => GeneratorState() is "Stopped" or "Cooling down" or "Stopping",
            GeneratorTimeout,
            ct);

        if (stopping)
        {
            return CommandResult.Applied("Generator stopping — cooling down");
        }

        // A run the auto-start conditions asked for carries on regardless of the manual flag.
        return VictronProjection.Generator(cache.Values)?.StartedByAutoStart == true
            ? CommandResult.Rejected(
                "The generator is running on an auto-start condition, which the manual stop does not override. "
                + "Disable auto-start if you want it to stay off.")
            : CommandResult.Unconfirmed("The stop was accepted but the generator has not reported stopping yet.");
    }

    // ---------------- fuel pump ----------------

    public Task<CommandResult> FuelPumpAsync(string command, string client, CancellationToken ct) =>
        RecordedAsync($"fuelPump.{command.ToLowerInvariant()}", null, client, () => FuelPumpCoreAsync(command, ct));

    private async Task<CommandResult> FuelPumpCoreAsync(string command, CancellationToken ct)
    {
        if (NotLive(SourceKeys.FuelPump) is { } offline)
        {
            return offline;
        }

        var before = fuelPump.Reading;
        if (before?.Status.Failsafe == true)
        {
            return CommandResult.Rejected(
                "The fail-safe is tripped. The controller has to be power-cycled in the RV before it will accept anything.");
        }

        ManualPumpRun? armed = null;
        if (command == "ON")
        {
            // Armed before the publish, not after the confirmation: if the reply is lost the pump is
            // probably running, and an unpoliced run reaches the 4-minute fail-safe latch.
            armed = new ManualPumpRun(time.GetUtcNow());
            Interlocked.Exchange(ref _manualRun, armed);
        }

        if (!await fuelPump.PublishAsync(fuelPump.CommandTopic, command, MqttQualityOfServiceLevel.AtMostOnce, ct))
        {
            if (armed is not null)
            {
                DisarmManualRun(armed);
            }

            return CommandResult.Rejected("Could not reach the fuel pump controller.");
        }

        var (check, already, applied) = command switch
        {
            "ON" => ((Func<bool>)(() => fuelPump.Reading is { Status.PumpOn: true }),
                before is { Status.PumpOn: true }, "Pump on"),
            "OFF" => (() => fuelPump.Reading is { Status.PumpOn: false },
                before is { Status.PumpOn: false }, "Pump off"),
            _ => (() => fuelPump.Reading is { Status.Manual: false },
                before is { Status.Manual: false }, "Pump returned to Auto"),
        };

        if (!await WaitForAsync(check, PumpTimeout, ct))
        {
            // The pump sends no acknowledgement, so silence is genuinely "we cannot tell". For ON the run
            // stays armed, which is what keeps the limiter responsible for it.
            return CommandResult.Unconfirmed(
                "The pump did not report the change. It sends no acknowledgement of its own, so check the tank before trying again.");
        }

        if (command is "OFF" or "AUTO" && ManualRun is { } run)
        {
            DisarmManualRun(run);
        }

        if (already)
        {
            // Confirming on the end state alone cannot tell "it worked" from "it was already so".
            return CommandResult.Applied(command switch
            {
                "ON" => "The pump was already running.",
                "OFF" => "The pump was already off.",
                _ => "The pump was already in Auto.",
            });
        }

        if (command == "ON")
        {
            var limit = options.Value.FuelPump.ManualRunLimitSecs;
            return CommandResult.Applied($"Pump on — stopping automatically in {limit / 60}:{limit % 60:00}");
        }

        return CommandResult.Applied(applied);
    }

    // ---------------- freeze protection settings ----------------

    public Task<CommandResult> CirculateConfigAsync(JsonObject edit, string client, CancellationToken ct) =>
        RecordedAsync("circulate.config", edit.ToJsonString(), client, () => EditAsync(
            SourceKeys.Circulate,
            _circulateGate,
            circulate,
            circulate.ConfigSetTopic,
            edit,
            handler => circulate.ConfigResultReceived += handler,
            handler => circulate.ConfigResultReceived -= handler,
            ct));

    public Task<CommandResult> TankHeatConfigAsync(JsonObject edit, string client, CancellationToken ct) =>
        RecordedAsync("tankHeat.config", edit.ToJsonString(), client, () => EditAsync(
            SourceKeys.TankHeat,
            _tankGate,
            tankHeat,
            tankHeat.ConfigSetTopic,
            edit,
            handler => tankHeat.ConfigResultReceived += handler,
            handler => tankHeat.ConfigResultReceived -= handler,
            ct));

    private async Task<CommandResult> EditAsync(
        string sourceKey,
        SemaphoreSlim gate,
        MqttSourceBase source,
        string topic,
        JsonObject edit,
        Action<Action<ConfigSetResultDto>> subscribe,
        Action<Action<ConfigSetResultDto>> unsubscribe,
        CancellationToken ct)
    {
        if (NotLive(sourceKey) is { } offline)
        {
            return offline;
        }

        await gate.WaitAsync(ct);
        var completion = new TaskCompletionSource<ConfigSetResultDto>(TaskCreationOptions.RunContinuationsAsynchronously);
        void Handler(ConfigSetResultDto result) => completion.TrySetResult(result);
        var timedOut = false;

        try
        {
            subscribe(Handler);

            // Must not be retained: a retained edit would be replayed at the controller's next connect.
            if (!await source.PublishAsync(topic, edit.ToJsonString(), MqttQualityOfServiceLevel.AtLeastOnce, ct))
            {
                return CommandResult.Rejected("Could not reach the controller.");
            }

            if (await Finished(completion.Task, SettingsTimeout, ct) is not { } result)
            {
                timedOut = true;
                return CommandResult.Unconfirmed(
                    "The controller did not answer. Its reply can be lost, so check the settings before trying again.");
            }

            return result.Success
                ? CommandResult.Applied("Settings saved")
                : CommandResult.RefusedBy(result.Errors, "The controller rejected the edit.");
        }
        finally
        {
            if (timedOut)
            {
                // These controllers send no correlation id, so a late reply would otherwise be read as
                // the answer to whatever edit came next. Swallow it while still holding the gate.
                _ = await Finished(completion.Task, LateReplyDrain, CancellationToken.None);
            }

            unsubscribe(Handler);
            gate.Release();
        }
    }

    // ---------------- tank heater override ----------------

    public Task<CommandResult> TankOverrideAsync(TankOverrideRequest request, string client, CancellationToken ct) =>
        RecordedAsync(
            "tankHeat.override",
            request.Minutes is { } minutes ? $"{request.Mode} {minutes} min" : request.Mode,
            client,
            () => TankOverrideCoreAsync(request, ct));

    /// <summary>
    /// Holds the tank heaters on or off for a while, or hands them back to the thresholds. The controller
    /// owns the override — including the 33 °F floor that ends an "off" early — so this only asks for it.
    /// Unlike a threshold edit it does not restart the controller's loop, so it needs none of the care
    /// <see cref="EditAsync"/> takes.
    /// </summary>
    private async Task<CommandResult> TankOverrideCoreAsync(TankOverrideRequest request, CancellationToken ct)
    {
        if (NotLive(SourceKeys.TankHeat) is { } offline)
        {
            return offline;
        }

        var requestId = Guid.NewGuid().ToString("N");
        var payload = new JsonObject { ["requestId"] = requestId, ["mode"] = request.Mode };
        if (request.Minutes is { } minutes)
        {
            payload["minutes"] = minutes;
        }

        // Taken before the publish, so that if the reply is lost the status can be judged by whether it moved.
        var before = tankHeat.Status?.Override;
        TankHeatStatusDto? after = null;

        var sent = await CorrelatedReply.SendAsync<TankOverrideResultDto>(
            requestId,
            reply => reply.RequestId,
            handler => tankHeat.OverrideResultReceived += handler,
            handler => tankHeat.OverrideResultReceived -= handler,
            // Must not be retained: a retained override would be replayed at the controller's next connect,
            // long after anyone meant it.
            token => tankHeat.PublishAsync(
                tankHeat.OverrideSetTopic, payload.ToJsonString(), MqttQualityOfServiceLevel.AtLeastOnce, token),
            SettingsTimeout,
            time,
            ct,
            // The reply goes out at QoS 0 and can be lost, so ask the broker for the retained status before
            // saying anything at all — still listening, in case the reply was only late.
            onNoReply: async token => after = await tankHeat.RereadStatusAsync(RereadWait, token));

        if (!sent.Published)
        {
            return CommandResult.Rejected("Could not reach the tank heater controller.");
        }

        return sent.Reply is { } reply
            ? ControlOutcome.TankOverride(request, reply)
            : ControlOutcome.TankOverrideWithoutReply(request, before, after);
    }

    // ---------------- diesel heater manager ----------------

    public Task<CommandResult> HeaterConfigAsync(JsonObject edit, string client, CancellationToken ct) =>
        RecordedAsync("dieselHeater.config", edit.ToJsonString(), client, () => HeaterConfigCoreAsync(edit, ct));

    private async Task<CommandResult> HeaterConfigCoreAsync(JsonObject edit, CancellationToken ct)
    {
        if (NotLive(SourceKeys.DieselHeater) is { } offline)
        {
            return offline;
        }

        var requestId = Guid.NewGuid().ToString("N");
        edit["requestId"] = requestId;

        var completion = new TaskCompletionSource<HeaterConfigResultDto>(TaskCreationOptions.RunContinuationsAsynchronously);
        void Handler(HeaterConfigResultDto result)
        {
            if (result.RequestId == requestId)
            {
                completion.TrySetResult(result);
            }
        }

        try
        {
            dieselHeater.ConfigResultReceived += Handler;
            if (!await dieselHeater.PublishAsync(dieselHeater.ConfigSetTopic, edit.ToJsonString(),
                    MqttQualityOfServiceLevel.AtLeastOnce, ct))
            {
                return CommandResult.Rejected("Could not reach the heater manager.");
            }

            if (await Finished(completion.Task, SettingsTimeout, ct) is not { } result)
            {
                return CommandResult.Unconfirmed(
                    "The heater manager did not answer. Its reply can be lost, so check the settings before trying again.");
            }

            return result.Success
                ? CommandResult.Applied("Settings saved")
                : CommandResult.RefusedBy(result.Errors, "The manager rejected the edit.");
        }
        finally
        {
            dieselHeater.ConfigResultReceived -= Handler;
        }
    }

    public Task<CommandResult> HeaterCommandAsync(string command, JsonObject? arguments, string client, CancellationToken ct) =>
        RecordedAsync($"dieselHeater.{command}", arguments?.ToJsonString(), client,
            () => HeaterCommandCoreAsync(command, arguments, ct));

    private async Task<CommandResult> HeaterCommandCoreAsync(string command, JsonObject? arguments, CancellationToken ct)
    {
        if (NotLive(SourceKeys.DieselHeater) is { } offline)
        {
            return offline;
        }

        var requestId = Guid.NewGuid().ToString("N");
        // setHeater goes out rebuilt from what validation passed — whole numbers, and no Heat Level for a
        // heater held off — rather than as the client happened to spell it.
        var payload = command == ControlOutcome.SetHeater && SetHeaterRequest.From(arguments) is { } setHeater
            ? setHeater.ToJson()
            : arguments is null ? new JsonObject() : JsonNode.Parse(arguments.ToJsonString())!.AsObject();
        payload["requestId"] = requestId;
        payload["command"] = command;

        // Taken before the publish, so that if a User Control reply is lost the status can be judged by
        // whether it moved.
        var before = dieselHeater.Status?.UserControl;
        HeaterStatusDto? after = null;

        var sent = await CorrelatedReply.SendAsync<HeaterCommandResultDto>(
            requestId,
            reply => reply.RequestId,
            handler => dieselHeater.CommandResultReceived += handler,
            handler => dieselHeater.CommandResultReceived -= handler,
            token => dieselHeater.PublishAsync(
                dieselHeater.CommandTopic, payload.ToJsonString(), MqttQualityOfServiceLevel.AtLeastOnce, token),
            HeaterCommandTimeout,
            time,
            ct,
            // The status carries User Control outright, so for these two a lost reply can still be settled:
            // ask the broker for the retained status before saying anything, still listening for a late reply.
            onNoReply: ControlOutcome.IsUserControl(command)
                ? async token => after = await dieselHeater.RereadStatusAsync(RereadWait, token)
                : null);

        if (!sent.Published)
        {
            return CommandResult.Rejected("Could not reach the heater manager.");
        }

        if (sent.Reply is not { } result)
        {
            return ControlOutcome.IsUserControl(command)
                ? ControlOutcome.UserControlWithoutReply(command, arguments, before, after)
                : CommandResult.Unconfirmed("The heater manager did not answer within 35 seconds.");
        }

        return result.Success
            ? CommandResult.Applied(ControlOutcome.HeaterApplied(command, arguments))
            : CommandResult.RefusedBy([result.Error], "The manager refused the command.");
    }

    // ---------------- helpers ----------------

    /// <summary>
    /// Runs a command and records it however it ends — including when it throws. The audit log is the
    /// only record of who asked the generator to start, so a command must never leave it silent.
    /// </summary>
    private async Task<CommandResult> RecordedAsync(
        string name,
        string? detail,
        string client,
        Func<Task<CommandResult>> run)
    {
        CommandResult result;
        try
        {
            result = await run();
        }
        catch (OperationCanceledException)
        {
            result = CommandResult.Unconfirmed("The request was canceled before the device answered.");
            audit.Record(name, detail, client, result);
            throw;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Command {Command} failed", name);
            result = CommandResult.Rejected("The dashboard could not complete the command.");
            audit.Record(name, detail, client, result);
            return result;
        }

        audit.Record(name, detail, client, result);
        return result;
    }

    /// <summary>Awaits a reply with a timeout, without leaving the timer running once it has arrived.</summary>
    private static async Task<T?> Finished<T>(Task<T> reply, TimeSpan timeout, CancellationToken ct) where T : class
    {
        using var timer = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var delay = Task.Delay(timeout, timer.Token);
        var completed = await Task.WhenAny(reply, delay);
        await timer.CancelAsync();

        return completed == reply ? await reply : null;
    }

    private string? GeneratorState() => VictronProjection.Generator(cache.Values)?.State;

    private CommandResult? NotLive(string sourceKey)
    {
        var health = tracker.Snapshot().GetValueOrDefault(sourceKey);
        if (health is null)
        {
            // Fail closed: this layer moves physical things.
            return CommandResult.Rejected("That system is not being tracked, so the command was not sent.");
        }

        if (health.Status == SourceHealth.Online)
        {
            return null;
        }

        return CommandResult.Rejected(
            health.Status == SourceHealth.Offline
                ? $"{health.Name} is offline, so the command was not sent."
                : $"{health.Name} is stale, so the command was not sent.");
    }

    private async Task<bool> WaitForAsync(Func<bool> condition, TimeSpan timeout, CancellationToken ct)
    {
        var deadline = time.GetUtcNow() + timeout;
        while (time.GetUtcNow() < deadline)
        {
            if (condition())
            {
                return true;
            }

            try
            {
                await Task.Delay(TimeSpan.FromMilliseconds(200), ct);
            }
            catch (OperationCanceledException)
            {
                logger.LogDebug("Command confirmation was canceled");
                return condition();
            }
        }

        return condition();
    }
}
