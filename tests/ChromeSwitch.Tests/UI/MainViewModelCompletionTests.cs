using ChromeSwitch.Core.Models;
using ChromeSwitch.UI.Services;
using ChromeSwitch.UI.ViewModels;
using Xunit;

namespace ChromeSwitch.Tests.Ui;

public sealed class MainViewModelCompletionTests
{
    [Fact]
    public async Task 保存与删除规则保留账号和图标所在的行以及目录告警()
    {
        var context = new MainTestContext();
        context.Catalog.Warnings.Add(new UserError("TEST_WARNING", "目录提示"));
        var vm = context.ViewModel;
        await vm.InitializeAsync();
        var account = vm.ChromeItems[0];
        var browser = vm.OtherItems[0];
        vm.RuleFilterText = "unrelated";
        vm.NewRule();
        vm.EditorRule!.EditHost = "example.com";

        await vm.SaveRuleAsync();
        Assert.Same(Assert.Single(vm.FilteredRules), vm.SelectedRule);
        Assert.Same(account, vm.ChromeItems[0]);
        Assert.Equal("规则已保存。", vm.StatusMessage);

        context.Dialogs.ConfirmResult = true;
        await vm.DeleteRuleAsync();
        Assert.Same(browser, vm.OtherItems[0]);
        Assert.Null(vm.EditorRule);
        Assert.Null(vm.SelectedRule);
        Assert.Empty(vm.Rules);
        Assert.Equal(1, context.Catalog.LoadCalls);
        Assert.Contains("目录提示", vm.LoadIssues);
    }

    [Fact]
    public async Task 预览齿轮返回原编辑器并保留未保存规则()
    {
        var context = new MainTestContext();
        await context.ViewModel.InitializeAsync();
        context.ViewModel.NewRule();
        var editor = context.ViewModel.EditorRule!;
        editor.EditHost = "draft.example";
        context.PickerDialogs.Exit = PickerExit.OpenManagement;

        await context.ViewModel.PreviewAsync();

        Assert.Single(context.PickerDialogs.Plans);
        Assert.Equal(1, context.Config.LoadCalls);
        Assert.Same(editor, context.ViewModel.EditorRule);
        Assert.Equal("draft.example", editor.EditHost);
        Assert.Equal(0, context.Rules.UpsertCalls);
    }

    [Fact]
    public async Task 自动保存期间连续修改会合并为最后一次写入()
    {
        var context = new MainTestContext();
        var vm = context.ViewModel;
        await vm.InitializeAsync();
        vm.AutoSavePreferences = true;
        var pending = new TaskCompletionSource<OperationResult<AppConfig>>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        context.Config.SaveChromeHandler = _ => pending.Task;
        context.Config.SaveOtherHandler = _ => pending.Task;

        vm.SetChromeHidden(vm.ChromeItems[0], true);
        vm.SetOtherHidden(vm.OtherItems[0], true);
        var chrome = vm.SaveChromeAsync();
        var other = vm.SaveOtherAsync();
        vm.SetChromeHidden(vm.ChromeItems[0], false);
        vm.SetChromeHidden(vm.ChromeItems[1], true);
        vm.SetOtherHidden(vm.OtherItems[0], false);
        await vm.SaveChromeAsync();
        await vm.SaveOtherAsync();
        context.Config.SaveChromeHandler = null;
        context.Config.SaveOtherHandler = null;
        pending.SetResult(OperationResult<AppConfig>.Success(AppConfig.Empty));
        await Task.WhenAll(chrome, other);

        Assert.Equal(2, context.Config.SaveChromeCalls);
        Assert.Equal(2, context.Config.SaveOtherCalls);
        Assert.Equal(["Profile 1"], context.Config.SavedChrome!.Hidden);
        Assert.Empty(context.Config.SavedOther!.Hidden);
        Assert.False(vm.ChromeDirty);
        Assert.False(vm.OtherDirty);
    }

    [Fact]
    public async Task 预览完成后配置规则目录和注册状态全部刷新()
    {
        var context = new MainTestContext();
        await context.ViewModel.InitializeAsync();
        var before = (
            context.Config.LoadCalls,
            context.Rules.LoadCalls,
            context.Catalog.LoadCalls,
            context.Registration.StatusCalls);

        await context.ViewModel.PreviewAsync();

        Assert.Equal(before.Item1 + 1, context.Config.LoadCalls);
        Assert.Equal(before.Item2 + 1, context.Rules.LoadCalls);
        Assert.Equal(before.Item3 + 1, context.Catalog.LoadCalls);
        Assert.Equal(before.StatusCalls + 1, context.Registration.StatusCalls);
    }

    [Fact]
    public async Task 预览未选择并取消时零浏览器零规则零注册写副作用()
    {
        var context = new MainTestContext();
        await context.ViewModel.InitializeAsync();
        FakeLinkHandlingService? links = null;
        var clipboard = new FakeClipboardService();
        context.PickerDialogs.Handler = plan =>
        {
            links = new FakeLinkHandlingService();
            var picker = new PickerViewModel(
                plan.Session!,
                plan.Catalog!,
                plan.CanRememberHost,
                plan.Warnings,
                links,
                clipboard,
                context.Dialogs);
            picker.Cancel();
            return Task.CompletedTask;
        };

        await context.ViewModel.PreviewAsync();

        Assert.NotNull(links);
        Assert.Empty(links!.Calls);
        Assert.Empty(clipboard.Texts);
        Assert.Equal(0, context.Rules.UpsertCalls);
        Assert.Equal(0, context.Rules.DeleteCalls);
        Assert.Equal(0, context.Registration.RegisterCalls);
        Assert.Equal(0, context.Registration.CleanupCalls);
        Assert.Equal(0, context.Config.SaveChromeCalls);
        Assert.Equal(0, context.Config.SaveOtherCalls);
    }

