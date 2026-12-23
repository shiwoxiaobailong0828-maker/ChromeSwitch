using ChromeSwitch.Core.Models;

namespace ChromeSwitch.UI.ViewModels;

internal sealed class CatalogItemViewModel : ViewModelBase
{
    private bool _isHidden;

    internal CatalogItemViewModel(
        OpenTarget target,
        string displayName,
        string? subtitle,
        bool isHidden)
    {
        Target = target;
        DisplayName = displayName;
        Subtitle = subtitle;
        _isHidden = isHidden;
    }

    internal OpenTarget Target { get; }

    public string Id => Target.Id;

    public string DisplayName { get; }

    public string? Subtitle { get; }

    public bool HasSubtitle => !string.IsNullOrWhiteSpace(Subtitle);

    public bool IsHidden
    {
        get => _isHidden;
        set => SetProperty(ref _isHidden, value);
    }
}
