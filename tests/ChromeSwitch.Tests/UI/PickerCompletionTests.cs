using ChromeSwitch.Core.Models;
using ChromeSwitch.Core.Services;
using ChromeSwitch.UI.Input;
using ChromeSwitch.UI.Services;
using ChromeSwitch.UI.ViewModels;
using Xunit;

namespace ChromeSwitch.Tests.Ui;

public sealed class PickerCompletionTests
{
    [Fact]
    public void 激活前失焦不取消激活后选号态失焦才取消()
    {
        var controller = new PickerActivationController();
        var cancellations = 0;

        controller.Deactivated(PickerState.Selecting, () => cancellations++);
        Assert.False(controller.HasBeenActive);
        Assert.Equal(0, cancellations);
        controller.Activated();
        controller.Deactivated(PickerState.Selecting, () => cancellations++);

        Assert.True(controller.HasBeenActive);
        Assert.Equal(1, cancellations);
    }

    [Theory]
    [InlineData((int)PickerState.Submitting)]
    [InlineData((int)PickerState.Completed)]
    [InlineData((int)PickerState.Cancelled)]
    public void 已激活后的内部提交和终态失焦均被抑制(int stateValue)
    {
        var controller = new PickerActivationController();
        controller.Activated();
        var cancelled = false;

        controller.Deactivated((PickerState)stateValue, () => cancelled = true);

        Assert.False(cancelled);
    }

    [Fact]
    public async Task 勾选记住后复制仍只复制原文且零链接写入()
    {
        var context = CreateContext(CatalogWithBoth, PickerOrigin.ExternalUrl);
        context.ViewModel.RememberHost = true;

        await context.ViewModel.CopyAsync();

        Assert.Equal([context.ViewModel.Session.Url.OriginalText], context.Clipboard.Texts);
        Assert.Empty(context.Links.Calls);
        Assert.Equal(PickerState.Completed, context.ViewModel.State);
    }

    [Fact]
    public async Task 保存失败后第二次动作可成功且只提交有效重试()
    {
        var context = CreateContext(CatalogWithBoth, PickerOrigin.ExternalUrl);
        context.ViewModel.RememberHost = true;
        context.Links.Result = OperationResult<LinkCompletion>.Failure(
            new UserError("JSON_WRITE", "合成保存失败"));
        await context.ViewModel.SelectNumberAsync(1, false);
        context.Links.Result = OperationResult<LinkCompletion>.Success(new LinkCompletion(
            PickerOrigin.ExternalUrl,
            true,
            new ProcessLaunchResult(123)));

        await context.ViewModel.OpenSelectedAsync();

        Assert.Equal(2, context.Links.Calls.Count);
        Assert.All(context.Links.Calls, call => Assert.True(call.Remember));
        Assert.Equal(PickerState.Completed, context.ViewModel.State);
    }

    [Fact]
    public async Task 禁止记住时即使复选状态为真也不向服务传保存意图()
    {
        var context = CreateContext(CatalogWithBoth, PickerOrigin.ExternalUrl, canRemember: false);
        context.ViewModel.RememberHost = true;

        await context.ViewModel.OpenSelectedAsync();

        Assert.False(Assert.Single(context.Links.Calls).Remember);
    }

    [Fact]
    public async Task 无Chrome时默认第一其他浏览器且无痕按钮无动作()
    {
        var context = CreateContext(CatalogOnlyOther, PickerOrigin.ExternalUrl);

        Assert.Equal("Firefox", context.ViewModel.SelectedItem!.Id);
        Assert.False(context.ViewModel.CanIncognito);
        await context.ViewModel.OpenIncognitoAsync();
        Assert.Empty(context.Links.Calls);
    }

    [Fact]
    public async Task 不存在序号不启动且Enter只打开当前选中项()
    {
        var context = CreateContext(CatalogWithBoth, PickerOrigin.ExternalUrl);

        await context.ViewModel.SelectNumberAsync(9, false);
        Assert.Empty(context.Links.Calls);
        context.ViewModel.MoveSelection(1);
        await context.ViewModel.OpenSelectedAsync();

        Assert.Equal("Profile 1", Assert.Single(context.Links.Calls).Target.Id);
    }

    [Fact]
    public void 管理预览取消只发出零规则变更完成事件且不调用链接服务()
    {
        var context = CreateContext(CatalogWithBoth, PickerOrigin.ManagementPreview);
        PickerFinishedEventArgs? finished = null;
        context.ViewModel.Finished += (_, args) => finished = args;

        context.ViewModel.Cancel();

        Assert.True(context.ViewModel.IsPreview);
        Assert.Equal(PickerState.Cancelled, context.ViewModel.State);
        Assert.False(finished!.RulesChanged);
        Assert.Empty(context.Links.Calls);
        Assert.Empty(context.Clipboard.Texts);
    }

    [Fact]
    public void 空目录按外部和预览来源给出不同中文退出提示()
    {
        var external = CreateContext(CatalogSnapshot.Empty, PickerOrigin.ExternalUrl);
        var preview = CreateContext(CatalogSnapshot.Empty, PickerOrigin.ManagementPreview);

        Assert.True(external.ViewModel.ShowEmptyState);
        Assert.Contains("齿轮", external.ViewModel.EmptyHint);
        external.ViewModel.OpenManagement();
        Assert.Equal(PickerExit.OpenManagement, external.ViewModel.Exit);
        Assert.Contains("返回管理", preview.ViewModel.EmptyHint);
        Assert.Null(external.ViewModel.SelectedItem);
    }

