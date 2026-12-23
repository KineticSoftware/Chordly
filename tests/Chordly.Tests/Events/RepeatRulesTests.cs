using System.Globalization;
using Chordly.Events;
using ModelContextProtocol;

namespace Chordly.Tests.Events;

/// <summary>The repeat words and the rules they become.</summary>
public class RepeatRulesTests
{
    private static DateTimeOffset At(string time) => DateTimeOffset.Parse(time, CultureInfo.InvariantCulture);

    [Theory]
    [InlineData("daily", 3, 1, null)]
    [InlineData("weekdays", 3, 1, "[0,1,2,3,4]")]
    [InlineData("weekly", 2, 1, "[4]")]
    [InlineData("every_other_week", 2, 2, "[4]")]
    public void A_repeat_word_becomes_the_rule_Discord_expects(string word, int frequency, int interval, string? weekdays)
    {
        // 2027-01-15 is a Friday.
        var rule = RepeatRules.Rule(word, At("2027-01-15T18:00:00Z"));

        Assert.Equal("2027-01-15T18:00:00Z", (string?)rule["start"]);
        Assert.Equal(frequency, (int?)rule["frequency"]);
        Assert.Equal(interval, (int?)rule["interval"]);
        Assert.Equal(weekdays, rule["by_weekday"]?.ToJsonString());
        Assert.Null(rule["by_n_weekday"]);
        Assert.Null(rule["by_month"]);
    }

    [Fact]
    public void Monthly_repeats_on_the_same_weekday_of_the_month_and_yearly_on_the_same_date()
    {
        var monthly = RepeatRules.Rule("monthly", At("2027-01-15T18:00:00Z"));
        Assert.Equal(1, (int?)monthly["frequency"]);
        Assert.Equal("""[{"n":3,"day":4}]""", monthly["by_n_weekday"]?.ToJsonString());

        // The 29th to the 31st fall in the fifth week, which Discord reads as the last one.
        var late = RepeatRules.Rule("monthly", At("2027-01-31T18:00:00Z"));
        Assert.Equal("""[{"n":5,"day":6}]""", late["by_n_weekday"]?.ToJsonString());

        var yearly = RepeatRules.Rule("yearly", At("2027-03-09T18:00:00Z"));
        Assert.Equal(0, (int?)yearly["frequency"]);
        Assert.Equal("[3]", yearly["by_month"]?.ToJsonString());
        Assert.Equal("[9]", yearly["by_month_day"]?.ToJsonString());

        // The day is read in UTC: 23:30 at UTC-5 on Friday is already Saturday there.
        var shifted = RepeatRules.Rule("weekly", At("2027-01-15T23:30:00-05:00"));
        Assert.Equal("[5]", shifted["by_weekday"]?.ToJsonString());
        Assert.Equal("2027-01-16T04:30:00Z", (string?)shifted["start"]);
    }

    [Fact]
    public void Words_are_read_loosely_and_said_back_in_plain_text()
    {
        Assert.Equal("every_other_week", RepeatRules.Choice(" Every-Other-Week "));
        Assert.Equal("every other week", RepeatRules.Name("every_other_week"));
        Assert.Equal("stopped", RepeatRules.Name("none"));
        Assert.Throws<McpException>(() => RepeatRules.Choice("hourly"));
        Assert.Throws<McpException>(() => RepeatRules.Rule("none", At("2027-01-15T18:00:00Z")));
    }
}
