using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;

namespace DeskAvatar;

public partial class BubbleWindow : Window
{
    private readonly DispatcherTimer _hideTimer;

    public BubbleWindow()
    {
        InitializeComponent();
        _hideTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(8) };
        _hideTimer.Tick += (_, _) =>
        {
            _hideTimer.Stop();
            Hide();
        };
    }

    public void ShowSpeech(string text)
    {
        var clean = System.Text.RegularExpressions.Regex.Replace(text ?? "", @"\[[^\]]+\]", "").Trim();
        if (string.IsNullOrWhiteSpace(clean)) return;
        BubbleText.Text = clean;
        _hideTimer.Stop();
        _hideTimer.Start();
        if (!IsVisible) Show();
        UpdateLayout();
    }

    private void Bubble_MouseDown(object sender, MouseButtonEventArgs e)
    {
        _hideTimer.Stop();
        Hide();
    }
}
