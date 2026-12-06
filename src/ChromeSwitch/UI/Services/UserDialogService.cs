using System.Windows;

namespace ChromeSwitch.UI.Services;

internal sealed class UserDialogService : IUserDialogService
{
    public void Error(string message)
    {
        MessageBox.Show(message, "ChromeSwitch", MessageBoxButton.OK, MessageBoxImage.Error);
    }

    public void Warning(string message)
    {
        MessageBox.Show(message, "ChromeSwitch", MessageBoxButton.OK, MessageBoxImage.Warning);
    }

    public void Info(string message)
    {
        MessageBox.Show(message, "ChromeSwitch", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    public bool Confirm(string message)
    {
        return MessageBox.Show(
            message,
            "ChromeSwitch",
            MessageBoxButton.YesNo,
            MessageBoxImage.Question) == MessageBoxResult.Yes;
    }
}
