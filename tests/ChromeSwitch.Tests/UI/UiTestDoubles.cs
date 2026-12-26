using ChromeSwitch.Core.Abstractions;
using ChromeSwitch.Core.Models;
using ChromeSwitch.UI.Services;

namespace ChromeSwitch.Tests.Ui;

internal sealed class FakeLinkHandlingService : ILinkHandlingService
{
    public OperationResult<LinkCompletion> Result { get; set; } =
        OperationResult<LinkCompletion>.Success(new LinkCompletion(
            PickerOrigin.ExternalUrl,
            false,
            new ProcessLaunchResult(123)));

    public Func<PickerSession, OpenTarget, bool, LaunchMode, Task<OperationResult<LinkCompletion>>>?
        Handler { get; set; }

    public List<(PickerSession Session, OpenTarget Target, bool Remember, LaunchMode Mode)> Calls { get; } = [];

    public Task<OperationResult<LinkCompletion>> CompleteSelectionAsync(
        PickerSession session,
        OpenTarget target,
        bool rememberHost,
        LaunchMode mode,
        CancellationToken cancellationToken)
    {
        Calls.Add((session, target, rememberHost, mode));
        return Handler?.Invoke(session, target, rememberHost, mode) ?? Task.FromResult(Result);
    }
}

internal sealed class FakeClipboardService : IClipboardService
{
    public OperationResult<bool> Result { get; set; } = OperationResult<bool>.Success(true);

    public List<string> Texts { get; } = [];

    public OperationResult<bool> Copy(string originalText)
    {
        Texts.Add(originalText);
        return Result;
    }
}

internal sealed class FakeUserDialogService : IUserDialogService
{
    public List<string> Errors { get; } = [];

    public List<string> Warnings { get; } = [];

    public List<string> Infos { get; } = [];

    public bool ConfirmResult { get; set; } = true;

    public int ConfirmCalls { get; private set; }

    public void Error(string message) => Errors.Add(message);

    public void Warning(string message) => Warnings.Add(message);

    public void Info(string message) => Infos.Add(message);

    public bool Confirm(string message)
    {
        ConfirmCalls++;
        return ConfirmResult;
    }
}

internal sealed class FakePickerDialogService : IPickerDialogService
{
    public List<StartupPlan> Plans { get; } = [];

    public Func<StartupPlan, Task>? Handler { get; set; }

    public PickerExit Exit { get; set; }

    public async Task<PickerExit> ShowAsync(StartupPlan plan)
    {
        Plans.Add(plan);
        await (Handler?.Invoke(plan) ?? Task.CompletedTask);
        return Exit;
    }
}