    [Theory]
    [InlineData(PickerOrigin.ExternalUrl)]
    [InlineData(PickerOrigin.ManagementPreview)]
    public async Task 齿轮只结束一次选号且不会提交链接或剪贴板(PickerOrigin origin)
    {
        var context = CreateContext(CatalogWithBoth, origin);
        var picker = context.ViewModel;
        picker.RememberHost = true;
        var completions = new List<PickerFinishedEventArgs>();
        picker.Finished += (_, result) => completions.Add(result);

        Assert.True(picker.CanOpenManagement);
        picker.OpenManagement();
        picker.Cancel();
        picker.OpenManagement();
        await picker.OpenSelectedAsync();
        await picker.CopyAsync();

        Assert.Equal(PickerExit.OpenManagement, picker.Exit);
        Assert.Equal(PickerState.Cancelled, picker.State);
        Assert.False(picker.CanOpenManagement);
        Assert.False(Assert.Single(completions).RulesChanged);
        Assert.Empty(context.Links.Calls);
        Assert.Empty(context.Clipboard.Texts);
    }

    [Fact]
    public async Task 正在启动时齿轮不能改变本次操作()
    {
        var context = CreateContext(CatalogWithBoth, PickerOrigin.ExternalUrl);
        var pending = new TaskCompletionSource<OperationResult<LinkCompletion>>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        context.Links.Handler = (_, _, _, _) => pending.Task;
        var opening = context.ViewModel.OpenSelectedAsync();
        Assert.False(context.ViewModel.CanOpenManagement);
        context.ViewModel.OpenManagement();
        pending.SetResult(context.Links.Result);
        await opening;

        Assert.Equal(PickerState.Completed, context.ViewModel.State);
        Assert.Equal(PickerExit.Close, context.ViewModel.Exit);
        Assert.Single(context.Links.Calls);
    }

    [Fact]
    public async Task 收起其他浏览器后回车不会打开已隐藏的选中项()
    {
        var context = CreateContext(CatalogWithBoth, PickerOrigin.ExternalUrl);
        var picker = context.ViewModel;
        picker.OpenSearch();
        picker.SearchText = "firefox";
        picker.CloseSearch();
        Assert.True(picker.ShowOtherItems);
        Assert.Equal("Firefox", picker.SelectedItem!.Id);

        picker.ToggleOtherExpanded();
        Assert.False(picker.ShowOtherItems);
        await picker.OpenSelectedAsync();
        Assert.Equal("Default", Assert.Single(context.Links.Calls).Target.Id);
    }

    [Fact]
    public async Task 无痕快捷键不会在搜索无结果时打开其他账号()
    {
        var context = CreateContext(CatalogWithBoth, PickerOrigin.ExternalUrl);
        context.ViewModel.OpenSearch();
        context.ViewModel.SearchText = "no-match";
        Assert.False(context.ViewModel.CanPrivateSelected);
        await context.ViewModel.OpenPrivateAsync();
        Assert.Empty(context.Links.Calls);
    }

    private static CatalogSnapshot CatalogWithBoth => new(
        [new ChromeProfile("Default", "大号", null, null), new ChromeProfile("Profile 1", "小号", null, null)],
        [new OtherBrowser("Firefox", "Firefox", @"C:\Firefox\firefox.exe")],
        [new ChromeProfile("Default", "大号", null, null), new ChromeProfile("Profile 1", "小号", null, null)],
        [new OtherBrowser("Firefox", "Firefox", @"C:\Firefox\firefox.exe")],
        [
            new OpenTarget(OpenTargetKind.ChromeProfile, "Default"),
            new OpenTarget(OpenTargetKind.ChromeProfile, "Profile 1"),
            new OpenTarget(OpenTargetKind.OtherBrowser, "Firefox"),
        ]);

    private static CatalogSnapshot CatalogOnlyOther => new(
        [],
        [new OtherBrowser("Firefox", "Firefox", @"C:\Firefox\firefox.exe")],
        [],
        [new OtherBrowser("Firefox", "Firefox", @"C:\Firefox\firefox.exe")],
        [new OpenTarget(OpenTargetKind.OtherBrowser, "Firefox")]);

    private static Context CreateContext(
        CatalogSnapshot catalog,
        PickerOrigin origin,
        bool canRemember = true)
    {
        var url = new UrlValidator(new HostNameNormalizer()).Validate("https://example.com/a%22b");
        var links = new FakeLinkHandlingService();
        var clipboard = new FakeClipboardService();
        var viewModel = new PickerViewModel(
            PickerSession.Create(url.Value!, origin, false),
            catalog,
            canRemember,
            [],
            links,
            clipboard,
            new FakeUserDialogService());
        return new Context(viewModel, links, clipboard);
    }

    private sealed record Context(
        PickerViewModel ViewModel,
        FakeLinkHandlingService Links,
        FakeClipboardService Clipboard);
}
