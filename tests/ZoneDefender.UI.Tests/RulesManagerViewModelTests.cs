using ZoneDefender.Core.IPC;
using ZoneDefender.Core.Models;
using ZoneDefender.UI.Pipe;
using ZoneDefender.UI.ViewModels;

namespace ZoneDefender.UI.Tests;

public class RulesManagerViewModelTests
{
    private static RulesManagerViewModel MakeVm() =>
        new(new PipeClient(), new Serilog.Core.LoggingLevelSwitch());

    [Fact]
    public void IsSettingsOpen_IsFalse_ByDefault()
    {
        var vm = MakeVm();
        Assert.False(vm.IsSettingsOpen);
    }

    [Fact]
    public void IsRulesViewVisible_IsTrue_ByDefault()
    {
        var vm = MakeVm();
        Assert.True(vm.IsRulesViewVisible);
    }

    [Fact]
    public void WindowTitle_IsRulesManager_ByDefault()
    {
        var vm = MakeVm();
        Assert.Equal("ZoneDefender — Rules Manager", vm.WindowTitle);
    }

    [Fact]
    public void OpenSettingsCommand_SetsIsSettingsOpen()
    {
        var vm = MakeVm();
        vm.OpenSettingsCommand.Execute(null);
        Assert.True(vm.IsSettingsOpen);
    }

    [Fact]
    public void OpenSettingsCommand_HidesRulesView()
    {
        var vm = MakeVm();
        vm.OpenSettingsCommand.Execute(null);
        Assert.False(vm.IsRulesViewVisible);
    }

    [Fact]
    public void OpenSettingsCommand_ChangesWindowTitle()
    {
        var vm = MakeVm();
        vm.OpenSettingsCommand.Execute(null);
        Assert.Equal("ZoneDefender — Settings", vm.WindowTitle);
    }

    [Fact]
    public void CloseSettingsCommand_RestoresRulesView()
    {
        var vm = MakeVm();
        vm.OpenSettingsCommand.Execute(null);
        vm.CloseSettingsCommand.Execute(null);
        Assert.False(vm.IsSettingsOpen);
        Assert.True(vm.IsRulesViewVisible);
        Assert.Equal("ZoneDefender — Rules Manager", vm.WindowTitle);
    }

    // ── ApplySnapshot ──────────────────────────────────────────────────────────

    [Fact]
    public void ApplySnapshot_MapsAttempts_AsIsAttemptTrueRows()
    {
        var vm   = MakeVm();
        var snap = new RulesSnapshot
        {
            Rules = [],
            UnansweredAttempts =
            [
                new AttemptDto(1, @"C:\foo.exe", "foo.exe", "1.2.3.4", 80,
                               ConnectionProtocol.TCP, DateTime.UtcNow)
            ]
        };
        vm.ApplySnapshot(snap);
        var row = Assert.Single(vm.Rules);
        Assert.True(row.IsAttempt);
        Assert.Equal(1, row.AttemptId);
        Assert.Equal(@"C:\foo.exe", row.ProcessPath);
        Assert.Null(row.Action);
    }

    [Fact]
    public void ApplySnapshot_MapsRules_AsIsAttemptFalseRows()
    {
        var vm   = MakeVm();
        var snap = new RulesSnapshot
        {
            Rules = [new RuleDto(5, @"C:\bar.exe", RuleAction.Allow, DateTime.UtcNow, DateTime.UtcNow)],
            UnansweredAttempts = []
        };
        vm.ApplySnapshot(snap);
        var row = Assert.Single(vm.Rules);
        Assert.False(row.IsAttempt);
        Assert.Equal(RuleAction.Allow, row.Action);
    }

    [Fact]
    public void ApplySnapshot_SetsIsUpdatingFalse_WhenDone()
    {
        var vm = MakeVm();
        vm.ApplySnapshot(new RulesSnapshot { Rules = [], UnansweredAttempts = [] });
        Assert.False(vm.IsUpdating);
    }

    // ── DeleteRule guard ────────────────────────────────────────────────────────

    [Fact]
    public void DeleteRule_IsNoOp_WhenIsAttemptTrue()
    {
        var vm      = MakeVm();
        var attempt = new RuleRow { IsAttempt = true, AttemptId = 42, ProcessPath = @"C:\foo.exe" };
        vm.Rules.Add(attempt);
        vm.DeleteRule(attempt);
        Assert.Contains(attempt, vm.Rules);
    }

    [Fact]
    public void DeleteRule_RemovesRow_WhenIsAttemptFalse()
    {
        var vm   = MakeVm();
        var rule = new RuleRow { Id = 1, ProcessPath = @"C:\foo.exe", Action = RuleAction.Allow };
        vm.Rules.Add(rule);
        vm.DeleteRule(rule);
        Assert.DoesNotContain(rule, vm.Rules);
    }

    // ── ResolveAttempt ──────────────────────────────────────────────────────────

    [Fact]
    public void ResolveAttempt_SetsPendingResolution_AndLeavesRowInRules()
    {
        var vm  = MakeVm();
        var row = new RuleRow { IsAttempt = true, AttemptId = 7, ProcessPath = @"C:\foo.exe" };
        vm.Rules.Add(row);
        vm.ResolveAttempt(row, RuleAction.Allow);
        Assert.True(row.IsPendingResolution);
        Assert.Contains(row, vm.Rules);
    }
}
