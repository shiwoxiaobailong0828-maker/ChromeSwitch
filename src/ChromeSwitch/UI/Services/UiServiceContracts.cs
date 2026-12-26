using ChromeSwitch.Core.Models;

namespace ChromeSwitch.UI.Services;

internal interface IUserDialogService
{
    void Error(string message);

    void Warning(string message);

    void Info(string message);

    bool Confirm(string message);
}

internal interface IClipboardService
{
    OperationResult<bool> Copy(string originalText);
}

internal enum PickerExit
{
    Close,
    OpenManagement,
}

internal interface IPickerDialogService
{
    Task<PickerExit> ShowAsync(StartupPlan plan);
}
