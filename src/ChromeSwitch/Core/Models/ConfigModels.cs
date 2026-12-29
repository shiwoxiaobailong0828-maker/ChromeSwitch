namespace ChromeSwitch.Core.Models;

public enum SourceAppAction
{
    Highlight,
    Silent,
}

public sealed record SourceAppRule(
    string ProcessName,
    OpenTarget Target,
    SourceAppAction Action = SourceAppAction.Highlight)
{
    internal static string NormalizeProcessName(string? value)
    {
        var name = System.IO.Path.GetFileName(value?.Trim() ?? string.Empty);
        return name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? name[..^4] : name;
    }
}

public sealed record ChromeDisplayPreferences
{
    public ChromeDisplayPreferences(
        IEnumerable<string> order,
        IEnumerable<string> hidden)
    {
        Order = ModelCollections.Freeze(order);
        Hidden = ModelCollections.Freeze(hidden);
    }

    public static ChromeDisplayPreferences Empty { get; } = new([], []);

    public IReadOnlyList<string> Order { get; }

    public IReadOnlyList<string> Hidden { get; }
}

public sealed record OtherBrowserDisplayPreferences
{
    public OtherBrowserDisplayPreferences(
        IEnumerable<string> order,
        IEnumerable<string> hidden)
    {
        Order = ModelCollections.Freeze(order);
        Hidden = ModelCollections.Freeze(hidden);
    }

    public static OtherBrowserDisplayPreferences Empty { get; } = new([], []);

    public IReadOnlyList<string> Order { get; }

    public IReadOnlyList<string> Hidden { get; }
}

public sealed record AppConfig
{
    public AppConfig(
        ChromeDisplayPreferences chromeProfiles,
        OtherBrowserDisplayPreferences otherBrowsers)
        : this(chromeProfiles, otherBrowsers, null, false, false, [])
    {
    }

    public AppConfig(
        ChromeDisplayPreferences chromeProfiles,
        OtherBrowserDisplayPreferences otherBrowsers,
        string? theme,
        bool stripTrackingParameters,
        bool autoSavePreferences,
        IEnumerable<SourceAppRule>? sourceAppRules)
    {
        ChromeProfiles = chromeProfiles ?? throw new ArgumentNullException(nameof(chromeProfiles));
        OtherBrowsers = otherBrowsers ?? throw new ArgumentNullException(nameof(otherBrowsers));
        Theme = NormalizeTheme(theme);
        StripTrackingParameters = stripTrackingParameters;
        AutoSavePreferences = autoSavePreferences;
        SourceAppRules = ModelCollections.Freeze(sourceAppRules ?? []);
    }

    public static AppConfig Empty { get; } = new(
        ChromeDisplayPreferences.Empty,
        OtherBrowserDisplayPreferences.Empty);

    public ChromeDisplayPreferences ChromeProfiles { get; }

    public OtherBrowserDisplayPreferences OtherBrowsers { get; }

    internal DualSettings Dual { get; init; } = new();

    public string? Theme { get; }

    public bool StripTrackingParameters { get; }

    public bool AutoSavePreferences { get; }

    public IReadOnlyList<SourceAppRule> SourceAppRules { get; }

    internal static string? NormalizeTheme(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        return value.Trim().ToLowerInvariant() switch
        {
            "dark" => "dark",
            "light" => "light",
            "system" => "system",
            _ => null,
        };
    }
}
