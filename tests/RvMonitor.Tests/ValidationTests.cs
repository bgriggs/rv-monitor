using System.Text.Json.Nodes;
using RvMonitor.Server.Api;

namespace RvMonitor.Tests;

/// <summary>
/// The devices validate their own settings, but an edit that could never be accepted should not be
/// published at all: every edit the tank controller receives restarts its control loop and switches the
/// heaters off for a moment.
/// </summary>
public class ValidationTests
{
    private static JsonObject Json(string text) => JsonNode.Parse(text)!.AsObject();

    [Fact]
    public void An_empty_edit_is_refused_rather_than_cycling_the_heaters()
    {
        Assert.NotNull(Validation.TankHeat(Json("{}")));
        Assert.NotNull(Validation.Circulate(Json("{}")));
        Assert.NotNull(Validation.Heater(Json("{}")));
    }

    [Fact]
    public void Tank_thresholds_in_range_pass()
    {
        Assert.Null(Validation.TankHeat(Json("""{"TempThresholdDegF":34,"TempThresholdOffDegF":34.5}""")));
    }

    [Fact]
    public void Tank_thresholds_must_not_cross()
    {
        var error = Validation.TankHeat(Json("""{"TempThresholdDegF":36,"TempThresholdOffDegF":34}"""));

        Assert.Contains("above the on threshold", error);
    }

    [Theory]
    [InlineData("""{"TempThresholdDegF":-50}""")]
    [InlineData("""{"TempThresholdDegF":"34"}""")]
    [InlineData("""{"SomethingElse":34}""")]
    public void Tank_edits_outside_the_controllers_own_rules_are_refused(string json)
    {
        Assert.NotNull(Validation.TankHeat(Json(json)));
    }

    [Fact]
    public void Circulation_stages_take_whole_numbers_only()
    {
        Assert.Null(Validation.Circulate(
            Json("""{"Stage1":{"TempThresholdF":36,"CirculateFrequencyMins":20,"CirculateDurationSecs":10}}""")));

        // The controller rejects decimals, so publishing one would only cycle it for nothing.
        Assert.NotNull(Validation.Circulate(Json("""{"Stage1":{"TempThresholdF":36.5}}""")));
        Assert.NotNull(Validation.Circulate(Json("""{"Stage1":{"CirculateDurationSecs":900}}""")));
        Assert.NotNull(Validation.Circulate(Json("""{"Stage3":{"TempThresholdF":10}}""")));
    }

    [Fact]
    public void Heater_settings_follow_the_managers_ranges()
    {
        Assert.Null(Validation.Heater(Json("""
            {"minimumTemperatureF":45,"hysteresisF":5,"faultRetries":3,
             "wakeTarget":{"time":"07:30","temperatureF":67},"holdLimitMins":240,"warmUpMarginMins":20}
            """)));

        Assert.NotNull(Validation.Heater(Json("""{"minimumTemperatureF":90}""")));
        Assert.NotNull(Validation.Heater(Json("""{"hysteresisF":0}""")));
        Assert.NotNull(Validation.Heater(Json("""{"faultRetries":4}""")));
        Assert.NotNull(Validation.Heater(Json("""{"holdLimitMins":5}""")));
        Assert.NotNull(Validation.Heater(Json("""{"unknownThing":1}""")));
    }

    [Fact]
    public void Turning_the_manager_off_is_a_valid_edit()
    {
        Assert.Null(Validation.Heater(Json("""{"enabled":false}""")));
        Assert.NotNull(Validation.Heater(Json("""{"enabled":"no"}""")));
    }

    [Fact]
    public void The_wake_target_time_must_be_a_real_time_of_day()
    {
        Assert.Null(Validation.Heater(Json("""{"wakeTarget":{"time":"07:30"}}""")));
        Assert.NotNull(Validation.Heater(Json("""{"wakeTarget":{"time":"7:30 AM"}}""")));
        Assert.NotNull(Validation.Heater(Json("""{"wakeTarget":{"time":"25:00"}}""")));
    }

    [Fact]
    public void A_fuel_measurement_must_fit_inside_the_tank()
    {
        // The Aux Tank is 24.1 cm deep on the outside.
        Assert.Null(Validation.HeaterCommandArguments(new HeaterCommandRequest("recordFuelMeasurement", Json("""{"fuelDepthCm":18.4}"""))));
        Assert.NotNull(Validation.HeaterCommandArguments(new HeaterCommandRequest("recordFuelMeasurement", Json("""{"fuelDepthCm":60}"""))));
        Assert.NotNull(Validation.HeaterCommandArguments(new HeaterCommandRequest("recordFuelMeasurement", Json("""{"fuelDepthCm":0}"""))));
        Assert.NotNull(Validation.HeaterCommandArguments(new HeaterCommandRequest("recordFuelMeasurement", null)));
    }

