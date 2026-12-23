namespace ChromeSwitch.Core.Models;

public enum OpenTargetKind
{
    ChromeProfile,
    OtherBrowser,
}

public enum LaunchMode
{
    Normal,
    Incognito,
    Private,
}

public sealed record OpenTarget(OpenTargetKind Kind, string Id);

public sealed record ResolvedLaunchTarget
{
    public ResolvedLaunchTarget(
        OpenTarget target,
        string executablePath)
        : this(target, executablePath, null)
    {
    }

    public ResolvedLaunchTarget(
        OpenTarget target,
        string executablePath,
        string? profileDirectory)
    {
        Target = target;
        ExecutablePath = executablePath;
        ProfileDirectory = string.IsNullOrWhiteSpace(profileDirectory) ? null : profileDirectory;
    }

    public OpenTarget Target { get; }

    public string ExecutablePath { get; }

    public string? ProfileDirectory { get; }
}

public sealed record LaunchRequest
{
    public LaunchRequest(
        ResolvedLaunchTarget target,
        ValidatedUrl url,
        LaunchMode mode)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(url);
        if (!Enum.IsDefined(mode))
        {
            throw new ArgumentOutOfRangeException(nameof(mode));
        }

        if (target.Target.Kind == OpenTargetKind.OtherBrowser &&
            mode == LaunchMode.Incognito)
        {
            throw new ArgumentException("其他浏览器不支持无痕启动契约。", nameof(mode));
        }

        Target = target;
        Url = url;
        Mode = mode;
    }

    public ResolvedLaunchTarget Target { get; }

    public ValidatedUrl Url { get; }

    public LaunchMode Mode { get; }
}

internal static class TargetIdValidator
{
    private static readonly HashSet<string> ReservedNames = new(
        ["CON", "PRN", "AUX", "NUL"],
        StringComparer.OrdinalIgnoreCase);

    public static bool IsValid(string? id)
    {
        if (string.IsNullOrEmpty(id) ||
            id.Length > 255 ||
            !id.Equals(id.Trim(), StringComparison.Ordinal) ||
            id.StartsWith("-", StringComparison.Ordinal) ||
            id is "." or ".." ||
            id.Any(character => character < 0x20 || character == 0x7f) ||
            id.IndexOfAny(System.IO.Path.GetInvalidFileNameChars()) >= 0 ||
            id.EndsWith(".", StringComparison.Ordinal) ||
            id.EndsWith(" ", StringComparison.Ordinal))
        {
            return false;
        }

        try
        {
            if (System.IO.Path.IsPathRooted(id))
            {
                return false;
            }
        }
        catch (ArgumentException)
        {
            return false;
        }

        var baseName = id.Split('.')[0];
        if (ReservedNames.Contains(baseName))
        {
            return false;
        }

        if ((baseName.StartsWith("COM", StringComparison.OrdinalIgnoreCase) ||
             baseName.StartsWith("LPT", StringComparison.OrdinalIgnoreCase)) &&
            IsReservedDeviceSuffix(baseName, 3))
        {
            return false;
        }

        return true;
    }

    private static bool IsReservedDeviceSuffix(string baseName, int prefixLength)
    {
        return baseName.Length == prefixLength + 1 &&
               baseName[prefixLength] is >= '1' and <= '9';
    }
}

public sealed class IconHandle : IDisposable
{
    private Action<IntPtr>? _release;

    internal IconHandle(IntPtr value, Action<IntPtr> release)
    {
        if (value == IntPtr.Zero)
        {
            throw new ArgumentException("图标句柄不能为空。", nameof(value));
        }

        ArgumentNullException.ThrowIfNull(release);
        Value = value;
        _release = release;
    }

    ~IconHandle()
    {
        Release();
    }

    public IntPtr Value { get; }

    public void Dispose()
    {
        Release();
        GC.SuppressFinalize(this);
    }

    private void Release()
    {
        Interlocked.Exchange(ref _release, null)?.Invoke(Value);
    }
}
