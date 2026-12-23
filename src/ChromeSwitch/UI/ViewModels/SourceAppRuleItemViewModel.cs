using ChromeSwitch.Core.Models;

namespace ChromeSwitch.UI.ViewModels;

internal sealed class SourceAppRuleItemViewModel : ViewModelBase
{
    private readonly SourceAppRule _rule;

    internal SourceAppRuleItemViewModel(SourceAppRule rule, string targetDisplayName)
    {
        _rule = rule;
        TargetDisplayName = targetDisplayName;
    }

    internal SourceAppRule Rule => _rule;

    public string ProcessName => _rule.ProcessName;

    public string TargetDisplayName { get; }

    public string ActionDisplay => _rule.Action == SourceAppAction.Silent ? "静默直达" : "仅高亮预选";
}
