using ChromeSwitch.Core.Models;
using ChromeSwitch.UI.ViewModels;
using Xunit;

namespace ChromeSwitch.Tests.Ui;

public sealed class MainViewModelTests
{
    [Fact]
    public async Task 初始化读取配置规则目录和注册状态()
    {
        var context = new MainTestContext();
        context.Config.LoadResult = ConfigReadResult.Success(new AppConfig(
            new ChromeDisplayPreferences([], ["Profile 1"]),
            OtherBrowserDisplayPreferences.Empty));

        await context.ViewModel.InitializeAsync();

        Assert.Equal(2, context.ViewModel.ChromeItems.Count);
        Assert.True(context.ViewModel.ChromeItems.Single(item => item.Id == "Profile 1").IsHidden);
        Assert.Single(context.ViewModel.OtherItems);
        Assert.Equal(1, context.Config.LoadCalls);
        Assert.Equal(1, context.Rules.LoadCalls);
        Assert.Equal(1, context.Catalog.LoadCalls);
        Assert.Contains("尚未注册", context.ViewModel.RegistrationText);
    }

    [Fact]
    public async Task 单个配置致命错误只禁用对应保存功能()
    {
        var context = new MainTestContext();
        context.Config.LoadResult = ConfigReadResult.Failure(
            new UserError("JSON_INVALID", "config.json 损坏"));

        await context.ViewModel.InitializeAsync();

        Assert.False(context.ViewModel.CanSaveConfig);
        Assert.True(context.ViewModel.CanEditRules);
        Assert.Single(context.ViewModel.OtherItems);
        Assert.Contains(context.ViewModel.LoadIssues, message => message.Contains("config.json"));
    }

    [Fact]
    public async Task 移动和隐藏产生dirty并提交完整Chrome偏好()
    {
        var context = new MainTestContext();
        await context.ViewModel.InitializeAsync();
        var second = context.ViewModel.ChromeItems[1];

        context.ViewModel.MoveChrome(second, -1);
        context.ViewModel.SetChromeHidden(second, true);
        await context.ViewModel.SaveChromeAsync();

        Assert.True(context.ViewModel.ChromeDirty == false);
        Assert.Equal(["Profile 1", "Default"], context.Config.SavedChrome!.Order);
        Assert.Equal(["Profile 1"], context.Config.SavedChrome.Hidden);
    }

    [Fact]
    public async Task 配置保存失败保留编辑值和未保存状态()
    {
        var context = new MainTestContext();
        await context.ViewModel.InitializeAsync();
        var second = context.ViewModel.ChromeItems[1];
        context.ViewModel.MoveChrome(second, -1);
        context.Config.SaveError = new UserError("JSON_WRITE", "目录不可写");

        await context.ViewModel.SaveChromeAsync();

        Assert.True(context.ViewModel.ChromeDirty);
        Assert.Equal("Profile 1", context.ViewModel.ChromeItems[0].Id);
        Assert.Contains("尚未保存", context.ViewModel.ChromeDirtyText);
        Assert.Single(context.Dialogs.Errors);
    }

    [Fact]
    public async Task 其他浏览器偏好独立保存()
    {
        var context = new MainTestContext();
        await context.ViewModel.InitializeAsync();
        var browser = context.ViewModel.OtherItems.Single();

        context.ViewModel.SetOtherHidden(browser, true);
        await context.ViewModel.SaveOtherAsync();

        Assert.False(context.ViewModel.OtherDirty);
        Assert.Equal(["Firefox"], context.Config.SavedOther!.Hidden);
        Assert.Null(context.Config.SavedChrome);
    }

