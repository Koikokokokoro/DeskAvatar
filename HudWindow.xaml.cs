using System.Windows;
using System.Windows.Media;

namespace DeskAvatar;

public partial class HudWindow : Window
{
    private readonly MainWindow _owner;
    private bool _isEditing;

    public HudWindow(MainWindow owner)
    {
        InitializeComponent();
        _owner = owner;
    }

    public void UpdateStates(bool isEditing, bool topmost, bool micActive, bool ttsMuted)
    {
        _isEditing = isEditing;
        EditBtn.Content = isEditing ? "✅ 完成" : "✏️ 编辑";
        EditBtn.Foreground = (SolidColorBrush)new BrushConverter().ConvertFromString(
            isEditing ? "#4ADE80" : "#E6EAF2"
        )!;
        PillBorder.Opacity = (isEditing || PillBorder.IsMouseOver) ? 0.96 : 0.45;

        PinBtn.Content = topmost ? "📌 已置顶" : "📌 置顶";
        PinBtn.Foreground = (SolidColorBrush)new BrushConverter().ConvertFromString(
            topmost ? "#6C8CFF" : "#E6EAF2"
        )!;

        MicSlash.Visibility = micActive ? Visibility.Collapsed : Visibility.Visible;
        MicBtn.Foreground = (SolidColorBrush)new BrushConverter().ConvertFromString(
            micActive ? "#4ADE80" : "#8D96AD"
        )!;
        MicBtn.ToolTip = micActive ? "麦克风收音中（点击禁麦）" : "麦克风已禁麦（点击开启）";

        MuteSlash.Visibility = ttsMuted ? Visibility.Visible : Visibility.Collapsed;
        MuteBtn.Foreground = (SolidColorBrush)new BrushConverter().ConvertFromString(
            ttsMuted ? "#8D96AD" : "#E6EAF2"
        )!;
        MuteBtn.ToolTip = ttsMuted ? "已静音（不请求 TTS，点击恢复语音）" : "语音播报已开启（点击静音并停止请求 TTS）";
    }

    private void Pill_MouseEnter(object sender, System.Windows.Input.MouseEventArgs e)
        => PillBorder.Opacity = 0.98;

    private void Pill_MouseLeave(object sender, System.Windows.Input.MouseEventArgs e)
        => PillBorder.Opacity = _isEditing ? 0.96 : 0.45;

    private async void Edit_Click(object sender, RoutedEventArgs e)
        => await _owner.ToggleEditModeAsync();

    private void Pin_Click(object sender, RoutedEventArgs e)
        => _owner.SetOptions(_owner.Config.ClickThrough, !_owner.Config.Topmost, _owner.Config.GazeEnabled);

    private void Chat_Click(object sender, RoutedEventArgs e)
        => _owner.ToggleChatWindow();

    private async void Mic_Click(object sender, RoutedEventArgs e)
        => await _owner.ToggleMicAsync();

    private void Mute_Click(object sender, RoutedEventArgs e)
        => _owner.ToggleTtsMute();

    private void Settings_Click(object sender, RoutedEventArgs e)
        => _owner.OpenSettings();
}
