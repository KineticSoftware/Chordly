using System.Text;
using Chordly.Tests.Support;

namespace Chordly.Tests.Live;

/// <summary>Which bots the live run may use, and that nothing about them gets into the report.</summary>
public class LiveAccountsTests
{
    private const string Bot = "111111111111111111", Member = "222222222222222222", Target = "555555555555555555";

    private static readonly string s_token = Token(Member);

    [Fact]
    public void Both_bots_are_read_from_the_environment()
    {
        var accounts = Read(s_token + "\n", " " + Target);

        Assert.Equal((s_token, Member, Target), (accounts.MemberToken, accounts.Member, accounts.BanTarget));
        Assert.Null(accounts.Problem(Bot));
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData("", "")]
    [InlineData("not a token", "somebody")]
    [InlineData("bm90IGFuIGlk.a.b", "123")]
    public void What_cannot_be_right_counts_as_not_set(string? token, string? target)
    {
        var accounts = Read(token, target);

        Assert.Equal((null, null, null), (accounts.MemberToken, accounts.Member, accounts.BanTarget));
        Assert.Null(accounts.Problem(Bot));
    }

    [Theory]
    [InlineData(Bot, Target, LiveAccounts.MemberVariable)]
    [InlineData(Member, Member, LiveAccounts.BanVariable)]
    [InlineData(Member, Bot, LiveAccounts.BanVariable)]
    public void One_bot_cannot_be_two_of_them(string member, string target, string variable)
    {
        var problem = Read(Token(member), target).Problem(Bot);

        Assert.StartsWith(variable, problem, StringComparison.Ordinal);
        Assert.DoesNotContain(member, problem, StringComparison.Ordinal);
        Assert.DoesNotContain(target, problem, StringComparison.Ordinal);
    }

    /// <summary>The member bot and the ban target may be none of the test bots, also not one that this run does not use.</summary>
    /// <param name="member">ID of the member bot.</param>
    /// <param name="target">ID of the ban target.</param>
    /// <param name="variable">The variable that is wrong.</param>
    [Theory]
    [InlineData("333333333333333333", Target, LiveAccounts.MemberVariable)]
    [InlineData(Member, "333333333333333333", LiveAccounts.BanVariable)]
    public void Another_test_bot_cannot_be_one_of_them(string member, string target, string variable)
        => Assert.StartsWith(variable, LiveSmokeTests.AccountsProblem(Read(Token(member), target), Bot, name => name == LiveTestBot.Variable(2) ? Token("333333333333333333") : null), StringComparison.Ordinal);

    [Fact]
    public void A_note_holds_neither_the_ids_nor_the_token()
    {
        var note = $"User {Member} with {s_token} and user {Target}";

        Assert.Equal("User (the member bot) with (token) and user (the ban target)", Read(s_token, Target).Hide(note));
        Assert.Equal(note, new LiveAccounts(null, null).Hide(note));
    }

    [Fact]
    public void The_id_is_in_the_token() => Assert.Equal(Bot, LiveAccounts.IdOf(FakeDiscordHandler.Token));

    [Theory]
    [InlineData(null)]
    [InlineData("a.b")]
    [InlineData("!!.b.c")]
    [InlineData("aGVsbG8.b.c")]
    public void What_is_no_bot_token_has_no_id(string? token) => Assert.Null(LiveAccounts.IdOf(token));

    private static string Token(string id) => Convert.ToBase64String(Encoding.UTF8.GetBytes(id)).TrimEnd('=') + ".abcdef.0123456789";

    private static LiveAccounts Read(string? token, string? target)
        => LiveAccounts.Read(name => name switch { LiveAccounts.MemberVariable => token, LiveAccounts.BanVariable => target, _ => null });
}
