using ChromeSwitch.Core.Models;

namespace ChromeSwitch.UI.ViewModels;

internal sealed class RuleTargetOption
{
    internal RuleTargetOption(OpenTarget target, string displayName)
    {
        Target = target;
        DisplayName = displayName;
    }

    internal OpenTarget Target { get; }

    public string DisplayName { get; }
}

internal sealed class RuleItemViewModel : ViewModelBase
{
    private string _editHost;
    private RuleTargetOption? _selectedTarget;

    internal RuleItemViewModel(
        string originalHost,
        string host,
        OpenTarget target,
        RuleTargetOption selectedTarget)
        : this(originalHost, host, null, target, selectedTarget)
    {
    }

    internal RuleItemViewModel(
        string originalHost,
        string host,
        string? pathPrefix,
        OpenTarget target,
        RuleTargetOption selectedTarget)
    {
        OriginalHost = originalHost;
        Host = host;
        PathPrefix = string.IsNullOrEmpty(pathPrefix) ? null : pathPrefix;
        Pattern = PathPrefix is null ? host : $"{host}{PathPrefix}";
        OriginalPattern = string.IsNullOrEmpty(originalHost)
            ? string.Empty
            : (PathPrefix is null ? originalHost : $"{originalHost}{PathPrefix}");
        Target = target;
        _editHost = Pattern;
        _selectedTarget = selectedTarget;
        DisplayTarget = selectedTarget.DisplayName;
    }

    internal string OriginalHost { get; }

    internal string OriginalPattern { get; }

    public string Host { get; }

    public string? PathPrefix { get; }

    public string Pattern { get; }

    internal OpenTarget Target { get; }

    public string DisplayTarget { get; }

    public string EditHost
    {
        get => _editHost;
        set => SetProperty(ref _editHost, value);
    }

    public RuleTargetOption? SelectedTarget
    {
        get => _selectedTarget;
        set => SetProperty(ref _selectedTarget, value);
    }

    internal RuleItemViewModel CreateEditor()
    {
        return new RuleItemViewModel(OriginalHost, Host, PathPrefix, Target, SelectedTarget!);
    }
}
