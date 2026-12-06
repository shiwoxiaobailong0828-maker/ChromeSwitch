using ChromeSwitch.Core.Abstractions;
using ChromeSwitch.Core.Models;

namespace ChromeSwitch.Core.Services;

public sealed class CommandLineParser : ICommandLineParser
{
    private const string Marker = "--single-argument";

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

            return StartupInput.Url(arguments[0], StartupSource.ManualUrl);
        }
        catch (Exception exception) when (
            exception is ArgumentException or IndexOutOfRangeException)
        {
            return Invalid("ARG_FORMAT", "无法解析启动命令行。");
        }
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

        return payload.Length == 0
            ? Invalid("ARG_EMPTY", "注册协议提供的目标链接为空。")
            : StartupInput.Url(payload, StartupSource.RegisteredUrl);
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
