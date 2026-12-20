using Chordly.Access;
using NetCord;

namespace Chordly.Tests.Access;

/// <summary>Reading permission names and raw bitfields.</summary>
public class PermissionNamesTests
{
    [Theory]
    [InlineData("VIEW_CHANNEL", Permissions.ViewChannel)]
    [InlineData("message_send", Permissions.SendMessages)]
    [InlineData("SendMessages", Permissions.SendMessages)]
    [InlineData("Send Messages", Permissions.SendMessages)]
    [InlineData("VOICE_CONNECT, VOICE_SPEAK", Permissions.Connect | Permissions.Speak)]
    [InlineData("MANAGE_PERMISSIONS", Permissions.ManageRoles)]
    [InlineData("MODERATE_MEMBERS", Permissions.ModerateUsers)]
    public void Permission_names_are_understood_in_three_styles(string names, Permissions expected)
    {
        Assert.Equal(expected, PermissionNames.ParseNames(names, "p"));
    }

    [Fact]
    public void Raw_bitfields_must_be_digits_and_blank_means_not_given()
    {
        Assert.Equal((Permissions)66560, PermissionNames.ParseRaw("66560", "p"));
        Assert.Null(PermissionNames.ParseRaw(" ", "p"));
        Assert.Throws<ModelContextProtocol.McpException>(() => PermissionNames.ParseRaw("-1", "p"));
        Assert.Throws<ModelContextProtocol.McpException>(() => PermissionNames.ParseRaw("0x10", "p"));
        Assert.Throws<ModelContextProtocol.McpException>(() => PermissionNames.ParseNames("MAKE_COFFEE", "p"));
    }
}
