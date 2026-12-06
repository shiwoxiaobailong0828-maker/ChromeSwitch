namespace ChromeSwitch.Core.Models;

public enum StartupSource
{
    Management,
    ManualUrl,
    RegisteredUrl,
    ManagementPreview,
}

public enum StartupInputKind
{
    Management,
    Url,
    Invalid,
}

public sealed record StartupInput
{
    private StartupInput(
        StartupInputKind kind,
        StartupSource source,
        string? rawUrl,
        UserError? error)
    {
        Kind = kind;
        Source = source;
        RawUrl = rawUrl;
        Error = error;
    }

    public StartupInputKind Kind { get; }

    public StartupSource Source { get; }

    public string? RawUrl { get; }

    public UserError? Error { get; }

    public static StartupInput Management()
    {
        return new StartupInput(
            StartupInputKind.Management,
            StartupSource.Management,
            null,
            null);
    }

    public static StartupInput Url(string rawUrl, StartupSource source)
    {
        ArgumentException.ThrowIfNullOrEmpty(rawUrl);
        if (source is not StartupSource.ManualUrl and
            not StartupSource.RegisteredUrl and
            not StartupSource.ManagementPreview)
        {
            throw new ArgumentOutOfRangeException(nameof(source));
        }

        return new StartupInput(StartupInputKind.Url, source, rawUrl, null);
    }

    public static StartupInput Invalid(UserError error)
    {
        ArgumentNullException.ThrowIfNull(error);
        return new StartupInput(
            StartupInputKind.Invalid,
            StartupSource.Management,
            null,
            error);
    }
}

public enum PickerOrigin
{
    ExternalUrl,
    ManagementPreview,
}

public sealed record PickerSession(
    Guid SessionId,
    ValidatedUrl Url,
    PickerOrigin Origin,
    bool ForcedByShift)
{
    public static PickerSession Create(
        ValidatedUrl url,
        PickerOrigin origin,
        bool forcedByShift)
    {
        ArgumentNullException.ThrowIfNull(url);
        return new PickerSession(Guid.NewGuid(), url, origin, forcedByShift);
    }
}

public enum StartupPlanKind
{
    ShowManagement,
    ShowPicker,
    SilentLaunch,
    Reject,
}

public sealed record StartupPlan
{
    private StartupPlan(
        StartupPlanKind kind,
        PickerSession? session,
        LaunchRequest? launchRequest,
        CatalogSnapshot? catalog,
        IEnumerable<UserError> warnings,
        bool canRememberHost,
        UserError? error)
    {
        Kind = kind;
        Session = session;
        LaunchRequest = launchRequest;
        Catalog = catalog;
        Warnings = ModelCollections.Freeze(warnings);
        CanRememberHost = canRememberHost;
        Error = error;
    }

    public StartupPlanKind Kind { get; }

    public PickerSession? Session { get; }

    public LaunchRequest? LaunchRequest { get; }

    public CatalogSnapshot? Catalog { get; }

    public IReadOnlyList<UserError> Warnings { get; }

    public bool CanRememberHost { get; }

    public UserError? Error { get; }

    public static StartupPlan Management()
    {
        return new StartupPlan(
            StartupPlanKind.ShowManagement,
            null,
            null,
            null,
            [],
            false,
            null);
    }

    public static StartupPlan Rejected(UserError error)
    {
        ArgumentNullException.ThrowIfNull(error);
        return new StartupPlan(
            StartupPlanKind.Reject,
            null,
            null,
            null,
            [],
            false,
            error);
    }

    public static StartupPlan Picker(
        PickerSession session,
        CatalogSnapshot catalog,
        IEnumerable<UserError> warnings,
        bool canRememberHost)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(catalog);
        return new StartupPlan(
            StartupPlanKind.ShowPicker,
            session,
            null,
            catalog,
            warnings,
            canRememberHost,
            null);
    }

    public static StartupPlan SilentLaunch(LaunchRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return new StartupPlan(
            StartupPlanKind.SilentLaunch,
            null,
            request,
            null,
            [],
            false,
            null);
    }
}
