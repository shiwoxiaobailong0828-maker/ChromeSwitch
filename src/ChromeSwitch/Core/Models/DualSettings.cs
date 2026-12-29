using ChromeSwitch.Core.Services;

namespace ChromeSwitch.Core.Models;

internal sealed record Favorite(string Name, string Url)
{
    public override string ToString() => Name;
}

internal enum DuplicatePolicy { New, Focus, Ask }
internal enum SplitLayout { Half, Wide, Displays }

internal sealed record DualSettings
{
    public string? A { get; init; }
    public string? B { get; init; }
    public bool Compact { get; init; } = true;
    public bool Gestures { get; init; }
    public int Distance { get; init; } = 64;
    public int Dwell { get; init; } = 220;
    public bool Unwrap { get; init; }
    public bool AllowSwitch { get; init; } = true;
    public bool AllowBatch { get; init; } = true;
    public bool AllowBoth { get; init; } = true;
    public bool AllowSplit { get; init; } = true;
    public DuplicatePolicy Duplicates { get; init; }
    public SplitLayout Layout { get; init; }
    // In order: A, B, both, split, copy, private, remember.
    public const string DefaultKeys = "12BDCIR";
    public string Keys { get; init; } = DefaultKeys;
    public Favorite[] Favorites { get; init; } = [];

    internal bool Paired => A != null && B != null;
    internal int Slot(string? id) => !Paired ? -1 :
        string.Equals(id, A, StringComparison.OrdinalIgnoreCase) ? 0 :
        string.Equals(id, B, StringComparison.OrdinalIgnoreCase) ? 1 : -1;

    internal string? Validate()
    {
        if ((A != null || B != null) && (!TargetIdValidator.IsValid(A) || !TargetIdValidator.IsValid(B) ||
            string.Equals(A, B, StringComparison.OrdinalIgnoreCase)))
            return "请选择两个不同的 Chrome 账号，或同时取消两个选择。";
        if (Distance is < 32 or > 200 || Dwell is < 120 or > 800 ||
            !Enum.IsDefined(Duplicates) || !Enum.IsDefined(Layout))
            return "滑动距离、确认时间或窗口选项无效。";
        if (Keys is not { Length: 7 } || Keys.Distinct().Count() != 7 ||
            Keys.Any(c => c is not (>= 'A' and <= 'Z' or '1' or '2')))
            return "快捷键只能使用不同的英文字母、1 或 2。";
        var validator = new UrlValidator(new HostNameNormalizer());
        if (Favorites == null || Favorites.Any(f => f == null || string.IsNullOrWhiteSpace(f.Name) ||
            f.Name.Length > 80 || !validator.Validate(f.Url).IsSuccess))
            return "请填写 1–80 字的网站名称和有效的 HTTP 或 HTTPS 网址。";
        return null;
    }
}
