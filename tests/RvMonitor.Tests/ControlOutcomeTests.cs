using System.Text.Json.Nodes;
using RvMonitor.Server.Commands;
using RvMonitor.Server.Sources.Controllers;
using RvMonitor.Server.Sources.DieselHeater;

namespace RvMonitor.Tests;

/// <summary>
/// What someone is told after asking for a tank heater override or User Control. Both replies go out at QoS 0,
/// so the rules for a lost one matter as much as the rules for a real one: the retained status can prove a
/// change landed, but it can never prove one did not.
/// </summary>
public class ControlOutcomeTests
{
    private static readonly DateTimeOffset Now = new(2026, 9, 21, 3, 10, 0, TimeSpan.Zero);

    private static readonly TankHeatStatusDto TankStatus =
        ControllerJson.Parse<TankHeatStatusDto>(
            """
            {"asOf":"2026-09-21T03:10:05Z","currentTemperatureF":38.2,"relayIsOn":false,
             "relayChangedAt":"2026-09-21T03:10:00Z","monthlyOnHours":4,"monthlyOnPercent":1,"override":null}
            """)!;

    private static TankHeatOverrideDto Held(string mode, int minutes, DateTimeOffset? from = null) =>
        new(mode, from ?? Now, (from ?? Now).AddMinutes(minutes));

    private static TankHeatStatusDto TankWith(TankHeatOverrideDto? held) => TankStatus with { Override = held };

    // ---------------- tank override, with a reply ----------------

    [Fact]
    public void A_confirmed_override_says_what_it_did()
    {
        var result = ControlOutcome.TankOverride(
            new TankOverrideRequest("off", 240), new TankOverrideResultDto("id", true, [], Held("off", 240)));

        Assert.True(result.Ok);
        Assert.False(result.Unknown);
        Assert.Equal("Tank heaters held off for 4 hours", result.Message);
    }

    [Fact]
    public void A_refused_override_passes_on_the_controllers_reasons()
    {
        var result = ControlOutcome.TankOverride(
            new TankOverrideRequest("off", 60),
            new TankOverrideResultDto("id", false, ["The tanks are at 32.8 °F, at or below the 33 °F freeze floor."], null));

        Assert.False(result.Ok);
        Assert.False(result.Unknown);
        Assert.Contains("freeze floor", result.Message);
    }

