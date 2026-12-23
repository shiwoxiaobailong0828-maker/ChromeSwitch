using System.Windows.Media;
using ChromeSwitch.Core.Models;

namespace ChromeSwitch.UI.ViewModels;

internal sealed class CatalogItemViewModel : ViewModelBase
{
    private bool _isHidden;
    private ImageSource? _image;

    internal CatalogItemViewModel(
        OpenTarget target,
        string displayName,
        string? subtitle,
        bool isHidden,
        string? avatarFilePath = null,
        string? iconExecutablePath = null,
        uint? highlightColorArgb = null)
    {
        Target = target;
        DisplayName = displayName;
        Subtitle = subtitle;
        _isHidden = isHidden;
        AvatarFilePath = avatarFilePath;
        IconExecutablePath = iconExecutablePath;
        HighlightColorArgb = highlightColorArgb;
    }

    internal OpenTarget Target { get; }

    public string Id => Target.Id;

    public string DisplayName { get; }

    public string? Subtitle { get; }

    public bool HasSubtitle => !string.IsNullOrWhiteSpace(Subtitle);

    internal string? AvatarFilePath { get; }

    internal string? IconExecutablePath { get; }

    internal uint? HighlightColorArgb { get; }

    public ImageSource? Image
    {
        get => _image;
        set => SetProperty(ref _image, value);
    }

    public bool IsHidden
    {
        get => _isHidden;
        set => SetProperty(ref _isHidden, value);
    }
}
