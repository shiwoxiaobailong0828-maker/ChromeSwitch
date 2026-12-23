using System.IO;

namespace ChromeSwitch.Core.Services;

internal static class BrowserIncognitoSupport
{
    internal static bool TryGetPrivateSwitch(string? executablePath, out string argument)
    {
        argument = string.Empty;
        if (string.IsNullOrWhiteSpace(executablePath))
        {
            return false;
        }

        var trimmed = executablePath.Trim();
        var sepIndex = trimmed.LastIndexOfAny(['\\', '/']);
        var fileName = sepIndex >= 0 ? trimmed[(sepIndex + 1)..] : trimmed;
        switch (fileName.ToLowerInvariant())
        {
            case "msedge.exe":
                argument = "--inprivate";
                return true;
            case "firefox.exe":
            case "librewolf.exe":
            case "zen.exe":
            case "waterfox.exe":
            case "floorp.exe":
                argument = "-private-window";
                return true;
            case "chrome.exe":
            case "brave.exe":
            case "vivaldi.exe":
            case "opera.exe":
            case "chromium.exe":
            case "arc.exe":
                argument = "--incognito";
                return true;
            default:
                return false;
        }
    }

    internal static bool SupportsPrivateWindow(string? executablePath)
    {
        return TryGetPrivateSwitch(executablePath, out _);
    }
}
