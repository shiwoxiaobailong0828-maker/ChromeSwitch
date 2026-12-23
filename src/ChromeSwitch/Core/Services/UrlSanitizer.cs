using ChromeSwitch.Core.Models;

namespace ChromeSwitch.Core.Services;

public static class UrlSanitizer
{
    private static readonly HashSet<string> TrackingParameters = new(StringComparer.OrdinalIgnoreCase)
    {
        "utm_source",
        "utm_medium",
        "utm_campaign",
        "utm_term",
        "utm_content",
        "utm_id",
        "utm_name",
        "utm_reader",
        "utm_pubreferrer",
        "utm_swu",
        "utm_viz_id",
        "fbclid",
        "gclid",
        "gclsrc",
        "dclid",
        "msclkid",
        "yclid",
        "twclid",
        "ttclid",
        "mc_cid",
        "mc_eid",
        "spm",
        "scm",
        "igshid",
        "vd_source",
        "share_source",
        "share_medium",
        "share_plat",
        "share_from",
        "mkt_tok",
        "_hsenc",
        "_hsmi",
        "vero_id",
    };

    public static bool HasTrackingParameters(ValidatedUrl url)
    {
        ArgumentNullException.ThrowIfNull(url);
        return StripTrackingParameters(url, out _).Length != url.OriginalText.Length;
    }

    public static ValidatedUrl ApplyIfNeeded(ValidatedUrl url, bool stripTrackingParameters)
    {
        ArgumentNullException.ThrowIfNull(url);
        if (!stripTrackingParameters)
        {
            return url;
        }

        var cleanedText = StripTrackingParameters(url, out var changed);
        if (!changed || !Uri.TryCreate(cleanedText, UriKind.Absolute, out var cleanedUri))
        {
            return url;
        }

        return new ValidatedUrl(
            cleanedText,
            cleanedUri,
            url.DisplayHost,
            url.NormalizedHost);
    }

    public static string StripTrackingParameters(ValidatedUrl url, out bool changed)
    {
        ArgumentNullException.ThrowIfNull(url);
        changed = false;
        var original = url.OriginalText;
        var queryIndex = original.IndexOf('?', StringComparison.Ordinal);
        if (queryIndex < 0)
        {
            return original;
        }

        var fragmentIndex = original.IndexOf('#', queryIndex);
        var queryEnd = fragmentIndex >= 0 ? fragmentIndex : original.Length;
        var prefix = original[..queryIndex];
        var query = original[(queryIndex + 1)..queryEnd];
        var fragment = fragmentIndex >= 0 ? original[fragmentIndex..] : string.Empty;
        if (query.Length == 0)
        {
            return original;
        }

        var kept = new List<string>();
        foreach (var pair in query.Split('&'))
        {
            if (pair.Length == 0)
            {
                kept.Add(pair);
                continue;
            }

            var equalsIndex = pair.IndexOf('=', StringComparison.Ordinal);
            var rawKey = equalsIndex >= 0 ? pair[..equalsIndex] : pair;
            string decodedKey;
            try
            {
                decodedKey = Uri.UnescapeDataString(rawKey.Replace('+', ' '));
            }
            catch (UriFormatException)
            {
                decodedKey = rawKey;
            }

            if (IsTrackingParameter(decodedKey))
            {
                changed = true;
                continue;
            }

            kept.Add(pair);
        }

        if (!changed)
        {
            return original;
        }

        var newQuery = string.Join('&', kept);
        return newQuery.Length == 0
            ? prefix + fragment
            : prefix + "?" + newQuery + fragment;
    }

    public static string? ExtractFirstHttpUrl(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        var start = 0;
        while (start < text.Length)
        {
            var httpIndex = text.IndexOf("http://", start, StringComparison.OrdinalIgnoreCase);
            var httpsIndex = text.IndexOf("https://", start, StringComparison.OrdinalIgnoreCase);
            int candidateStart;
            if (httpIndex < 0 && httpsIndex < 0)
            {
                return null;
            }

            if (httpIndex < 0)
            {
                candidateStart = httpsIndex;
            }
            else if (httpsIndex < 0)
            {
                candidateStart = httpIndex;
            }
            else
            {
                candidateStart = Math.Min(httpIndex, httpsIndex);
            }

            var end = candidateStart;
            while (end < text.Length && !IsUrlBoundary(text[end]))
            {
                end++;
            }

            var candidate = TrimTrailingPunctuation(text[candidateStart..end]);
            if (Uri.TryCreate(candidate, UriKind.Absolute, out var uri) &&
                (uri.Scheme.Equals(Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase) ||
                 uri.Scheme.Equals(Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)) &&
                !string.IsNullOrEmpty(uri.Host))
            {
                return candidate;
            }

            start = candidateStart + 7;
        }

        return null;
    }

    private static bool IsTrackingParameter(string key)
    {
        return TrackingParameters.Contains(key) ||
               key.StartsWith("utm_", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsUrlBoundary(char c)
    {
        return char.IsWhiteSpace(c) || c is '<' or '>' or '"' or '\'' or '`' or '\0' or '\u3002' or '\uff0c' or '\uff1b' or '\uff01' or '\uff1f';
    }

    private static string TrimTrailingPunctuation(string value)
    {
        var end = value.Length;
        while (end > 0 && value[end - 1] is '.' or ',' or ';' or '!' or '?' or ')' or ']' or '}')
        {
            if (value[end - 1] == ')' && value[..end].Count(c => c == '(') >= value[..end].Count(c => c == ')'))
            {
                break;
            }

            end--;
        }

        return value[..end];
    }
}
