using ChromeSwitch.Core.Models;
using ChromeSwitch.UI.ViewModels;
using Xunit;

namespace ChromeSwitch.Tests.Ui;

public sealed class PickerStateTests
{
    [Fact]
    public void 默认第一可见Chrome且统一编号先Chrome后其他浏览器()
    {
        var context = CreateContext();

        Assert.Equal("Default", context.ViewModel.SelectedItem!.Id);
        Assert.False(context.ViewModel.RememberHost);
        Assert.Equal(
            ["Default", "Profile 1", "Firefox"],
            context.ViewModel.ChromeItems.Concat(context.ViewModel.OtherItems).Select(item => item.Id));
        Assert.True(context.ViewModel.CanIncognito);
        Assert.True(context.ViewModel.HasTargets);
        Assert.False(context.ViewModel.IsOtherExpanded);
        Assert.True(context.ViewModel.ShowExpandToggle);
        Assert.False(context.ViewModel.ShowOtherItems);
        context.ViewModel.ToggleOtherExpanded();
        Assert.True(context.ViewModel.ShowOtherItems);
    }

    [Fact]
    public async Task 数字选择普通打开且只使用会话内原始URL()
    {
        var context = CreateContext();

        await context.ViewModel.SelectNumberAsync(2, false);

        var call = Assert.Single(context.Links.Calls);
        Assert.Equal("Profile 1", call.Target.Id);
        Assert.Equal(LaunchMode.Normal, call.Mode);
        Assert.Same(context.ViewModel.Session.Url, call.Session.Url);
        Assert.False(call.Remember);
        Assert.Equal(PickerState.Completed, context.ViewModel.State);
    }

    [Fact]
    public async Task Ctrl数字无痕即使勾选记住也不传保存意图()
    {
        var context = CreateContext();
        context.ViewModel.RememberHost = true;

        await context.ViewModel.SelectNumberAsync(2, true);

        var call = Assert.Single(context.Links.Calls);
        Assert.Equal(LaunchMode.Incognito, call.Mode);
        Assert.False(call.Remember);
    }

    [Fact]
    public async Task Ctrl其他浏览器只警告不启动()
    {
        var context = CreateContext();

        await context.ViewModel.SelectNumberAsync(3, true);

        Assert.Empty(context.Links.Calls);
        Assert.Equal("无痕模式仅支持 Chrome 账号。", Assert.Single(context.Dialogs.Warnings));
        Assert.Equal(PickerState.Selecting, context.ViewModel.State);
    }

    [Fact]
    public async Task 选中其他浏览器时无痕按钮回退第一可见Chrome()
    {
        var context = CreateContext();
        context.ViewModel.SelectedItem = context.ViewModel.OtherItems.Single();

        await context.ViewModel.OpenIncognitoAsync();

        var call = Assert.Single(context.Links.Calls);
        Assert.Equal("Default", call.Target.Id);
        Assert.Equal(LaunchMode.Incognito, call.Mode);
    }

    [Fact]
    public async Task 快速重复动作最多调用一次()
    {
        var context = CreateContext();
        var pending = new TaskCompletionSource<OperationResult<LinkCompletion>>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        context.Links.Handler = (_, _, _, _) => pending.Task;

        var first = context.ViewModel.SelectNumberAsync(1, false);
        await context.ViewModel.SelectNumberAsync(2, false);

        Assert.Single(context.Links.Calls);
        Assert.Equal(PickerState.Submitting, context.ViewModel.State);
        pending.SetResult(OperationResult<LinkCompletion>.Success(new LinkCompletion(
            PickerOrigin.ExternalUrl,
            false,
            new ProcessLaunchResult(123))));
        await first;
        Assert.Equal(PickerState.Completed, context.ViewModel.State);
    }

    [Fact]
    public async Task 规则保存失败回到选号态且不关闭窗口()
    {
        var context = CreateContext();
        context.ViewModel.RememberHost = true;
        context.Links.Result = OperationResult<LinkCompletion>.Failure(
            new UserError("JSON_WRITE", "规则保存失败"));
        var finished = false;
        context.ViewModel.Finished += (_, _) => finished = true;

        await context.ViewModel.SelectNumberAsync(1, false);

        Assert.Equal(PickerState.Selecting, context.ViewModel.State);
        Assert.False(finished);
        Assert.Single(context.Dialogs.Errors);
    }

