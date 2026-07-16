using ZoneDefender.Core.Models;
using ZoneDefender.UI.ViewModels;

namespace ZoneDefender.UI.Tests.ViewModels;

public class RuleRowTests
{
    [Theory]
    [InlineData(@"C:\Windows\System32\svchost.exe", "System")]
    [InlineData(@"C:\Windows\explorer.exe",          "System")]
    [InlineData(@"c:\windows\system32\ntoskrnl.exe", "System")]  // case-insensitive
    [InlineData(@"C:\Program Files\Google\Chrome\chrome.exe", "Applications")]
    [InlineData(@"C:\Program Files (x86)\Steam\steam.exe",    "Applications")]
    [InlineData(@"C:\Users\User\AppData\Local\slack.exe",     "Applications")]
    [InlineData(@"C:\Program Files\ZoneDefender\ui\ZoneDefender.UI.exe", "Applications")]
    public void Category_ClassifiesCorrectly(string path, string expected)
    {
        var row = new RuleRow { ProcessPath = path, Action = RuleAction.Allow };
        Assert.Equal(expected, row.Category);
    }

    [Fact]
    public void CategoryOrder_SystemSortsAfterApplications()
    {
        var system = new RuleRow { ProcessPath = @"C:\Windows\svchost.exe",           Action = RuleAction.Allow };
        var app    = new RuleRow { ProcessPath = @"C:\Program Files\chrome.exe",      Action = RuleAction.Allow };
        Assert.True(system.CategoryOrder > app.CategoryOrder);
    }

    [Fact]
    public void CategoryOrder_AllApplicationsHaveSameOrder()
    {
        var chrome = new RuleRow { ProcessPath = @"C:\Program Files\chrome.exe", Action = RuleAction.Allow };
        var slack  = new RuleRow { ProcessPath = @"C:\Users\User\slack.exe",     Action = RuleAction.Allow };
        Assert.Equal(chrome.CategoryOrder, slack.CategoryOrder);
    }

    [Fact]
    public void Category_IsUnanswered_WhenIsAttemptTrue()
    {
        var row = new RuleRow { ProcessPath = @"C:\Program Files\chrome.exe", IsAttempt = true };
        Assert.Equal("Unanswered", row.Category);
    }

    [Fact]
    public void CategoryOrder_IsMinusOne_WhenIsAttemptTrue()
    {
        var row = new RuleRow { ProcessPath = @"C:\Program Files\chrome.exe", IsAttempt = true };
        Assert.Equal(-1, row.CategoryOrder);
    }

    [Fact]
    public void CategoryOrder_UnansweredSortsBeforeApplicationsAndSystem()
    {
        var unanswered = new RuleRow { ProcessPath = @"C:\Program Files\chrome.exe", IsAttempt = true };
        var app        = new RuleRow { ProcessPath = @"C:\Program Files\chrome.exe", Action = RuleAction.Allow };
        var system     = new RuleRow { ProcessPath = @"C:\Windows\svchost.exe",       Action = RuleAction.Allow };
        Assert.True(unanswered.CategoryOrder < app.CategoryOrder);
        Assert.True(unanswered.CategoryOrder < system.CategoryOrder);
    }

    [Fact]
    public void Action_DefaultsToNull_WhenIsAttemptTrue()
    {
        var row = new RuleRow { IsAttempt = true };
        Assert.Null(row.Action);
    }
}