    [Fact]
    public async Task 规则新建保存经统一主机规范化()
    {
        var context = new MainTestContext();
        await context.ViewModel.InitializeAsync();
        context.ViewModel.NewRule();
        context.ViewModel.EditorRule!.EditHost = "Example.COM.";

        await context.ViewModel.SaveRuleAsync();

        Assert.Equal(1, context.Rules.UpsertCalls);
        Assert.Equal("example.com", context.ViewModel.Rules.Single().Host);
        Assert.Equal(OpenTargetKind.ChromeProfile, context.ViewModel.Rules.Single().Target.Kind);
    }

    [Fact]
    public async Task 非法规则主机不会进入仓储()
    {
        var context = new MainTestContext();
        await context.ViewModel.InitializeAsync();
        context.ViewModel.NewRule();
        context.ViewModel.EditorRule!.EditHost = "https://example.com/path";

        await context.ViewModel.SaveRuleAsync();

        Assert.Equal(0, context.Rules.UpsertCalls);
        Assert.Single(context.Dialogs.Errors);
    }

    [Fact]
    public async Task 删除规则需确认且取消时零写入()
    {
        var context = new MainTestContext();
        await context.ViewModel.InitializeAsync();
        context.ViewModel.NewRule();
        context.ViewModel.EditorRule!.EditHost = "example.com";
        await context.ViewModel.SaveRuleAsync();
        context.Dialogs.ConfirmResult = false;

        await context.ViewModel.DeleteRuleAsync();

        Assert.Equal(0, context.Rules.DeleteCalls);
        context.Dialogs.ConfirmResult = true;
        await context.ViewModel.DeleteRuleAsync();
        Assert.Equal(1, context.Rules.DeleteCalls);
        Assert.Empty(context.ViewModel.Rules);
    }

    [Fact]
    public async Task 非法预览输入不会创建启动计划或弹窗()
    {
        var context = new MainTestContext();
        context.ViewModel.TestUrl = "file:///C:/test.txt";

        await context.ViewModel.PreviewAsync();

        Assert.NotEmpty(context.ViewModel.PreviewError);
        Assert.Empty(context.Startup.Calls);
        Assert.Empty(context.PickerDialogs.Plans);
    }

    [Fact]
    public async Task 合法预览强制使用管理来源并在完成后刷新()
    {
        var context = new MainTestContext();
        context.ViewModel.TestUrl = "https://example.com/a%22b";
        await context.ViewModel.InitializeAsync();
        var catalogCalls = context.Catalog.LoadCalls;

        await context.ViewModel.PreviewAsync();

        var call = Assert.Single(context.Startup.Calls);
        Assert.Equal(StartupSource.ManagementPreview, call.Input.Source);
        Assert.False(call.Shift);
        Assert.Single(context.PickerDialogs.Plans);
        Assert.True(context.Catalog.LoadCalls > catalogCalls);
        Assert.Equal(string.Empty, context.ViewModel.PreviewError);
    }

    [Fact]
    public async Task 预览期间禁止第二个并行预览()
    {
        var context = new MainTestContext();
        var pending = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        context.PickerDialogs.Handler = _ => pending.Task;

        var first = context.ViewModel.PreviewAsync();
        await context.ViewModel.PreviewAsync();

        Assert.Single(context.Startup.Calls);
        Assert.Single(context.PickerDialogs.Plans);
        pending.SetResult();
        await first;
    }

    [Fact]
    public async Task 保存偏好不会删除未发现的过期ID()
    {
        var context = new MainTestContext();
        context.Config.LoadResult = ConfigReadResult.Success(new AppConfig(
            new ChromeDisplayPreferences(["Default", "Removed"], ["Removed"]),
            OtherBrowserDisplayPreferences.Empty));
        await context.ViewModel.InitializeAsync();

        await context.ViewModel.SaveChromeAsync();

        Assert.Contains("Removed", context.Config.SavedChrome!.Order);
        Assert.Contains("Removed", context.Config.SavedChrome.Hidden);
    }