    [Fact]
    public async Task 规则已保存但启动失败进入终态并通知刷新()
    {
        var context = CreateContext();
        context.ViewModel.RememberHost = true;
        context.Links.Result = OperationResult<LinkCompletion>.Failure(
            new UserError("LAUNCH_FAILED_RULE_SAVED", "规则已保存，但启动失败"));
        PickerFinishedEventArgs? finished = null;
        context.ViewModel.Finished += (_, args) => finished = args;

        await context.ViewModel.SelectNumberAsync(1, false);

        Assert.Equal(PickerState.Completed, context.ViewModel.State);
        Assert.True(finished!.RulesChanged);
    }

    [Fact]
    public async Task 复制只复制原文且不进入链接服务()
    {
        var context = CreateContext();
        var finished = false;
        context.ViewModel.Finished += (_, _) => finished = true;

        await context.ViewModel.CopyAsync();

        Assert.Equal([context.ViewModel.Session.Url.OriginalText], context.Clipboard.Texts);
        Assert.Empty(context.Links.Calls);
        Assert.True(finished);
        Assert.Equal(PickerState.Completed, context.ViewModel.State);
    }

    [Fact]
    public async Task 复制失败留在原窗口并可重试()
    {
        var context = CreateContext();
        context.Clipboard.Result = OperationResult<bool>.Failure(
            new UserError("CLIPBOARD_FAILED", "复制失败"));

        await context.ViewModel.CopyAsync();

        Assert.Equal(PickerState.Selecting, context.ViewModel.State);
        Assert.Single(context.Dialogs.Errors);
    }

    [Fact]
    public void 取消不写规则不启动且只完成一次()
    {
        var context = CreateContext();
        var finished = 0;
        context.ViewModel.Finished += (_, _) => finished++;

        context.ViewModel.Cancel();
        context.ViewModel.Cancel();

        Assert.Equal(PickerState.Cancelled, context.ViewModel.State);
        Assert.Equal(1, finished);
        Assert.Empty(context.Links.Calls);
    }

    [Fact]
    public void 方向与Tab语义移动选中项且支持首尾循环()
    {
        var context = CreateContext();

        context.ViewModel.MoveSelection(1);
        Assert.Equal("Profile 1", context.ViewModel.SelectedItem!.Id);
        context.ViewModel.MoveSelection(1);
        Assert.Equal("Firefox", context.ViewModel.SelectedItem!.Id);
        context.ViewModel.MoveSelection(1);
        Assert.Equal("Default", context.ViewModel.SelectedItem!.Id);
        context.ViewModel.MoveSelection(-1);
        Assert.Equal("Firefox", context.ViewModel.SelectedItem!.Id);
    }

    private static Context CreateContext()
    {
        const string original = "https://例子.测试/a%22b?next=--incognito&x=1";
        var url = new ChromeSwitch.Core.Services.UrlValidator(
            new ChromeSwitch.Core.Services.HostNameNormalizer()).Validate(original);
        Assert.True(url.IsSuccess, url.Error?.UserMessage);
        var catalog = new CatalogSnapshot(
            [
                new ChromeProfile("Default", "大号", "default@example.test", null),
                new ChromeProfile("Profile 1", "小号", null, null),
            ],
            [new OtherBrowser("Firefox", "Firefox", @"C:\Firefox\firefox.exe")],
            [
                new ChromeProfile("Default", "大号", "default@example.test", null),
                new ChromeProfile("Profile 1", "小号", null, null),
            ],
            [new OtherBrowser("Firefox", "Firefox", @"C:\Firefox\firefox.exe")],
            [
                new OpenTarget(OpenTargetKind.ChromeProfile, "Default"),
                new OpenTarget(OpenTargetKind.ChromeProfile, "Profile 1"),
                new OpenTarget(OpenTargetKind.OtherBrowser, "Firefox"),
            ]);
        var links = new FakeLinkHandlingService();
        var clipboard = new FakeClipboardService();
        var dialogs = new FakeUserDialogService();
        var viewModel = new PickerViewModel(
            PickerSession.Create(url.Value!, PickerOrigin.ExternalUrl, false),
            catalog,
            true,
            [],
            links,
            clipboard,
            dialogs);
        return new Context(viewModel, links, clipboard, dialogs);
    }

    private sealed record Context(
        PickerViewModel ViewModel,
        FakeLinkHandlingService Links,
        FakeClipboardService Clipboard,
        FakeUserDialogService Dialogs);
}
