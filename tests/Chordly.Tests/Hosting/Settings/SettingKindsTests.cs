using Chordly.Configuration;
using Chordly.Hosting.Settings;
using Microsoft.Extensions.Configuration;

namespace Chordly.Tests.Hosting.Settings;

public class SettingKindsTests
{
    private static IConfiguration Build(string key, string value)
        => new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { [key] = value }).Build();

    /// <summary>Every option that is not text, as its configuration key and whether it is a number.</summary>
    private static IEnumerable<(string Key, bool IsNumber)> NotTextOptions(Type type, string path)
    {
        foreach (var property in type.GetProperties())
        {
            var key = $"{path}:{property.Name}";
            var kind = Nullable.GetUnderlyingType(property.PropertyType) ?? property.PropertyType;
            if (kind == typeof(string))
            {
                continue;
            }

            if (kind.IsClass)
            {
                foreach (var nested in NotTextOptions(kind, key))
                {
                    yield return nested;
                }

                continue;
            }

            Assert.True(kind == typeof(bool) || kind == typeof(int), $"{key} is a {kind.Name}: teach SettingKinds to check it.");
            yield return (key, kind == typeof(int));
        }
    }

    [Fact]
    public void Every_option_that_is_not_text_is_checked()
        => Assert.Equal(
            NotTextOptions(typeof(ChordlyOptions), ChordlyOptions.SectionName).OrderBy(o => o.Key, StringComparer.Ordinal),
            SettingKinds.NotText.Select(s => (s.Key, s.IsNumber)).OrderBy(o => o.Key, StringComparer.Ordinal));

    [Fact]
    public void Each_variable_is_the_one_that_sets_its_key()
    {
        foreach (var (key, variable, _) in SettingKinds.NotText)
        {
            if (variable is null)
            {
                continue;
            }

            var configuration = new ConfigurationBuilder()
                .AddDiscordEnvironmentAliases(name => name == variable ? "a value" : null)
                .Build();

            Assert.Equal("a value", configuration[key]);
        }
    }

    [Theory]
    [InlineData("Discord:Tools:ReadOnly", "yes", "CHORDLY_READONLY (Discord:Tools:ReadOnly) must be true or false.")]
    [InlineData("Discord:Presence:HoldSeconds", "soon", "CHORDLY_PRESENCE_HOLD_SECONDS (Discord:Presence:HoldSeconds) must be a whole number.")]
    [InlineData("Discord:ToolCallTimeoutSeconds", "2m", "Discord:ToolCallTimeoutSeconds must be a whole number.")]
    public void A_value_of_the_wrong_kind_names_the_setting_and_not_the_value(string key, string value, string expected)
        => Assert.Equal(expected, SettingKinds.Problem(Build(key, value)));

    [Theory]
    [InlineData("Discord:Tools:ReadOnly", "TRUE")]
    [InlineData("Discord:Persona:Enabled", " false ")]
    [InlineData("Discord:Persona:Enabled", "")]
    [InlineData("Discord:Presence:HoldSeconds", " 90 ")]
    [InlineData("Discord:ToolCallTimeoutSeconds", "-1")]
    [InlineData("Discord:Presence:Status", "yes")]
    public void A_value_the_binder_can_read_is_left_alone(string key, string value)
        => Assert.Null(SettingKinds.Problem(Build(key, value)));
}