    [Fact]
    public void A_devices_own_words_read_as_sentences_under_not_applied()
    {
        // The controllers write their refusals like log lines: lowercase, with no final stop.
        var one = CommandResult.RefusedBy(["the service heats at Heat Level 4 at the Minimum Temperature"], "fallback");
        var two = CommandResult.RefusedBy(["tanks at 32.8 °F", "  no recent reading.  "], "fallback");

        Assert.Equal("The service heats at Heat Level 4 at the Minimum Temperature.", one.Message);
        Assert.Equal("Tanks at 32.8 °F. No recent reading.", two.Message);
        Assert.False(one.Ok);
        Assert.False(one.Unknown);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void A_refusal_with_no_reason_uses_our_own_words(string? reason)
    {
        Assert.Equal(
            "The manager refused the command.",
            CommandResult.RefusedBy([reason], "The manager refused the command.").Message);
        Assert.Equal("Ours.", CommandResult.RefusedBy(null, "Ours.").Message);
    }

    [Fact]
    public void Ending_an_override_says_the_thresholds_are_back()
    {
        var result = ControlOutcome.TankOverride(
            new TankOverrideRequest("auto", null), new TankOverrideResultDto("id", true, [], null));

        Assert.Equal("Tank heaters back on their thresholds", result.Message);
    }

    // ---------------- tank override, reply lost ----------------

    [Fact]
    public void A_lost_reply_is_applied_when_the_status_shows_the_new_override()
    {
        var result = ControlOutcome.TankOverrideWithoutReply(
            new TankOverrideRequest("on", 120), null, TankWith(Held("on", 120)));

        Assert.True(result.Ok);
        Assert.Equal("Tank heaters held on for 2 hours", result.Message);
    }

    [Fact]
    public void A_lost_reply_is_unknown_not_failed_when_the_status_has_not_moved()
    {
        var result = ControlOutcome.TankOverrideWithoutReply(new TankOverrideRequest("off", 120), null, TankWith(null));

        // The controller may simply not have republished yet. "Not applied" would send someone to try again.
        Assert.False(result.Ok);
        Assert.True(result.Unknown);
    }

    [Fact]
    public void An_override_identical_to_the_one_before_proves_nothing()
    {
        var before = Held("off", 60, Now.AddMinutes(-30));

        var result = ControlOutcome.TankOverrideWithoutReply(new TankOverrideRequest("off", 240), before, TankWith(before));

        Assert.True(result.Unknown);
    }

    [Fact]
    public void A_changed_override_of_the_same_mode_is_the_request_landing()
    {
        var before = Held("off", 60, Now.AddMinutes(-30));

        var result = ControlOutcome.TankOverrideWithoutReply(
            new TankOverrideRequest("off", 240), before, TankWith(Held("off", 240)));

        Assert.True(result.Ok);
    }

    [Fact]
    public void An_override_the_other_way_is_not_the_one_asked_for()
    {
        var result = ControlOutcome.TankOverrideWithoutReply(
            new TankOverrideRequest("off", 60), null, TankWith(Held("on", 60)));

        Assert.True(result.Unknown);
    }

    [Fact]
    public void Back_to_auto_is_applied_once_the_status_shows_no_override()
    {
        var result = ControlOutcome.TankOverrideWithoutReply(
            new TankOverrideRequest("auto", null), Held("off", 60), TankWith(null));

        Assert.True(result.Ok);
        Assert.Equal("Tank heaters back on their thresholds", result.Message);
    }

    [Fact]
    public void Back_to_auto_is_unknown_while_the_override_still_shows()
    {
        var result = ControlOutcome.TankOverrideWithoutReply(
            new TankOverrideRequest("auto", null), Held("off", 60), TankWith(Held("off", 60)));

        Assert.True(result.Unknown);
    }

    [Fact]
    public void No_status_at_all_can_prove_nothing()
    {
        Assert.True(ControlOutcome.TankOverrideWithoutReply(new TankOverrideRequest("auto", null), null, null).Unknown);
    }

    // ---------------- User Control ----------------

    private static readonly HeaterStatusDto HeaterStatus =
        ControllerJson.Parse<HeaterStatusDto>(
            """
            {"asOf":"2026-09-21T03:10:05Z","enabled":true,"away":false,"activity":"minimum","rationing":false,
             "clockSynchronized":true,"userControl":null}
            """)!;

    private static JsonObject Args(string json) => JsonNode.Parse(json)!.AsObject();

    private static HeaterUserControlDto Running(bool on, int? level, int minutes, DateTimeOffset? from = null) =>
        new(on, level, from ?? Now, (from ?? Now).AddMinutes(minutes));

    private static HeaterStatusDto HeaterWith(HeaterUserControlDto? control) =>
        HeaterStatus with { Activity = control is null ? "minimum" : "userControl", UserControl = control };

    [Theory]
    [InlineData("""{"on":true,"heatLevel":3,"minutes":120}""", "Heater on at Heat Level 3 for 2 hours")]
    [InlineData("""{"on":false,"minutes":60}""", "Heater held off for 1 hour")]
    [InlineData("""{"on":false,"minutes":90}""", "Heater held off for 90 minutes")]
    public void Set_heater_says_what_it_did(string json, string expected)
    {
        Assert.Equal(expected, ControlOutcome.HeaterApplied("setHeater", Args(json)));
    }

    [Fact]
    public void Set_heater_goes_out_in_whole_numbers_without_a_level_for_a_heater_held_off()
    {
        var on = SetHeaterRequest.From(Args("""{"on":true,"heatLevel":3.0,"minutes":120.0,"extra":1}"""))!.ToJson();
        var off = SetHeaterRequest.From(Args("""{"on":false,"heatLevel":4,"minutes":60}"""))!.ToJson();

        Assert.Equal("""{"on":true,"heatLevel":3,"minutes":120}""", on.ToJsonString());
        // The manager spells it the same way in its own status: an explicit null, never a level.
        Assert.Equal("""{"on":false,"heatLevel":null,"minutes":60}""", off.ToJsonString());
    }

    [Fact]
    public void The_older_heater_commands_keep_their_plain_answer()
    {
        Assert.Equal("Done", ControlOutcome.HeaterApplied("endHold", null));
        Assert.Equal(
            "User Control ended — normal control resumes", ControlOutcome.HeaterApplied("releaseUserControl", null));
    }

    [Fact]
    public void A_lost_set_heater_reply_is_applied_when_the_status_shows_it()
    {
        var result = ControlOutcome.UserControlWithoutReply(
            "setHeater", Args("""{"on":true,"heatLevel":3,"minutes":120}"""), null, HeaterWith(Running(true, 3, 120)));

        Assert.True(result.Ok);
        Assert.Equal("Heater on at Heat Level 3 for 2 hours", result.Message);
    }

    [Fact]
    public void A_different_heat_level_is_not_the_one_asked_for()
    {
        var result = ControlOutcome.UserControlWithoutReply(
            "setHeater", Args("""{"on":true,"heatLevel":3,"minutes":120}"""), null, HeaterWith(Running(true, 2, 120)));

        Assert.True(result.Unknown);
    }

    [Fact]
    public void Holding_off_ignores_the_heat_level()
    {
        var result = ControlOutcome.UserControlWithoutReply(
            "setHeater", Args("""{"on":false,"heatLevel":4,"minutes":60}"""), null, HeaterWith(Running(false, null, 60)));

        Assert.True(result.Ok);
    }

    [Fact]
    public void An_unchanged_user_control_proves_nothing()
    {
        var before = Running(false, null, 60, Now.AddMinutes(-10));

        var result = ControlOutcome.UserControlWithoutReply(
            "setHeater", Args("""{"on":false,"minutes":240}"""), before, HeaterWith(before));

        Assert.True(result.Unknown);
    }

    [Fact]
    public void A_lost_set_heater_reply_is_unknown_not_failed_when_nothing_shows()
    {
        var result = ControlOutcome.UserControlWithoutReply(
            "setHeater", Args("""{"on":true,"heatLevel":1,"minutes":60}"""), null, HeaterWith(null));

        Assert.False(result.Ok);
        Assert.True(result.Unknown);
    }

    [Fact]
    public void A_lost_release_reply_is_settled_by_user_control_being_gone()
    {
        var before = Running(true, 2, 60, Now.AddMinutes(-10));

        Assert.True(ControlOutcome.UserControlWithoutReply("releaseUserControl", null, before, HeaterWith(null)).Ok);
        Assert.True(ControlOutcome.UserControlWithoutReply("releaseUserControl", null, before, HeaterWith(before)).Unknown);
        Assert.True(ControlOutcome.UserControlWithoutReply("releaseUserControl", null, before, null).Unknown);
    }

    [Theory]
    [InlineData("setHeater", true)]
    [InlineData("releaseUserControl", true)]
    [InlineData("releaseOverride", false)]
    [InlineData("endHold", false)]
    public void Only_the_user_control_commands_are_settled_from_the_status(string command, bool settled)
    {
        // The older commands leave nothing in the status that says for certain whether they landed.
        Assert.Equal(settled, ControlOutcome.IsUserControl(command));
    }
}
