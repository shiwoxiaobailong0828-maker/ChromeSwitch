using System.Windows;
using System.Windows.Controls;
using ChromeSwitch.Core.Models;
using ChromeSwitch.Core.Services;
using ChromeSwitch.UI.Services;
using ChromeSwitch.UI.ViewModels;

namespace ChromeSwitch.UI.Views;

public partial class DualPanel : UserControl
{
    private sealed record Account(string Id, string Label);
    private readonly DualController _controller;
    private readonly Account[] _profiles;
    private readonly List<TextBox> _keys = [];
    private int _editing = -1;

    internal DualPanel(DualController controller, IEnumerable<CatalogItemViewModel> profiles)
    {
        _controller = controller;
        _profiles = profiles.Select(x => new Account(x.Id, $"{x.DisplayName} · {x.Id}" + (x.IsHidden ? "（已隐藏）" : ""))).ToArray();
        InitializeComponent();
        First.ItemsSource = _profiles;
        Second.ItemsSource = _profiles;
        Policy.ItemsSource = new[] { "始终新建", "跳到已有页面", "每次询问" };
        LayoutChoice.ItemsSource = new[] { "左右各半", "A 占六成", "双显示器各一窗" };
        foreach (var name in new[] { "A", "B", "双开", "分屏", "复制", "无痕", "记住" })
        {
            var input = new TextBox
            {
                Style = (Style)FindResource("InputTextBox"), MaxLength = 1, Width = 42,
                CharacterCasing = CharacterCasing.Upper, HorizontalContentAlignment = HorizontalAlignment.Center,
                Padding = new Thickness(6, 4, 6, 4), Margin = new Thickness(4, 2, 12, 2)
            };
            input.GotKeyboardFocus += (_, _) => input.SelectAll();
            _keys.Add(input);
            KeyRow.Children.Insert(KeyRow.Children.Count - 1, new TextBlock
                { Text = name, VerticalAlignment = VerticalAlignment.Center });
            KeyRow.Children.Insert(KeyRow.Children.Count - 1, input);
        }
        Restore();
        UpdateOverview();
        if (!controller.Settings.Paired) Editor.Visibility = Visibility.Visible;
    }

    private void UpdateOverview()
    {
        var s = _controller.Settings;
        string Label(string? id) => _profiles.FirstOrDefault(x => x.Id == id)?.Label ?? "账号失效，请重新选择";
        Overview.Text = s.Paired ? $"A   {Label(s.A)}     /     B   {Label(s.B)}" :
            "选择两个常用 Chrome 账号，快捷打开网站。其余账号保留在完整列表中。";
        Sites.ItemsSource = s.Favorites;
    }

    private void SetKeys(string keys)
    {
        for (var i = 0; i < _keys.Count; i++) _keys[i].Text = keys[i].ToString();
    }

    private void Restore()
    {
        var s = _controller.Settings;
        First.SelectedValue = s.A;
        Second.SelectedValue = s.B;
        Compact.IsChecked = s.Compact;
        Gesture.IsChecked = s.Gestures;
        Swap.IsChecked = s.AllowSwitch;
        Batch.IsChecked = s.AllowBatch;
        Both.IsChecked = s.AllowBoth;
        Split.IsChecked = s.AllowSplit;
        Unwrap.IsChecked = s.Unwrap;
        Policy.SelectedIndex = (int)s.Duplicates;
        LayoutChoice.SelectedIndex = (int)s.Layout;
        Distance.Value = s.Distance;
        Dwell.Value = s.Dwell;
        SetKeys(s.Keys);
        _initialEditor = ReadEditor();
    }

    private async Task<bool> SaveAsync(DualSettings s)
    {
        if (await _controller.SaveAsync(s) is { } error)
        {
            Status.Text = error;
            return false;
        }
        UpdateOverview();
        Status.Text = "已保存。";
        return true;
    }

    private DualSettings _initialEditor = new();

    internal bool HasDraft => SiteName.Text.Length > 0 || Address.Text.Length > 0 ||
        ReadEditor() != (_initialEditor with { Favorites = _controller.Settings.Favorites });

