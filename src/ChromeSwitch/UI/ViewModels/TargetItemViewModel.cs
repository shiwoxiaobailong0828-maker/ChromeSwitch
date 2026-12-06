using System.Globalization;
using System.Windows.Media;
using ChromeSwitch.Core.Models;

namespace ChromeSwitch.UI.ViewModels;

internal sealed class TargetItemViewModel : ViewModelBase
{
    private bool _isSelected;
    private ImageSource? _image;

    internal TargetItemViewModel(
        OpenTarget target,
        string displayName,
        string? subtitle,
        string? avatarFilePath,
        string? iconExecutablePath,
        int number)
    {
        Target = target;
        DisplayName = displayName;
        Subtitle = subtitle;
        AvatarFilePath = avatarFilePath;
        IconExecutablePath = iconExecutablePath;
        Number = number;
    }

    internal OpenTarget Target { get; }

    public string Id => Target.Id;

    public string DisplayName { get; }

    public string? Subtitle { get; }

    public bool HasSubtitle => !string.IsNullOrWhiteSpace(Subtitle);

    internal string? AvatarFilePath { get; }

    internal string? IconExecutablePath { get; }

    public int Number { get; }

    internal bool IsChrome => Target.Kind == OpenTargetKind.ChromeProfile;

    internal string Initial
    {
        get
        {
            var first = string.IsNullOrEmpty(DisplayName)
                ? null
                : StringInfo.GetNextTextElement(DisplayName);
            return string.IsNullOrEmpty(first) ? "?" : first;
        }
    }

    public bool IsSelected
    {
        get => _isSelected;
        set => SetProperty(ref _isSelected, value);
    }

    public ImageSource? Image
    {
        get => _image;
        set => SetProperty(ref _image, value);
    }
}
