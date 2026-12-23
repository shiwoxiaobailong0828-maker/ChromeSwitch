using System.Windows;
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
        ThemeManager.ApplyDefaultTheme();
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
        var browserDiscovery = new RegistryBrowserDiscovery();
        var catalogService = new CatalogService(chromeLocator, profileReader, browserDiscovery);
        var targetResolver = new OpenTargetResolver(chromeLocator, profileReader, browserDiscovery);
        var launcher = new BrowserLauncher();
        var linkService = new LinkHandlingService(ruleRepository, targetResolver, launcher);
        var ruleMatcher = new RuleMatcher();
        var dialogs = new UserDialogService();
        var clipboard = new ClipboardService();
        var iconExtractor = new NativeIconExtractor();
        var pickerDialogs = new PickerDialogService(linkService, clipboard, dialogs, iconExtractor);
        var startupCoordinator = new StartupCoordinator(
            validator,
            configRepository,
            ruleRepository,
            ruleMatcher,
            targetResolver,
            catalogService);
        var input = new CommandLineParser().Parse(_rawCommandLine, _arguments);
        var plan = await startupCoordinator.CreatePlanAsync(input, _shiftPressed, CancellationToken.None)
            .ConfigureAwait(true);
        switch (plan.Kind)
        {
            case StartupPlanKind.ShowManagement:
                await ShowManagementAsync(
                    paths,
                    configRepository,
                    ruleRepository,
                    catalogService,
                    validator,
                    normalizer,
                    startupCoordinator,
                    pickerDialogs,
                    dialogs).ConfigureAwait(true);
                break;
            case StartupPlanKind.ShowPicker:
                await pickerDialogs.ShowAsync(plan).ConfigureAwait(true);
                Shutdown();
                break;
            case StartupPlanKind.SilentLaunch:
                var launched = launcher.Launch(plan.LaunchRequest!);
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

    private async Task ShowManagementAsync(
        IPortablePathProvider paths,
        IConfigRepository configRepository,
        IRuleRepository ruleRepository,
        ICatalogService catalogService,
        IUrlValidator validator,
        IHostNameNormalizer normalizer,
        IStartupCoordinator startupCoordinator,
        IPickerDialogService pickerDialogs,
        IUserDialogService dialogs)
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
            dialogs);
        await viewModel.InitializeAsync().ConfigureAwait(true);
        var window = new MainWindow(viewModel);
        MainWindow = window;
        window.Closed += (_, _) => Shutdown();
        window.Show();
        window.Activate();
    }
}