    [Fact]
    public async Task Chrome目录致命失败禁用该类保存但不影响另一类()
    {
        var context = new MainTestContext();
        context.Catalog.Warnings.Add(new UserError("CHROME_NOT_FOUND", "未找到 Chrome"));
        await context.ViewModel.InitializeAsync();

        await context.ViewModel.SaveChromeAsync();

        Assert.False(context.ViewModel.CanSaveChrome);
        Assert.True(context.ViewModel.CanSaveOther);
        Assert.Equal(0, context.Config.SaveChromeCalls);
    }

    [Fact]
    public async Task 保存期间的新修改不会被旧保存结果标记为已保存()
    {
        var context = new MainTestContext();
        await context.ViewModel.InitializeAsync();
        context.ViewModel.MoveChrome(context.ViewModel.ChromeItems[1], -1);
        var pending = new TaskCompletionSource<OperationResult<AppConfig>>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        context.Config.SaveChromeHandler = _ => pending.Task;

        var save = context.ViewModel.SaveChromeAsync();
        context.ViewModel.SetChromeHidden(context.ViewModel.ChromeItems[1], true);
        await context.ViewModel.SaveChromeAsync();
        pending.SetResult(OperationResult<AppConfig>.Success(new AppConfig(
            context.Config.SavedChrome!,
            OtherBrowserDisplayPreferences.Empty)));
        await save;

        Assert.Equal(1, context.Config.SaveChromeCalls);
        Assert.True(context.ViewModel.ChromeDirty);
        Assert.Contains("新的", context.ViewModel.ChromeDirtyText);
    }

    [Fact]
    public async Task 已有规则修改主机会移除旧主机而不是新增并存()
    {
        var context = new MainTestContext();
        await context.ViewModel.InitializeAsync();
        context.ViewModel.NewRule();
        context.ViewModel.EditorRule!.EditHost = "old.example";
        await context.ViewModel.SaveRuleAsync();
        context.ViewModel.EditorRule!.EditHost = "new.example";

        await context.ViewModel.SaveRuleAsync();

        var rule = Assert.Single(context.ViewModel.Rules);
        Assert.Equal("new.example", rule.Host);
        Assert.DoesNotContain(context.ViewModel.Rules, item => item.Host == "old.example");
    }

    [Fact]
    public async Task 目录恢复后保存按钮计算属性会通知变化()
    {
        var context = new MainTestContext();
        context.Catalog.Warnings.Add(new UserError("CHROME_NOT_FOUND", "未找到 Chrome"));
        await context.ViewModel.InitializeAsync();
        Assert.False(context.ViewModel.CanSaveChrome);
        var notifications = 0;
        context.ViewModel.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(context.ViewModel.CanSaveChrome))
            {
                notifications++;
            }
        };
        context.Catalog.Warnings.Clear();

        await context.ViewModel.RefreshAsync();

        Assert.True(context.ViewModel.CanSaveChrome);
        Assert.True(notifications > 0);
    }

    [Fact]
    public async Task 注册路径变化和系统按钮反馈使用真实服务结果()
    {
        var context = new MainTestContext();
        context.Registration.Status = new RegistrationStatus(
            RegistrationState.RegisteredDifferentPath,
            "程序位置已变化，请重新注册");
        await context.ViewModel.InitializeAsync();

        Assert.True(context.ViewModel.PathChanged);
        Assert.Contains("程序位置已变化", context.ViewModel.RegistrationText);
        context.ViewModel.Register();
        context.ViewModel.OpenSettings();
        context.ViewModel.Cleanup();

        Assert.Equal(context.Paths.ExecutablePath, context.Registration.RegisteredPath);
        Assert.Equal(1, context.Registration.RegisterCalls);
        Assert.Equal(1, context.Settings.Calls);
        Assert.Equal(1, context.Registration.CleanupCalls);
        Assert.Contains(context.Dialogs.Infos, message => message.Contains("默认应用设置"));
        Assert.Contains(context.Dialogs.Infos, message => message.Contains("重新选择"));
    }
}
