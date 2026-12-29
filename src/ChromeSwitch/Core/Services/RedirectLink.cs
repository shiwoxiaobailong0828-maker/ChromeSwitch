using ChromeSwitch.Core.Models;

namespace ChromeSwitch.Core.Services;

internal static class RedirectLink
{
    // Match the entire host and route. Only decode the wrapper's value once.
    internal static ValidatedUrl? Extract(ValidatedUrl source)
    {
        var uri = source.ParsedUri;
        if (!uri.IsDefaultPort || uri.UserInfo.Length != 0) return null;
        var key = (source.NormalizedHost, uri.AbsolutePath) switch
        {
            ("link.zhihu.com" or "link.juejin.cn" or "link.csdn.net", "/") => "target",
            ("www.google.com" or "google.com", "/url") => "q",
            ("www.youtube.com", "/redirect") => "q",
            ("www.jianshu.com", "/go-wild") => "url",
            _ => null
        };
        if (key == null || uri.Query.Length < 2) return null;
        string? raw = null;
        foreach (var part in uri.Query[1..].Split('&'))
        {
            var entry = part.Split('=', 2);
            if (Uri.UnescapeDataString(entry[0]) != key) continue;
            if (entry.Length != 2 || raw != null) return null;
            raw = Uri.UnescapeDataString(entry[1].Replace('+', ' '));
        }
        if (raw == null || raw.Contains('\\') || raw.Any(char.IsWhiteSpace)) return null;
        var result = new UrlValidator(new HostNameNormalizer()).Validate(raw);
        return result.Value is { ParsedUri.UserInfo.Length: 0 } target ? target : null;
    }
}
