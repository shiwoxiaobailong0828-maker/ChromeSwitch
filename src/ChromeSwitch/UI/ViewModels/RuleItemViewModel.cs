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
    {
        OriginalHost = originalHost;
        Host = host;
        Target = target;
        _editHost = host;
        _selectedTarget = selectedTarget;
        DisplayTarget = selectedTarget.DisplayName;
    }

    internal string OriginalHost { get; }

    public string Host { get; }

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
        return new RuleItemViewModel(OriginalHost, EditHost, Target, SelectedTarget!);
    }
}
