using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;
using Microsoft.Win32;
using WinForms = System.Windows.Forms;

namespace DeskAvatar;

public class ModelLayout
{
    public double ModelScale { get; set; } = 1.15;
    public double OffsetX { get; set; } = 0;
    public double OffsetY { get; set; } = 0;
    public double BubbleX { get; set; } = -1;
    public double BubbleY { get; set; } = 72;
}

public class VrmOutfitState
{
    public List<string> HiddenMeshes { get; set; } = new();
    public string ChestPreset { get; set; } = "normal";
    public string OutfitGlb { get; set; } = "";
    public Dictionary<string, double> Morphs { get; set; } = new();
}

public class VrmMeshPartInfo
{
    public string Name { get; set; } = "";
    public string Label { get; set; } = "";
    public bool Visible { get; set; } = true;
    public bool IsCore { get; set; } = false;
}

public class VrmMorphPartInfo
{
    public string Name { get; set; } = "";
    public double Value { get; set; } = 0;
}

public class PetConfig
{
    public string TargetDeviceName { get; set; } = @"\\.\DISPLAY2";
    public string SelectedMic { get; set; } = "系统默认麦克风";
    public string RenderMode { get; set; } = "vrm"; // "live2d" or "vrm"
    public List<string> VrmScanDirs { get; set; } = new() { @"E:\models" };
    public string VrmModelPath { get; set; } = @"E:\models\Lulum 3D 1.01 配布版\vrm\lulum_1.04.vrm";
    public List<string> Live2DScanDirs { get; set; } = new();
    public string Live2DModelPath { get; set; } = "";
    public string TtsEngine { get; set; } = "edge_tts";
    public string EdgeVoice { get; set; } = "zh-CN-XiaoyiNeural";
    public int EdgePitchHz { get; set; } = 0;
    public string SherpaTtsModelDir { get; set; } = @"runtime\sherpa_tts\vits-zh-hf-fanchen-C";
    public int SherpaTtsSpeakerId { get; set; } = 0;
    public double SherpaTtsSpeed { get; set; } = 1.0;
    public string OpenAiTtsUrl { get; set; } = "http://127.0.0.1:8880/v1";
    public string OpenAiTtsKey { get; set; } = "";
    public string OpenAiTtsModel { get; set; } = "tts-1";
    public string OpenAiTtsVoice { get; set; } = "alloy";
    public bool TtsTranslateEnabled { get; set; } = false;
    public string TtsTranslateLang { get; set; } = "ja"; // "ja" | "en" | "ko" | "zh"
    public int TtsTranslateProfileIndex { get; set; } = 0;
    public string SystemPrompt { get; set; } = "你是活泼可爱的桌面宠物，请用简洁自然的简体中文回复（1-3 句话），不要使用 Markdown 格式。";
    public List<LlmProfile> LlmProfiles { get; set; } = new() { new LlmProfile() };
    public int ActiveProfileIndex { get; set; } = 0;
    public Dictionary<string, ModelLayout> ModelLayouts { get; set; } = new();
    public double ModelScale { get; set; } = 1.15;
    public double OffsetX { get; set; } = 0;
    public double OffsetY { get; set; } = 0;
    public double BubbleX { get; set; } = -1;
    public double BubbleY { get; set; } = 72;
    public bool ClickThrough { get; set; } = true;
    public bool Topmost { get; set; } = false;
    public bool GazeEnabled { get; set; } = true;
    public string SettingsTheme { get; set; } = "cream";
    public string ChatBackendMode { get; set; } = "ws_brain"; // "ws_brain" or "local_llm"
    public string WsHost { get; set; } = "127.0.0.1";
    public int WsPort { get; set; } = 18393;
    public string WsToken { get; set; } = "";
    public bool WakeWordEnabled { get; set; } = false;
    public string WakeKeywords { get; set; } = "心奈,日和,小奈";
    public double WakeThreshold { get; set; } = 0.018;
    public bool TtsMuted { get; set; } = false;
    public string HotkeyChatPosition { get; set; } = "cursor"; // "cursor" or "saved"
    public bool HotkeyChatSingleUse { get; set; } = true;
    public bool HotkeyChatRespawnOnRepeat { get; set; } = true;
    public List<string> DisabledPlugins { get; set; } = new();
    public List<StartupPluginCommandItem> StartupPluginCommands { get; set; } = new();
    public bool StartupPluginCommandsCustomized { get; set; } = false;
    public Dictionary<string, VrmOutfitState> ModelOutfits { get; set; } = new();
    public double VrmExposure { get; set; } = 1.00;
    public double VrmContrast { get; set; } = 1.06;
    public double VrmRimLight { get; set; } = 0.75;
    public double VrmShadowLift { get; set; } = 0.35;
    public double VrmShadeShift { get; set; } = 0.00;
    public int IdleBreakMinSec { get; set; } = 18;
    public int IdleBreakMaxSec { get; set; } = 35;
}

public partial class MainWindow : Window
{
    private static readonly string ConfigPath = Path.Combine(AppContext.BaseDirectory, "pet_config.json");
    private readonly DirectLlmClient _directLlm = new();

    private const int GWL_EXSTYLE = -20;
    private const int WS_EX_TRANSPARENT = 0x00000020;
    private const int WS_EX_TOOLWINDOW = 0x00000080;
    private const int WM_HOTKEY = 0x0312;
    private const int HOTKEY_ID_CHAT = 9001;
    private const uint MOD_ALT = 0x0001;
    private const uint VK_Q = 0x51;

    public PetConfig Config { get; private set; } = new();
    public bool PurePetMode { get; private set; } = true;
    public bool IsEditMode { get; private set; } = false;
    public bool IsMicActive { get; private set; } = false;