    [Fact]
    public async Task 规则已保存但启动失败的预览终态仍刷新管理数据()
    {
        var context = new MainTestContext();
        await context.ViewModel.InitializeAsync();
        var rulesBefore = context.Rules.LoadCalls;
        var registrationBefore = context.Registration.StatusCalls;
        context.PickerDialogs.Handler = async plan =>
        {
            var links = new FakeLinkHandlingService();
            links.Handler = async (session, target, remember, mode) =>
            {
                await context.Rules.UpsertAsync(session.Url.NormalizedHost, target, CancellationToken.None);
                return OperationResult<LinkCompletion>.Failure(
                    new UserError("LAUNCH_FAILED_RULE_SAVED", "规则已保存，但启动失败"));
            };
            var picker = new PickerViewModel(
                plan.Session!,
                plan.Catalog!,
                plan.CanRememberHost,
                plan.Warnings,
                links,
                new FakeClipboardService(),
                context.Dialogs);
            picker.RememberHost = true;
            await picker.SelectNumberAsync(1, false);
            Assert.Equal(PickerState.Completed, picker.State);
        };

        await context.ViewModel.PreviewAsync();

        Assert.True(context.Rules.LoadCalls > rulesBefore);
        Assert.True(context.Registration.StatusCalls > registrationBefore);
        Assert.Equal("example.com", Assert.Single(context.ViewModel.Rules).Host);
        Assert.Contains(context.Dialogs.Errors, message => message.Contains("规则已保存"));
    }

    [Fact]
    public async Task 其他浏览器保存失败保留dirty和编辑值()
    {
        var context = new MainTestContext();
        await context.ViewModel.InitializeAsync();
        var browser = context.ViewModel.OtherItems.Single();
        context.ViewModel.SetOtherHidden(browser, true);
        context.Config.SaveError = new UserError("JSON_WRITE", "目录不可写");

        await context.ViewModel.SaveOtherAsync();

        Assert.True(context.ViewModel.OtherDirty);
        Assert.True(browser.IsHidden);
        Assert.Contains("尚未保存", context.ViewModel.OtherDirtyText);
        Assert.Contains("目录不可写", Assert.Single(context.Dialogs.Errors));
    }

    [Fact]
    public async Task 规则保存和删除失败均保留编辑内容且提示中文()
    {
        var context = new MainTestContext();
        await context.ViewModel.InitializeAsync();
        context.ViewModel.NewRule();
        context.ViewModel.EditorRule!.EditHost = "example.com";
        context.Rules.WriteError = new UserError("JSON_WRITE", "规则文件不可写");

        await context.ViewModel.SaveRuleAsync();

        Assert.Equal("example.com", context.ViewModel.EditorRule.EditHost);
        Assert.Contains("规则未保存", context.ViewModel.StatusMessage);
        context.Rules.WriteError = null;
        await context.ViewModel.SaveRuleAsync();
        context.ViewModel.SelectedRule = context.ViewModel.Rules.Single();
        context.Rules.WriteError = new UserError("JSON_WRITE", "删除时文件不可写");

        await context.ViewModel.DeleteRuleAsync();

        Assert.NotNull(context.ViewModel.EditorRule);
        Assert.Single(context.ViewModel.Rules);
        Assert.Contains("规则未删除", context.ViewModel.StatusMessage);
        Assert.Contains("删除时文件不可写", context.Dialogs.Errors[^1]);
    }

    [Fact]
    public async Task 仅修改规则目标时提交新目标而不新增重复主机()
    {
        var context = new MainTestContext();
        await context.ViewModel.InitializeAsync();
        context.ViewModel.NewRule();
        context.ViewModel.EditorRule!.EditHost = "example.com";
        await context.ViewModel.SaveRuleAsync();
        context.ViewModel.SelectedRule = context.ViewModel.Rules.Single();
        context.ViewModel.EditorRule!.SelectedTarget = context.ViewModel.TargetOptions.Single(
            option => option.Target.Kind == OpenTargetKind.OtherBrowser);

        await context.ViewModel.SaveRuleAsync();

        var rule = Assert.Single(context.ViewModel.Rules);
        Assert.Equal("example.com", rule.Host);
        Assert.Equal(OpenTargetKind.OtherBrowser, rule.Target.Kind);
        Assert.Equal("Firefox", rule.Target.Id);
    }

    [Fact]
    public void 注册设置和清理失败如实反馈且清理可取消()
    {
        var context = new MainTestContext();
        context.Registration.RegisterError = new UserError("REG_FAILED", "注册表不可用");
        context.Settings.Error = new UserError("SETTINGS_OPEN_FAILED", "设置页无法打开");
        context.Registration.CleanupError = new UserError("REG_CLEANUP_FAILED", "清理失败");

        context.ViewModel.Register();
        Assert.Contains("注册失败", context.ViewModel.StatusMessage);
        context.ViewModel.OpenSettings();
        Assert.Contains("设置页无法打开", context.ViewModel.StatusMessage);
        context.ViewModel.Cleanup();

        Assert.Equal(3, context.Dialogs.Errors.Count);
        Assert.All(context.Dialogs.Errors, message => Assert.Matches("[\\p{IsCJKUnifiedIdeographs}]", message));
        Assert.Contains("清理失败", context.ViewModel.StatusMessage);
        var cleanupCalls = context.Registration.CleanupCalls;
        context.Dialogs.ConfirmResult = false;
        context.ViewModel.Cleanup();
        Assert.Equal(cleanupCalls, context.Registration.CleanupCalls);
    }
}
