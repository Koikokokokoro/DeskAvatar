using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

namespace DeskAvatar;

public partial class ChatWindow : Window
{
    private readonly MainWindow _owner;
    private readonly DispatcherTimer _blurTimer;

    public ChatWindow(MainWindow owner)
    {
        InitializeComponent();
        _owner = owner;

        _blurTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(8) };
        _blurTimer.Tick += (_, _) =>
        {
            _blurTimer.Stop();
            CmdPopup.IsOpen = false;
            Hide();
        };

        Activated += (_, _) => _blurTimer.Stop();
        Deactivated += (_, _) =>
        {
            CmdPopup.IsOpen = false;
            if (IsVisible)
            {
                _blurTimer.Stop();
                _blurTimer.Start();
            }
        };
    }

    public void FocusInput()
    {
        _blurTimer.Stop();
        InputBox.Focus();
    }

    public void UpdateMicState(bool micActive)
    {
        MicSlash.Visibility = micActive ? Visibility.Collapsed : Visibility.Visible;
        MicBtn.Foreground = (System.Windows.Media.SolidColorBrush)new System.Windows.Media.BrushConverter().ConvertFromString(
            micActive ? "#16A34A" : "#8C8273"
        )!;
        MicBtn.ToolTip = micActive ? "麦克风收音中（点击禁麦）" : "麦克风已禁麦（点击开启）";
    }

    private void Border_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        _blurTimer.Stop();
        if (e.ChangedButton == MouseButton.Left)
            DragMove();
    }

    private void RefreshCommandCandidates()
    {
        var raw = InputBox.Text ?? "";
        if (!raw.StartsWith('/') || raw.Contains(' '))
        {
            CmdPopup.IsOpen = false;
            return;
        }
        var matches = _owner.Plugins.GetActiveCommands()
            .Where(c => c.MatchesPrefix(raw))
            .ToList();
        if (matches.Count == 0)
        {
            CmdPopup.IsOpen = false;
            return;
        }
        CmdList.ItemsSource = matches;
        CmdList.SelectedIndex = 0;
        CmdPopup.IsOpen = true;
    }

    private void InputBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        _blurTimer.Stop();
        RefreshCommandCandidates();
    }

    private async Task SendCurrentTextAsync()
    {
        CmdPopup.IsOpen = false;
        var txt = InputBox.Text.Trim();
        if (string.IsNullOrEmpty(txt)) return;
        InputBox.Clear();
        await _owner.SendTextToVtuberAsync(txt);
        if (_owner.IsChatOpenedByHotkey && _owner.Config.HotkeyChatSingleUse)
        {
            _blurTimer.Stop();
            Hide();
        }
    }

    private async void Send_Click(object sender, RoutedEventArgs e)
        => await SendCurrentTextAsync();

    private async void InputBox_PreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        _blurTimer.Stop();
        if (CmdPopup.IsOpen && CmdList.Items.Count > 0)
        {
            if (e.Key == Key.Down)
            {
                CmdList.SelectedIndex = (CmdList.SelectedIndex + 1) % CmdList.Items.Count;
                CmdList.ScrollIntoView(CmdList.SelectedItem);
                e.Handled = true;
                return;
            }
            if (e.Key == Key.Up)
            {
                CmdList.SelectedIndex = (CmdList.SelectedIndex - 1 + CmdList.Items.Count) % CmdList.Items.Count;
                CmdList.ScrollIntoView(CmdList.SelectedItem);
                e.Handled = true;
                return;
            }
            if (e.Key == Key.Tab)
            {
                if (CmdList.SelectedItem is PluginCommandInfo sel)
                {
                    InputBox.Text = sel.Name + " ";
                    InputBox.CaretIndex = InputBox.Text.Length;
                    CmdPopup.IsOpen = false;
                }
                e.Handled = true;
                return;
            }
            if (e.Key == Key.Enter)
            {
                if (CmdList.SelectedItem is PluginCommandInfo sel)
                {
                    InputBox.Text = sel.Name;
                    CmdPopup.IsOpen = false;
                }
                e.Handled = true;
                await SendCurrentTextAsync();
                return;
            }
        }

        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            await SendCurrentTextAsync();
        }
    }

    private async void CmdList_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (CmdList.SelectedItem is PluginCommandInfo sel)
        {
            InputBox.Text = sel.Name;
            CmdPopup.IsOpen = false;
            await SendCurrentTextAsync();
        }
    }

    private async void Mic_Click(object sender, RoutedEventArgs e)
        => await _owner.ToggleMicAsync();

    private void Window_PreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            if (CmdPopup.IsOpen)
            {
                CmdPopup.IsOpen = false;
                e.Handled = true;
                return;
            }
            _blurTimer.Stop();
            Hide();
            e.Handled = true;
        }
    }

    private void Close_Click(object sender, RoutedEventArgs e)
    {
        _blurTimer.Stop();
        CmdPopup.IsOpen = false;
        Hide();
    }
}
