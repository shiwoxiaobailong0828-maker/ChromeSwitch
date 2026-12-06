using System.Globalization;
using System.Net;
using System.Net.Sockets;
using ChromeSwitch.Core.Abstractions;
using ChromeSwitch.Core.Models;

namespace ChromeSwitch.Core.Services;

public sealed class HostNameNormalizer : IHostNameNormalizer
{
    private static readonly IdnMapping Idn = new()
    {
        UseStd3AsciiRules = true,
    };

    public OperationResult<string> NormalizeFromUri(Uri uri)
    {
        ArgumentNullException.ThrowIfNull(uri);
        if (!uri.IsAbsoluteUri ||
            (!uri.Scheme.Equals(Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase) &&
             !uri.Scheme.Equals(Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)))
        {
            return Failure("网址协议或格式不受支持。");
        }

        try
        {
            _ = uri.Port;
            var host = uri.Host;
            if (string.IsNullOrEmpty(host))
            {
                return Failure("网址缺少有效主机名。");
            }

            return uri.HostNameType switch
            {
                UriHostNameType.IPv4 => NormalizeIPv4FromOriginal(uri, host),
                UriHostNameType.IPv6 => NormalizeIPv6(host),
                _ => NormalizeDomain(host),
            };
        }
        catch (Exception exception) when (
            exception is ArgumentException or UriFormatException)
        {
            return Failure("网址主机名无效。");
        }
    }

    public OperationResult<string> NormalizeRuleHost(string? hostText)
    {
        if (string.IsNullOrEmpty(hostText))
        {
            return Failure("规则主机名不能为空。");
        }

        if (hostText.Any(IsInvalidControlOrWhitespace))
        {
            return Failure("规则主机名不能包含空白或控制字符。");
        }

        try
        {
            if (hostText[0] == '[' || hostText[^1] == ']')
            {
                if (hostText.Length < 2 ||
                    hostText[0] != '[' ||
                    hostText[^1] != ']')
                {
                    return Failure("IPv6 规则主机名不能包含端口或不完整括号。");
                }

                return NormalizeIPv6(hostText);
            }

            if (hostText.Contains(':', StringComparison.Ordinal))
            {
                return NormalizeIPv6(hostText);
            }

            if (IsNumericAddressCandidate(hostText))
            {
                return NormalizeIPv4(hostText);
            }

            return NormalizeDomain(hostText);
        }
        catch (ArgumentException)
        {
            return Failure("规则主机名格式无效。");
        }
    }

    private static OperationResult<string> NormalizeIPv4FromOriginal(
        Uri uri,
        string normalizedUriHost)
    {
        if (!TryGetRawHost(uri.OriginalString, out var rawHost))
        {
            return Failure("无法确认原始 IPv4 主机名。");
        }

        var original = new HostNameNormalizer().NormalizeRuleHost(rawHost);
        var parsed = NormalizeIPv4(normalizedUriHost);
        if (!original.IsSuccess ||
            !parsed.IsSuccess ||
            !string.Equals(original.Value, parsed.Value, StringComparison.Ordinal))
        {
            return Failure("IPv4 主机名必须使用四段点分十进制，不接受缩写或其他进制。");
        }

        return parsed;
    }

    private static bool TryGetRawHost(string originalText, out string host)
    {
        host = string.Empty;
        var schemeEnd = originalText.IndexOf("://", StringComparison.Ordinal);
        if (schemeEnd < 0)
        {
            return false;
        }

        var start = schemeEnd + 3;
        var end = start;
        while (end < originalText.Length &&
               originalText[end] is not '/' and not '\\' and not '?' and not '#')
        {
            end++;
        }

        var authority = originalText[start..end];
        var userInfoEnd = authority.LastIndexOf('@');
        if (userInfoEnd >= 0)
        {
            authority = authority[(userInfoEnd + 1)..];
        }

        var portSeparator = authority.LastIndexOf(':');
        if (portSeparator >= 0)
        {
            authority = authority[..portSeparator];
        }

        host = authority;
        return host.Length > 0;
    }

    private static OperationResult<string> NormalizeIPv4(string host)
    {
        if (Uri.CheckHostName(host) != UriHostNameType.IPv4 ||
            !IsFourPartDecimalAddress(host) ||
            !IPAddress.TryParse(host, out var address) ||
            address.AddressFamily != AddressFamily.InterNetwork)
        {
            return Failure("IPv4 主机名必须使用四段有效十进制地址。");
        }

        return OperationResult<string>.Success(address.ToString());
    }

    private static OperationResult<string> NormalizeIPv6(string host)
    {
        var candidate = host;
        if (candidate.Length >= 2 && candidate[0] == '[' && candidate[^1] == ']')
        {
            candidate = candidate[1..^1];
        }

        if (candidate.Length == 0 ||
            candidate.Contains('%', StringComparison.Ordinal) ||
            candidate.Contains('[', StringComparison.Ordinal) ||
            candidate.Contains(']', StringComparison.Ordinal) ||
            !IPAddress.TryParse(candidate, out var address) ||
            address.AddressFamily != AddressFamily.InterNetworkV6)
        {
            return Failure("IPv6 主机名无效，且不支持区域索引或端口。");
        }

        return OperationResult<string>.Success(address.ToString());
    }

    private static OperationResult<string> NormalizeDomain(string host)
    {
        if (ContainsForbiddenDomainCharacter(host) ||
            host.Any(IsInvalidControlOrWhitespace))
        {
            return Failure("主机名包含路径、端口、查询或其他禁用字符。");
        }

        string ascii;
        try
        {
            ascii = Idn.GetAscii(host.ToLowerInvariant());
        }
        catch (ArgumentException)
        {
            return Failure("国际化主机名无法转换为有效格式。");
        }

        if (ascii.EndsWith(".", StringComparison.Ordinal))
        {
            ascii = ascii[..^1];
        }

        if (ascii.Length == 0 || ascii.Length > 253 || ascii.All(char.IsDigit))
        {
            return Failure("主机名为空、纯数字或超过长度限制。");
        }

        var labels = ascii.Split('.');
        foreach (var label in labels)
        {
            if (label.Length is < 1 or > 63 ||
                label[0] == '-' ||
                label[^1] == '-' ||
                label.Any(character => !IsAsciiDomainCharacter(character)))
            {
                return Failure("主机名标签或长度不符合规则。");
            }
        }

        return OperationResult<string>.Success(ascii);
    }

    private static bool IsFourPartDecimalAddress(string host)
    {
        var parts = host.Split('.');
        return parts.Length == 4 && parts.All(part =>
            part.Length is >= 1 and <= 3 &&
            part.All(character => character is >= '0' and <= '9') &&
            int.TryParse(
                part,
                NumberStyles.None,
                CultureInfo.InvariantCulture,
                out var value) &&
            value <= 255);
    }

    private static bool IsNumericAddressCandidate(string host)
    {
        return host.All(character =>
            character is >= '0' and <= '9' || character == '.');
    }

    private static bool ContainsForbiddenDomainCharacter(string host)
    {
        return host.IndexOfAny(['/', '\\', '?', '#', ':', '@', '%']) >= 0;
    }

    private static bool IsInvalidControlOrWhitespace(char value)
    {
        return char.IsWhiteSpace(value) || value < 0x20 || value == 0x7f;
    }

    private static bool IsAsciiDomainCharacter(char value)
    {
        return value is >= 'a' and <= 'z' or >= '0' and <= '9' or '-';
    }

    private static OperationResult<string> Failure(string message)
    {
        return OperationResult<string>.Failure(
            new UserError("URL_HOST", message));
    }
}
