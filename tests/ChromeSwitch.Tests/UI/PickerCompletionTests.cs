using ChromeSwitch.Core.Models;
using ChromeSwitch.Core.Services;
using ChromeSwitch.UI.Input;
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
        Assert.Contains("退出", external.ViewModel.EmptyHint);
        Assert.Contains("返回管理", preview.ViewModel.EmptyHint);
        Assert.Null(external.ViewModel.SelectedItem);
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
