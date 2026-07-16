using ZoneDefender.Core.Models;

namespace ZoneDefender.Core.Tests.Models;

public class RuleTests
{
    [Fact]
    public void Rule_MatchesProcessPath_CaseInsensitive()
    {
        var rule = new Rule { ProcessPath = @"C:\Windows\System32\wget.exe", Action = RuleAction.Allow };
        Assert.True(rule.Matches(@"c:\windows\system32\wget.exe"));
    }

    [Fact]
    public void Rule_DoesNotMatch_DifferentPath()
    {
        var rule = new Rule { ProcessPath = @"C:\Windows\System32\wget.exe", Action = RuleAction.Allow };
        Assert.False(rule.Matches(@"C:\Windows\System32\curl.exe"));
    }

    [Fact]
    public void Rule_DefaultAction_IsBlock()
    {
        var rule = new Rule();
        Assert.Equal(RuleAction.Block, rule.Action);
    }

    [Fact]
    public void UnansweredConnectionAttempt_CanSetProtocol()
    {
        var attempt = new UnansweredConnectionAttempt { Protocol = ConnectionProtocol.TCP };
        Assert.Equal(ConnectionProtocol.TCP, attempt.Protocol);
    }
}
