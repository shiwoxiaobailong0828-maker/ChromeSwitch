using ChromeSwitch.Core.Abstractions;
using ChromeSwitch.Core.Models;

namespace ChromeSwitch.Core.Services;

public sealed class CommandLineParser : ICommandLineParser
{
    private const string Marker = "--single-argument";
    private const string ClipboardFlag = "--clipboard";
    private const string ListTargetsFlag = "--list-targets";
    private const string JsonFlag = "--json";
    private const string OpenFlag = "--open";
    private const string TargetFlag = "--target";
    private const string KindFlag = "--kind";
    private const string IncognitoFlag = "--incognito";
    private const string ProtocolScheme = "chromeswitch://";

    public StartupInput Parse(
        string rawCommandLine,
        IReadOnlyList<string> arguments)
    {
        if (rawCommandLine is null)
        {
            return Invalid("ARG_FORMAT", "无法解析启动命令行。");
        }

        ArgumentNullException.ThrowIfNull(arguments);

        try
        {
            var firstArgumentStart = GetFirstArgumentStart(rawCommandLine);
            if (firstArgumentStart < 0)
            {
                return Invalid("ARG_FORMAT", "启动命令行缺少有效的程序路径。");
            }

            var firstNonWhitespace = SkipTransportWhitespace(
                rawCommandLine,
                firstArgumentStart);
            if (firstNonWhitespace == rawCommandLine.Length)
            {
                return arguments.Count == 0
                    ? StartupInput.Management()
                    : Invalid("ARG_FORMAT", "启动命令行与参数列表不一致。");
            }

            if (IsExactMarker(rawCommandLine, firstNonWhitespace))
            {
                if (arguments.Count > 0 &&
                    !string.Equals(arguments[0], Marker, StringComparison.Ordinal))
                {
                    return Invalid("ARG_FORMAT", "注册协议标记与参数列表不一致。");
                }

                var payload = ParseRegisteredPayload(rawCommandLine, firstNonWhitespace);
                if (payload.Kind == StartupInputKind.Url && arguments.Count == 0)
                {
                    return Invalid("ARG_FORMAT", "启动命令行与参数列表不一致。");
                }

                return payload;
            }

            if (arguments.Count == 0)
            {
                return Invalid("ARG_FORMAT", "启动命令行与参数列表不一致。");
            }

            if (string.Equals(arguments[0], ClipboardFlag, StringComparison.Ordinal))
            {
                return arguments.Count == 1
                    ? StartupInput.Clipboard()
                    : Invalid("ARG_COUNT", "--clipboard 不接受额外参数。");
            }

            if (string.Equals(arguments[0], ListTargetsFlag, StringComparison.Ordinal))
            {
                if (arguments.Count == 1)
                {
                    return StartupInput.ListTargets(jsonOutput: false);
                }

                if (arguments.Count == 2 && string.Equals(arguments[1], JsonFlag, StringComparison.Ordinal))
                {
                    return StartupInput.ListTargets(jsonOutput: true);
                }

                return Invalid("ARG_FORMAT", "--list-targets 只接受可选的 --json 参数。");
            }

            if (string.Equals(arguments[0], OpenFlag, StringComparison.Ordinal))
            {
                return ParseDirectOpen(arguments);
            }

            if (arguments.Count != 1)
            {
                return Invalid(
                    "ARG_COUNT",
                    "手工启动时只能提供一个目标链接参数。");
            }

            if (string.IsNullOrWhiteSpace(arguments[0]))
            {
                return Invalid("ARG_EMPTY", "目标链接不能为空。");
            }

            return TryParseCompanionProtocol(arguments[0]) ??
                   StartupInput.Url(arguments[0], StartupSource.ManualUrl);
        }
        catch (Exception exception) when (
            exception is ArgumentException or IndexOutOfRangeException)
        {
            return Invalid("ARG_FORMAT", "无法解析启动命令行。");
        }
    }

    private static StartupInput ParseDirectOpen(IReadOnlyList<string> arguments)
    {
        string? targetId = null;
        OpenTargetKind? targetKind = null;
        var incognito = false;
        string? url = null;

        for (var i = 1; i < arguments.Count; i++)
        {
            var arg = arguments[i];
            if (string.Equals(arg, TargetFlag, StringComparison.Ordinal))
            {
                if (i + 1 >= arguments.Count || targetId is not null)
                {
                    return Invalid("ARG_FORMAT", "--open 需要唯一的 --target <id> 参数。");
                }

                targetId = arguments[++i];
            }
            else if (string.Equals(arg, KindFlag, StringComparison.Ordinal))
            {
                if (i + 1 >= arguments.Count || targetKind is not null)
                {
                    return Invalid("ARG_FORMAT", "--kind 只能指定一次。");
                }

                var kindText = arguments[++i];
                targetKind = kindText switch
                {
                    "chromeProfile" => OpenTargetKind.ChromeProfile,
                    "otherBrowser" => OpenTargetKind.OtherBrowser,
                    _ => null,
                };
                if (targetKind is null)
                {
                    return Invalid("ARG_FORMAT", "--kind 只支持 chromeProfile 或 otherBrowser。");
                }
            }
            else if (string.Equals(arg, IncognitoFlag, StringComparison.Ordinal))
            {
                incognito = true;
            }
            else if (url is null && !arg.StartsWith("--", StringComparison.Ordinal))
            {
                url = arg;
            }
            else
            {
                return Invalid("ARG_FORMAT", "--open 包含无法识别或重复的参数。");
            }
        }

        if (string.IsNullOrWhiteSpace(targetId) || !TargetIdValidator.IsValid(targetId))
        {
            return Invalid("ARG_FORMAT", "--open 缺少有效的目标 ID。");
        }

        if (string.IsNullOrWhiteSpace(url))
        {
            return Invalid("ARG_EMPTY", "--open 缺少目标链接。");
        }

        return StartupInput.OpenDirect(new DirectOpenOptions(targetId, targetKind, incognito, url));
    }