    [Fact]
    public void Away_must_say_which_way()
    {
        Assert.Null(Validation.HeaterCommandArguments(new HeaterCommandRequest("setAway", Json("""{"away":true}"""))));
        Assert.NotNull(Validation.HeaterCommandArguments(new HeaterCommandRequest("setAway", null)));
    }

    [Fact]
    public void Commands_without_arguments_need_none()
    {
        Assert.Null(Validation.HeaterCommandArguments(new HeaterCommandRequest("endHold", null)));
        Assert.Null(Validation.HeaterCommandArguments(new HeaterCommandRequest("releaseOverride", null)));
        Assert.Null(Validation.HeaterCommandArguments(new HeaterCommandRequest("releaseUserControl", null)));
    }

    [Theory]
    [InlineData("""{"mode":"on","minutes":240}""")]
    [InlineData("""{"mode":"off","minutes":1}""")]
    [InlineData("""{"mode":"off","minutes":720}""")]
    [InlineData("""{"mode":"on","minutes":60.0}""")]
    public void A_tank_override_for_a_whole_number_of_minutes_up_to_12_hours_passes(string json)
    {
        Assert.Null(Validation.TankOverride(Json(json)));
    }

    [Theory]
    [InlineData("""{"mode":"auto"}""")]
    [InlineData("""{"mode":"auto","minutes":null}""")]
    // The controller ignores minutes for auto. "Back to normal" must not fail over a field nobody reads.
    [InlineData("""{"mode":"auto","minutes":5000}""")]
    public void Ending_a_tank_override_needs_no_duration(string json)
    {
        Assert.Null(Validation.TankOverride(Json(json)));
    }

    [Theory]
    [InlineData("""{"mode":"on"}""", "minutes")]
    [InlineData("""{"mode":"off","minutes":0}""", "minutes")]
    [InlineData("""{"mode":"off","minutes":721}""", "minutes")]
    [InlineData("""{"mode":"on","minutes":90.5}""", "minutes")]
    [InlineData("""{"mode":"on","minutes":"60"}""", "minutes")]
    [InlineData("""{"mode":"forever","minutes":60}""", "mode")]
    [InlineData("""{"mode":"ON","minutes":60}""", "mode")]
    [InlineData("""{"mode":true,"minutes":60}""", "mode")]
    [InlineData("""{"minutes":60}""", "mode")]
    [InlineData("""{"mode":"on","minutes":60,"requestId":"mine"}""", "requestId")]
    public void Tank_overrides_outside_the_controllers_rules_are_refused(string json, string naming)
    {
        var error = Validation.TankOverride(Json(json));

        Assert.NotNull(error);
        Assert.Contains(naming, error);
    }

    [Theory]
    [InlineData("""{"on":true,"heatLevel":1,"minutes":60}""")]
    [InlineData("""{"on":true,"heatLevel":4,"minutes":720}""")]
    [InlineData("""{"on":false,"minutes":120}""")]
    // The manager ignores the Heat Level when the heater is to be off, so it is not checked then either.
    [InlineData("""{"on":false,"heatLevel":9,"minutes":120}""")]
    public void Set_heater_follows_the_managers_bounds(string json)
    {
        Assert.Null(Validation.HeaterCommandArguments(new HeaterCommandRequest("setHeater", Json(json))));
    }

    [Theory]
    [InlineData("""{"on":true,"minutes":60}""", "heatLevel")]
    [InlineData("""{"on":true,"heatLevel":0,"minutes":60}""", "heatLevel")]
    [InlineData("""{"on":true,"heatLevel":5,"minutes":60}""", "heatLevel")]
    [InlineData("""{"on":true,"heatLevel":2.5,"minutes":60}""", "heatLevel")]
    [InlineData("""{"on":true,"heatLevel":3}""", "minutes")]
    [InlineData("""{"on":false}""", "minutes")]
    [InlineData("""{"on":false,"minutes":721}""", "minutes")]
    [InlineData("""{"on":true,"heatLevel":3,"minutes":0}""", "minutes")]
    [InlineData("""{"on":"yes","heatLevel":3,"minutes":60}""", "on")]
    [InlineData("""{"heatLevel":3,"minutes":60}""", "on")]
    public void Set_heater_outside_the_managers_bounds_is_refused(string json, string naming)
    {
        var error = Validation.HeaterCommandArguments(new HeaterCommandRequest("setHeater", Json(json)));

        Assert.NotNull(error);
        Assert.Contains(naming, error);
    }

    [Fact]
    public void Set_heater_without_arguments_is_refused()
    {
        Assert.NotNull(Validation.HeaterCommandArguments(new HeaterCommandRequest("setHeater", null)));
    }
}
