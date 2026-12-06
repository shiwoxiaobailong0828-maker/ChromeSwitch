namespace ChromeSwitch.Core.Models;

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

public sealed record AppConfig(
    ChromeDisplayPreferences ChromeProfiles,
    OtherBrowserDisplayPreferences OtherBrowsers)
{
    public static AppConfig Empty { get; } = new(
        ChromeDisplayPreferences.Empty,
        OtherBrowserDisplayPreferences.Empty);
}