    private DualSettings ReadEditor() => _controller.Settings with
    {
        A = First.SelectedValue as string, B = Second.SelectedValue as string,
        Compact = Compact.IsChecked == true, Gestures = Gesture.IsChecked == true,
        Distance = (int)Distance.Value, Dwell = (int)Dwell.Value,
        AllowBatch = Batch.IsChecked == true, AllowSwitch = Swap.IsChecked == true,
        AllowBoth = Both.IsChecked == true, AllowSplit = Split.IsChecked == true,
        Unwrap = Unwrap.IsChecked == true, Duplicates = (DuplicatePolicy)Policy.SelectedIndex,
        Layout = (SplitLayout)LayoutChoice.SelectedIndex, Keys = string.Concat(_keys.Select(k => k.Text))
    };

    private async Task SaveEditorAsync(bool connect)
    {
        IsEnabled = false;
        try
        {
            var settings = ReadEditor();
            if (connect && !settings.Paired) { Status.Text = "请先选择两个账号。"; return; }
            if (!await SaveAsync(settings)) return;
            _initialEditor = settings;
            if (connect)
            {
                Status.Text = "正在连接…";
                Status.Text = await _controller.ConnectAsync();
            }
            else Editor.Visibility = Visibility.Collapsed;
        }
        finally { IsEnabled = true; }
    }

    private void Toggle_Click(object sender, RoutedEventArgs e) =>
        Editor.Visibility = Editor.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
    private void Reset_Click(object sender, RoutedEventArgs e) => SetKeys(DualSettings.DefaultKeys);
    private void Unpair_Click(object sender, RoutedEventArgs e)
    {
        First.SelectedIndex = Second.SelectedIndex = -1;
        Status.Text = "点击「保存设置」确认取消配对。";
    }
    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        Restore();
        Status.Text = "";
        Editor.Visibility = Visibility.Collapsed;
    }
    private async void Save_Click(object sender, RoutedEventArgs e) => await SaveEditorAsync(false);
    private async void Connect_Click(object sender, RoutedEventArgs e) => await SaveEditorAsync(true);

    private void CancelEdit_Click(object sender, RoutedEventArgs e)
    {
        _editing = -1;
        Pin.Content = "添加网站";
        SiteName.Clear();
        Address.Clear();
        CancelEdit.Visibility = Visibility.Collapsed;
    }

    private async void Pin_Click(object sender, RoutedEventArgs e)
    {
        var next = _controller.Settings.Favorites.ToList();
        var site = new Favorite(SiteName.Text.Trim(), Address.Text.Trim());
        if (_editing == -1) next.Add(site);
        else next[_editing] = site;
        IsEnabled = false;
        try
        {
            if (await SaveAsync(_controller.Settings with { Favorites = next.ToArray() }))
                CancelEdit_Click(sender, e);
        }
        finally { IsEnabled = true; }
    }

    private async void Site_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: Favorite site, Tag: string action }) return;
        var s = _controller.Settings;
        var next = s.Favorites.ToList();
        int index = next.FindIndex(f => ReferenceEquals(f, site));
        if (index < 0) return;
        IsEnabled = false;
        try
        {
            switch (action)
            {
                case "edit":
                    SiteName.Text = site.Name;
                    Address.Text = site.Url;
                    _editing = index;
                    Pin.Content = "更新网站";
                    CancelEdit.Visibility = Visibility.Visible;
                    SiteName.Focus();
                    return;
                case "remove":
                    if (MessageBox.Show($"移除「{site.Name}」？", "ChromeSwitch", MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
                    next.RemoveAt(index);
                    break;
                case "up": case "down":
                    int to = index + (action == "up" ? -1 : 1);
                    if (to < 0 || to >= next.Count) return;
                    (next[index], next[to]) = (next[to], next[index]);
                    break;
                default:
                    int slot = action == "A" ? 0 : action == "B" ? 1 : -1;
                    if (!s.Paired || slot == -1 && !s.AllowBoth || action == "split" && !s.AllowSplit)
                    {
                        Status.Text = "请在双账号设置中保存配对并启用相应功能。";
                        return;
                    }
                    var url = new UrlValidator(new HostNameNormalizer()).Validate(site.Url);
                    if (url.Value != null) await _controller.OpenAsync(url.Value, slot,
                        action == "split" ? s.Layout : null, confirmRedirect: true);
                    return;
            }
            if (await SaveAsync(s with { Favorites = next.ToArray() })) CancelEdit_Click(sender, e);
        }
        finally { IsEnabled = true; }
    }
}
