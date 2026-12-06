using ChromeSwitch.Core.Abstractions;
using ChromeSwitch.Core.Models;

namespace ChromeSwitch.Core.Services;

public sealed class UrlValidator : IUrlValidator
{
    private readonly IHostNameNormalizer _hostNameNormalizer;

    public UrlValidator(IHostNameNormalizer hostNameNormalizer)
    {
        _hostNameNormalizer = hostNameNormalizer ??
            throw new ArgumentNullException(nameof(hostNameNormalizer));
    }

    public OperationResult<ValidatedUrl> Validate(string? rawUrl)
    {
        if (string.IsNullOrEmpty(rawUrl))
        {
            return Failure("URL_INVALID", "目标链接不能为空。");
        }

        if (rawUrl.Any(IsRejectedControlCharacter))
        {
            return Failure(
                "URL_INVALID",
                "目标链接包含不允许的控制字符。");
        }

        if (!Uri.TryCreate(rawUrl, UriKind.Absolute, out var uri))
        {
            return Failure(
                "URL_INVALID",
                "目标链接不是合法的绝对网址。");
        }

        if (!uri.Scheme.Equals(Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase) &&
            !uri.Scheme.Equals(Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
        {
            return Failure(
                "URL_SCHEME",
                "仅支持 http 或 https 目标链接。");
        }

        try
        {
            if (string.IsNullOrEmpty(uri.Host))
            {
                return Failure("URL_HOST", "目标链接缺少有效主机名。");
            }

            _ = uri.Port;
            var normalizedHost = _hostNameNormalizer.NormalizeFromUri(uri);
            if (!normalizedHost.IsSuccess)
            {
                return OperationResult<ValidatedUrl>.Failure(
                    normalizedHost.Error!);
            }

            return OperationResult<ValidatedUrl>.Success(new ValidatedUrl(
                rawUrl,
                uri,
                uri.Host,
                normalizedHost.Value!));
        }
        catch (Exception exception) when (
            exception is UriFormatException or InvalidOperationException)
        {
            return Failure("URL_INVALID", "目标链接的格式无效。");
        }
    }

    private static bool IsRejectedControlCharacter(char value)
    {
        return value < 0x20 || value == 0x7f;
    }

    private static OperationResult<ValidatedUrl> Failure(
        string code,
        string message)
    {
        return OperationResult<ValidatedUrl>.Failure(
            new UserError(code, message));
    }
}
