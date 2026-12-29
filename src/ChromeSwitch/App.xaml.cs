using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Shell;
using ChromeSwitch.Core.Abstractions;
using ChromeSwitch.Core.Models;
using ChromeSwitch.Core.Persistence;
using ChromeSwitch.Core.Services;
using ChromeSwitch.SystemLayer.Browsers;
using ChromeSwitch.SystemLayer.Chrome;
using ChromeSwitch.SystemLayer.Icons;
using ChromeSwitch.SystemLayer.Paths;
using ChromeSwitch.SystemLayer.Processes;
using ChromeSwitch.SystemLayer.Registration;
using ChromeSwitch.SystemLayer.Settings;
using ChromeSwitch.UI.Services;
using ChromeSwitch.UI.Styles;
using ChromeSwitch.UI.ViewModels;
using ChromeSwitch.UI.Views;

namespace ChromeSwitch;

public partial class App : Application
{
    private readonly string _rawCommandLine;
    private readonly IReadOnlyList<string> _arguments;
    private readonly bool _shiftPressed;

    public App()
        : this(
            Environment.CommandLine,
            Environment.GetCommandLineArgs().Skip(1).ToArray(),
            new SystemLayer.Input.WindowsKeyboardState().IsShiftPressed())
    {
    }

    public App(string rawCommandLine, IReadOnlyList<string> arguments, bool shiftPressed)
    {
        _rawCommandLine = rawCommandLine ?? throw new ArgumentNullException(nameof(rawCommandLine));
        _arguments = arguments?.ToArray() ?? throw new ArgumentNullException(nameof(arguments));
        _shiftPressed = shiftPressed;
        InitializeComponent();
        ShutdownMode = ShutdownMode.OnExplicitShutdown;
    }

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        try
        {
            await RunStartupAsync().ConfigureAwait(true);
        }
        catch (Exception)
        {
            new UserDialogService().Error("ChromeSwitch 启动失败，请重试。");
            Shutdown();
        }
    }

    private async Task RunStartupAsync()
    {
        var paths = new PortablePathProvider();
        var normalizer = new HostNameNormalizer();
        var validator = new UrlValidator(normalizer);
        var configRepository = new JsonConfigRepository(paths, normalizer);
        var ruleRepository = new JsonRuleRepository(paths, normalizer);
        var chromeLocator = new ChromeLocator();
        var profileReader = new LocalStateProfileReader();
        var browserDiscovery = new MultiChannelBrowserDiscovery(new RegistryBrowserDiscovery());
        var catalogService = new CatalogService(chromeLocator, profileReader, browserDiscovery);
        var targetResolver = new OpenTargetResolver(chromeLocator, profileReader, browserDiscovery);
        var launcher = new BrowserLauncher();
        var dual = new DualController(configRepository, targetResolver, launcher, new WindowsRegistrationService(), Dispatcher);
        dual.Apply((await configRepository.LoadAsync(CancellationToken.None)).Config);
        if (SystemLayer.Companion.NativeBridge.IsHost(_arguments))
        {
            await dual.RunNativeAsync();
            Shutdown();
            return;
        }
        var linkService = new LinkHandlingService(ruleRepository, targetResolver, launcher)
        {
            InteractiveLaunch = dual.LaunchAsync
        };
        var ruleMatcher = new RuleMatcher();
        var dialogs = new UserDialogService();
        var clipboard = new ClipboardService();
        var iconExtractor = new NativeIconExtractor();
        var pickerDialogs = new PickerDialogService(linkService, clipboard, dialogs, iconExtractor, dual);
        var parentInspector = new ParentProcessInspector();
        var directoryProbe = new PortableDirectoryProbe(paths);
        var startupCoordinator = new StartupCoordinator(
            validator,
            configRepository,
            ruleRepository,
            ruleMatcher,
            targetResolver,
            catalogService,
            parentInspector);

        var input = new CommandLineParser().Parse(_rawCommandLine, _arguments);

        if (input.Kind == StartupInputKind.ListTargets)
        {
            var config = await configRepository.LoadAsync(CancellationToken.None).ConfigureAwait(true);
            await HandleListTargetsAsync(catalogService, config.Config, input.JsonOutput).ConfigureAwait(true);
            Shutdown(0);
            return;
        }

        if (input.Kind == StartupInputKind.DirectOpen && input.DirectOpen is not null)
        {
            var config = await configRepository.LoadAsync(CancellationToken.None).ConfigureAwait(true);
            var exitCode = await HandleDirectOpenAsync(
                validator,
                targetResolver,
                launcher,
                input.DirectOpen,
                config.Config.StripTrackingParameters).ConfigureAwait(true);
            Shutdown(exitCode);
            return;
        }

        if (input.Kind == StartupInputKind.Clipboard)
        {
            string? clipText = null;
            try
            {
                if (Clipboard.ContainsText())
                {
                    clipText = Clipboard.GetText();
                }
            }
            catch (ExternalException)
            {
                dialogs.Error("无法读取剪贴板，请重试。");
                Shutdown(1);
                return;
            }

            var extracted = UrlSanitizer.ExtractFirstHttpUrl(clipText);
            if (extracted is null)
            {
                dialogs.Warning("剪贴板中未找到有效的 http 或 https 链接。");
                Shutdown(1);
                return;
            }

            input = StartupInput.Url(extracted, StartupSource.Clipboard);
        }

        if (input.Kind == StartupInputKind.Url && validator.Validate(input.RawUrl).Value is { } original)
        {
            if (dual.ConfirmRedirect(original) is not { } accepted) { Shutdown(); return; }
            input = StartupInput.Url(accepted.OriginalText, input.Source);
        }
        var plan = await startupCoordinator.CreatePlanAsync(input, _shiftPressed, CancellationToken.None)
            .ConfigureAwait(true);
        switch (plan.Kind)
        {
            case StartupPlanKind.ShowPicker:
                ThemeManager.ApplyFromConfig(plan.ThemePreference);
                if (await pickerDialogs.ShowAsync(plan).ConfigureAwait(true) == PickerExit.OpenManagement)
                {
                    goto case StartupPlanKind.ShowManagement;
                }

                Shutdown();
                break;
            case StartupPlanKind.ShowManagement:
                RegisterJumpList(paths.ExecutablePath);
                await ShowManagementAsync(
                    paths,
                    configRepository,
                    ruleRepository,
                    catalogService,
                    validator,
                    normalizer,
                    startupCoordinator,
                    pickerDialogs,
                    dialogs,
                    directoryProbe, dual).ConfigureAwait(true);
                break;
            case StartupPlanKind.SilentLaunch:
                var launched = await dual.LaunchAsync(plan.LaunchRequest!);
                if (!launched.IsSuccess)
                {
                    dialogs.Error(launched.Error!.UserMessage);
                }

                Shutdown();
                break;
            case StartupPlanKind.Reject:
                dialogs.Error(plan.Error!.UserMessage);
                Shutdown();
                break;
        }
    }

    private static async Task HandleListTargetsAsync(
        ICatalogService catalogService,
        AppConfig config,
        bool jsonOutput)
    {
        var result = await catalogService.LoadAsync(config, CancellationToken.None).ConfigureAwait(true);
        var hiddenChrome = new HashSet<string>(config.ChromeProfiles.Hidden, StringComparer.OrdinalIgnoreCase);
        var hiddenOther = new HashSet<string>(config.OtherBrowsers.Hidden, StringComparer.OrdinalIgnoreCase);
        var entries = result.Catalog.ChromeProfiles.Select(p => new
        {
            kind = "chromeProfile",
            id = p.ProfileId,
            displayName = p.DisplayName,
            subtitle = p.Subtitle,
            hidden = hiddenChrome.Contains(p.ProfileId),
        }).Concat(result.Catalog.OtherBrowsers.Select(b => new
        {
            kind = "otherBrowser",
            id = b.RegistrationId,
            displayName = b.DisplayName,
            subtitle = b.Subtitle,
            hidden = hiddenOther.Contains(b.RegistrationId),
        })).ToArray();

        if (jsonOutput)
        {
            var json = JsonSerializer.Serialize(entries, new JsonSerializerOptions { WriteIndented = true });
            Console.Out.WriteLine(json);
        }
        else
        {
            foreach (var entry in entries)
            {
                Console.Out.WriteLine($"{entry.kind}\t{entry.id}\t{entry.displayName}");
            }
        }
    }

    private static async Task<int> HandleDirectOpenAsync(
        IUrlValidator validator,
        IOpenTargetResolver targetResolver,
        IBrowserLauncher launcher,
        DirectOpenOptions options,
        bool stripTracking)
    {
        var urlResult = validator.Validate(options.Url);
        if (!urlResult.IsSuccess)
        {
            Console.Error.WriteLine(urlResult.Error!.UserMessage);
            return 2;
        }

        OpenTargetKind resolvedKind;
        OperationResult<ResolvedLaunchTarget> targetResult;
        if (options.TargetKind.HasValue)
        {
            resolvedKind = options.TargetKind.Value;
            targetResult = await targetResolver.ResolveAsync(
                new OpenTarget(resolvedKind, options.TargetId),
                CancellationToken.None).ConfigureAwait(true);
        }
        else
        {
            resolvedKind = OpenTargetKind.ChromeProfile;
            targetResult = await targetResolver.ResolveAsync(
                new OpenTarget(OpenTargetKind.ChromeProfile, options.TargetId),
                CancellationToken.None).ConfigureAwait(true);
            if (!targetResult.IsSuccess)
            {
                resolvedKind = OpenTargetKind.OtherBrowser;
                targetResult = await targetResolver.ResolveAsync(
                    new OpenTarget(OpenTargetKind.OtherBrowser, options.TargetId),
                    CancellationToken.None).ConfigureAwait(true);
            }
        }

        if (!targetResult.IsSuccess)
        {
            Console.Error.WriteLine(targetResult.Error!.UserMessage);
            return 3;
        }

        var mode = options.Incognito
            ? (resolvedKind == OpenTargetKind.ChromeProfile ? LaunchMode.Incognito : LaunchMode.Private)
            : LaunchMode.Normal;
        var launchUrl = UrlSanitizer.ApplyIfNeeded(urlResult.Value!, stripTracking);
        var launched = launcher.Launch(new LaunchRequest(targetResult.Value!, launchUrl, mode));
        if (!launched.IsSuccess)
        {
            Console.Error.WriteLine(launched.Error!.UserMessage);
            return 4;
        }

        return 0;
    }

    private void RegisterJumpList(string executablePath)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(executablePath) || !File.Exists(executablePath))
            {
                return;
            }

            var jumpList = new JumpList
            {
                ShowFrequentCategory = false,
                ShowRecentCategory = false,
            };
            jumpList.JumpItems.Add(new JumpTask
            {
                Title = "从剪贴板打开链接",
                Description = "提取剪贴板中的 http/https 链接并弹出选号窗",
                ApplicationPath = executablePath,
                Arguments = "--clipboard",
                IconResourcePath = executablePath,
                CustomCategory = "快捷操作",
            });
            jumpList.JumpItems.Add(new JumpTask
            {
                Title = "打开管理中心",
                Description = "管理账号顺序、域名规则与外观主题",
                ApplicationPath = executablePath,
                IconResourcePath = executablePath,
                CustomCategory = "快捷操作",
            });
            JumpList.SetJumpList(this, jumpList);
            jumpList.Apply();
        }
        catch (Exception)
        {
            // Ignore JumpList registration failures in restricted shells.
        }
    }

    private async Task ShowManagementAsync(
        IPortablePathProvider paths,
        IConfigRepository configRepository,
        IRuleRepository ruleRepository,
        ICatalogService catalogService,
        IUrlValidator validator,
        IHostNameNormalizer normalizer,
        IStartupCoordinator startupCoordinator,
        IPickerDialogService pickerDialogs,
        IUserDialogService dialogs,
        IPortableDirectoryProbe directoryProbe, DualController dual)
    {
        var viewModel = new MainViewModel(
            configRepository,
            ruleRepository,
            catalogService,
            new WindowsRegistrationService(),
            new WindowsSettingsOpener(),
            paths,
            validator,
            normalizer,
            startupCoordinator,
            pickerDialogs,
            dialogs,
            directoryProbe);
        await viewModel.InitializeAsync().ConfigureAwait(true);
        ThemeManager.ApplyFromConfig(viewModel.ThemePreference);
        var window = new MainWindow(viewModel, dual);
        MainWindow = window;
        window.Closed += (_, _) => Shutdown();
        window.Show();
        window.Activate();
    }
}