    private readonly DispatcherTimer _gazeTimer;
    private readonly DispatcherTimer _monitorTimer;
    private WinForms.NotifyIcon? _trayIcon;
    private SettingsWindow? _settingsWin;
    private HudWindow? _hudWin;
    private ChatWindow? _chatWin;
    private BubbleWindow? _bubbleWin;
    private PetWsServer? _wsServer;
    private WakeWordService? _wakeWordService;
    private readonly PluginManager _pluginManager = new();
    public PluginManager Plugins => _pluginManager;
    public List<VrmMeshPartInfo> CurrentVrmMeshes { get; private set; } = new();
    public List<VrmMorphPartInfo> CurrentVrmMorphs { get; private set; } = new();
    public bool CurrentVrmHasChestPresets { get; private set; } = false;
    public List<string> CurrentSupportedChestPresets { get; private set; } = new() { "normal", "flat", "small", "big", "cow" };
    public event Action? VrmPartsUpdated;
    private DateTime _gazeOverrideUntil = DateTime.MinValue;
    public string WsEndpointUrl => _wsServer?.EndpointUrl ?? $"ws://127.0.0.1:{Config.WsPort}/ws";
    public bool WsRunning => _wsServer?.IsRunning == true;
    public int WsClientCount => _wsServer?.ClientCount ?? 0;
    public string WakeWordStatus => _wakeWordService?.StatusText ?? "未启用";
    private int? _savedChatPxX = null;
    private int? _savedChatPxY = null;
    private bool _chatOpenedNearCursor = false;
    public bool IsChatOpenedByHotkey { get; private set; } = false;
    private Rect _modelScreenRect = new(200, 100, 400, 800);

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT { public int X; public int Y; }

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out POINT lpPoint);

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int vKey);

    private const int VK_LBUTTON = 0x01;
    private bool _wasLeftDown = false;
    private bool _vrmTouchTracking = false;
    private double _lastTouchX = double.NaN;
    private double _lastTouchY = double.NaN;
    private DateTime _lastPokeTime = DateTime.MinValue;
    private double _lastGazeNx = double.NaN;
    private double _lastGazeNy = double.NaN;

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool MoveWindow(IntPtr hWnd, int X, int Y, int nWidth, int nHeight, bool bRepaint);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);

    private static readonly IntPtr HWND_TOP = IntPtr.Zero;
    private static readonly IntPtr HWND_TOPMOST = new(-1);
    private static readonly IntPtr HWND_NOTOPMOST = new(-2);
    private const uint SWP_NOSIZE = 0x0001;
    private const uint SWP_NOMOVE = 0x0002;
    private const uint SWP_NOZORDER = 0x0004;
    private const uint SWP_NOACTIVATE = 0x0010;
    private const uint SWP_SHOWWINDOW = 0x0040;
    private System.Drawing.Rectangle _lastLockedBounds = System.Drawing.Rectangle.Empty;
    private bool? _lastLockedTopmost = null;

    [DllImport("user32.dll")]
    private static extern int GetWindowLong(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll")]
    private static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);

    [DllImport("user32.dll")]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll")]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

    public MainWindow()
    {
        InitializeComponent();
        LoadConfig();
        Topmost = Config.Topmost;
        SetupTrayIcon();

        // Pre-position on target monitor in DIPs before window is ever shown
        var initScreen = FindTargetMonitor();
        if (initScreen != null)
        {
            Left = initScreen.Bounds.X;
            Top = initScreen.Bounds.Y;
            Width = initScreen.Bounds.Width;
            Height = initScreen.Bounds.Height;
        }

        _gazeTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(50) };
        _gazeTimer.Tick += GazeTimer_Tick;

        _monitorTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
        _monitorTimer.Tick += (_, _) => EnforceFullscreenMonitorLock();

        _wsServer = new PetWsServer(Config.WsHost, Config.WsPort, Config.WsToken, HandleWsProtocolMessageAsync, BuildProtocolState);
        _wsServer.Start();

        _wakeWordService = new WakeWordService();
        _wakeWordService.StatusChanged += status => Dispatcher.Invoke(() =>
        {
            if (_settingsWin != null && _settingsWin.IsVisible)
                _settingsWin.UpdateWakeWordStatus(status);
        });
        _wakeWordService.WakeTriggered += kw => Dispatcher.Invoke(async () =>
        {
            var wakeLines = new[] { "在听呢~ 请说！", "嗯？叫我啦？", "我在哦~" };
            var voiceLine = wakeLines[Random.Shared.Next(wakeLines.Length)];
            var displayLine = string.IsNullOrWhiteSpace(kw) ? $"🎙️ {voiceLine}" : $"🎙️「{kw}」{voiceLine}";
            var b64 = Config.TtsMuted ? null : await VtuberConfigHelper.GetOrSynthesizeCachedSpeechBase64Async(Config, voiceLine);
            if (WebView.CoreWebView2 == null) return;
            var payload = !string.IsNullOrEmpty(b64)
                ? JsonSerializer.Serialize(new { type = "audio", data = b64, text = displayLine, expression = "joy", is_poke = true })
                : JsonSerializer.Serialize(new { type = "text", text = displayLine, expression = "joy", tts = false });
            await WebView.CoreWebView2.ExecuteScriptAsync(
                $"if(window.__petProto) window.__petProto.handle({payload});"
            );
        });
        _wakeWordService.CommandRecognized += (kw, text) => Dispatcher.Invoke(async () =>
        {
            if (WebView.CoreWebView2 != null)
            {
                var heard = JsonSerializer.Serialize($"🎙️「{kw}」{text}");
                await WebView.CoreWebView2.ExecuteScriptAsync($"if(window.__showSpeechBubble) window.__showSpeechBubble({heard});");
                await Task.Delay(650);
            }
            await SendTextToVtuberAsync(text);
        });
        if (Config.WakeWordEnabled)
            _wakeWordService.Restart(true, Config.WakeKeywords, Config.SelectedMic, Config.WakeThreshold);

        // Silently pre-warm local preset voice cache for wake & poke phrases (0 VRAM, skips existing)
        VtuberConfigHelper.PrewarmPresetVoicesInBackground(Config);

        // Discover & auto-run enabled startup plugins (e.g. kokoro.agy_quota)
        _pluginManager.Discover(Config.DisabledPlugins);
        _pluginManager.StartWatching(
            () => Config.DisabledPlugins,
            () => ($"ws://127.0.0.1:{Config.WsPort}/ws", Config.WsToken)
        );
        _pluginManager.RunStartupPlugins(
            $"ws://127.0.0.1:{Config.WsPort}/ws",
            Config.WsToken,
            Config.StartupPluginCommands,
            Config.StartupPluginCommandsCustomized);

        SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;

        SourceInitialized += (_, _) =>
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            if (hwnd != IntPtr.Zero)
            {
                HwndSource.FromHwnd(hwnd)?.AddHook(WndProc);
                RegisterHotKey(hwnd, HOTKEY_ID_CHAT, MOD_ALT, VK_Q);
            }
            ApplyWindowExStyles();
            EnforceFullscreenMonitorLock();
        };
        Loaded += MainWindow_Loaded;
        Closing += (_, _) =>
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            if (hwnd != IntPtr.Zero)
                UnregisterHotKey(hwnd, HOTKEY_ID_CHAT);
            _gazeTimer.Stop();
            _monitorTimer.Stop();
            _wsServer?.Dispose();
            _wakeWordService?.Dispose();
            _pluginManager.Dispose();
            SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
            _hudWin?.Close();
            _chatWin?.Close();
            _bubbleWin?.Close();
            _settingsWin?.Close();
            SaveConfig();
            if (_trayIcon != null)
            {
                _trayIcon.Visible = false;
                _trayIcon.Dispose();
            }
        };
    }

    private void LoadConfig()
    {
        try
        {
            if (File.Exists(ConfigPath))
            {
                var loaded = JsonSerializer.Deserialize<PetConfig>(File.ReadAllText(ConfigPath));
                if (loaded != null) Config = loaded;
            }
        }
        catch { }
    }

    public void SaveConfigPublic() => SaveConfig();

    public void RestoreConfigFromSnapshot(PetConfig snapshot)
    {
        Config = snapshot;
        SaveConfig();
        ApplyWindowExStyles();
    }

    public async Task SetSelectedMicAsync(string micName)
    {
        Config.SelectedMic = micName;
        SaveConfig();
        if (WebView.CoreWebView2 != null)
        {
            var esc = JsonSerializer.Serialize(micName);
            await WebView.CoreWebView2.ExecuteScriptAsync($"window.__preferredMicName = {esc};");
        }
        if (Config.WakeWordEnabled)
            _wakeWordService?.Restart(true, Config.WakeKeywords, Config.SelectedMic, Config.WakeThreshold);
    }

    public void SetWakeWordSettings(bool enabled, string keywords, double threshold)
    {
        Config.WakeWordEnabled = enabled;
        Config.WakeKeywords = string.IsNullOrWhiteSpace(keywords) ? "心奈,日和,小奈" : keywords.Trim();
        Config.WakeThreshold = Math.Clamp(threshold, 0.005, 0.08);
        SaveConfig();
        _wakeWordService?.Restart(Config.WakeWordEnabled, Config.WakeKeywords, Config.SelectedMic, Config.WakeThreshold);
    }

    public void SetChatBackendMode(string mode)
    {
        Config.ChatBackendMode = string.Equals(mode, "local_llm", StringComparison.OrdinalIgnoreCase) ? "local_llm" : "ws_brain";
        SaveConfig();
    }

    public void SetChatHotkeyOptions(string positionMode, bool singleUse, bool respawnOnRepeat)
    {
        Config.HotkeyChatPosition = string.Equals(positionMode, "saved", StringComparison.OrdinalIgnoreCase) ? "saved" : "cursor";
        Config.HotkeyChatSingleUse = singleUse;
        Config.HotkeyChatRespawnOnRepeat = respawnOnRepeat;
        SaveConfig();
    }

    public void SetPluginEnabled(string pluginId, bool enabled)
    {
        Config.DisabledPlugins.RemoveAll(x => string.Equals(x, pluginId, StringComparison.OrdinalIgnoreCase));
        if (!enabled) Config.DisabledPlugins.Add(pluginId);
        SaveConfig();
        _pluginManager.Discover(Config.DisabledPlugins);
    }

    public bool RunPluginNow(string pluginId, string command = "", string args = "")
        => _pluginManager.RunPluginNow(pluginId, $"ws://127.0.0.1:{Config.WsPort}/ws", Config.WsToken, command, args);

    public List<StartupPluginCommandItem> GetEffectiveStartupCommands()
    {
        if (Config.StartupPluginCommandsCustomized)
            return Config.StartupPluginCommands ??= new List<StartupPluginCommandItem>();

        var list = new List<StartupPluginCommandItem>();
        foreach (var p in _pluginManager.Plugins)
        {
            if (p.Enabled && p.OneShot && p.RunOnStartup && p.Runtime == "ws-external")
            {
                list.Add(new StartupPluginCommandItem
                {
                    PluginId = p.Id,
                    Command = p.Commands.FirstOrDefault()?.Name ?? "",
                    Args = ""
                });
            }
        }
        return list;
    }

    public void EnsureStartupCommandsInitialized()
    {
        if (!Config.StartupPluginCommandsCustomized)
        {
            Config.StartupPluginCommands = GetEffectiveStartupCommands();
            Config.StartupPluginCommandsCustomized = true;
        }
    }

    public void SetStartupCommandEnabled(string pluginId, string command, bool enabled)
    {
        EnsureStartupCommandsInitialized();
        var cmdNorm = (command ?? "").Trim();
        Config.StartupPluginCommands.RemoveAll(x =>
            string.Equals(x.PluginId, pluginId, StringComparison.OrdinalIgnoreCase) &&
            string.Equals((x.Command ?? "").Trim(), cmdNorm, StringComparison.OrdinalIgnoreCase));
        if (enabled)
        {
            Config.StartupPluginCommands.Add(new StartupPluginCommandItem
            {
                PluginId = pluginId,
                Command = cmdNorm,
                Args = ""
            });
        }
        SaveConfig();
    }

    public void MoveStartupCommand(int index, int delta)
    {
        EnsureStartupCommandsInitialized();
        var list = Config.StartupPluginCommands;
        int target = index + delta;
        if (index < 0 || index >= list.Count || target < 0 || target >= list.Count) return;
        (list[index], list[target]) = (list[target], list[index]);
        SaveConfig();
    }

    public void RemoveStartupCommandAt(int index)
    {
        EnsureStartupCommandsInitialized();
        var list = Config.StartupPluginCommands;
        if (index < 0 || index >= list.Count) return;
        list.RemoveAt(index);
        SaveConfig();
    }

    public void RunStartupSequenceNow()
    {
        var seq = GetEffectiveStartupCommands();
        _pluginManager.RunStartupSequenceNow($"ws://127.0.0.1:{Config.WsPort}/ws", Config.WsToken, seq);
    }

    public int HotReloadPlugins()
        => _pluginManager.HotReload(Config.DisabledPlugins, $"ws://127.0.0.1:{Config.WsPort}/ws", Config.WsToken);

    public void ToggleTtsMute()
    {
        Config.TtsMuted = !Config.TtsMuted;
        SaveConfig();
        _hudWin?.UpdateStates(IsEditMode, Config.Topmost, IsMicActive, Config.TtsMuted);
    }

    public string GetCurrentModelKey()
    {
        if (Config.RenderMode == "vrm")
        {
            var fname = string.IsNullOrWhiteSpace(Config.VrmModelPath) ? "default" : Path.GetFileName(Config.VrmModelPath);
            return $"vrm:{fname}";
        }
        var l2dName = string.IsNullOrWhiteSpace(Config.Live2DModelPath) ? "Hiyori" : Path.GetFileName(Config.Live2DModelPath);
        return $"live2d:{l2dName}";
    }

    public ModelLayout GetActiveLayout()
    {
        var key = GetCurrentModelKey();
        if (!Config.ModelLayouts.TryGetValue(key, out var layout))
        {
            layout = new ModelLayout
            {
                ModelScale = Config.RenderMode == "vrm" ? 1.0 : Config.ModelScale,
                OffsetX = Config.RenderMode == "vrm" ? 0 : Config.OffsetX,
                OffsetY = Config.RenderMode == "vrm" ? 0 : Config.OffsetY,
                BubbleX = Config.BubbleX,
                BubbleY = Config.BubbleY
            };
            Config.ModelLayouts[key] = layout;
        }
        return layout;
    }

    private void SaveConfig()
    {
        try
        {
            File.WriteAllText(ConfigPath, JsonSerializer.Serialize(Config, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch { }
    }

    private void SetupTrayIcon()
    {
        System.Drawing.Icon trayIco = SystemIcons.Application;
        try
        {
            var icoPath = Path.Combine(AppContext.BaseDirectory, "assets", "app_icon.ico");
            if (File.Exists(icoPath))
                trayIco = new System.Drawing.Icon(icoPath);
            else
                trayIco = System.Drawing.Icon.ExtractAssociatedIcon(Environment.ProcessPath ?? "") ?? SystemIcons.Application;
        }
        catch { }

        _trayIcon = new WinForms.NotifyIcon
        {
            Icon = trayIco,
            Text = "DeskAvatar",
            Visible = true
        };
        var menu = new WinForms.ContextMenuStrip();
        menu.Items.Add("✏️ 进入/退出编辑模式", null, (_, _) => Dispatcher.Invoke(async () => await ToggleEditModeAsync()));
        menu.Items.Add("🎤 开/关麦克风", null, (_, _) => Dispatcher.Invoke(async () => await ToggleMicAsync()));
        menu.Items.Add("⚙️ 设置", null, (_, _) => Dispatcher.Invoke(OpenSettings));
        menu.Items.Add("🎯 重置位置与大小", null, (_, _) => Dispatcher.Invoke(async () => await UpdateModelTransformAsync(1.15, 0, 0)));
        menu.Items.Add("-");
        menu.Items.Add("退出", null, (_, _) => Dispatcher.Invoke(Close));
        _trayIcon.ContextMenuStrip = menu;
        _trayIcon.DoubleClick += (_, _) => Dispatcher.Invoke(OpenSettings);
    }

    private void ApplyWindowExStyles()
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero) return;

        int style = GetWindowLong(hwnd, GWL_EXSTYLE);
        style |= WS_EX_TOOLWINDOW;

        bool shouldPassThrough = PurePetMode && !IsEditMode && Config.ClickThrough;
        if (shouldPassThrough)
        {
            style |= WS_EX_TRANSPARENT;
            Background = System.Windows.Media.Brushes.Transparent;
        }
        else
        {
            style &= ~WS_EX_TRANSPARENT;
            Background = new SolidColorBrush(System.Windows.Media.Color.FromArgb(1, 0, 0, 0));
        }
        SetWindowLong(hwnd, GWL_EXSTYLE, style);
        SyncHudWindow();
        RaiseSettingsWindow();
    }

    private WinForms.Screen? FindTargetMonitor()
    {
        var screens = WinForms.Screen.AllScreens;
        if (!string.IsNullOrWhiteSpace(Config.TargetDeviceName))
        {
            // Strictly match the user-selected monitor; if disconnected, return null (do NOT jump to another monitor)
            return screens.FirstOrDefault(s =>
                string.Equals(s.DeviceName, Config.TargetDeviceName, StringComparison.OrdinalIgnoreCase));
        }

        // First-run auto-pick when no target is configured yet
        var portraitSecondary = screens.FirstOrDefault(s => !s.Primary && s.Bounds.Height > s.Bounds.Width);
        if (portraitSecondary != null)
        {
            Config.TargetDeviceName = portraitSecondary.DeviceName;
            return portraitSecondary;
        }
        var anySecondary = screens.FirstOrDefault(s => !s.Primary);
        if (anySecondary != null)
        {
            Config.TargetDeviceName = anySecondary.DeviceName;
            return anySecondary;
        }
        var primary = screens.FirstOrDefault();
        if (primary != null) Config.TargetDeviceName = primary.DeviceName;
        return primary;
    }

    public void SetTargetMonitor(string deviceName)
    {
        Config.TargetDeviceName = deviceName;
        _savedChatPxX = null;
        _savedChatPxY = null;
        SaveConfig();
        EnforceFullscreenMonitorLock();
        RaiseSettingsWindow();
    }

    private void OnDisplaySettingsChanged(object? sender, EventArgs e)
    {
        Dispatcher.Invoke(EnforceFullscreenMonitorLock);
    }

    private void EnforceFullscreenMonitorLock()
    {
        var target = FindTargetMonitor();
        if (target == null)
        {
            if (IsVisible) Hide();
            _hudWin?.Hide();
            _chatWin?.Hide();
            _bubbleWin?.Hide();
            _gazeTimer.Stop();
            return;
        }

        if (!IsVisible) Show();

        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd != IntPtr.Zero)
        {
            var b = target.Bounds;
            bool boundsChanged = b != _lastLockedBounds;
            bool topmostChanged = _lastLockedTopmost != Config.Topmost;
            if (boundsChanged || topmostChanged)
            {
                var insertAfter = Config.Topmost ? HWND_TOPMOST : HWND_NOTOPMOST;
                SetWindowPos(hwnd, insertAfter, b.X, b.Y, b.Width, b.Height, SWP_NOACTIVATE | SWP_SHOWWINDOW);
                _lastLockedBounds = b;
                _lastLockedTopmost = Config.Topmost;
            }
        }

        SyncHudWindow();
        RaiseSettingsWindow();

        if (WebView.CoreWebView2 != null && Config.GazeEnabled && !_gazeTimer.IsEnabled)
            _gazeTimer.Start();
    }

    private void SyncHudWindow()
    {
        var target = FindTargetMonitor();
        if (target == null || !IsVisible)
        {
            _hudWin?.Hide();
            return;
        }

        var b = target.Bounds;
        var source = PresentationSource.FromVisual(this);
        double dpiX = source?.CompositionTarget?.TransformToDevice.M11 ?? 1.0;
        double dpiY = source?.CompositionTarget?.TransformToDevice.M22 ?? 1.0;

        int hudW = 272;
        int hudH = 38;
        // Fixed at top-right corner of the locked secondary vertical monitor (\\.\DISPLAY2)
        int pxX = b.X + b.Width - hudW - 16;
        int pxY = b.Y + 14;

        if (_hudWin == null)
        {
            _hudWin = new HudWindow(this)
            {
                Left = pxX / dpiX,
                Top = pxY / dpiY
            };
            _hudWin.Closed += (_, _) => _hudWin = null;
            _hudWin.Show();
        }
        else if (!_hudWin.IsVisible)
        {
            _hudWin.Show();
        }

        _hudWin.UpdateStates(IsEditMode, Config.Topmost, IsMicActive, Config.TtsMuted);

        var hudHwnd = new WindowInteropHelper(_hudWin).Handle;
        if (hudHwnd != IntPtr.Zero)
        {
            int actualW = Math.Max(hudW, (int)(_hudWin.ActualWidth * dpiX));
            int actualH = Math.Max(hudH, (int)(_hudWin.ActualHeight * dpiY));
            SetWindowPos(hudHwnd, HWND_TOPMOST, b.X + b.Width - actualW - 16, b.Y + 14, actualW, actualH, SWP_NOACTIVATE | SWP_SHOWWINDOW);
        }
    }

    private async void MainWindow_Loaded(object sender, RoutedEventArgs e)
    {
        EnforceFullscreenMonitorLock();
        _monitorTimer.Start();

        try
        {
            var userDataDir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "DeskAvatar_WebView2"
            );
            var envOptions = new CoreWebView2EnvironmentOptions(
                "--js-flags=--max-old-space-size=256 --renderer-process-limit=1 --disable-background-networking --disable-features=Translate,BackForwardCache,MediaRouter,OptimizationHints"
            );
            var env = await CoreWebView2Environment.CreateAsync(null, userDataDir, envOptions);
            await WebView.EnsureCoreWebView2Async(env);

            WebView.CoreWebView2.Settings.AreDefaultContextMenusEnabled = false;
            WebView.CoreWebView2.Settings.IsStatusBarEnabled = false;

            WebView.CoreWebView2.PermissionRequested += (_, args) =>
            {
                if (args.PermissionKind == CoreWebView2PermissionKind.Microphone)
                    args.State = CoreWebView2PermissionState.Allow;
            };

            WebView.CoreWebView2.WebMessageReceived += (_, args) =>
            {
                try
                {
                    using var doc = JsonDocument.Parse(args.WebMessageAsJson);
                    var r = doc.RootElement;
                    if (r.TryGetProperty("type", out var t) && t.GetString() == "transform")
                    {
                        var layout = GetActiveLayout();
                        layout.OffsetX = r.GetProperty("x").GetDouble();
                        layout.OffsetY = r.GetProperty("y").GetDouble();
                        layout.ModelScale = r.GetProperty("scale").GetDouble();
                        SaveConfig();
                    }
                    else if (r.TryGetProperty("type", out var t2) && t2.GetString() == "exitEdit")
                    {
                        Dispatcher.Invoke(async () =>
                        {
                            if (IsEditMode) await ToggleEditModeAsync();
                        });
                    }
                    else if (r.TryGetProperty("type", out var t3) && t3.GetString() == "modelRect")
                    {
                        _modelScreenRect = new Rect(
                            r.GetProperty("left").GetDouble(),
                            r.GetProperty("top").GetDouble(),
                            r.GetProperty("width").GetDouble(),
                            r.GetProperty("height").GetDouble()
                        );
                    }
                    else if (r.TryGetProperty("type", out var t4) && t4.GetString() == "toggleChat")
                    {
                        Dispatcher.Invoke(ToggleChatWindow);
                    }
                    else if (r.TryGetProperty("type", out var t6) && t6.GetString() == "bubblePos")
                    {
                        var layout = GetActiveLayout();
                        layout.BubbleX = r.GetProperty("x").GetDouble();
                        layout.BubbleY = r.GetProperty("y").GetDouble();
                        SaveConfig();
                    }
                    else if (r.TryGetProperty("type", out var t5) && t5.GetString() == "aiReply")
                    {
                        var reply = r.GetProperty("text").GetString() ?? "";
                        Dispatcher.Invoke(() => ShowSpeechBubble(reply));
                    }
                    else if (r.TryGetProperty("type", out var t9) && t9.GetString() == "vrmChestSupport")
                    {
                        var presets = new List<string>();
                        if (r.TryGetProperty("presets", out var pArr) && pArr.ValueKind == JsonValueKind.Array)
                        {
                            foreach (var item in pArr.EnumerateArray())
                            {
                                var s = item.GetString();
                                if (!string.IsNullOrWhiteSpace(s)) presets.Add(s);
                            }
                        }
                        var cur = r.TryGetProperty("current", out var cEl) ? (cEl.GetString() ?? "normal") : "normal";
                        Dispatcher.Invoke(() =>
                        {
                            if (presets.Count > 0) CurrentSupportedChestPresets = presets;
                            var st = GetActiveVrmOutfit();
                            if (!string.Equals(st.ChestPreset, cur, StringComparison.OrdinalIgnoreCase))
                            {
                                st.ChestPreset = cur;
                                SaveConfig();
                            }
                            VrmPartsUpdated?.Invoke();
                        });
                    }
                    else if (r.TryGetProperty("type", out var t8) && t8.GetString() == "vrmParts")
                    {
                        var meshes = new List<VrmMeshPartInfo>();
                        if (r.TryGetProperty("meshes", out var mArr) && mArr.ValueKind == JsonValueKind.Array)
                        {
                            foreach (var item in mArr.EnumerateArray())
                            {
                                meshes.Add(new VrmMeshPartInfo
                                {
                                    Name = item.TryGetProperty("name", out var np) ? (np.GetString() ?? "") : "",
                                    Label = item.TryGetProperty("label", out var lp) ? (lp.GetString() ?? "") : "",
                                    Visible = !item.TryGetProperty("visible", out var vp) || vp.GetBoolean(),
                                    IsCore = item.TryGetProperty("isCore", out var cp) && cp.GetBoolean()
                                });
                            }
                        }
                        var morphs = new List<VrmMorphPartInfo>();
                        if (r.TryGetProperty("morphs", out var moArr) && moArr.ValueKind == JsonValueKind.Array)
                        {
                            foreach (var item in moArr.EnumerateArray())
                            {
                                morphs.Add(new VrmMorphPartInfo
                                {
                                    Name = item.TryGetProperty("name", out var np) ? (np.GetString() ?? "") : "",
                                    Value = item.TryGetProperty("value", out var vp) && vp.TryGetDouble(out var dv) ? dv : 0
                                });
                            }
                        }
                        bool hasChest = r.TryGetProperty("hasChestPresets", out var hc) && hc.ValueKind == JsonValueKind.True;
                        Dispatcher.Invoke(async () =>
                        {
                            CurrentVrmMeshes = meshes;
                            CurrentVrmMorphs = morphs;
                            CurrentVrmHasChestPresets = hasChest;
                            await ApplySavedVrmOutfitAsync();
                            VrmPartsUpdated?.Invoke();
                        });
                    }
                    else if (r.TryGetProperty("type", out var t7) && t7.GetString() == "pokeSpeak")
                    {
                        var text = r.TryGetProperty("text", out var txtEl) ? (txtEl.GetString() ?? "") : "";
                        if (!string.IsNullOrWhiteSpace(text))
                        {
                            _ = Task.Run(async () =>
                            {
                                var b64 = Config.TtsMuted ? null : await VtuberConfigHelper.GetOrSynthesizeCachedSpeechBase64Async(Config, text);
                                var payload = !string.IsNullOrEmpty(b64)
                                    ? JsonSerializer.Serialize(new { type = "audio", data = b64, text, is_poke = true })
                                    : JsonSerializer.Serialize(new { type = "text", text, tts = false, is_poke = true });
                                await Dispatcher.InvokeAsync(async () =>
                                {
                                    if (WebView.CoreWebView2 != null)
                                        await WebView.CoreWebView2.ExecuteScriptAsync(
                                            $"if(window.__petProto) window.__petProto.handle({payload});"
                                        );
                                });
                            });
                        }
                    }
                }
                catch { }
            };

            WebView.Visibility = Visibility.Hidden;

            // Pre-inject WebSocket listener FIRST (document.head is null at DocumentCreated!)
            await WebView.CoreWebView2.AddScriptToExecuteOnDocumentCreatedAsync(@"
                (function() {
                    const OrigWS = window.WebSocket;
                    window.WebSocket = function(url, protocols) {
                        const ws = protocols ? new OrigWS(url, protocols) : new OrigWS(url);
                        if (String(url).includes('client-ws')) {
                            window.__vtuberWs = ws;
                        }
                        ws.addEventListener('message', (ev) => {
                            try {
                                const msg = JSON.parse(ev.data);
                                if (!msg) return;
                                if (msg.type === 'control' && msg.text === 'conversation-chain-start') {
                                    if (window.__resetSpeechBubble) window.__resetSpeechBubble();
                                    return;
                                }
                                const dt = msg.display_text || msg.displayText;
                                if (dt && dt.text) {
                                    if (window.__appendSpeechBubble) window.__appendSpeechBubble(String(dt.text));
                                } else if (msg.type === 'full-text' && msg.text &&
                                           !/^(Connection established|Thinking\.\.\.|Connected)$/i.test(String(msg.text).trim())) {
                                    if (window.__appendSpeechBubble) window.__appendSpeechBubble(String(msg.text));
                                }
                            } catch {}
                        });
                        return ws;
                    };
                    window.WebSocket.prototype = OrigWS.prototype;
                    Object.assign(window.WebSocket, OrigWS);

                    // Hook getUserMedia to honor user's preferred microphone selected in Settings
                    if (navigator.mediaDevices && navigator.mediaDevices.getUserMedia) {
                        const origGUM = navigator.mediaDevices.getUserMedia.bind(navigator.mediaDevices);
                        navigator.mediaDevices.getUserMedia = async function(constraints) {
                            try {
                                const pref = window.__preferredMicName;
                                if (pref && pref !== '系统默认麦克风' && constraints && constraints.audio) {
                                    const devs = await navigator.mediaDevices.enumerateDevices();
                                    const match = devs.find(d => d.kind === 'audioinput' && d.label && d.label.toLowerCase().includes(pref.toLowerCase().slice(0, 12)));
                                    if (match) {
                                        const audioObj = typeof constraints.audio === 'object' ? { ...constraints.audio } : {};
                                        audioObj.deviceId = { exact: match.deviceId };
                                        return await origGUM({ ...constraints, audio: audioObj });
                                    }
                                }
                            } catch {}
                            return await origGUM(constraints);
                        };
                    }

                    const addPreHide = () => {
                        if (document.getElementById('l2d-pre-hide')) return;
                        const s = document.createElement('style');
                        s.id = 'l2d-pre-hide';
                        s.textContent = 'html,body,#root{background:transparent!important;overflow:hidden!important;} img,aside,nav,header,footer,textarea,input,[role=dialog],[role=status],[role=alert],[data-scope=toast],[id^=chakra-toast]{display:none!important;} #root>div>*:not(:has(canvas)){display:none!important;}';
                        (document.head || document.documentElement)?.appendChild(s);
                    };
                    if (document.documentElement) addPreHide();
                    else document.addEventListener('DOMContentLoaded', addPreHide, { once: true });
                })();
            ");

            WebView.CoreWebView2.NavigationCompleted += async (_, _) =>
            {
                await WebView.CoreWebView2.ExecuteScriptAsync($"window.__preferredMicName = {JsonSerializer.Serialize(Config.SelectedMic)};");
                WebView.Visibility = Visibility.Visible;
                if (IsVisible && Config.GazeEnabled) _gazeTimer.Start();
            };

            NavigateCurrentMode();
        }
        catch (Exception ex)
        {
            System.Windows.MessageBox.Show($"WebView2 初始化失败：{ex.Message}", "DeskAvatar");
        }
    }

    private async Task InjectPurePetAndEditBoxAsync()
    {
        if (WebView.CoreWebView2 == null) return;

        var layout = GetActiveLayout();
        var js = $@"
            (function() {{
                let style = document.getElementById('l2d-pet-pure-style');
                if (!style) {{
                    style = document.createElement('style');
                    style.id = 'l2d-pet-pure-style';
                    document.head.appendChild(style);
                }}

                window.__petState = {{
                    x: {layout.OffsetX:F1},
                    y: {layout.OffsetY:F1},
                    scale: {layout.ModelScale:F3},
                    bubbleX: {layout.BubbleX:F1},
                    bubbleY: {layout.BubbleY:F1},
                    pure: {(PurePetMode ? "true" : "false")},
                    editing: {(IsEditMode ? "true" : "false")}
                }};

                // Dynamically compute the model's FULL maximum bounding box using Live2D authored canvas bounds + live vertices union!
                const computeModelRect = () => {{
                    const canvas = document.querySelector('canvas');
                    const mgr = window.__l2dMgr;
                    if (!canvas || !mgr || !mgr.getModel) return null;
                    const lapp = mgr.getModel(0);
                    if (!lapp || !lapp.getModel) return null;
                    const m = lapp.getModel();
                    if (!m) return null;

                    // Start from the model's full authored canvas bounds (covers all motions, arm raises, hair sways)
                    const mcw = (m.getCanvasWidth ? m.getCanvasWidth() : 2.0) || 2.0;
                    const mch = (m.getCanvasHeight ? m.getCanvasHeight() : 2.0) || 2.0;
                    let minX = -mcw * 0.5, maxX = mcw * 0.5;
                    let minY = -mch * 0.5, maxY = mch * 0.5;

                    // Also union with current live vertices in case any mesh extends beyond canvasinfo
                    if (m.getDrawableCount) {{
                        const count = m.getDrawableCount();
                        for (let i = 0; i < count; i++) {{
                            if (m.getDrawableOpacity && m.getDrawableOpacity(i) <= 0.05) continue;
                            const verts = m.getDrawableVertexPositions(i);
                            if (!verts) continue;
                            for (let j = 0; j < verts.length; j += 2) {{
                                const vx = verts[j], vy = verts[j + 1];
                                if (vx < minX) minX = vx;
                                if (vx > maxX) maxX = vx;
                                if (vy < minY) minY = vy;
                                if (vy > maxY) maxY = vy;
                            }}
                        }}
                    }}

                    const modelMat = lapp.getModelMatrix();
                    const viewMat = mgr._viewMatrix;
                    const cw = canvas.width || window.innerWidth;
                    const ch = canvas.height || window.innerHeight;
                    const rect = canvas.getBoundingClientRect();

                    const toScreen = (x, y) => {{
                        let tx = modelMat ? modelMat.transformX(x) : x;
                        let ty = modelMat ? modelMat.transformY(y) : y;
                        if (viewMat) {{
                            tx = viewMat.transformX(tx);
                            ty = viewMat.transformY(ty);
                        }}
                        if (m.getCanvasWidth && m.getCanvasWidth() > 1 && cw < ch) {{
                            ty *= (cw / ch);
                        }} else {{
                            tx *= (ch / cw);
                        }}
                        return {{
                            sx: rect.left + ((tx + 1) * 0.5) * rect.width,
                            sy: rect.top + ((1 - ty) * 0.5) * rect.height
                        }};
                    }};

                    const p1 = toScreen(minX, maxY); // top-left
                    const p2 = toScreen(maxX, minY); // bottom-right
                    const left = Math.min(p1.sx, p2.sx);
                    const right = Math.max(p1.sx, p2.sx);
                    const top = Math.min(p1.sy, p2.sy);
                    const bottom = Math.max(p1.sy, p2.sy);
                    return {{ left, top, width: Math.max(40, right - left), height: Math.max(40, bottom - top) }};
                }};

                const updateEditBox = () => {{
                    const r = computeModelRect();
                    if (r) {{
                        window.chrome?.webview?.postMessage({{
                            type: 'modelRect',
                            left: r.left,
                            top: r.top,
                            width: r.width,
                            height: r.height
                        }});
                    }}
                    const box = document.getElementById('l2d-edit-box');
                    if (!box) return;
                    const st = window.__petState;
                    if (!st.editing || !st.pure) {{
                        box.style.display = 'none';
                        return;
                    }}
                    if (!r) return;
                    box.style.display = 'block';
                    box.style.left = r.left + 'px';
                    box.style.top = r.top + 'px';
                    box.style.width = r.width + 'px';
                    box.style.height = r.height + 'px';
                }};

                window.__applyPetTransform = function() {{
                    const st = window.__petState;
                    document.querySelectorAll('canvas').forEach(c => {{
                        c.style.transform = st.pure
                            ? `translate(${{st.x}}px, ${{st.y}}px) scale(${{st.scale}})`
                            : 'none';
                    }});
                    updateEditBox();
                }};

                const applyBubblePos = () => {{
                    const bub = document.getElementById('l2d-speech-bubble');
                    if (!bub) return;
                    const st = window.__petState;
                    if (st.bubbleX >= 0) {{
                        bub.style.left = st.bubbleX + 'px';
                        bub.style.transform = 'none';
                    }} else {{
                        bub.style.left = '50%';
                        bub.style.transform = 'translateX(-50%)';
                    }}
                    bub.style.top = st.bubbleY + 'px';
                }};

                window.__setEditMode = function(editing) {{
                    window.__petState.editing = editing;
                    updateEditBox();
                    const bub = document.getElementById('l2d-speech-bubble');
                    if (bub) {{
                        if (editing) {{
                            if (!bub.textContent.trim()) bub.textContent = '语言气泡位置（按住拖动）';
                            bub.style.display = 'block';
                            bub.style.opacity = '1';
                            bub.style.pointerEvents = 'auto';
                            bub.style.cursor = 'move';
                            bub.style.borderStyle = 'dashed';
                            bub.style.borderColor = '#6c8cff';
                        }} else {{
                            bub.style.pointerEvents = 'none';
                            bub.style.cursor = 'default';
                            bub.style.borderStyle = 'solid';
                            bub.style.borderColor = 'rgba(214,204,184,0.85)';
                            if (bub.textContent === '语言气泡位置（按住拖动）') bub.style.opacity = '0';
                        }}
                    }}
                }};

                window.__setPurePetMode = function(pure) {{
                    window.__petState.pure = pure;
                    if (pure) {{
                        style.textContent = `
                            html, body {{
                                overflow: hidden !important;
                                background: transparent !important;
                                user-select: none !important;
                            }}
                            html, body, #root, #root > div, #root > div > div, #root > div > div > div {{
                                background: transparent !important;
                                background-color: transparent !important;
                                background-image: none !important;
                                border: none !important;
                                box-shadow: none !important;
                            }}
                            img, aside, nav, header, footer, textarea, input,
                            [role='dialog'], [role='status'], [role='alert'], [data-scope='toast'], [id^='chakra-toast'],
                            [class*='toast' i], [class*='sidebar' i], [class*='footer' i], [class*='header' i] {{
                                display: none !important;
                            }}
                            #root > div > *:not(:has(canvas)) {{
                                display: none !important;
                            }}
                            canvas {{
                                background: transparent !important;
                                position: fixed !important;
                                inset: 0 !important;
                                width: 100vw !important;
                                height: 100vh !important;
                                transform-origin: 50% 51% !important;
                            }}
                        `;
                    }} else {{
                        style.textContent = `
                            html, body, #root {{
                                background: rgba(19, 22, 31, 0.88) !important;
                            }}
                            img[src*='bg'], img[alt*='background' i] {{
                                display: none !important;
                            }}
                        `;
                    }}
                    window.__applyPetTransform();
                }};

                // Create interactive bounding box for Edit Mode (drag inside to move, drag edges/corners to scale proportionally!)
                if (!document.getElementById('l2d-edit-box')) {{
                    const box = document.createElement('div');
                    box.id = 'l2d-edit-box';
                    box.style.cssText = 'position:fixed;z-index:2147483640;display:none;border:2px dashed #6c8cff;background:rgba(108,140,255,0.08);border-radius:8px;box-sizing:border-box;cursor:move;';

                    const tag = document.createElement('div');
                    tag.textContent = '框内拖动位置 · 拖动边缘/四角等比缩放';
                    tag.style.cssText = 'position:absolute;top:-26px;left:50%;transform:translateX(-50%);white-space:nowrap;background:rgba(19,22,31,0.88);color:#e6eaf2;font-size:11px;padding:2px 8px;border-radius:8px;border:1px solid #6c8cff;pointer-events:none;font-family:Segoe UI,sans-serif;';
                    box.appendChild(tag);

                    // Visual corner dots
                    [['-5px','-5px'],['-5px','calc(100% - 5px)'],['calc(100% - 5px)','-5px'],['calc(100% - 5px)','calc(100% - 5px)']].forEach(([t,l]) => {{
                        const dot = document.createElement('div');
                        dot.style.cssText = `position:absolute;top:${{t}};left:${{l}};width:10px;height:10px;border-radius:50%;background:#6c8cff;border:2px solid #fff;pointer-events:none;`;
                        box.appendChild(dot);
                    }});

                    document.body.appendChild(box);

                    let mode = null; // 'move' or 'scale'
                    let startX = 0, startY = 0, origX = 0, origY = 0, origScale = 1, origDist = 1, origCx = 0, origCy = 0;

                    const getHitMode = (e) => {{
                        const r = box.getBoundingClientRect();
                        const edge = 18;
                        const nearL = e.clientX - r.left < edge;
                        const nearR = r.right - e.clientX < edge;
                        const nearT = e.clientY - r.top < edge;
                        const nearB = r.bottom - e.clientY < edge;
                        if ((nearL && nearT) || (nearR && nearB)) return {{ m: 'scale', cur: 'nwse-resize' }};
                        if ((nearR && nearT) || (nearL && nearB)) return {{ m: 'scale', cur: 'nesw-resize' }};
                        if (nearL || nearR) return {{ m: 'scale', cur: 'ew-resize' }};
                        if (nearT || nearB) return {{ m: 'scale', cur: 'ns-resize' }};
                        return {{ m: 'move', cur: 'move' }};
                    }};

                    const postTransform = () => {{
                        window.chrome?.webview?.postMessage({{
                            type: 'transform',
                            x: window.__petState.x,
                            y: window.__petState.y,
                            scale: window.__petState.scale
                        }});
                    }};

                    box.addEventListener('pointermove', (e) => {{
                        if (mode) return;
                        box.style.cursor = getHitMode(e).cur;
                    }});

                    box.addEventListener('pointerdown', (e) => {{
                        if (e.button !== 0 || !window.__petState.editing) return;
                        e.preventDefault();
                        e.stopPropagation();
                        box.setPointerCapture(e.pointerId);
                        const hit = getHitMode(e);
                        mode = hit.m;
                        startX = e.clientX;
                        startY = e.clientY;
                        origX = window.__petState.x;
                        origY = window.__petState.y;
                        origScale = window.__petState.scale;
                        const r = box.getBoundingClientRect();
                        origCx = (r.left + r.right) / 2;
                        origCy = (r.top + r.bottom) / 2;
                        origDist = Math.max(40, Math.hypot(e.clientX - origCx, e.clientY - origCy));
                    }});

                    window.addEventListener('pointermove', (e) => {{
                        if (!mode) return;
                        if (mode === 'move') {{
                            window.__petState.x = origX + (e.clientX - startX);
                            window.__petState.y = origY + (e.clientY - startY);
                        }} else if (mode === 'scale') {{
                            const curDist = Math.max(40, Math.hypot(e.clientX - origCx, e.clientY - origCy));
                            window.__petState.scale = Math.max(0.35, Math.min(3.0, origScale * (curDist / origDist)));
                        }}
                        window.__applyPetTransform();
                    }});

                    const endEditDrag = () => {{
                        if (!mode) return;
                        mode = null;
                        postTransform();
                    }};
                    window.addEventListener('pointerup', endEditDrag);
                    window.addEventListener('pointercancel', endEditDrag);

                    // Press Esc or double-click outside box to exit Edit Mode cleanly
                    window.addEventListener('keydown', (e) => {{
                        if (e.key === 'Escape' && window.__petState.editing) {{
                            window.chrome?.webview?.postMessage({{ type: 'exitEdit' }});
                        }}
                    }});
                    window.addEventListener('dblclick', (e) => {{
                        if (window.__petState.editing && e.target !== box) {{
                            window.chrome?.webview?.postMessage({{ type: 'exitEdit' }});
                        }}
                    }});

                    // Single-click on model (when not editing) pops up the floating chat box!
                    window.addEventListener('click', (e) => {{
                        if (window.__petState.editing || !window.__petState.pure) return;
                        const r = computeModelRect();
                        if (!r) return;
                        if (e.clientX >= r.left && e.clientX <= r.left + r.width &&
                            e.clientY >= r.top && e.clientY <= r.top + r.height) {{
                            window.chrome?.webview?.postMessage({{ type: 'toggleChat' }});
                        }}
                    }});
                }}

                // Create sleek cream-white speech bubble directly inside WebView2 overlay (draggable in Edit Mode!)
                if (!document.getElementById('l2d-speech-bubble')) {{
                    const bub = document.createElement('div');
                    bub.id = 'l2d-speech-bubble';
                    bub.style.cssText = 'position:fixed;top:72px;left:50%;transform:translateX(-50%);max-width:420px;min-width:160px;padding:12px 18px;border-radius:18px;background:rgba(251,247,239,0.86);border:1.5px solid rgba(214,204,184,0.85);color:#2e2924;font-family:Segoe UI,Microsoft YaHei,sans-serif;font-size:15px;font-weight:500;line-height:1.55;text-align:center;z-index:2147483645;pointer-events:none;opacity:0;transition:opacity 0.25s ease;box-shadow:0 6px 20px rgba(59,51,40,0.16);word-break:break-word;user-select:none;';
                    document.body.appendChild(bub);

                    let bDrag = false, bStartX = 0, bStartY = 0, bOrigX = 0, bOrigY = 0;
                    bub.addEventListener('pointerdown', (e) => {{
                        if (!window.__petState.editing || e.button !== 0) return;
                        e.preventDefault();
                        e.stopPropagation();
                        bub.setPointerCapture(e.pointerId);
                        const rect = bub.getBoundingClientRect();
                        bDrag = true;
                        bStartX = e.clientX;
                        bStartY = e.clientY;
                        bOrigX = rect.left;
                        bOrigY = rect.top;
                        window.__petState.bubbleX = bOrigX;
                        window.__petState.bubbleY = bOrigY;
                        applyBubblePos();
                    }});
                    window.addEventListener('pointermove', (e) => {{
                        if (!bDrag) return;
                        window.__petState.bubbleX = Math.max(8, Math.min(window.innerWidth - bub.offsetWidth - 8, bOrigX + (e.clientX - bStartX)));
                        window.__petState.bubbleY = Math.max(8, Math.min(window.innerHeight - bub.offsetHeight - 8, bOrigY + (e.clientY - bStartY)));
                        applyBubblePos();
                    }});
                    const endBDrag = () => {{
                        if (!bDrag) return;
                        bDrag = false;
                        window.chrome?.webview?.postMessage({{
                            type: 'bubblePos',
                            x: window.__petState.bubbleX,
                            y: window.__petState.bubbleY
                        }});
                    }};
                    window.addEventListener('pointerup', endBDrag);
                    window.addEventListener('pointercancel', endBDrag);
                }}
                applyBubblePos();

                let bubbleTimer = null;
                let thinkingTimer = null;
                let typingQueue = [];
                let isTyping = false;
                let lastSegment = '';

                const stopThinking = () => {{
                    if (thinkingTimer) {{
                        clearInterval(thinkingTimer);
                        thinkingTimer = null;
                    }}
                }};

                const resetHideTimer = (ms = 6500) => {{
                    if (bubbleTimer) clearTimeout(bubbleTimer);
                    bubbleTimer = setTimeout(() => {{
                        const bub = document.getElementById('l2d-speech-bubble');
                        if (bub && !window.__petState.editing && !isTyping && typingQueue.length === 0) {{
                            stopThinking();
                            bub.style.opacity = '0';
                            setTimeout(() => {{
                                if (bub.style.opacity === '0' && !window.__petState.editing) {{
                                    bub.style.display = 'none';
                                }}
                            }}, 300);
                        }}
                    }}, ms);
                }};

                const pumpTypingQueue = () => {{
                    if (isTyping || typingQueue.length === 0) return;
                    const bub = document.getElementById('l2d-speech-bubble');
                    if (!bub) return;
                    isTyping = true;
                    const text = typingQueue.shift();
                    const p = document.createElement('p');
                    p.style.cssText = 'margin:4px 0;text-align:left;';
                    bub.style.display = 'block';
                    bub.appendChild(p);
                    bub.style.opacity = '1';

                    let idx = 0;
                    const step = () => {{
                        if (idx < text.length) {{
                            p.textContent += text[idx++];
                            setTimeout(step, 26);
                        }} else {{
                            isTyping = false;
                            if (typingQueue.length > 0) {{
                                pumpTypingQueue();
                            }} else {{
                                resetHideTimer(6500);
                            }}
                        }}
                    }};
                    step();
                }};

                window.__resetSpeechBubble = function() {{
                    typingQueue = [];
                    isTyping = false;
                    lastSegment = '';
                    stopThinking();
                    const bub = document.getElementById('l2d-speech-bubble');
                    if (!bub) return;
                    bub.innerHTML = '';
                    bub.style.display = 'block';
                    // Show cute animated thinking dots while waiting for first sentence (never an empty box!)
                    const p = document.createElement('p');
                    p.id = 'l2d-thinking-line';
                    p.style.cssText = 'margin:2px 0;text-align:center;color:#7c7265;letter-spacing:1px;';
                    p.textContent = '思考中.';
                    bub.appendChild(p);
                    bub.style.opacity = '1';
                    let dots = 1;
                    thinkingTimer = setInterval(() => {{
                        dots = (dots % 3) + 1;
                        const el = document.getElementById('l2d-thinking-line');
                        if (el) el.textContent = '思考中' + '.'.repeat(dots);
                        else stopThinking();
                    }}, 420);
                    resetHideTimer(18000);
                }};

                window.__appendSpeechBubble = function(rawText) {{
                    const clean = String(rawText || '').replace(/\[[^\]]+\]/g, '').trim();
                    if (!clean || clean === lastSegment) return;
                    lastSegment = clean;
                    stopThinking();
                    const bub = document.getElementById('l2d-speech-bubble');
                    if (bub && (document.getElementById('l2d-thinking-line') ||
                        bub.textContent === '语言气泡位置（按住拖动）' ||
                        bub.textContent === '日和已上线~ 按 Alt+Q 跟我聊天吧！')) {{
                        bub.innerHTML = '';
                    }}
                    typingQueue.push(clean);
                    pumpTypingQueue();
                }};

                window.__showSpeechBubble = function(rawText) {{
                    typingQueue = [];
                    isTyping = false;
                    lastSegment = '';
                    stopThinking();
                    const bub = document.getElementById('l2d-speech-bubble');
                    if (bub) bub.innerHTML = '';
                    window.__appendSpeechBubble(rawText);
                }};

                const spawnPokeParticles = (zone, x, y) => {{
                    const sets = {{
                        head: {{ syms: ['♥', '✦', '✿', '♡'], colors: ['#ff8fab', '#ffb3c6', '#ffd166', '#ff758f'] }},
                        body: {{ syms: ['✦', '✧', '·', '⋆'], colors: ['#86a2ff', '#a5b4fc', '#fde68a', '#f9a8d4'] }},
                        lower: {{ syms: ['💢', '✦', '×'], colors: ['#f87171', '#fb923c', '#facc15'] }}
                    }};
                    const cfg = sets[zone] || sets.body;
                    const count = zone === 'lower' ? 7 : 10;
                    for (let i = 0; i < count; i++) {{
                        const el = document.createElement('span');
                        el.textContent = cfg.syms[i % cfg.syms.length];
                        const color = cfg.colors[i % cfg.colors.length];
                        const angle = (Math.PI * 2 * i) / count + (Math.random() - 0.5) * 0.5;
                        const dist = 28 + Math.random() * 44;
                        const dx = Math.cos(angle) * dist;
                        const dy = Math.sin(angle) * dist - (zone === 'head' ? 28 : 10);
                        const size = 16 + Math.random() * 10;
                        el.style.cssText = `position:fixed;left:${{x}}px;top:${{y}}px;z-index:2147483646;pointer-events:none;user-select:none;color:${{color}};font-size:${{size}}px;font-weight:bold;text-shadow:0 0 10px ${{color}};`;
                        document.body.appendChild(el);
                        const rot = ((Math.random() - 0.5) * 60).toFixed(0);
                        el.animate([
                            {{ transform: 'translate(-50%,-50%) scale(0.4) rotate(0deg)', opacity: 1 }},
                            {{ transform: `translate(calc(-50% + ${{(dx * 0.65).toFixed(1)}}px), calc(-50% + ${{(dy * 0.65).toFixed(1)}}px)) scale(1.25) rotate(${{rot}}deg)`, opacity: 0.95, offset: 0.45 }},
                            {{ transform: `translate(calc(-50% + ${{dx.toFixed(1)}}px), calc(-50% + ${{dy.toFixed(1)}}px)) scale(0.85) rotate(${{rot}}deg)`, opacity: 0 }}
                        ], {{ duration: 780, easing: 'cubic-bezier(0.16,1,0.3,1)', fill: 'forwards' }});
                        setTimeout(() => el.remove(), 820);
                    }}
                }};

                let lastPokeReactionAt = 0;
                window.__onPoke = function(zone, x, y) {{
                    if (typeof x === 'number' && typeof y === 'number') spawnPokeParticles(zone, x, y);
                    const now = Date.now();
                    if (now - lastPokeReactionAt < 1400) return;
                    lastPokeReactionAt = now;
                    const mgr = window.__l2dMgr;
                    const lapp = mgr && mgr.getModel ? mgr.getModel(0) : null;
                    const pick = (arr) => arr[Math.floor(Math.random() * arr.length)];
                    const bEl = document.getElementById('l2d-speech-bubble');
                    const canShowPoke = !bEl || bEl.style.opacity !== '1';
                    let pokeLine = '';
                    if (zone === 'head') {{
                        if (lapp && lapp.setExpression) try {{ lapp.setExpression('joy'); }} catch {{}}
                        if (lapp && lapp.startRandomMotion) try {{ lapp.startRandomMotion('TapBody', 2); }} catch {{}}
                        pokeLine = pick(['诶嘿~ 摸头会变笨的啦！', '嗯嗯，好舒服~', '再摸一下也可以哦~']);
                    }} else if (zone === 'lower') {{
                        if (lapp && lapp.setExpression) try {{ lapp.setExpression('anger'); }} catch {{}}
                        if (lapp && lapp.startRandomMotion) try {{ lapp.startRandomMotion('TapBody', 2); }} catch {{}}
                        pokeLine = pick(['喂！乱戳哪里呢！', '哼，不理你了！']);
                    }} else {{
                        if (lapp && lapp.setExpression) try {{ lapp.setExpression('surprise'); }} catch {{}}
                        if (lapp && lapp.startRandomMotion) try {{ lapp.startRandomMotion('TapBody', 2); }} catch {{}}
                        pokeLine = pick(['呀！干嘛突然戳我啦！', '别戳啦，痒死了~', '喂，专心干活啦！']);
                    }}
                    if (canShowPoke && pokeLine) window.chrome?.webview?.postMessage({{ type: 'pokeSpeak', text: pokeLine }});
                    setTimeout(() => {{
                        if (lapp && lapp.setExpression) try {{ lapp.setExpression('neutral'); }} catch {{}}
                    }}, 3200);
                }};

                // Lightweight WebSocket protocol receiver for Live2D mode
                let protoAudioCtx = null;
                window.__petProto = {{
                    handle(msg) {{
                        if (!msg || !msg.type) return;
                        const t = String(msg.type).toLowerCase();
                        const mgr = window.__l2dMgr;
                        const lapp = mgr && mgr.getModel ? mgr.getModel(0) : null;
                        if (t === 'text' || t === 'cmd.screen.display') {{
                            const mode = (msg.mode || 'show').toLowerCase();
                            const txt = msg.text || '';
                            if (mode === 'clear') {{ const b = document.getElementById('l2d-speech-bubble'); if (b) b.style.opacity = '0'; }}
                            else if (mode === 'thinking') window.__resetSpeechBubble?.();
                            else if (mode === 'append') window.__appendSpeechBubble?.(txt);
                            else if (txt) window.__showSpeechBubble?.(txt);
                            if (msg.expression && lapp && lapp.setExpression) try {{ lapp.setExpression(String(msg.expression)); }} catch {{}}
                        }} else if (t === 'state.brain_stage') {{
                            const st = String(msg.stage || '').toLowerCase();
                            if (st.includes('planner') || st.includes('工具') || st.includes('think')) {{
                                window.__resetSpeechBubble?.();
                            }}
                        }} else if (t === 'expression' || t === 'cmd.expression') {{
                            const name = String(msg.name || msg.expression || 'neutral');
                            if (lapp && lapp.setExpression) try {{ lapp.setExpression(name); }} catch {{}}
                            const dur = Number(msg.duration || msg.duration_sec || 0);
                            if (dur > 0) setTimeout(() => {{ if (lapp && lapp.setExpression) try {{ lapp.setExpression('neutral'); }} catch {{}} }}, dur * 1000);
                        }} else if (t === 'motion' || t === 'cmd.motion') {{
                            const grp = String(msg.group || msg.name || msg.motion || 'TapBody');
                            if (lapp && typeof msg.index === 'number' && lapp.startMotion) try {{ lapp.startMotion(grp, msg.index, 2); }} catch {{}}
                            else if (lapp && lapp.startRandomMotion) try {{ lapp.startRandomMotion(grp, 2); }} catch {{}}
                        }} else if (t === 'audio' || t === 'cmd.speak' || t === 'cmd.speaker.speak') {{
                            if (msg.text) window.__showSpeechBubble?.(String(msg.text));
                            if (msg.expression && lapp && lapp.setExpression) try {{ lapp.setExpression(String(msg.expression)); }} catch {{}}
                            const b64 = msg.data || msg.audio_base64 || msg.audio || '';
                            const url = msg.url || msg.audio_url || '';
                            if (b64 || url) {{
                                (async () => {{
                                    try {{
                                        if (!protoAudioCtx) protoAudioCtx = new (window.AudioContext || window.webkitAudioContext)();
                                        let arrBuf;
                                        if (b64) {{
                                            const bin = atob(b64);
                                            const bytes = new Uint8Array(bin.length);
                                            for (let i = 0; i < bin.length; i++) bytes[i] = bin.charCodeAt(i);
                                            arrBuf = bytes.buffer;
                                        }} else {{
                                            arrBuf = await (await fetch(url)).arrayBuffer();
                                        }}
                                        const decoded = await protoAudioCtx.decodeAudioData(arrBuf.slice(0));
                                        const src = protoAudioCtx.createBufferSource();
                                        src.buffer = decoded;
                                        src.connect(protoAudioCtx.destination);
                                        src.start(0);
                                    }} catch {{}}
                                }})();
                            }}
                        }}
                    }}
                }};

                window.__setPurePetMode(window.__petState.pure);
                setTimeout(window.__applyPetTransform, 600);
                setTimeout(window.__applyPetTransform, 1500);
            }})();
        ";
        await WebView.CoreWebView2.ExecuteScriptAsync(js);
    }

    private async void GazeTimer_Tick(object? sender, EventArgs e)
    {
        if (!IsVisible || !Config.GazeEnabled || WebView.CoreWebView2 == null) return;
        if (!GetCursorPos(out var pt)) return;

        var target = FindTargetMonitor();
        if (target == null) return;

        var b = target.Bounds;
        var source = PresentationSource.FromVisual(this);
        double dpiX = source?.CompositionTarget?.TransformToDevice.M11 ?? 1.0;
        double dpiY = source?.CompositionTarget?.TransformToDevice.M22 ?? 1.0;

        // Non-blocking poke & continuous touch-drag detection (hair rub + cheek pinch + click poke!)
        bool isLeftDown = (GetAsyncKeyState(VK_LBUTTON) & 0x8000) != 0;
        double relX = (pt.X - b.X) / dpiX;
        double relY = (pt.Y - b.Y) / dpiY;

        if (isLeftDown && !_wasLeftDown && PurePetMode && !IsEditMode)
        {
            // Ignore clicks inside our own HUD / Chat / Settings windows
            bool inOwnUi = IsPointInWindow(_hudWin, pt.X, pt.Y) ||
                           IsPointInWindow(_chatWin, pt.X, pt.Y) ||
                           IsPointInWindow(_settingsWin, pt.X, pt.Y);
            if (!inOwnUi && pt.X >= b.X && pt.X <= b.X + b.Width && pt.Y >= b.Y && pt.Y <= b.Y + b.Height)
            {
                if (Config.RenderMode == "vrm")
                {
                    _vrmTouchTracking = true;
                    _lastTouchX = relX;
                    _lastTouchY = relY;
                    try
                    {
                        await WebView.CoreWebView2.ExecuteScriptAsync($"if(window.__onTouchStart) window.__onTouchStart({relX:F1}, {relY:F1});");
                    }
                    catch { }
                }
                else
                {
                    double padX = _modelScreenRect.Width * 0.24;
                    double padTop = _modelScreenRect.Height * 0.06;
                    if (relX >= _modelScreenRect.Left + padX && relX <= _modelScreenRect.Right - padX &&
                        relY >= _modelScreenRect.Top + padTop && relY <= _modelScreenRect.Bottom)
                    {
                        double ratioY = (relY - _modelScreenRect.Top) / Math.Max(1.0, _modelScreenRect.Height);
                        string zone = ratioY < 0.24 ? "head" : (ratioY < 0.62 ? "body" : "lower");
                        try
                        {
                            await WebView.CoreWebView2.ExecuteScriptAsync($"if(window.__onPoke) window.__onPoke('{zone}', {relX:F1}, {relY:F1});");
                        }
                        catch { }
                    }
                }
            }
        }
        else if (isLeftDown && _wasLeftDown && _vrmTouchTracking && Config.RenderMode == "vrm" && PurePetMode && !IsEditMode)
        {
            if (double.IsNaN(_lastTouchX) || Math.Abs(relX - _lastTouchX) >= 1.5 || Math.Abs(relY - _lastTouchY) >= 1.5)
            {
                _lastTouchX = relX;
                _lastTouchY = relY;
                try
                {
                    await WebView.CoreWebView2.ExecuteScriptAsync($"if(window.__onTouchMove) window.__onTouchMove({relX:F1}, {relY:F1});");
                }
                catch { }
            }
        }
        else if (!isLeftDown && _wasLeftDown && _vrmTouchTracking)
        {
            _vrmTouchTracking = false;
            if (Config.RenderMode == "vrm")
            {
                try
                {
                    await WebView.CoreWebView2.ExecuteScriptAsync($"if(window.__onTouchEnd) window.__onTouchEnd({relX:F1}, {relY:F1});");
                }
                catch { }
            }
        }
        _wasLeftDown = isLeftDown;

        if (DateTime.UtcNow < _gazeOverrideUntil) return;

        // Exact eye-level horizon: 14% down from the model's real bounding box top (works at any zoom/position!)
        double headX = b.X + (_modelScreenRect.Left + _modelScreenRect.Width * 0.50) * dpiX;
        double headY = b.Y + (_modelScreenRect.Top + _modelScreenRect.Height * 0.14) * dpiY;

        double nx = Math.Clamp((pt.X - headX) / 950.0, -1.0, 1.0);
        double ny = Math.Clamp(-(pt.Y - headY) / 520.0, -1.0, 1.0);

        // Skip IPC completely when mouse hasn't moved (eliminates 20-30x/sec V8 GC churn!)
        if (!double.IsNaN(_lastGazeNx) && Math.Abs(nx - _lastGazeNx) < 0.008 && Math.Abs(ny - _lastGazeNy) < 0.008)
            return;
        _lastGazeNx = nx;
        _lastGazeNy = ny;

        try
        {
            await WebView.CoreWebView2.ExecuteScriptAsync(
                $"if(window.__l2dMgr){{window.__l2dMgr.onDrag({nx:F3},{ny:F3});}}"
            );
        }
        catch { }
    }

    private bool IsPointInWindow(Window? win, int pxX, int pxY)
    {
        if (win == null || !win.IsVisible) return false;
        var hwnd = new WindowInteropHelper(win).Handle;
        if (hwnd == IntPtr.Zero || !GetWindowRect(hwnd, out var r)) return false;
        return pxX >= r.Left && pxX <= r.Right && pxY >= r.Top && pxY <= r.Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT { public int Left, Top, Right, Bottom; }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WM_HOTKEY && wParam.ToInt32() == HOTKEY_ID_CHAT)
        {
            ToggleChatWindow(fromHotkey: true);
            handled = true;
        }
        return IntPtr.Zero;
    }

    // ---- Public Controls ----

    public async Task ToggleEditModeAsync()
    {
        IsEditMode = !IsEditMode;
        ApplyWindowExStyles();
        if (WebView.CoreWebView2 != null)
        {
            await WebView.CoreWebView2.ExecuteScriptAsync(
                $"if(window.__setEditMode) window.__setEditMode({(IsEditMode ? "true" : "false")});"
            );
        }
        if (!IsEditMode) SaveConfig();
    }

    private void RaiseSettingsWindow()
    {
        if (_settingsWin != null && _settingsWin.IsVisible)
        {
            var shwnd = new WindowInteropHelper(_settingsWin).Handle;
            if (shwnd != IntPtr.Zero)
                SetWindowPos(shwnd, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
        }
        if (_chatWin != null && _chatWin.IsVisible)
        {
            var chwnd = new WindowInteropHelper(_chatWin).Handle;
            if (chwnd != IntPtr.Zero)
                SetWindowPos(chwnd, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
        }
        if (_bubbleWin != null && _bubbleWin.IsVisible)
        {
            var bhwnd = new WindowInteropHelper(_bubbleWin).Handle;
            if (bhwnd != IntPtr.Zero)
                SetWindowPos(bhwnd, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
        }
    }

    public void ShowSpeechBubble(string text)
    {
        if (string.IsNullOrWhiteSpace(text) || !IsVisible) return;
        var target = FindTargetMonitor();
        if (target == null) return;

        var b = target.Bounds;
        var source = PresentationSource.FromVisual(this);
        double dpiX = source?.CompositionTarget?.TransformToDevice.M11 ?? 1.0;
        double dpiY = source?.CompositionTarget?.TransformToDevice.M22 ?? 1.0;

        double screenW = b.Width / dpiX;
        double screenH = b.Height / dpiY;

        double visLeft = Math.Max(0, _modelScreenRect.Left);
        double visRight = Math.Min(screenW, _modelScreenRect.Right);
        double visTop = Math.Max(0, _modelScreenRect.Top);
        double visBottom = Math.Min(screenH, _modelScreenRect.Bottom);

        double visCenterX = (visRight > visLeft) ? (visLeft + visRight) * 0.5 : screenW * 0.5;
        double bubbleW = 360;
        double bubbleH = 110;

        // Place speech bubble cleanly near upper-center of the vertical monitor using exact HudWindow SetWindowPos pattern
        double localX = Math.Clamp((screenW - bubbleW) * 0.5, 16, Math.Max(16, screenW - bubbleW - 16));
        double localY = 72;
        int pxX = b.X + (int)(localX * dpiX);
        int pxY = b.Y + (int)(localY * dpiY);
        int pxW = (int)(bubbleW * dpiX);
        int pxH = (int)(bubbleH * dpiY);

        if (_bubbleWin == null)
        {
            _bubbleWin = new BubbleWindow
            {
                Left = pxX / dpiX,
                Top = pxY / dpiY
            };
            _bubbleWin.Closed += (_, _) => _bubbleWin = null;
        }

        _bubbleWin.ShowSpeech(text);
        var bhwnd = new WindowInteropHelper(_bubbleWin).Handle;
        if (bhwnd != IntPtr.Zero)
            SetWindowPos(bhwnd, HWND_TOPMOST, pxX, pxY, pxW, pxH, SWP_NOACTIVATE | SWP_SHOWWINDOW);
    }

    public void ToggleChatWindow(bool fromHotkey = false)
    {
        // Remember user's dragged position whenever the HUD-opened chat window is hidden or moved
        if (_chatWin != null && !_chatOpenedNearCursor)
        {
            var curHwnd = new WindowInteropHelper(_chatWin).Handle;
            if (curHwnd != IntPtr.Zero && GetWindowRect(curHwnd, out var wr))
            {
                _savedChatPxX = wr.Left;
                _savedChatPxY = wr.Top;
            }
        }

        if (_chatWin != null && _chatWin.IsVisible)
        {
            if (fromHotkey && Config.HotkeyChatRespawnOnRepeat)
            {
                // Cancel old box and respawn a fresh one at the new position
                _chatWin.Hide();
            }
            else
            {
                _chatWin.Hide();
                return;
            }
        }

        var source = PresentationSource.FromVisual(this);
        double dpiX = source?.CompositionTarget?.TransformToDevice.M11 ?? 1.0;
        double dpiY = source?.CompositionTarget?.TransformToDevice.M22 ?? 1.0;

        double chatW = 400;
        double chatH = 56;
        int pxW = (int)(chatW * dpiX);
        int pxH = (int)(chatH * dpiY);
        int pxX, pxY;

        bool nearCursor = fromHotkey && string.Equals(Config.HotkeyChatPosition, "cursor", StringComparison.OrdinalIgnoreCase);

        if (nearCursor && GetCursorPos(out var curPt))
        {
            // Hotkey (Alt+Q) in cursor mode: pop up right next to the mouse cursor, clamped inside the cursor's monitor
            var curScreen = WinForms.Screen.FromPoint(new System.Drawing.Point(curPt.X, curPt.Y)).WorkingArea;
            pxX = Math.Clamp(curPt.X - pxW / 2, curScreen.Left + 12, Math.Max(curScreen.Left + 12, curScreen.Right - pxW - 12));
            int belowY = curPt.Y + 18;
            pxY = (belowY + pxH <= curScreen.Bottom - 12)
                ? belowY
                : Math.Clamp(curPt.Y - pxH - 18, curScreen.Top + 12, Math.Max(curScreen.Top + 12, curScreen.Bottom - pxH - 12));
            _chatOpenedNearCursor = true;
        }
        else
        {
            // HUD button (💬) or Hotkey in saved-position mode: restore saved position or smart waist-center on target monitor
            var target = FindTargetMonitor();
            if (target == null) return;
            var b = target.Bounds;

            if (_savedChatPxX.HasValue && _savedChatPxY.HasValue)
            {
                pxX = _savedChatPxX.Value;
                pxY = _savedChatPxY.Value;
            }
            else
            {
                double screenW = b.Width / dpiX;
                double screenH = b.Height / dpiY;
                double visLeft = Math.Max(0, _modelScreenRect.Left);
                double visRight = Math.Min(screenW, _modelScreenRect.Right);
                double visTop = Math.Max(0, _modelScreenRect.Top);
                double visBottom = Math.Min(screenH, _modelScreenRect.Bottom);
                double visCenterX = (visRight > visLeft) ? (visLeft + visRight) * 0.5 : screenW * 0.5;
                double visHeight = (visBottom > visTop) ? (visBottom - visTop) : screenH;

                double localX = Math.Clamp(visCenterX - chatW * 0.5, 20, Math.Max(20, screenW - chatW - 20));
                double localY = Math.Clamp(visTop + visHeight * 0.62 - chatH * 0.5, 80, Math.Max(80, screenH - chatH - 36));
                pxX = b.X + (int)(localX * dpiX);
                pxY = b.Y + (int)(localY * dpiY);
                _savedChatPxX = pxX;
                _savedChatPxY = pxY;
            }
            _chatOpenedNearCursor = false;
        }

        IsChatOpenedByHotkey = fromHotkey;

        if (_chatWin == null)
        {
            _chatWin = new ChatWindow(this)
            {
                Left = pxX / dpiX,
                Top = pxY / dpiY
            };
            _chatWin.Closed += (_, _) => { _chatWin = null; };
            _chatWin.Show();
            var chwnd = new WindowInteropHelper(_chatWin).Handle;
            if (chwnd != IntPtr.Zero)
                SetWindowPos(chwnd, HWND_TOPMOST, pxX, pxY, pxW, pxH, SWP_SHOWWINDOW);
        }
        else
        {
            _chatWin.Show();
            var chwnd = new WindowInteropHelper(_chatWin).Handle;
            if (chwnd != IntPtr.Zero)
                SetWindowPos(chwnd, HWND_TOPMOST, pxX, pxY, pxW, pxH, SWP_SHOWWINDOW);
        }

        _chatWin.UpdateMicState(IsMicActive);
        _chatWin.Activate();
        _chatWin.FocusInput();
    }

    public async Task SendTextToVtuberAsync(string text)
    {
        // Intercept registered plugin slash commands (e.g. /quota, /额度) before routing to LLM
        if (_pluginManager.TryExecuteSlashCommand(text, $"ws://127.0.0.1:{Config.WsPort}/ws", Config.WsToken, out var matchedCmd) && matchedCmd != null)
        {
            if (WebView.CoreWebView2 != null)
            {
                var tip = JsonSerializer.Serialize($"⚡ 正在执行 {matchedCmd.Name}（{matchedCmd.PluginName}）...");
                await WebView.CoreWebView2.ExecuteScriptAsync($"if(window.__showSpeechBubble) window.__showSpeechBubble({tip});");
            }
            return;
        }

        if (string.Equals(Config.ChatBackendMode, "ws_brain", StringComparison.OrdinalIgnoreCase))
        {
            // Strictly locked to WebSocket Brain mode — NEVER fall back to local standalone LLM!
            if (_wsServer != null && _wsServer.ClientCount > 0)
            {
                _wsServer.BroadcastEvent("event.text_input", new { source = "desktop_pet", text });
                if (WebView.CoreWebView2 != null)
                    await WebView.CoreWebView2.ExecuteScriptAsync("if(window.__resetSpeechBubble) window.__resetSpeechBubble();");
            }
            else if (WebView.CoreWebView2 != null)
            {
                var warn = JsonSerializer.Serialize("⚠️ 大脑 WebSocket 未连接（已锁定 WS 模式，不会回退独立 LLM）");
                await WebView.CoreWebView2.ExecuteScriptAsync($"if(window.__showSpeechBubble) window.__showSpeechBubble({warn});");
            }
            return;
        }

        // Standalone Local LLM mode: direct C# OpenAI-compatible /chat/completions (0 Python server!)
        if (WebView.CoreWebView2 == null) return;
        await WebView.CoreWebView2.ExecuteScriptAsync("if(window.__resetSpeechBubble) window.__resetSpeechBubble();");

        var idx = Math.Clamp(Config.ActiveProfileIndex, 0, Math.Max(0, Config.LlmProfiles.Count - 1));
        var profile = Config.LlmProfiles.Count > 0 ? Config.LlmProfiles[idx] : new LlmProfile();
        _ = Task.Run(async () =>
        {
            var (reply, err) = await _directLlm.ChatAsync(profile, text, Config.SystemPrompt);
            var finalText = reply ?? $"⚠️ 请求失败：{err}";
            string? b64 = (!Config.TtsMuted && reply != null)
                ? await VtuberConfigHelper.SynthesizeSpeechBase64Async(Config, finalText)
                : null;
            var payload = !string.IsNullOrEmpty(b64)
                ? JsonSerializer.Serialize(new { type = "audio", data = b64, text = finalText, mode = "show" })
                : JsonSerializer.Serialize(new { type = "text", text = finalText, mode = "show", tts = false });
            await Dispatcher.InvokeAsync(async () =>
            {
                if (WebView.CoreWebView2 != null)
                    await WebView.CoreWebView2.ExecuteScriptAsync(
                        $"if(window.__petProto && window.__petProto.handle) window.__petProto.handle({payload});"
                    );
            });
        });
    }

    public void OpenSettings()
    {
        if (_settingsWin == null || !_settingsWin.IsLoaded)
        {
            _settingsWin = new SettingsWindow(this);
            if (IsVisible) _settingsWin.Owner = this;
            _settingsWin.Show();
        }
        else
        {
            _settingsWin.SyncFromOwner();
            _settingsWin.Activate();
        }
        RaiseSettingsWindow();
    }

    public async Task UpdateModelTransformAsync(double scale, double offsetX, double offsetY)
    {
        var layout = GetActiveLayout();
        layout.ModelScale = scale;
        layout.OffsetX = offsetX;
        layout.OffsetY = offsetY;
        SaveConfig();
        if (WebView.CoreWebView2 != null)
        {
            await WebView.CoreWebView2.ExecuteScriptAsync(
                $"if(window.__petState){{window.__petState.x={offsetX:F1};window.__petState.y={offsetY:F1};window.__petState.scale={scale:F3};window.__applyPetTransform();}}"
            );
        }
    }

    public void SetOptions(bool clickThrough, bool topmost, bool gazeEnabled)
    {
        Config.ClickThrough = clickThrough;
        Config.Topmost = topmost;
        Config.GazeEnabled = gazeEnabled;
        Topmost = topmost;
        ApplyWindowExStyles();

        if (gazeEnabled && IsVisible) _gazeTimer.Start();
        else _gazeTimer.Stop();
        SaveConfig();
    }

    public async Task TogglePurePetModeAsync()
    {
        PurePetMode = !PurePetMode;
        if (!PurePetMode) IsEditMode = false;
        ApplyWindowExStyles();
        if (WebView.CoreWebView2 != null)
        {
            await WebView.CoreWebView2.ExecuteScriptAsync(
                $"if(window.__setPurePetMode) window.__setPurePetMode({(PurePetMode ? "true" : "false")});"
            );
        }
    }

    public async Task ToggleMicAsync()
    {
        if (WebView.CoreWebView2 == null) return;
        IsMicActive = !IsMicActive;
        _hudWin?.UpdateStates(IsEditMode, Config.Topmost, IsMicActive, Config.TtsMuted);
        _chatWin?.UpdateMicState(IsMicActive);
        if (_settingsWin != null && _settingsWin.IsVisible) _settingsWin.SyncFromOwner();

        await WebView.CoreWebView2.ExecuteScriptAsync(@"
            (function() {
                const btns = Array.from(document.querySelectorAll('button'));
                const mic = btns.find(b => /mic|麦克风|语音/i.test(b.getAttribute('aria-label') || b.title || b.innerText || ''));
                if (mic) mic.click();
            })();
        ");
    }

    public void NavigateCurrentMode()
    {
        if (WebView.CoreWebView2 == null) return;
        IsEditMode = false;
        ApplyWindowExStyles();

        var vrmDir = Path.Combine(AppContext.BaseDirectory, "vrm");
        if (Directory.Exists(vrmDir))
        {
            WebView.CoreWebView2.SetVirtualHostNameToFolderMapping(
                "vrm-app.local", vrmDir, CoreWebView2HostResourceAccessKind.Allow);
        }

        var layout = GetActiveLayout();

        if (Config.RenderMode == "vrm")
        {
            var motionsDir = Path.Combine(vrmDir, "motions");
            EnsureMotionCategoryFolders(motionsDir);
            var categorizedMotions = ScanCategorizedVrmMotions(motionsDir);
            var motionsParam = Uri.EscapeDataString(string.Join("|", categorizedMotions.Select(m => $"{m.Category}::{m.RelPath}")));

            string modelParam = "";
            if (!string.IsNullOrWhiteSpace(Config.VrmModelPath) && File.Exists(Config.VrmModelPath))
            {
                var modelFolder = Path.GetDirectoryName(Config.VrmModelPath)!;
                var fileName = Uri.EscapeDataString(Path.GetFileName(Config.VrmModelPath));
                WebView.CoreWebView2.SetVirtualHostNameToFolderMapping(
                    "vrm-models.local", modelFolder, CoreWebView2HostResourceAccessKind.Allow);
                modelParam = Uri.EscapeDataString($"https://vrm-models.local/{fileName}");
            }

            // 版本戳：按舞台文件最后写入时间生成。WebView2 的虚拟主机映射会走磁盘缓存，
            // 不带版本参数时「重载舞台画面」会用同一个 URL 导航 -> 命中旧缓存，改了 html 也看不到效果。
            var stageTag = (File.Exists(Path.Combine(vrmDir, "vrm_stage.html"))
                ? File.GetLastWriteTimeUtc(Path.Combine(vrmDir, "vrm_stage.html")).Ticks
                : DateTime.UtcNow.Ticks).ToString();
            var url = $"https://vrm-app.local/vrm_stage.html?v={stageTag}&model={modelParam}&motions={motionsParam}&x={layout.OffsetX:F1}&y={layout.OffsetY:F1}&scale={layout.ModelScale:F3}&bx={layout.BubbleX:F1}&by={layout.BubbleY:F1}";
            WebView.Visibility = Visibility.Visible;
            WebView.Source = new Uri(url);
        }
        else
        {
            // Standalone Live2D stage — loads *.model3.json from user's Live2D scan directories (0 Open-LLM-VTuber!)
            if (Config.Live2DScanDirs.Count == 0)
                Config.Live2DScanDirs.Add(VtuberConfigHelper.DefaultLive2DModelsDir);

            string l2dPath = Config.Live2DModelPath;
            if (string.IsNullOrWhiteSpace(l2dPath) || !File.Exists(l2dPath))
            {
                var found = VtuberConfigHelper.ScanLive2DModels(Config.Live2DScanDirs);
                l2dPath = found.FirstOrDefault() ?? "";
                Config.Live2DModelPath = l2dPath;
            }

            string modelParam = "";
            if (!string.IsNullOrWhiteSpace(l2dPath) && File.Exists(l2dPath))
            {
                var modelFolder = Path.GetDirectoryName(l2dPath)!;
                var fileName = Uri.EscapeDataString(Path.GetFileName(l2dPath));
                WebView.CoreWebView2.SetVirtualHostNameToFolderMapping(
                    "l2d-models.local", modelFolder, CoreWebView2HostResourceAccessKind.Allow);
                modelParam = Uri.EscapeDataString($"https://l2d-models.local/{fileName}");
            }

            // 同上：Live2D 舞台同样需要版本戳，否则重载会命中旧缓存
            var l2dTag = (File.Exists(Path.Combine(vrmDir, "l2d_stage.html"))
                ? File.GetLastWriteTimeUtc(Path.Combine(vrmDir, "l2d_stage.html")).Ticks
                : DateTime.UtcNow.Ticks).ToString();
            var url = $"https://vrm-app.local/l2d_stage.html?v={l2dTag}&model={modelParam}&x={layout.OffsetX:F1}&y={layout.OffsetY:F1}&scale={layout.ModelScale:F3}&bx={layout.BubbleX:F1}&by={layout.BubbleY:F1}";
            WebView.Visibility = Visibility.Visible;
            WebView.Source = new Uri(url);
        }
    }

    public void SetRenderMode(string mode, string modelPath)
    {
        Config.RenderMode = mode == "vrm" ? "vrm" : "live2d";
        if (!string.IsNullOrWhiteSpace(modelPath))
        {
            if (Config.RenderMode == "vrm") Config.VrmModelPath = modelPath;
            else Config.Live2DModelPath = modelPath;
        }
        SaveConfig();
        NavigateCurrentMode();
    }

    public void ReloadWebView() => NavigateCurrentMode();

    // ---- Lightweight WebSocket Control Protocol (l2d-pet-ws/1.0) ----

    private static readonly string[] KnownMotionCategories =
        { "idle", "touch", "touch_head", "touch_body", "touch_lower", "greet", "talk", "special" };

    private static void EnsureMotionCategoryFolders(string motionsDir)
    {
        Directory.CreateDirectory(motionsDir);
        foreach (var cat in KnownMotionCategories)
            Directory.CreateDirectory(Path.Combine(motionsDir, cat));

        var readmePath = Path.Combine(motionsDir, "分类说明.txt");
        if (!File.Exists(readmePath))
        {
            try
            {
                File.WriteAllText(readmePath,
                    "VRMA 动作分类隔离说明（放入对应文件夹后点击设置页「重载舞台画面」生效）：\r\n" +
                    "- idle/        : 待机动作池（基础循环为 idle_loop.vrma，放入其中的其他 .vrma 会在待机间隔 18~35 秒后随机触发一次再平滑回切待机）\r\n" +
                    "- touch/       : 戳动通用随机池（摸头/戳身/戳下身通用）\r\n" +
                    "- touch_head/  : 摸头专属随机池（优先于 touch/）\r\n" +
                    "- touch_body/  : 戳身体专属随机池（优先于 touch/）\r\n" +
                    "- touch_lower/ : 戳下身专属随机池（优先于 touch/）\r\n" +
                    "- greet/       : 上线/打招呼动作\r\n" +
                    "- talk/        : 对话互动动作\r\n" +
                    "- special/     : 特殊动作（绝不参与随机戳动！仅支持按文件名指名播放；其他未分类子目录也会自动归入此类）\r\n");
            }
            catch { }
        }
    }

    public List<(string Category, string RelPath)> ScanCategorizedVrmMotions(string? customDir = null)
    {
        var motionsDir = customDir ?? Path.Combine(AppContext.BaseDirectory, "vrm", "motions");
        if (!Directory.Exists(motionsDir)) return new List<(string, string)>();

        var knownSet = new HashSet<string>(KnownMotionCategories, StringComparer.OrdinalIgnoreCase);
        var result = new List<(string, string)>();
        foreach (var f in Directory.EnumerateFiles(motionsDir, "*.vrma", SearchOption.AllDirectories))
        {
            var rel = Path.GetRelativePath(motionsDir, f).Replace('\\', '/');
            if (string.IsNullOrWhiteSpace(rel)) continue;
            var firstSeg = rel.Contains('/') ? rel[..rel.IndexOf('/')] : "";
            var cat = knownSet.Contains(firstSeg) ? firstSeg.ToLowerInvariant() : "special";
            result.Add((cat, rel));
        }
        return result;
    }

    private List<string> GetAvailableVrmMotions()
        => ScanCategorizedVrmMotions().Select(m => $"{m.Category}:{m.RelPath}").ToList();

    private object BuildProtocolState()
    {
        var categorized = ScanCategorizedVrmMotions();
        var byCat = categorized.GroupBy(m => m.Category)
            .ToDictionary(g => g.Key, g => g.Select(x => x.RelPath).ToArray());
        return new
        {
            mode = Config.RenderMode,
            model = GetCurrentModelKey(),
            topmost = Config.Topmost,
            click_through = Config.ClickThrough,
            gaze_enabled = Config.GazeEnabled,
            edit_mode = IsEditMode,
            mic_active = IsMicActive,
            motions = categorized.Select(m => m.RelPath).ToArray(),
            motions_by_category = byCat,
            expressions = new[] { "neutral", "joy", "anger", "sadness", "surprise", "smirk", "fear" },
            vrm_meshes = CurrentVrmMeshes.Select(m => m.Name).ToArray(),
            vrm_morphs = CurrentVrmMorphs.Select(m => m.Name).ToArray()
        };
    }

    public VrmOutfitState GetActiveVrmOutfit()
    {
        var key = (Config.VrmModelPath ?? "").Trim().ToLowerInvariant();
        if (string.IsNullOrEmpty(key)) key = "default";
        if (!Config.ModelOutfits.TryGetValue(key, out var st) || st == null)
        {
            st = new VrmOutfitState();
            Config.ModelOutfits[key] = st;
        }
        return st;
    }

    public string GetActiveVrmModelName()
    {
        var p = (Config.VrmModelPath ?? "").Trim();
        if (string.IsNullOrEmpty(p)) return "default";
        var stem = Path.GetFileNameWithoutExtension(p).Trim();
        return string.IsNullOrEmpty(stem) ? "default" : stem;
    }

    public string GetActiveVrmOutfitsDir()
    {
        return Path.Combine(AppContext.BaseDirectory, "vrm", "outfits", GetActiveVrmModelName());
    }

    public List<(string RelPath, string DisplayName)> GetAvailableVrmOutfits()
    {
        var list = new List<(string, string)>();
        var rootDir = Path.Combine(AppContext.BaseDirectory, "vrm", "outfits");
        var modelDir = GetActiveVrmOutfitsDir();
        if (!Directory.Exists(modelDir)) return list;
        var friendly = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["sleepdress_black"] = "睡裙 · 黑色 (Sleepdress Black)",
            ["sleepdress_white"] = "睡裙 · 白色 (Sleepdress White)",
            ["wooly_winter"] = "冬日毛衣 (WoolyWinter)"
        };
        foreach (var f in Directory.GetFiles(modelDir, "*.glb", SearchOption.AllDirectories).OrderBy(x => x))
        {
            var rel = Path.GetRelativePath(rootDir, f).Replace('\\', '/');
            var stem = Path.GetFileNameWithoutExtension(f);
            var label = friendly.TryGetValue(stem, out var cn) ? cn : stem;
            list.Add((rel, label));
        }
        return list;
    }

    private static string BuildOutfitGlbUrl(string relPath)
    {
        if (string.IsNullOrWhiteSpace(relPath)) return "";
        var segs = relPath.Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries)
            .Select(Uri.EscapeDataString);
        return "./outfits/" + string.Join("/", segs);
    }

    public async Task ApplySavedVrmOutfitAsync()
    {
        if (WebView.CoreWebView2 == null) return;
        var st = GetActiveVrmOutfit();
        var payload = JsonSerializer.Serialize(new
        {
            hidden = st.HiddenMeshes,
            chestPreset = st.ChestPreset,
            outfitGlbUrl = BuildOutfitGlbUrl(st.OutfitGlb),
            morphs = st.Morphs
        });
        await WebView.CoreWebView2.ExecuteScriptAsync($"if(window.__applyVrmOutfit) window.__applyVrmOutfit({payload});");
        await ApplyVrmLightingAsync();
        await ApplyIdleBreakIntervalAsync();
    }

    public async Task ApplyIdleBreakIntervalAsync()
    {
        if (WebView.CoreWebView2 == null) return;
        await WebView.CoreWebView2.ExecuteScriptAsync(
            $"if(window.__setIdleBreakInterval) window.__setIdleBreakInterval({Config.IdleBreakMinSec}, {Config.IdleBreakMaxSec});"
        );
    }

    public async Task SetIdleBreakIntervalAsync(int minSec, int maxSec)
    {
        int mn = Math.Clamp(minSec, 0, 600);
        int mx = mn <= 0 ? 0 : Math.Clamp(Math.Max(mn, maxSec), mn, 600);
        Config.IdleBreakMinSec = mn;
        Config.IdleBreakMaxSec = mx;
        SaveConfig();
        await ApplyIdleBreakIntervalAsync();
    }

    public async Task ApplyVrmLightingAsync()
    {
        if (WebView.CoreWebView2 == null) return;
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        await WebView.CoreWebView2.ExecuteScriptAsync(
            $"if(window.__setVrmLighting) window.__setVrmLighting({Config.VrmExposure.ToString("F2", inv)}, {Config.VrmContrast.ToString("F2", inv)}, {Config.VrmRimLight.ToString("F2", inv)}, {Config.VrmShadowLift.ToString("F2", inv)}, {Config.VrmShadeShift.ToString("F2", inv)});"
        );
    }

    public async Task SetVrmLightingAsync(double exposure, double contrast, double rim, double shadowLift, double shadeShift)
    {
        Config.VrmExposure = Math.Clamp(exposure, 0.5, 1.6);
        Config.VrmContrast = Math.Clamp(contrast, 0.7, 1.5);
        Config.VrmRimLight = Math.Clamp(rim, 0.0, 2.0);
        Config.VrmShadowLift = Math.Clamp(shadowLift, 0.0, 1.0);
        Config.VrmShadeShift = Math.Clamp(shadeShift, -0.5, 0.5);
        SaveConfig();
        await ApplyVrmLightingAsync();
    }

    public async Task SetVrmOutfitGlbAsync(string relPath)
    {
        var st = GetActiveVrmOutfit();
        st.OutfitGlb = (relPath ?? "").Trim();
        SaveConfig();
        if (WebView.CoreWebView2 != null)
        {
            var url = BuildOutfitGlbUrl(st.OutfitGlb);
            await WebView.CoreWebView2.ExecuteScriptAsync(
                $"if(window.__loadVrmOutfitGlb) window.__loadVrmOutfitGlb({JsonSerializer.Serialize(url)});"
            );
        }
    }

    public async Task SetVrmMeshVisibleAsync(string meshName, bool visible)
    {
        var st = GetActiveVrmOutfit();
        st.HiddenMeshes.RemoveAll(x => string.Equals(x, meshName, StringComparison.Ordinal));
        if (!visible) st.HiddenMeshes.Add(meshName);
        SaveConfig();
        if (WebView.CoreWebView2 != null)
            await WebView.CoreWebView2.ExecuteScriptAsync(
                $"if(window.__setVrmMeshVisible) window.__setVrmMeshVisible({JsonSerializer.Serialize(meshName)}, {(visible ? "true" : "false")});"
            );
    }

    public async Task SetVrmChestPresetAsync(string preset)
    {
        var st = GetActiveVrmOutfit();
        st.ChestPreset = (preset ?? "normal").Trim().ToLowerInvariant();
        foreach (var k in st.Morphs.Keys.Where(k => k.Contains("breast", StringComparison.OrdinalIgnoreCase) || k.Contains("flat chest", StringComparison.OrdinalIgnoreCase)).ToList())
            st.Morphs.Remove(k);
        SaveConfig();
        if (WebView.CoreWebView2 != null)
            await WebView.CoreWebView2.ExecuteScriptAsync(
                $"if(window.__setVrmChestPreset) window.__setVrmChestPreset({JsonSerializer.Serialize(st.ChestPreset)});"
            );
    }

    public async Task SetVrmMorphAsync(string morphName, double value)
    {
        var st = GetActiveVrmOutfit();
        double v = Math.Clamp(value, 0, 1);
        st.Morphs[morphName] = v;
        SaveConfig();
        if (WebView.CoreWebView2 != null)
            await WebView.CoreWebView2.ExecuteScriptAsync(
                $"if(window.__setVrmMorph) window.__setVrmMorph({JsonSerializer.Serialize(morphName)}, {v.ToString("F3", System.Globalization.CultureInfo.InvariantCulture)});"
            );
    }

    public async Task ResetVrmOutfitAsync()
    {
        var st = GetActiveVrmOutfit();
        st.HiddenMeshes.Clear();
        st.ChestPreset = "normal";
        st.OutfitGlb = "";
        st.Morphs.Clear();
        SaveConfig();
        if (WebView.CoreWebView2 != null)
            await WebView.CoreWebView2.ExecuteScriptAsync("if(window.__resetVrmOutfit) window.__resetVrmOutfit();");
    }

    private async Task<object?> HandleWsProtocolMessageAsync(JsonElement msg)
    {
        var type = msg.TryGetProperty("type", out var tp) ? (tp.GetString() ?? "").ToLowerInvariant() : "";
        if (string.IsNullOrEmpty(type)) throw new ArgumentException("Missing 'type' field");

        if (type == "ping")
            return new { pong = true, ts = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() };

        if (type is "state" or "get_state")
            return await Dispatcher.InvokeAsync(BuildProtocolState);

        if (type == "batch")
        {
            var results = new List<object?>();
            if (msg.TryGetProperty("items", out var items) && items.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in items.EnumerateArray())
                    results.Add(await HandleWsProtocolMessageAsync(item));
            }
            return new { count = results.Count, results };
        }

        return await await Dispatcher.InvokeAsync(async () =>
        {
            var payloadJson = msg.GetRawText();

            switch (type)
            {
                case "text":
                case "cmd.screen.display":
                {
                    if (WebView.CoreWebView2 == null)
                        throw new InvalidOperationException("WebView2 not ready");

                    var mode = msg.TryGetProperty("mode", out var mEl) ? (mEl.GetString() ?? "show").ToLowerInvariant() : "show";
                    var txt = msg.TryGetProperty("text", out var tEl) ? (tEl.GetString() ?? "").Trim() : "";
                    var expr = msg.TryGetProperty("expression", out var exEl) ? (exEl.GetString() ?? "") : "";
                    bool wantTts = !Config.TtsMuted && (!msg.TryGetProperty("tts", out var ttsEl) || ttsEl.ValueKind != JsonValueKind.False);

                    if (wantTts && !string.IsNullOrWhiteSpace(txt) && (mode == "show" || mode == "append"))
                    {
                        // Synthesize TTS first, then trigger audio + text + lip-sync simultaneously!
                        _ = Task.Run(async () =>
                        {
                            var b64 = await VtuberConfigHelper.SynthesizeSpeechBase64Async(Config, txt);
                            string dispatchJson;
                            if (!string.IsNullOrEmpty(b64))
                            {
                                dispatchJson = JsonSerializer.Serialize(new
                                {
                                    type = "audio",
                                    data = b64,
                                    text = txt,
                                    mode,
                                    expression = string.IsNullOrWhiteSpace(expr) ? null : expr
                                });
                            }
                            else
                            {
                                // Fallback to text-only if TTS failed
                                dispatchJson = payloadJson;
                            }
                            await Dispatcher.InvokeAsync(async () =>
                            {
                                if (WebView.CoreWebView2 != null)
                                    await WebView.CoreWebView2.ExecuteScriptAsync(
                                        $"if(window.__petProto && window.__petProto.handle) window.__petProto.handle({dispatchJson});"
                                    );
                            });
                        });
                    }
                    else
                    {
                        await WebView.CoreWebView2.ExecuteScriptAsync(
                            $"if(window.__petProto && window.__petProto.handle) window.__petProto.handle({payloadJson});"
                        );
                    }
                    return (object)new { dispatched = type, mode = Config.RenderMode, tts_synced = wantTts };
                }

                case "audio":
                case "cmd.speak":
                case "cmd.speaker.speak":
                    if (WebView.CoreWebView2 == null)
                        throw new InvalidOperationException("WebView2 not ready");
                    if (Config.TtsMuted)
                    {
                        var mutedText = msg.TryGetProperty("text", out var mtEl) ? (mtEl.GetString() ?? "").Trim() : "";
                        var mutedExpr = msg.TryGetProperty("expression", out var meEl) ? (meEl.GetString() ?? "") : "";
                        if (!string.IsNullOrWhiteSpace(mutedText) || !string.IsNullOrWhiteSpace(mutedExpr))
                        {
                            var textOnly = JsonSerializer.Serialize(new
                            {
                                type = "text",
                                text = mutedText,
                                expression = string.IsNullOrWhiteSpace(mutedExpr) ? null : mutedExpr,
                                tts = false
                            });
                            await WebView.CoreWebView2.ExecuteScriptAsync(
                                $"if(window.__petProto && window.__petProto.handle) window.__petProto.handle({textOnly});"
                            );
                        }
                        return (object)new { dispatched = type, muted = true };
                    }
                    await WebView.CoreWebView2.ExecuteScriptAsync(
                        $"if(window.__petProto && window.__petProto.handle) window.__petProto.handle({payloadJson});"
                    );
                    return (object)new { dispatched = type, mode = Config.RenderMode };

                case "expression":
                case "motion":
                case "cmd.expression":
                case "cmd.motion":
                case "state.brain_stage":
                    if (WebView.CoreWebView2 == null)
                        throw new InvalidOperationException("WebView2 not ready");
                    await WebView.CoreWebView2.ExecuteScriptAsync(
                        $"if(window.__petProto && window.__petProto.handle) window.__petProto.handle({payloadJson});"
                    );
                    return (object)new { dispatched = type, mode = Config.RenderMode };

                case "cmd.gimbal.move":
                {
                    double pan = msg.TryGetProperty("pan", out var pEl) && pEl.TryGetDouble(out var pv) ? pv : 0;
                    double tilt = msg.TryGetProperty("tilt", out var tEl) && tEl.TryGetDouble(out var tv) ? tv : 0;
                    // Normalize degrees (-45..45) or direct (-1..1)
                    double gx = Math.Clamp(Math.Abs(pan) > 1.5 ? pan / 45.0 : pan, -1, 1);
                    double gy = Math.Clamp(Math.Abs(tilt) > 1.5 ? tilt / 35.0 : tilt, -1, 1);
                    double holdSec = msg.TryGetProperty("duration_sec", out var dEl) && dEl.TryGetDouble(out var dv) ? Math.Clamp(dv, 0.2, 60) : 4.0;
                    _gazeOverrideUntil = DateTime.UtcNow.AddSeconds(holdSec);
                    if (WebView.CoreWebView2 != null)
                        await WebView.CoreWebView2.ExecuteScriptAsync($"if(window.__l2dMgr) window.__l2dMgr.onDrag({gx:F3}, {gy:F3});");
                    return new { dispatched = type, x = gx, y = gy, duration_sec = holdSec };
                }

                case "cmd.screen.capture":
                {
                    var mon = msg.TryGetProperty("monitor", out var monEl) ? (monEl.GetString() ?? "primary") : "primary";
                    int maxW = msg.TryGetProperty("max_width", out var mwEl) && mwEl.TryGetInt32(out var mwv) ? Math.Clamp(mwv, 320, 2560) : 1280;
                    long qual = msg.TryGetProperty("quality", out var qEl) && qEl.TryGetInt64(out var qv) ? Math.Clamp(qv, 40, 95) : 78;
                    return CaptureScreenBase64(mon, maxW, qual);
                }

                case "command":
                {
                    var action = msg.TryGetProperty("action", out var actEl) ? (actEl.GetString() ?? "").ToLowerInvariant() : "";
                    switch (action)
                    {
                        case "poke":
                        {
                            var zone = msg.TryGetProperty("zone", out var zEl) ? (zEl.GetString() ?? "body") : "body";
                            double x = msg.TryGetProperty("x", out var xEl) && xEl.TryGetDouble(out var xv)
                                ? xv : (_modelScreenRect.Left + _modelScreenRect.Width * 0.5);
                            double y = msg.TryGetProperty("y", out var yEl) && yEl.TryGetDouble(out var yv)
                                ? yv : (_modelScreenRect.Top + _modelScreenRect.Height * (zone == "head" ? 0.16 : (zone == "lower" ? 0.72 : 0.42)));
                            if (WebView.CoreWebView2 != null)
                                await WebView.CoreWebView2.ExecuteScriptAsync($"if(window.__onPoke) window.__onPoke({JsonSerializer.Serialize(zone)}, {x:F1}, {y:F1});");
                            return new { action, zone };
                        }
                        case "gaze":
                        {
                            bool auto = msg.TryGetProperty("auto", out var autoEl) && autoEl.ValueKind == JsonValueKind.True;
                            if (auto)
                            {
                                _gazeOverrideUntil = DateTime.MinValue;
                                return new { action, auto = true };
                            }
                            double gx = msg.TryGetProperty("x", out var gxEl) && gxEl.TryGetDouble(out var gxv) ? Math.Clamp(gxv, -1, 1) : 0;
                            double gy = msg.TryGetProperty("y", out var gyEl) && gyEl.TryGetDouble(out var gyv) ? Math.Clamp(gyv, -1, 1) : 0;
                            double holdSec = msg.TryGetProperty("duration", out var dEl) && dEl.TryGetDouble(out var dv) ? Math.Clamp(dv, 0.2, 60) : 3.0;
                            _gazeOverrideUntil = DateTime.UtcNow.AddSeconds(holdSec);
                            if (WebView.CoreWebView2 != null)
                                await WebView.CoreWebView2.ExecuteScriptAsync($"if(window.__l2dMgr) window.__l2dMgr.onDrag({gx:F3}, {gy:F3});");
                            return new { action, x = gx, y = gy, duration = holdSec };
                        }
                        case "transform":
                        {
                            if (msg.TryGetProperty("reset", out var rEl) && rEl.ValueKind == JsonValueKind.True)
                            {
                                await UpdateModelTransformAsync(Config.RenderMode == "vrm" ? 1.0 : 1.15, 0, 0);
                                return new { action, reset = true };
                            }
                            var cur = GetActiveLayout();
                            double sc = msg.TryGetProperty("scale", out var sEl) && sEl.TryGetDouble(out var sv) ? Math.Clamp(sv, 0.35, 3.5) : cur.ModelScale;
                            double ox = msg.TryGetProperty("x", out var oxEl) && oxEl.TryGetDouble(out var oxv) ? oxv : cur.OffsetX;
                            double oy = msg.TryGetProperty("y", out var oyEl) && oyEl.TryGetDouble(out var oyv) ? oyv : cur.OffsetY;
                            await UpdateModelTransformAsync(sc, ox, oy);
                            return new { action, scale = sc, x = ox, y = oy };
                        }
                        case "set_mode":
                        {
                            var mode = msg.TryGetProperty("mode", out var mEl) ? (mEl.GetString() ?? Config.RenderMode) : Config.RenderMode;
                            var modelPath = msg.TryGetProperty("model", out var mpEl) ? (mpEl.GetString() ?? "") : "";
                            SetRenderMode(mode, modelPath);
                            _wsServer?.BroadcastEvent("event.state_changed", BuildProtocolState());
                            return new { action, mode = Config.RenderMode };
                        }
                        case "set_options":
                        {
                            bool ct = msg.TryGetProperty("click_through", out var ctEl) && ctEl.ValueKind is JsonValueKind.True or JsonValueKind.False
                                ? ctEl.GetBoolean() : Config.ClickThrough;
                            bool tm = msg.TryGetProperty("topmost", out var tmEl) && tmEl.ValueKind is JsonValueKind.True or JsonValueKind.False
                                ? tmEl.GetBoolean() : Config.Topmost;
                            bool gz = msg.TryGetProperty("gaze_enabled", out var gzEl) && gzEl.ValueKind is JsonValueKind.True or JsonValueKind.False
                                ? gzEl.GetBoolean() : Config.GazeEnabled;
                            SetOptions(ct, tm, gz);
                            _wsServer?.BroadcastEvent("event.state_changed", BuildProtocolState());
                            return new { action, click_through = ct, topmost = tm, gaze_enabled = gz };
                        }
                        case "edit_mode":
                        {
                            bool targetEdit = msg.TryGetProperty("enabled", out var eEl) && eEl.ValueKind is JsonValueKind.True or JsonValueKind.False
                                ? eEl.GetBoolean() : !IsEditMode;
                            if (targetEdit != IsEditMode) await ToggleEditModeAsync();
                            return new { action, edit_mode = IsEditMode };
                        }
                        case "chat":
                        {
                            var text = msg.TryGetProperty("text", out var tEl) ? (tEl.GetString() ?? "") : "";
                            if (!string.IsNullOrWhiteSpace(text))
                                await SendTextToVtuberAsync(text);
                            return new { action, sent = !string.IsNullOrWhiteSpace(text) };
                        }
                        case "reload":
                        {
                            ReloadWebView();
                            return new { action, reloaded = true };
                        }
                        case "screenshot":
                        {
                            var mon = msg.TryGetProperty("monitor", out var monEl) ? (monEl.GetString() ?? "primary") : "primary";
                            int maxW = msg.TryGetProperty("max_width", out var mwEl) && mwEl.TryGetInt32(out var mwv) ? Math.Clamp(mwv, 320, 2560) : 1280;
                            long qual = msg.TryGetProperty("quality", out var qEl) && qEl.TryGetInt64(out var qv) ? Math.Clamp(qv, 40, 95) : 78;
                            return CaptureScreenBase64(mon, maxW, qual);
                        }
                        case "outfit":
                        {
                            if (msg.TryGetProperty("reset", out var rsEl) && rsEl.ValueKind == JsonValueKind.True)
                            {
                                await ResetVrmOutfitAsync();
                                return new { action, reset = true };
                            }
                            if (msg.TryGetProperty("outfit_glb", out var ogEl) && ogEl.ValueKind == JsonValueKind.String)
                            {
                                await SetVrmOutfitGlbAsync(ogEl.GetString() ?? "");
                            }
                            if (msg.TryGetProperty("chest_preset", out var cpEl) && cpEl.ValueKind == JsonValueKind.String)
                            {
                                await SetVrmChestPresetAsync(cpEl.GetString() ?? "normal");
                            }
                            if (msg.TryGetProperty("mesh", out var meEl) && meEl.ValueKind == JsonValueKind.String)
                            {
                                var mName = meEl.GetString() ?? "";
                                bool vis = !msg.TryGetProperty("visible", out var vEl) || vEl.ValueKind != JsonValueKind.False;
                                if (!string.IsNullOrWhiteSpace(mName))
                                    await SetVrmMeshVisibleAsync(mName, vis);
                            }
                            if (msg.TryGetProperty("morphs", out var moEl) && moEl.ValueKind == JsonValueKind.Object)
                            {
                                foreach (var prop in moEl.EnumerateObject())
                                {
                                    if (prop.Value.TryGetDouble(out var mv))
                                        await SetVrmMorphAsync(prop.Name, mv);
                                }
                            }
                            var st = GetActiveVrmOutfit();
                            return new { action, chest_preset = st.ChestPreset, hidden = st.HiddenMeshes, morphs = st.Morphs };
                        }
                        default:
                            throw new ArgumentException($"Unknown command action: '{action}'");
                    }
                }

                default:
                    throw new ArgumentException($"Unknown message type: '{type}'");
            }
        });
    }

    private object CaptureScreenBase64(string monitor, int maxWidth, long quality)
    {
        var monKey = (monitor ?? "primary").Trim().ToLowerInvariant();
        System.Drawing.Rectangle bounds;
        string label;

        if (monKey == "all")
        {
            bounds = WinForms.SystemInformation.VirtualScreen;
            label = "all";
        }
        else if (monKey == "pet")
        {
            var s = FindTargetMonitor() ?? WinForms.Screen.PrimaryScreen!;
            bounds = s.Bounds;
            label = s.DeviceName.Replace(@"\\.\", "");
        }
        else if (int.TryParse(monKey, out int idx) && idx >= 0 && idx < WinForms.Screen.AllScreens.Length)
        {
            var s = WinForms.Screen.AllScreens[idx];
            bounds = s.Bounds;
            label = s.DeviceName.Replace(@"\\.\", "");
        }
        else
        {
            var s = WinForms.Screen.PrimaryScreen ?? WinForms.Screen.AllScreens[0];
            bounds = s.Bounds;
            label = s.DeviceName.Replace(@"\\.\", "");
        }

        using var rawBmp = new Bitmap(bounds.Width, bounds.Height, System.Drawing.Imaging.PixelFormat.Format24bppRgb);
        using (var g = Graphics.FromImage(rawBmp))
        {
            g.CopyFromScreen(bounds.X, bounds.Y, 0, 0, bounds.Size, CopyPixelOperation.SourceCopy);
        }

        int outW = bounds.Width;
        int outH = bounds.Height;
        Bitmap targetBmp = rawBmp;
        Bitmap? resizedBmp = null;
        if (outW > maxWidth)
        {
            double scale = (double)maxWidth / outW;
            outW = maxWidth;
            outH = Math.Max(1, (int)Math.Round(bounds.Height * scale));
            resizedBmp = new Bitmap(outW, outH, System.Drawing.Imaging.PixelFormat.Format24bppRgb);
            using var gr = Graphics.FromImage(resizedBmp);
            gr.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
            gr.DrawImage(rawBmp, 0, 0, outW, outH);
            targetBmp = resizedBmp;
        }

        try
        {
            using var ms = new MemoryStream();
            var jpgCodec = System.Drawing.Imaging.ImageCodecInfo.GetImageEncoders()
                .FirstOrDefault(c => c.FormatID == System.Drawing.Imaging.ImageFormat.Jpeg.Guid);
            if (jpgCodec != null)
            {
                using var encParams = new System.Drawing.Imaging.EncoderParameters(1);
                encParams.Param[0] = new System.Drawing.Imaging.EncoderParameter(System.Drawing.Imaging.Encoder.Quality, quality);
                targetBmp.Save(ms, jpgCodec, encParams);
            }
            else
            {
                targetBmp.Save(ms, System.Drawing.Imaging.ImageFormat.Jpeg);
            }
            var b64 = Convert.ToBase64String(ms.ToArray());
            return new
            {
                image_base64 = b64,
                mime_type = "image/jpeg",
                width = outW,
                height = outH,
                monitor = label
            };
        }
        finally
        {
            resizedBmp?.Dispose();
        }
    }
}