    private static StartupInput? TryParseCompanionProtocol(string rawPayload)
    {
        if (!rawPayload.StartsWith(ProtocolScheme, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        if (!Uri.TryCreate(rawPayload, UriKind.Absolute, out var protocolUri) ||
            !string.Equals(protocolUri.Scheme, "chromeswitch", StringComparison.OrdinalIgnoreCase))
        {
            return Invalid("PROTOCOL_INVALID", "chromeswitch:// 协议链接格式无效。");
        }

        if (!string.Equals(protocolUri.Host, "pick", StringComparison.OrdinalIgnoreCase))
        {
            return Invalid("PROTOCOL_ACTION", "chromeswitch:// 目前只支持 pick 操作。");
        }

        var query = protocolUri.Query;
        if (string.IsNullOrEmpty(query) || query[0] != '?')
        {
            return Invalid("PROTOCOL_URL_MISSING", "chromeswitch://pick 缺少 url 参数。");
        }

        string? innerUrl = null;
        foreach (var part in query[1..].Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var eq = part.IndexOf('=', StringComparison.Ordinal);
            if (eq <= 0)
            {
                continue;
            }

            var key = part[..eq];
            if (!string.Equals(key, "url", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            try
            {
                innerUrl = Uri.UnescapeDataString(part[(eq + 1)..].Replace('+', ' '));
            }
            catch (UriFormatException)
            {
                return Invalid("PROTOCOL_URL_INVALID", "chromeswitch://pick 的 url 参数编码无效。");
            }

            break;
        }

        if (string.IsNullOrWhiteSpace(innerUrl))
        {
            return Invalid("PROTOCOL_URL_MISSING", "chromeswitch://pick 的 url 参数为空。");
        }

        return StartupInput.Url(innerUrl, StartupSource.CompanionProtocol);
    }

    private static int GetFirstArgumentStart(string rawCommandLine)
    {
        if (rawCommandLine.Length == 0)
        {
            return -1;
        }

        var index = 0;
        if (rawCommandLine[0] == '"')
        {
            index = rawCommandLine.IndexOf('"', 1);
            return index < 0 ? -1 : index + 1;
        }

        while (index < rawCommandLine.Length &&
               !IsTransportWhitespace(rawCommandLine[index]))
        {
            index++;
        }

        return index;
    }

    private static bool IsExactMarker(string rawCommandLine, int start)
    {
        if (start + Marker.Length > rawCommandLine.Length)
        {
            return false;
        }

        if (!rawCommandLine.AsSpan(start, Marker.Length).SequenceEqual(Marker))
        {
            return false;
        }

        var end = start + Marker.Length;
        return end == rawCommandLine.Length ||
               IsTransportWhitespace(rawCommandLine[end]);
    }

    private static StartupInput ParseRegisteredPayload(
        string rawCommandLine,
        int markerStart)
    {
        var payloadStart = SkipTransportWhitespace(
            rawCommandLine,
            markerStart + Marker.Length);
        var payloadEnd = rawCommandLine.Length;
        while (payloadEnd > payloadStart &&
               IsTransportWhitespace(rawCommandLine[payloadEnd - 1]))
        {
            payloadEnd--;
        }

        if (payloadStart == payloadEnd)
        {
            return Invalid("ARG_EMPTY", "注册协议未提供目标链接。");
        }

        var payload = rawCommandLine[payloadStart..payloadEnd];
        if (HasSingleOuterQuotePair(payload))
        {
            payload = payload[1..^1];
        }

        if (payload.Length == 0)
        {
            return Invalid("ARG_EMPTY", "注册协议提供的目标链接为空。");
        }

        return TryParseCompanionProtocol(payload) ??
               StartupInput.Url(payload, StartupSource.RegisteredUrl);
    }

    private static bool HasSingleOuterQuotePair(string payload)
    {
        if (payload.Length < 2 || payload[0] != '"' || payload[^1] != '"')
        {
            return false;
        }

        return payload.IndexOf('"', 1) == payload.Length - 1;
    }

    private static int SkipTransportWhitespace(string text, int start)
    {
        var index = start;
        while (index < text.Length && IsTransportWhitespace(text[index]))
        {
            index++;
        }

        return index;
    }

    private static bool IsTransportWhitespace(char value)
    {
        return value is ' ' or '\t';
    }

    private static StartupInput Invalid(string code, string message)
    {
        return StartupInput.Invalid(new UserError(code, message));
    }
}
