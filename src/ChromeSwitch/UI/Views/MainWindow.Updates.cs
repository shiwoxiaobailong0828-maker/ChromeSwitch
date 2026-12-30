using System.IO;
using System.Windows;
using ChromeSwitch.SystemLayer.Updates;
using ChromeSwitch.Updates;

namespace ChromeSwitch.UI.Views;

public partial class MainWindow
{
    private CancellationTokenSource? _update;
    private bool _installing;
    private bool _closeAfterCancel;

    private void InitializeUpdates()
    {
        VersionLabel.Text = $"v{PortableUpdate.Current}";
        ContentRendered += (_, _) =>
        {
            if (PortableUpdate.ConfirmRestart())
                ShowUpdate($"已更新到 v{PortableUpdate.Current}。");
        };
        Closing += (_, args) =>
        {
            if (_update == null) return;
            args.Cancel = true;
            if (_installing) return;
            _closeAfterCancel = true;
            _update.Cancel();
        };
    }

    private void ShowUpdate(string message, bool busy = false)
    {
        UpdateStatus.Text = message;
        UpdatePanel.Visibility = Visibility.Visible;
        UpdateProgress.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        UpdateProgress.IsIndeterminate = busy;
    }

    private bool HasPendingEdits()
    {
        var rule = _viewModel.EditorRule;
        return _viewModel.IsBusy || _viewModel.ChromeDirty || _viewModel.OtherDirty ||
            !string.IsNullOrWhiteSpace(_viewModel.NewSourceAppName) ||
            rule != null && (rule.EditHost != rule.Pattern || rule.SelectedTarget?.Target != rule.Target) ||
            DualHost.Content is DualPanel panel && panel.HasDraft;
    }

    private async void CheckUpdate_Click(object sender, RoutedEventArgs e)
    {
        if (_update != null)
        {
            if (!_installing) _update.Cancel();
            return;
        }

        using var cancellation = new CancellationTokenSource();
        _update = cancellation;
        ManagementContent.IsEnabled = ThemeButton.IsEnabled = false;
        CheckUpdate.Content = "取消";
        ShowUpdate("正在检查 GitHub 正式版…", true);
        bool restart = false;
        try
        {
            using var client = new GitHubReleaseClient();
            var release = await client.CheckAsync(PortableUpdate.Current, cancellation.Token);
            if (release == null)
            {
                ShowUpdate($"当前版本 v{PortableUpdate.Current}，暂无更新。");
                return;
            }
            if (HasPendingEdits())
            {
                ShowUpdate($"发现 v{release.Version}。请先保存或放弃未完成的修改，再点击「检查更新」。");
                return;
            }
            ShowUpdate($"正在下载 v{release.Version}…", true);
            UpdateProgress.Value = 0;
            UpdateProgress.IsIndeterminate = false;
            var progress = new Progress<int>(percent =>
            {
                if (_update != cancellation || _installing) return;
                UpdateProgress.Value = percent;
                UpdateStatus.Text = $"正在下载 v{release.Version}  ·  {percent}%";
            });
            await PortableUpdate.DownloadAndInstallAsync(client, release, progress, () =>
            {
                _installing = true;
                CheckUpdate.IsEnabled = false;
                ShowUpdate($"正在校验并启动 v{release.Version}，请稍候…", true);
            }, cancellation.Token);
            restart = true;
        }
        catch (OperationCanceledException)
        {
            ShowUpdate(cancellation.IsCancellationRequested ? "已取消更新。" : "连接或下载超时，请稍后重试。");
        }
        catch (UpdateException error) { ShowUpdate(error.Message); }
        catch (UnauthorizedAccessException) { ShowUpdate("当前目录无法写入，请将程序放到可写目录。"); }
        catch (IOException) { ShowUpdate("文件正在使用或无法写入，请检查磁盘空间并关闭其他 ChromeSwitch 窗口后重试。"); }
        catch (Exception) { ShowUpdate("无法确认更新文件，请检查网络和正式发布记录后重试。"); }
        finally
        {
            _update = null;
            _installing = false;
            CheckUpdate.Content = "检查更新";
            ManagementContent.IsEnabled = ThemeButton.IsEnabled = CheckUpdate.IsEnabled = true;
            if (restart || _closeAfterCancel) Close();
        }
    }
}
