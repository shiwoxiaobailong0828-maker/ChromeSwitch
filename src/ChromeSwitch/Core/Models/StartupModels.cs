namespace ChromeSwitch.Core.Models;

public enum StartupSource
{
    Management,
    ManualUrl,
    RegisteredUrl,
    ManagementPreview,
    CompanionProtocol,
    Clipboard,
}

public enum StartupInputKind
{
    Management,
    Url,
    Invalid,
    Clipboard,
    ListTargets,
    DirectOpen,
}

public sealed record DirectOpenOptions(
    string TargetId,
    OpenTargetKind? TargetKind,
    bool Incognito,
    string Url);

public sealed record StartupInput
{
    private StartupInput(
        StartupInputKind kind,
        StartupSource source,
        string? rawUrl,
        UserError? error,
        bool jsonOutput = false,
        DirectOpenOptions? directOpen = null)
    {
        Kind = kind;
        Source = source;
        RawUrl = rawUrl;
        Error = error;
        JsonOutput = jsonOutput;
        DirectOpen = directOpen;
    }

    public StartupInputKind Kind { get; }

    public StartupSource Source { get; }

    public string? RawUrl { get; }

    public UserError? Error { get; }

    public bool JsonOutput { get; }

    public DirectOpenOptions? DirectOpen { get; }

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
            not StartupSource.ManagementPreview and
            not StartupSource.CompanionProtocol and
            not StartupSource.Clipboard)
        {
            throw new ArgumentOutOfRangeException(nameof(source));
        }

        return new StartupInput(StartupInputKind.Url, source, rawUrl, null);
    }

    public static StartupInput Clipboard()
    {
        return new StartupInput(
            StartupInputKind.Clipboard,
            StartupSource.Clipboard,
            null,
            null);
    }

    public static StartupInput ListTargets(bool jsonOutput)
    {
        return new StartupInput(
            StartupInputKind.ListTargets,
            StartupSource.Management,
            null,
            null,
            jsonOutput: jsonOutput);
    }

    public static StartupInput OpenDirect(DirectOpenOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        return new StartupInput(
            StartupInputKind.DirectOpen,
            StartupSource.ManualUrl,
            options.Url,
            null,
            directOpen: options);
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

public sealed record PickerSession
{
    public PickerSession(
        Guid sessionId,
        ValidatedUrl url,
        PickerOrigin origin,
        bool forcedByShift)
        : this(sessionId, url, origin, forcedByShift, false, null, null, false)
    {
    }

    public PickerSession(
        Guid sessionId,
        ValidatedUrl url,
        PickerOrigin origin,
        bool forcedByShift,
        bool forcedByProtocol,
        string? sourceAppName,
        OpenTarget? highlightedTarget,
        bool stripTrackingParameters)
    {
        SessionId = sessionId;
        Url = url;
        Origin = origin;
        ForcedByShift = forcedByShift;
        ForcedByProtocol = forcedByProtocol;
        SourceAppName = string.IsNullOrWhiteSpace(sourceAppName) ? null : sourceAppName;
        HighlightedTarget = highlightedTarget;
        StripTrackingParameters = stripTrackingParameters;
    }

    public Guid SessionId { get; }

    public ValidatedUrl Url { get; }

    public PickerOrigin Origin { get; }

    public bool ForcedByShift { get; }

    public bool ForcedByProtocol { get; }

    public string? SourceAppName { get; }

    public OpenTarget? HighlightedTarget { get; }

    public bool StripTrackingParameters { get; }

    public static PickerSession Create(
        ValidatedUrl url,
        PickerOrigin origin,
        bool forcedByShift)
    {
        ArgumentNullException.ThrowIfNull(url);
        return new PickerSession(Guid.NewGuid(), url, origin, forcedByShift);
    }

    public static PickerSession Create(
        ValidatedUrl url,
        PickerOrigin origin,
        bool forcedByShift,
        bool forcedByProtocol,
        string? sourceAppName,
        OpenTarget? highlightedTarget,
        bool stripTrackingParameters)
    {
        ArgumentNullException.ThrowIfNull(url);
        return new PickerSession(
            Guid.NewGuid(),
            url,
            origin,
            forcedByShift,
            forcedByProtocol,
            sourceAppName,
            highlightedTarget,
            stripTrackingParameters);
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
        UserError? error,
        string? themePreference = null,
        bool stripTrackingParameters = false)
    {
        Kind = kind;
        Session = session;
        LaunchRequest = launchRequest;
        Catalog = catalog;
        Warnings = ModelCollections.Freeze(warnings);
        CanRememberHost = canRememberHost;
        Error = error;
        ThemePreference = themePreference;
        StripTrackingParameters = stripTrackingParameters;
    }

    public StartupPlanKind Kind { get; }

    public PickerSession? Session { get; }

    public LaunchRequest? LaunchRequest { get; }

    public CatalogSnapshot? Catalog { get; }

    public IReadOnlyList<UserError> Warnings { get; }

    public bool CanRememberHost { get; }

    public UserError? Error { get; }

    public string? ThemePreference { get; }

    public bool StripTrackingParameters { get; }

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
        bool canRememberHost,
        string? themePreference = null,
        bool stripTrackingParameters = false)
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
            null,
            themePreference,
            stripTrackingParameters);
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
