namespace ChromeSwitch.Core.Models;

public sealed record ValidatedUrl(
    string OriginalText,
    Uri ParsedUri,
    string DisplayHost,
    string NormalizedHost);
