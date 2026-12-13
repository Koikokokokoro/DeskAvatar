using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media.Animation;
using WinForms = System.Windows.Forms;

namespace DeskAvatar;

public partial class SettingsWindow : Window
{
    private readonly MainWindow _owner;
    private readonly System.Windows.Media.MediaPlayer _previewPlayer = new();
    private bool _initializing = true;
    private bool _allowImmediateClose = false;
    private bool _closingAnimStarted = false;
    private string _cleanConfigJson = "";
    private string _cleanFormSig = "";
    private bool _isDirty = false;

    private static readonly string[] DefaultEdgeVoices =
    {
        "zh-CN-XiaoyiNeural",
        "zh-TW-HsiaoChenNeural",
        "zh-TW-HsiaoYuNeural",
        "zh-CN-XiaoxiaoNeural",
        "zh-CN-YunxiNeural",
        "zh-CN-YunjianNeural",
        "zh-CN-liaoning-XiaobeiNeural",
        "ja-JP-NanamiNeural",
        "en-US-JennyNeural"
    };

    private sealed class MonitorOption
    {
        public string DeviceName { get; init; } = "";
        public string DisplayLabel { get; init; } = "";
        public override string ToString() => DisplayLabel;
    }

    private sealed class VrmModelOption
    {
        public string FullPath { get; init; } = "";
        public string DisplayName { get; init; } = "";
        public override string ToString() => DisplayName;
    }

    public SettingsWindow(MainWindow owner)
    {
        InitializeComponent();
        _owner = owner;
        _owner.VrmPartsUpdated += OnOwnerVrmPartsUpdated;
        _owner.Plugins.PluginsReloaded += OnOwnerPluginsReloaded;
        Closed += (_, _) =>
        {
            _owner.VrmPartsUpdated -= OnOwnerVrmPartsUpdated;
            _owner.Plugins.PluginsReloaded -= OnOwnerPluginsReloaded;
        };
        SyncFromOwner();
        _initializing = false;
        CaptureCleanBaseline();

        Loaded += (_, _) =>
        {
            PlayOpenAnimation();
            MoveNavIndicatorToActive(animate: false);
        };
        Closing += OnSettingsWindowClosing;

        // Global dirty-state watcher on editable controls inside RootShell
        RootShell.AddHandler(System.Windows.Controls.Primitives.TextBoxBase.TextChangedEvent, new TextChangedEventHandler(OnAnyInputChanged));
        RootShell.AddHandler(Selector.SelectionChangedEvent, new SelectionChangedEventHandler(OnAnyInputChanged));
        RootShell.AddHandler(ToggleButton.CheckedEvent, new RoutedEventHandler(OnAnyInputChanged));
        RootShell.AddHandler(ToggleButton.UncheckedEvent, new RoutedEventHandler(OnAnyInputChanged));
        RootShell.AddHandler(RangeBase.ValueChangedEvent, new RoutedPropertyChangedEventHandler<double>(OnAnyInputChanged));
    }

    private void PlayOpenAnimation()
    {
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        var dur = TimeSpan.FromMilliseconds(260);
        RootShell.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, dur) { EasingFunction = ease });
        RootScale.BeginAnimation(System.Windows.Media.ScaleTransform.ScaleXProperty, new DoubleAnimation(0.95, 1.0, dur) { EasingFunction = ease });
        RootScale.BeginAnimation(System.Windows.Media.ScaleTransform.ScaleYProperty, new DoubleAnimation(0.95, 1.0, dur) { EasingFunction = ease });
    }

    private void OnSettingsWindowClosing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (_allowImmediateClose) return;
        e.Cancel = true;
        if (_closingAnimStarted) return;
        _closingAnimStarted = true;

        var ease = new CubicEase { EasingMode = EasingMode.EaseIn };
        var dur = TimeSpan.FromMilliseconds(190);
        var fade = new DoubleAnimation(RootShell.Opacity, 0, dur) { EasingFunction = ease };
        fade.Completed += (_, _) =>
        {
            _allowImmediateClose = true;
            Close();
        };
        RootShell.BeginAnimation(OpacityProperty, fade);
        RootScale.BeginAnimation(System.Windows.Media.ScaleTransform.ScaleXProperty, new DoubleAnimation(1.0, 0.95, dur) { EasingFunction = ease });
        RootScale.BeginAnimation(System.Windows.Media.ScaleTransform.ScaleYProperty, new DoubleAnimation(1.0, 0.95, dur) { EasingFunction = ease });
    }

    private string ComputeFormSignature()
    {
        try
        {
            var cfgJson = JsonSerializer.Serialize(_owner.Config);
            var form = new
            {
                ttsEng = (TtsEngineCombo?.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "",
                edgeVoice = EdgeVoiceCombo?.Text?.Trim() ?? "",
                edgePitch = (int)Math.Round(EdgePitchSlider?.Value ?? 0),
                sherpaDir = SherpaModelDirBox?.Text?.Trim() ?? "",
                sherpaSid = SherpaSidBox?.Text?.Trim() ?? "",
                sherpaSpd = SherpaSpeedBox?.Text?.Trim() ?? "",
                ttsUrl = TtsUrlBox?.Text?.Trim() ?? "",
                ttsKey = TtsKeyBox?.Text?.Trim() ?? "",
                ttsModel = TtsModelBox?.Text?.Trim() ?? "",
                ttsVoice = TtsVoiceBox?.Text?.Trim() ?? "",
                ttsTrans = TtsTranslateCheck?.IsChecked == true,
                ttsTransLang = (TtsTranslateLangCombo?.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "",
                ttsTransApi = TtsTranslateApiCombo?.SelectedIndex ?? 0,
                llmName = ProfileNameBox?.Text?.Trim() ?? "",
                llmUrl = BaseUrlBox?.Text?.Trim() ?? "",
                llmKey = ApiKeyBox?.Text?.Trim() ?? "",
                llmModel = ModelCombo?.Text?.Trim() ?? "",
                idleMin = IdleMinBox?.Text?.Trim() ?? "",
                idleMax = IdleMaxBox?.Text?.Trim() ?? ""
            };
            return cfgJson + "|" + JsonSerializer.Serialize(form);
        }
        catch
        {
            return "";
        }
    }

    private void CaptureCleanBaseline()
    {
        try { _cleanConfigJson = JsonSerializer.Serialize(_owner.Config); } catch { _cleanConfigJson = ""; }
        _cleanFormSig = ComputeFormSignature();
        SetDirtyVisual(false);
    }

    private void OnAnyInputChanged(object sender, RoutedEventArgs e)
    {
        if (_initializing) return;
        if (e.OriginalSource is System.Windows.Controls.RadioButton rb &&
            (rb == NavDisplay || rb == NavCharacter || rb == NavTts || rb == NavApi || rb == NavPlugins))
            return;
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background, new Action(() =>
        {
            if (_initializing) return;
            bool dirty = !string.Equals(ComputeFormSignature(), _cleanFormSig, StringComparison.Ordinal);
            SetDirtyVisual(dirty);
        }));
    }

    private void SetDirtyVisual(bool dirty)
    {
        if (DirtyActionsPanel == null) return;
        if (_isDirty == dirty && (dirty ? DirtyActionsPanel.Visibility == Visibility.Visible : DirtyActionsPanel.Visibility == Visibility.Collapsed))
            return;
        _isDirty = dirty;
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        if (dirty)
        {
            DirtyActionsPanel.Visibility = Visibility.Visible;
            DirtyActionsPanel.BeginAnimation(OpacityProperty, new DoubleAnimation(DirtyActionsPanel.Opacity, 1.0, TimeSpan.FromMilliseconds(220)) { EasingFunction = ease });
            if (SaveStatusText != null)
                SaveStatusText.Text = "● 检测到未保存的更改";
        }
        else
        {
            var fadeOut = new DoubleAnimation(DirtyActionsPanel.Opacity, 0.0, TimeSpan.FromMilliseconds(180)) { EasingFunction = ease };
            fadeOut.Completed += (_, _) =>
            {
                if (!_isDirty) DirtyActionsPanel.Visibility = Visibility.Collapsed;
            };
            DirtyActionsPanel.BeginAnimation(OpacityProperty, fadeOut);
        }
    }

    private async void CancelChanges_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(_cleanConfigJson)) return;
        try
        {
            var restored = JsonSerializer.Deserialize<PetConfig>(_cleanConfigJson);
            if (restored != null)
            {
                _owner.RestoreConfigFromSnapshot(restored);
                _initializing = true;
                SyncFromOwner();
                _initializing = false;
                await _owner.ApplyVrmLightingAsync();
                await _owner.ApplyIdleBreakIntervalAsync();
                CaptureCleanBaseline();
                SaveStatusText.Text = "↩ 已取消更改并恢复到上次保存状态";
            }
        }
        catch (Exception ex)
        {
            SaveStatusText.Text = $"⚠️ 取消更改失败：{ex.Message}";
        }
    }

    private void OnOwnerPluginsReloaded()
    {
        Dispatcher.Invoke(() =>
        {
            RefreshPluginsList();
            var cmdCount = _owner.Plugins.GetActiveCommands().Count;
            SaveStatusText.Text = $"🔄 已自动热重载 {_owner.Plugins.Plugins.Count} 个插件（{cmdCount} 条斜杠指令）";
        });
    }

    private void OnOwnerVrmPartsUpdated()
    {
        Dispatcher.Invoke(() =>
        {
            var prev = _initializing;
            _initializing = true;
            RefreshVrmOutfitPanel();
            _initializing = prev;
        });
    }

    public void SyncFromOwner()
    {
        _initializing = true;
        var cfg = _owner.Config;

        // 1. Monitors
        MonitorCombo.Items.Clear();
        int selMon = -1;
        var screens = WinForms.Screen.AllScreens;
        for (int i = 0; i < screens.Length; i++)
        {
            var s = screens[i];
            var shortName = s.DeviceName.Replace(@"\\.\", "");
            var tag = s.Primary ? "主屏" : (s.Bounds.Height > s.Bounds.Width ? "竖屏副屏" : "副屏");
            MonitorCombo.Items.Add(new MonitorOption
            {
                DeviceName = s.DeviceName,
                DisplayLabel = $"{shortName} — {s.Bounds.Width}×{s.Bounds.Height} ({tag})"
            });
            if (string.Equals(s.DeviceName, cfg.TargetDeviceName, StringComparison.OrdinalIgnoreCase))
                selMon = i;
        }
        if (selMon >= 0) MonitorCombo.SelectedIndex = selMon;

        // 2. Microphones
        MicDeviceCombo.Items.Clear();
        var mics = VtuberConfigHelper.GetMicrophones();
        int selMic = 0;
        for (int i = 0; i < mics.Count; i++)
        {
            MicDeviceCombo.Items.Add(mics[i]);
            if (string.Equals(mics[i], cfg.SelectedMic, StringComparison.OrdinalIgnoreCase))
                selMic = i;
        }
        MicDeviceCombo.SelectedIndex = selMic;

        // 3. Toggles
        ClickThroughCheck.IsChecked = cfg.ClickThrough;
        TopmostCheck.IsChecked = cfg.Topmost;
        GazeCheck.IsChecked = cfg.GazeEnabled;

        // Chat hotkey options
        var hkPos = string.Equals(cfg.HotkeyChatPosition, "saved", StringComparison.OrdinalIgnoreCase) ? "saved" : "cursor";
        foreach (ComboBoxItem item in HotkeyPosCombo.Items)
        {
            if (string.Equals(item.Tag?.ToString(), hkPos, StringComparison.OrdinalIgnoreCase))
            {
                HotkeyPosCombo.SelectedItem = item;
                break;
            }
        }
        if (HotkeyPosCombo.SelectedItem == null) HotkeyPosCombo.SelectedIndex = 0;
        HotkeySingleUseCheck.IsChecked = cfg.HotkeyChatSingleUse;
        HotkeyRespawnCheck.IsChecked = cfg.HotkeyChatRespawnOnRepeat;
        MicToggleBtn.Content = _owner.IsMicActive ? "🎤 麦克风收音中" : "🔇 麦克风已禁麦";
        if (_owner.IsMicActive)
        {
            MicToggleBtn.Background = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0x16, 0xA3, 0x4A));
            MicToggleBtn.Foreground = System.Windows.Media.Brushes.White;
        }
        else
        {
            MicToggleBtn.ClearValue(BackgroundProperty);
            MicToggleBtn.ClearValue(ForegroundProperty);
        }

        // Theme sync
        var themeKey = string.IsNullOrWhiteSpace(cfg.SettingsTheme) ? "cream" : cfg.SettingsTheme;
        ApplyTheme(themeKey, save: false);

        // 4. LLM Profiles
        RefreshProfileCombo();

        // 5. Render Mode, Live2D, VRM & TTS (100% native pet_config.json)
        foreach (ComboBoxItem item in RenderModeCombo.Items)
        {
            if (string.Equals(item.Tag?.ToString(), cfg.RenderMode, StringComparison.OrdinalIgnoreCase))
            {
                RenderModeCombo.SelectedItem = item;
                break;
            }
        }
        if (RenderModeCombo.SelectedItem == null) RenderModeCombo.SelectedIndex = 0;

        RefreshLive2DScanDirsAndModels();
        RefreshVrmScanDirsAndModels();
        RefreshVrmOutfitPanel();
        UpdateRenderModePanelVisibility();

        foreach (ComboBoxItem item in TtsEngineCombo.Items)
        {
            if (string.Equals(item.Tag?.ToString(), cfg.TtsEngine, StringComparison.OrdinalIgnoreCase))
            {
                TtsEngineCombo.SelectedItem = item;
                break;
            }
        }
        if (TtsEngineCombo.SelectedItem == null) TtsEngineCombo.SelectedIndex = 0;

        EdgeVoiceCombo.Items.Clear();
        foreach (var v in DefaultEdgeVoices) EdgeVoiceCombo.Items.Add(v);
        EdgeVoiceCombo.Text = string.IsNullOrWhiteSpace(cfg.EdgeVoice) ? "zh-CN-XiaoyiNeural" : cfg.EdgeVoice;
        EdgePitchSlider.Value = Math.Clamp(cfg.EdgePitchHz, -20, 45);
        EdgePitchVal.Text = cfg.EdgePitchHz >= 0 ? $"+{cfg.EdgePitchHz}Hz" : $"{cfg.EdgePitchHz}Hz";

        SherpaModelDirBox.Text = string.IsNullOrWhiteSpace(cfg.SherpaTtsModelDir) ? @"runtime\sherpa_tts\vits-zh-hf-fanchen-C" : cfg.SherpaTtsModelDir;
        SherpaSidBox.Text = cfg.SherpaTtsSpeakerId.ToString();
        SherpaSpeedBox.Text = cfg.SherpaTtsSpeed.ToString("F2", System.Globalization.CultureInfo.InvariantCulture);

        TtsUrlBox.Text = cfg.OpenAiTtsUrl;
        TtsKeyBox.Text = cfg.OpenAiTtsKey;
        TtsModelBox.Text = cfg.OpenAiTtsModel;
        TtsVoiceBox.Text = cfg.OpenAiTtsVoice;
        UpdateTtsPanelVisibility();

        TtsTranslateCheck.IsChecked = cfg.TtsTranslateEnabled;
        foreach (ComboBoxItem item in TtsTranslateLangCombo.Items)
        {
            if (string.Equals(item.Tag?.ToString(), cfg.TtsTranslateLang, StringComparison.OrdinalIgnoreCase))
            {
                TtsTranslateLangCombo.SelectedItem = item;
                break;
            }
        }
        if (TtsTranslateLangCombo.SelectedItem == null) TtsTranslateLangCombo.SelectedIndex = 0;
        RefreshTtsTranslateApiCombo(cfg.TtsTranslateProfileIndex);
        UpdateTtsTranslateVisibility();

        WsEndpointBox.Text = _owner.WsEndpointUrl;
        WsStatusBadge.Text = _owner.WsRunning ? $"● 运行中 ({_owner.WsClientCount} 连接)" : "● 未启动";

        var backendMode = string.Equals(cfg.ChatBackendMode, "local_llm", StringComparison.OrdinalIgnoreCase) ? "local_llm" : "ws_brain";
        foreach (ComboBoxItem item in ChatBackendModeCombo.Items)
        {
            if (string.Equals(item.Tag?.ToString(), backendMode, StringComparison.OrdinalIgnoreCase))
            {
                ChatBackendModeCombo.SelectedItem = item;
                break;
            }
        }
        if (ChatBackendModeCombo.SelectedItem == null) ChatBackendModeCombo.SelectedIndex = 0;
        UpdateChatBackendPanelVisibility();

        // Wake word sync
        WakeWordCheck.IsChecked = cfg.WakeWordEnabled;
        WakeKeywordsBox.Text = string.IsNullOrWhiteSpace(cfg.WakeKeywords) ? "心奈,日和,小奈" : cfg.WakeKeywords;
        int sensIdx = cfg.WakeThreshold <= 0.013 ? 0 : (cfg.WakeThreshold >= 0.025 ? 2 : 1);
        WakeSensitivityCombo.SelectedIndex = sensIdx;
        UpdateWakeWordStatus(_owner.WakeWordStatus);
        RefreshPluginsList();

        _initializing = false;
    }

    private void RefreshProfileCombo()
    {
        var cfg = _owner.Config;
        if (cfg.LlmProfiles.Count == 0)
            cfg.LlmProfiles.Add(new LlmProfile());
        if (cfg.ActiveProfileIndex < 0 || cfg.ActiveProfileIndex >= cfg.LlmProfiles.Count)
            cfg.ActiveProfileIndex = 0;

        ProfileCombo.Items.Clear();
        foreach (var p in cfg.LlmProfiles) ProfileCombo.Items.Add(p);
        ProfileCombo.SelectedIndex = cfg.ActiveProfileIndex;
        LoadSelectedProfileToFields();
    }

    private void LoadSelectedProfileToFields()
    {
        var idx = ProfileCombo.SelectedIndex;
        if (idx < 0 || idx >= _owner.Config.LlmProfiles.Count) return;
        var p = _owner.Config.LlmProfiles[idx];
        ProfileNameBox.Text = p.Name;
        BaseUrlBox.Text = p.BaseUrl;
        ApiKeyBox.Text = p.ApiKey;
        ModelCombo.Text = p.Model;
    }

    private void SaveFieldsToCurrentProfile()
    {
        var idx = _owner.Config.ActiveProfileIndex;
        if (idx < 0 || idx >= _owner.Config.LlmProfiles.Count) return;
        var p = _owner.Config.LlmProfiles[idx];
        p.Name = string.IsNullOrWhiteSpace(ProfileNameBox.Text) ? "自定义线路" : ProfileNameBox.Text.Trim();
        p.BaseUrl = BaseUrlBox.Text.Trim();
        p.ApiKey = ApiKeyBox.Text.Trim();
        p.Model = ModelCombo.Text.Trim();
    }

    private void ProfileCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_initializing || ProfileCombo.SelectedIndex < 0) return;
        SaveFieldsToCurrentProfile();
        _owner.Config.ActiveProfileIndex = ProfileCombo.SelectedIndex;
        LoadSelectedProfileToFields();
    }

    private void AddProfile_Click(object sender, RoutedEventArgs e)
    {
        SaveFieldsToCurrentProfile();
        _owner.Config.LlmProfiles.Add(new LlmProfile
        {
            Name = $"新线路 {_owner.Config.LlmProfiles.Count + 1}",
            BaseUrl = "https://api.openai.com/v1",
            ApiKey = "",
            Model = "gpt-4o-mini"
        });
        _owner.Config.ActiveProfileIndex = _owner.Config.LlmProfiles.Count - 1;
        _initializing = true;
        RefreshProfileCombo();
        _initializing = false;
    }

    private void DelProfile_Click(object sender, RoutedEventArgs e)
    {
        if (_owner.Config.LlmProfiles.Count <= 1) return;
        int idx = _owner.Config.ActiveProfileIndex;
        _owner.Config.LlmProfiles.RemoveAt(idx);
        _owner.Config.ActiveProfileIndex = Math.Max(0, idx - 1);
        _initializing = true;
        RefreshProfileCombo();
        _initializing = false;
    }

    private async void FetchModels_Click(object sender, RoutedEventArgs e)
    {
        FetchModelsBtn.IsEnabled = false;
        FetchModelsBtn.Content = "拉取中...";
        var models = await VtuberConfigHelper.FetchModelsAsync(BaseUrlBox.Text.Trim(), ApiKeyBox.Text.Trim());
        if (models.Count > 0)
        {
            var cur = ModelCombo.Text;
            ModelCombo.Items.Clear();
            foreach (var m in models) ModelCombo.Items.Add(m);
            ModelCombo.Text = models.Contains(cur) ? cur : models[0];
            SaveStatusText.Text = $"✅ 已拉取 {models.Count} 个模型";
        }
        else
        {
            SaveStatusText.Text = "⚠️ 拉取失败，请检查 Base URL 和 Key";
        }
        FetchModelsBtn.Content = "🔍 拉取模型";
        FetchModelsBtn.IsEnabled = true;
    }

    private void UpdateRenderModePanelVisibility()
    {
        var mode = (RenderModeCombo.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "live2d";
        L2DModelPanel.Visibility = mode == "live2d" ? Visibility.Visible : Visibility.Collapsed;
        VrmModelPanel.Visibility = mode == "vrm" ? Visibility.Visible : Visibility.Collapsed;
    }

    private void RefreshLive2DScanDirsAndModels()
    {
        var cfg = _owner.Config;
        if (cfg.Live2DScanDirs.Count == 0) cfg.Live2DScanDirs.Add(VtuberConfigHelper.DefaultLive2DModelsDir);

        L2DScanDirsList.Items.Clear();
        foreach (var d in cfg.Live2DScanDirs) L2DScanDirsList.Items.Add(d);

        L2DModelCombo.Items.Clear();
        var files = VtuberConfigHelper.ScanLive2DModels(cfg.Live2DScanDirs);
        int selIdx = -1;
        for (int i = 0; i < files.Count; i++)
        {
            var f = files[i];
            L2DModelCombo.Items.Add(new VrmModelOption
            {
                FullPath = f,
                DisplayName = System.IO.Path.GetFileName(f).Replace(".model3.json", "", StringComparison.OrdinalIgnoreCase)
            });
            if (string.Equals(f, cfg.Live2DModelPath, StringComparison.OrdinalIgnoreCase))
                selIdx = i;
        }
        if (selIdx >= 0) L2DModelCombo.SelectedIndex = selIdx;
        else if (L2DModelCombo.Items.Count > 0) L2DModelCombo.SelectedIndex = 0;
    }

    private void L2DModelCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_initializing) return;
        if (L2DModelCombo.SelectedItem is VrmModelOption opt)
        {
            _owner.SetRenderMode("live2d", opt.FullPath);
            SaveStatusText.Text = $"✅ 已切换 Live2D 模型：{opt.DisplayName}";
        }
    }

    private void AddL2DScanDir_Click(object sender, RoutedEventArgs e)
    {
        using var dlg = new WinForms.FolderBrowserDialog { Description = "选择包含 Live2D (*.model3.json) 模型的目录" };
        if (dlg.ShowDialog() == WinForms.DialogResult.OK && !string.IsNullOrWhiteSpace(dlg.SelectedPath))
        {
            var dir = dlg.SelectedPath.Trim();
            if (!_owner.Config.Live2DScanDirs.Any(x => string.Equals(x, dir, StringComparison.OrdinalIgnoreCase)))
            {
                _owner.Config.Live2DScanDirs.Add(dir);
                _owner.SaveConfigPublic();
                _initializing = true;
                RefreshLive2DScanDirsAndModels();
                _initializing = false;
                SaveStatusText.Text = $"✅ 已添加 Live2D 目录：{dir}";
            }
        }
    }

    private void RemoveL2DScanDir_Click(object sender, RoutedEventArgs e)
    {
        if (L2DScanDirsList.SelectedItem is not string dir) return;
        _owner.Config.Live2DScanDirs.RemoveAll(x => string.Equals(x, dir, StringComparison.OrdinalIgnoreCase));
        _owner.SaveConfigPublic();
        _initializing = true;
        RefreshLive2DScanDirsAndModels();
        _initializing = false;
        SaveStatusText.Text = "🗑️ 已移除 Live2D 目录";
    }

    private void RefreshVrmScanDirsAndModels()
    {
        var cfg = _owner.Config;
        if (cfg.VrmScanDirs.Count == 0) cfg.VrmScanDirs.Add(@"E:\models");

        VrmScanDirsList.Items.Clear();
        foreach (var d in cfg.VrmScanDirs) VrmScanDirsList.Items.Add(d);

        VrmModelCombo.Items.Clear();
        var files = VtuberConfigHelper.ScanVrmModels(cfg.VrmScanDirs);
        int selIdx = -1;
        for (int i = 0; i < files.Count; i++)
        {
            var f = files[i];
            VrmModelCombo.Items.Add(new VrmModelOption
            {
                FullPath = f,
                DisplayName = System.IO.Path.GetFileName(f)
            });
            if (string.Equals(f, cfg.VrmModelPath, StringComparison.OrdinalIgnoreCase))
                selIdx = i;
        }
        if (selIdx >= 0) VrmModelCombo.SelectedIndex = selIdx;
        else if (VrmModelCombo.Items.Count > 0) VrmModelCombo.SelectedIndex = 0;
    }

    private void RenderModeCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_initializing) return;
        UpdateRenderModePanelVisibility();
        var mode = (RenderModeCombo.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "vrm";
        var modelPath = mode == "vrm"
            ? ((VrmModelCombo.SelectedItem as VrmModelOption)?.FullPath ?? _owner.Config.VrmModelPath)
            : ((L2DModelCombo.SelectedItem as VrmModelOption)?.FullPath ?? _owner.Config.Live2DModelPath);
        _owner.SetRenderMode(mode, modelPath);
        SaveStatusText.Text = mode == "vrm" ? "✅ 已切换到 3D VRM 模式" : "✅ 已切换到 Live2D 模式";
    }

    private void VrmModelCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_initializing) return;
        if (VrmModelCombo.SelectedItem is VrmModelOption opt)
        {
            _owner.SetRenderMode("vrm", opt.FullPath);
            SaveStatusText.Text = $"✅ 已切换模型：{opt.DisplayName}";
        }
    }

    private void AddScanDir_Click(object sender, RoutedEventArgs e)
    {
        using var dlg = new WinForms.FolderBrowserDialog
        {
            Description = "选择包含 .vrm 模型的目录"
        };
        if (dlg.ShowDialog() == WinForms.DialogResult.OK && !string.IsNullOrWhiteSpace(dlg.SelectedPath))
        {
            var dir = dlg.SelectedPath.Trim();
            if (!_owner.Config.VrmScanDirs.Any(x => string.Equals(x, dir, StringComparison.OrdinalIgnoreCase)))
            {
                _owner.Config.VrmScanDirs.Add(dir);
                _owner.SaveConfigPublic();
                _initializing = true;
                RefreshVrmScanDirsAndModels();
        RefreshVrmOutfitPanel();
                _initializing = false;
                SaveStatusText.Text = $"✅ 已添加扫描目录：{dir}";
            }
        }
    }

    private void RemoveScanDir_Click(object sender, RoutedEventArgs e)
    {
        if (VrmScanDirsList.SelectedItem is not string dir) return;
        _owner.Config.VrmScanDirs.RemoveAll(x => string.Equals(x, dir, StringComparison.OrdinalIgnoreCase));
        _owner.SaveConfigPublic();
        _initializing = true;
        RefreshVrmScanDirsAndModels();
        RefreshVrmOutfitPanel();
        _initializing = false;
        SaveStatusText.Text = "🗑️ 已移除扫描目录";
    }

    private void OpenVrmMotionsDir_Click(object sender, RoutedEventArgs e)
    {
        var dir = System.IO.Path.Combine(AppContext.BaseDirectory, "vrm", "motions");
        System.IO.Directory.CreateDirectory(dir);
        System.Diagnostics.Process.Start("explorer.exe", dir);
    }

    private void RefreshVrmOutfitPanel()
    {
        if (VrmOutfitGlbCombo == null) return;

        var outfit = _owner.GetActiveVrmOutfit();
        var modelName = _owner.GetActiveVrmModelName();
        var availableOutfits = _owner.GetAvailableVrmOutfits();

        VrmOutfitGlbCombo.Items.Clear();
        if (availableOutfits.Count == 0)
        {
            VrmOutfitGlbCombo.Items.Add(new ComboBoxItem { Content = $"（无外挂服装，请放入 vrm\\outfits\\{modelName}\\）", Tag = "" });
            VrmOutfitGlbCombo.SelectedIndex = 0;
            VrmOutfitGlbCombo.IsEnabled = false;
            VrmOutfitSummaryText.Text = $"当前模型（{modelName}）暂无外挂服装，可将 .glb 放入 vrm\\outfits\\{modelName}\\";
        }
        else
        {
            VrmOutfitGlbCombo.IsEnabled = true;
            VrmOutfitGlbCombo.Items.Add(new ComboBoxItem { Content = "👗 默认原装服装（模型自带）", Tag = "" });
            int selOutfitIdx = 0;
            for (int i = 0; i < availableOutfits.Count; i++)
            {
                var (rel, label) = availableOutfits[i];
                VrmOutfitGlbCombo.Items.Add(new ComboBoxItem { Content = $"✨ {label}", Tag = rel });
                if (string.Equals(rel, outfit.OutfitGlb, StringComparison.OrdinalIgnoreCase))
                    selOutfitIdx = i + 1;
            }
            VrmOutfitGlbCombo.SelectedIndex = selOutfitIdx;
            VrmOutfitSummaryText.Text = $"当前模型（{modelName}）已发现 {availableOutfits.Count} 套外挂服装包，切换即时生效并自动保存";
        }

        // Chest preset selector: ONLY show presets actually supported by the current outfit!
        var supportedPresets = _owner.CurrentSupportedChestPresets;
        bool showChest = _owner.CurrentVrmHasChestPresets && supportedPresets.Count > 1;
        VrmChestPresetPanel.Visibility = showChest ? Visibility.Visible : Visibility.Collapsed;
        if (showChest)
        {
            var presetLabels = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["normal"] = "通常体型 (Normal · 默认)",
                ["flat"] = "平胸 / 小体型 (FlatChest)",
                ["small"] = "小胸 (Small)",
                ["big"] = "大胸 (Big)",
                ["cow"] = "超丰满 (Cow)"
            };
            VrmChestPresetCombo.Items.Clear();
            var curPreset = (outfit.ChestPreset ?? "normal").Trim().ToLowerInvariant();
            int selPresetIdx = 0;
            for (int i = 0; i < supportedPresets.Count; i++)
            {
                var key = supportedPresets[i].ToLowerInvariant();
                var label = presetLabels.TryGetValue(key, out var cn) ? cn : key;
                VrmChestPresetCombo.Items.Add(new ComboBoxItem { Content = label, Tag = key });
                if (string.Equals(key, curPreset, StringComparison.OrdinalIgnoreCase))
                    selPresetIdx = i;
            }
            VrmChestPresetCombo.SelectedIndex = selPresetIdx;
        }

        // Update VRMA motion category counts summary
        if (VrmMotionsSummaryText != null)
        {
            var motions = _owner.ScanCategorizedVrmMotions();
            int cIdle = motions.Count(m => m.Category == "idle");
            int cTouch = motions.Count(m => m.Category.StartsWith("touch"));
            int cGreet = motions.Count(m => m.Category == "greet");
            int cTalk = motions.Count(m => m.Category == "talk");
            int cSpec = motions.Count(m => m.Category == "special");
            VrmMotionsSummaryText.Text = $"待机(idle) {cIdle} · 戳动(touch*) {cTouch} · 打招呼(greet) {cGreet} · 对话(talk) {cTalk} · 仅指定(special) {cSpec}（special 与未分类动作绝不随机触发）";
        }

        // Sync idle-break interval inputs
        if (IdleMinBox != null && IdleMaxBox != null)
        {
            IdleMinBox.Text = _owner.Config.IdleBreakMinSec.ToString();
            IdleMaxBox.Text = _owner.Config.IdleBreakMaxSec.ToString();
        }

        // Sync lighting sliders
        if (VrmExposureSlider != null)
        {
            VrmExposureSlider.Value = _owner.Config.VrmExposure;
            VrmExposureVal.Text = _owner.Config.VrmExposure.ToString("F2");
            VrmContrastSlider.Value = _owner.Config.VrmContrast;
            VrmContrastVal.Text = _owner.Config.VrmContrast.ToString("F2");
            VrmRimSlider.Value = _owner.Config.VrmRimLight;
            VrmRimVal.Text = _owner.Config.VrmRimLight.ToString("F2");
            VrmShadowLiftSlider.Value = _owner.Config.VrmShadowLift;
            VrmShadowLiftVal.Text = _owner.Config.VrmShadowLift.ToString("F2");
            VrmShadeShiftSlider.Value = _owner.Config.VrmShadeShift;
            VrmShadeShiftVal.Text = _owner.Config.VrmShadeShift.ToString("F2");
        }
    }

    private async void VrmOutfitGlbCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_initializing) return;
        var rel = (VrmOutfitGlbCombo.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "";
        await _owner.SetVrmOutfitGlbAsync(rel);
        SaveStatusText.Text = string.IsNullOrEmpty(rel)
            ? "👗 已切回默认原装服装"
            : $"✨ 已实时换装：{(VrmOutfitGlbCombo.SelectedItem as ComboBoxItem)?.Content}";
    }

    private void OpenVrmOutfitsDir_Click(object sender, RoutedEventArgs e)
    {
        var dir = _owner.GetActiveVrmOutfitsDir();
        System.IO.Directory.CreateDirectory(dir);
        System.Diagnostics.Process.Start("explorer.exe", dir);
    }

    private async void VrmChestPresetCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_initializing) return;
        var preset = (VrmChestPresetCombo.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "normal";
        await _owner.SetVrmChestPresetAsync(preset);
        SaveStatusText.Text = $"👗 已切换体型预设：{preset}";
    }

    private async void ApplyIdleBreakInterval_Click(object sender, RoutedEventArgs e)
    {
        if (!int.TryParse(IdleMinBox.Text.Trim(), out int mn)) mn = 18;
        if (!int.TryParse(IdleMaxBox.Text.Trim(), out int mx)) mx = Math.Max(mn, 35);
        await _owner.SetIdleBreakIntervalAsync(mn, mx);
        IdleMinBox.Text = _owner.Config.IdleBreakMinSec.ToString();
        IdleMaxBox.Text = _owner.Config.IdleBreakMaxSec.ToString();
        SaveStatusText.Text = _owner.Config.IdleBreakMinSec <= 0
            ? "⏸️ 已关闭待机变体随机触发"
            : $"✅ 已更新待机变体随机间隔：{_owner.Config.IdleBreakMinSec} ~ {_owner.Config.IdleBreakMaxSec} 秒";
    }

    private async void VrmLightingSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (VrmExposureVal == null || VrmContrastVal == null || VrmRimVal == null || VrmShadowLiftVal == null || VrmShadeShiftVal == null) return;
        VrmExposureVal.Text = VrmExposureSlider.Value.ToString("F2");
        VrmContrastVal.Text = VrmContrastSlider.Value.ToString("F2");
        VrmRimVal.Text = VrmRimSlider.Value.ToString("F2");
        VrmShadowLiftVal.Text = VrmShadowLiftSlider.Value.ToString("F2");
        VrmShadeShiftVal.Text = VrmShadeShiftSlider.Value.ToString("F2");
        if (_initializing) return;
        await _owner.SetVrmLightingAsync(VrmExposureSlider.Value, VrmContrastSlider.Value, VrmRimSlider.Value, VrmShadowLiftSlider.Value, VrmShadeShiftSlider.Value);
    }

    private async void ResetVrmLighting_Click(object sender, RoutedEventArgs e)
    {
        _initializing = true;
        VrmExposureSlider.Value = 1.00;
        VrmContrastSlider.Value = 1.06;
        VrmRimSlider.Value = 0.75;
        VrmShadowLiftSlider.Value = 0.35;
        VrmShadeShiftSlider.Value = 0.00;
        VrmExposureVal.Text = "1.00";
        VrmContrastVal.Text = "1.06";
        VrmRimVal.Text = "0.75";
        VrmShadowLiftVal.Text = "0.35";
        VrmShadeShiftVal.Text = "0.00";
        _initializing = false;
        await _owner.SetVrmLightingAsync(1.00, 1.06, 0.75, 0.35, 0.00);
        SaveStatusText.Text = "💡 已重置打光与对比度";
    }

    private async void ResetVrmOutfit_Click(object sender, RoutedEventArgs e)
    {
        await _owner.ResetVrmOutfitAsync();
        var prev = _initializing;
        _initializing = true;
        RefreshVrmOutfitPanel();
        _initializing = prev;
        SaveStatusText.Text = "🔄 已恢复默认穿搭与体型";
    }

    private void UpdateTtsPanelVisibility()
    {
        var eng = (TtsEngineCombo.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "edge_tts";
        EdgeTtsPanel.Visibility = eng == "edge_tts" ? Visibility.Visible : Visibility.Collapsed;
        SherpaTtsPanel.Visibility = eng == "sherpa_tts" ? Visibility.Visible : Visibility.Collapsed;
        OpenAiTtsPanel.Visibility = eng == "openai_tts" ? Visibility.Visible : Visibility.Collapsed;
    }

    private void RefreshTtsTranslateApiCombo(int preferredIndex = -1)
    {
        if (TtsTranslateApiCombo == null) return;
        int targetIdx = preferredIndex >= 0 ? preferredIndex : Math.Max(0, TtsTranslateApiCombo.SelectedIndex);
        TtsTranslateApiCombo.Items.Clear();
        var profiles = _owner.Config.LlmProfiles;
        for (int i = 0; i < profiles.Count; i++)
        {
            var p = profiles[i];
            var label = string.IsNullOrWhiteSpace(p.Name) ? $"线路 {i + 1}" : p.Name;
            if (!string.IsNullOrWhiteSpace(p.Model)) label += $" ({p.Model})";
            TtsTranslateApiCombo.Items.Add(new ComboBoxItem { Content = label, Tag = i });
        }
        if (TtsTranslateApiCombo.Items.Count > 0)
            TtsTranslateApiCombo.SelectedIndex = Math.Clamp(targetIdx, 0, TtsTranslateApiCombo.Items.Count - 1);
    }

    private void UpdateTtsTranslateVisibility()
    {
        if (TtsTranslatePanel == null || TtsTranslateCheck == null) return;
        TtsTranslatePanel.Visibility = TtsTranslateCheck.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
    }

    private void TtsTranslateCheck_Changed(object sender, RoutedEventArgs e)
    {
        if (_initializing) return;
        RefreshTtsTranslateApiCombo();
        UpdateTtsTranslateVisibility();
    }

    private void EdgePitchSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (EdgePitchVal == null) return;
        int hz = (int)Math.Round(EdgePitchSlider.Value);
        EdgePitchVal.Text = hz >= 0 ? $"+{hz}Hz" : $"{hz}Hz";
    }

    private void TtsEngineCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_initializing) return;
        UpdateTtsPanelVisibility();
    }

    private async void PreviewTts_Click(object sender, RoutedEventArgs e)
    {
        PreviewTtsBtn.IsEnabled = false;
        PreviewTtsBtn.Content = "⏳ 生成试听中...";
        SaveStatusText.Text = "正在合成试听语音...";

        var eng = (TtsEngineCombo.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "edge_tts";
        int pitchHz = (int)Math.Round(EdgePitchSlider.Value);
        int.TryParse(SherpaSidBox.Text.Trim(), out int sid);
        if (!double.TryParse(SherpaSpeedBox.Text.Trim(), System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out double speed)) speed = 1.0;
        SaveFieldsToCurrentProfile();
        var previewCfg = new PetConfig
        {
            TtsEngine = eng,
            EdgeVoice = EdgeVoiceCombo.Text.Trim(),
            EdgePitchHz = pitchHz,
            OpenAiTtsUrl = TtsUrlBox.Text.Trim(),
            OpenAiTtsKey = TtsKeyBox.Text.Trim(),
            OpenAiTtsModel = TtsModelBox.Text.Trim(),
            OpenAiTtsVoice = TtsVoiceBox.Text.Trim(),
            SherpaTtsModelDir = SherpaModelDirBox.Text.Trim(),
            SherpaTtsSpeakerId = Math.Max(0, sid),
            SherpaTtsSpeed = Math.Clamp(speed, 0.5, 1.8),
            TtsTranslateEnabled = TtsTranslateCheck.IsChecked == true,
            TtsTranslateLang = (TtsTranslateLangCombo.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "ja",
            TtsTranslateProfileIndex = Math.Max(0, TtsTranslateApiCombo.SelectedIndex),
            LlmProfiles = _owner.Config.LlmProfiles
        };
        var (audioFile, err) = await VtuberConfigHelper.GeneratePreviewAudioAsync(previewCfg);

        if (audioFile != null)
        {
            _previewPlayer.Stop();
            _previewPlayer.Open(new Uri(audioFile));
            _previewPlayer.Play();
            SaveStatusText.Text = "🔊 正在播放试听...";
        }
        else
        {
            SaveStatusText.Text = $"⚠️ 试听失败：{err}";
        }

        PreviewTtsBtn.Content = "🔊 试听当前音色";
        PreviewTtsBtn.IsEnabled = true;
    }

    private void ApplyBackend_Click(object sender, RoutedEventArgs e)
    {
        SaveFieldsToCurrentProfile();
        var cfg = _owner.Config;
        cfg.TtsEngine = (TtsEngineCombo.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "edge_tts";
        cfg.EdgeVoice = string.IsNullOrWhiteSpace(EdgeVoiceCombo.Text) ? "zh-CN-XiaoyiNeural" : EdgeVoiceCombo.Text.Trim();
        cfg.EdgePitchHz = (int)Math.Round(EdgePitchSlider.Value);
        cfg.SherpaTtsModelDir = SherpaModelDirBox.Text.Trim();
        cfg.SherpaTtsSpeakerId = int.TryParse(SherpaSidBox.Text.Trim(), out int savedSid) ? Math.Max(0, savedSid) : 0;
        cfg.SherpaTtsSpeed = double.TryParse(SherpaSpeedBox.Text.Trim(), System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out double savedSpd) ? Math.Clamp(savedSpd, 0.5, 1.8) : 1.0;
        cfg.OpenAiTtsUrl = TtsUrlBox.Text.Trim();
        cfg.OpenAiTtsKey = TtsKeyBox.Text.Trim();
        cfg.OpenAiTtsModel = TtsModelBox.Text.Trim();
        cfg.OpenAiTtsVoice = TtsVoiceBox.Text.Trim();
        cfg.TtsTranslateEnabled = TtsTranslateCheck.IsChecked == true;
        cfg.TtsTranslateLang = (TtsTranslateLangCombo.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "ja";
        cfg.TtsTranslateProfileIndex = Math.Max(0, TtsTranslateApiCombo.SelectedIndex);
        RefreshTtsTranslateApiCombo(cfg.TtsTranslateProfileIndex);
        _owner.SaveConfigPublic();
        VtuberConfigHelper.PrewarmPresetVoicesInBackground(cfg);
        CaptureCleanBaseline();
        SaveStatusText.Text = "✅ 更改已保存并即时生效！";
    }

    private void MonitorCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_initializing) return;
        if (MonitorCombo.SelectedItem is MonitorOption opt)
            _owner.SetTargetMonitor(opt.DeviceName);
    }

    private async void MicDeviceCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_initializing) return;
        if (MicDeviceCombo.SelectedItem is string micName)
            await _owner.SetSelectedMicAsync(micName);
    }

    private void Option_Changed(object sender, RoutedEventArgs e)
    {
        if (_initializing) return;
        _owner.SetOptions(
            ClickThroughCheck.IsChecked == true,
            TopmostCheck.IsChecked == true,
            GazeCheck.IsChecked == true
        );
    }

    private void ChatHotkeyOption_Changed(object sender, RoutedEventArgs e)
    {
        if (_initializing) return;
        var pos = (HotkeyPosCombo.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "cursor";
        _owner.SetChatHotkeyOptions(
            pos,
            HotkeySingleUseCheck.IsChecked == true,
            HotkeyRespawnCheck.IsChecked == true
        );
    }

    private async void Mic_Click(object sender, RoutedEventArgs e) => await _owner.ToggleMicAsync();

    private async void ResetTransform_Click(object sender, RoutedEventArgs e)
        => await _owner.UpdateModelTransformAsync(1.15, 0, 0);

    private async void ToggleWebUi_Click(object sender, RoutedEventArgs e)
    {
        await _owner.TogglePurePetModeAsync();
        SyncFromOwner();
    }

    private void Reload_Click(object sender, RoutedEventArgs e) => _owner.ReloadWebView();

    public void UpdateWakeWordStatus(string status)
    {
        if (WakeWordStatusText == null) return;
        WakeWordStatusText.Text = $"● {status}";
        var key = status.StartsWith("监听中") ? "SuccessFg" : (status.StartsWith("错误") || status.StartsWith("缺少") ? "DangerFg" : "TextMuted");
        if (TryFindResource(key) is System.Windows.Media.Brush b)
            WakeWordStatusText.Foreground = b;
    }

    private double GetSelectedWakeThreshold()
    {
        var tag = (WakeSensitivityCombo.SelectedItem as ComboBoxItem)?.Tag?.ToString();
        return double.TryParse(tag, System.Globalization.CultureInfo.InvariantCulture, out var v) ? v : 0.018;
    }

    private void WakeWordToggle_Changed(object sender, RoutedEventArgs e)
    {
        if (_initializing) return;
        _owner.SetWakeWordSettings(WakeWordCheck.IsChecked == true, WakeKeywordsBox.Text, GetSelectedWakeThreshold());
        SaveStatusText.Text = WakeWordCheck.IsChecked == true ? "🎙️ 正在启动离线语音唤醒..." : "🔇 已关闭语音关键词唤醒";
    }

    private void ApplyWakeWord_Click(object sender, RoutedEventArgs e)
    {
        _owner.SetWakeWordSettings(WakeWordCheck.IsChecked == true, WakeKeywordsBox.Text, GetSelectedWakeThreshold());
        SaveStatusText.Text = "✅ 已保存并应用唤醒词设置";
    }

    private void CopyWsEndpoint_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            System.Windows.Clipboard.SetText(WsEndpointBox.Text);
            SaveStatusText.Text = $"📋 已复制协议地址：{WsEndpointBox.Text}";
        }
        catch { }
    }

    private void UpdateChatBackendPanelVisibility()
    {
        var mode = (ChatBackendModeCombo.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "ws_brain";
        WsBrainPanel.Visibility = mode == "ws_brain" ? Visibility.Visible : Visibility.Collapsed;
        LocalLlmConfigPanel.Visibility = mode == "local_llm" ? Visibility.Visible : Visibility.Collapsed;
    }

    private void ChatBackendModeCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_initializing) return;
        UpdateChatBackendPanelVisibility();
        var mode = (ChatBackendModeCombo.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "ws_brain";
        _owner.SetChatBackendMode(mode);
        SaveStatusText.Text = mode == "ws_brain"
            ? "✅ 已切换为 WebSocket 大脑模式（断连不回退）"
            : "✅ 已切换为独立 LLM 模式";
    }

    private void TitleBar_MouseLeftButtonDown(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (e.LeftButton == System.Windows.Input.MouseButtonState.Pressed)
            DragMove();
    }

    private void CloseBtn_Click(object sender, RoutedEventArgs e) => Close();

    private void NavTab_Checked(object sender, RoutedEventArgs e)
    {
        if (PageDisplay == null || PageCharacter == null || PageTts == null || PageApi == null || PagePlugins == null) return;
        PageDisplay.Visibility = NavDisplay.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        PageCharacter.Visibility = NavCharacter.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        PageTts.Visibility = NavTts.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        PageApi.Visibility = NavApi.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        PagePlugins.Visibility = NavPlugins.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;

        MoveNavIndicatorToActive(animate: !_initializing);
        if (!_initializing && ContentHost != null && ContentSlideY != null)
        {
            ContentScroll?.ScrollToTop();
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            var dur = TimeSpan.FromMilliseconds(240);
            ContentHost.BeginAnimation(OpacityProperty, new DoubleAnimation(0.0, 1.0, dur) { EasingFunction = ease });
            ContentSlideY.BeginAnimation(System.Windows.Media.TranslateTransform.YProperty, new DoubleAnimation(12.0, 0.0, dur) { EasingFunction = ease });
        }
    }

    private void MoveNavIndicatorToActive(bool animate)
    {
        if (NavActiveIndicator == null || NavIndicatorY == null || NavGrid == null) return;
        System.Windows.Controls.RadioButton? active =
            NavDisplay?.IsChecked == true ? NavDisplay :
            NavCharacter?.IsChecked == true ? NavCharacter :
            NavTts?.IsChecked == true ? NavTts :
            NavApi?.IsChecked == true ? NavApi :
            NavPlugins?.IsChecked == true ? NavPlugins : null;
        if (active == null || active.ActualHeight <= 0)
        {
            Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, new Action(() => MoveNavIndicatorToActive(false)));
            return;
        }
        var pt = active.TranslatePoint(new System.Windows.Point(0, (active.ActualHeight - NavActiveIndicator.Height) * 0.5), NavGrid);
        NavActiveIndicator.Opacity = 1;
        if (animate)
        {
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            NavIndicatorY.BeginAnimation(System.Windows.Media.TranslateTransform.YProperty,
                new DoubleAnimation(pt.Y, TimeSpan.FromMilliseconds(240)) { EasingFunction = ease });
        }
        else
        {
            NavIndicatorY.BeginAnimation(System.Windows.Media.TranslateTransform.YProperty, null);
            NavIndicatorY.Y = pt.Y;
        }
    }

    private void RefreshPluginsList()
    {
        if (PluginsListPanel == null) return;
        PluginsListPanel.Children.Clear();
        _owner.Plugins.Discover(_owner.Config.DisabledPlugins);

        var startupList = _owner.GetEffectiveStartupCommands();
        RefreshStartupSequencePanel(startupList);

        if (_owner.Plugins.Plugins.Count == 0)
        {
            PluginsListPanel.Children.Add(new TextBlock
            {
                Text = "暂无已安装插件（可将符合 pet-plugin-spec/1.0 的插件放入 plugins\\ 目录）",
                Foreground = (System.Windows.Media.Brush)FindResource("TextMuted"),
                FontSize = 12,
                Margin = new Thickness(4)
            });
            return;
        }

        foreach (var p in _owner.Plugins.Plugins)
        {
            var card = new Border { Style = (Style)FindResource("CardBorder") };
            var stack = new StackPanel();

            var top = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
            var toggle = new System.Windows.Controls.CheckBox
            {
                Style = (Style)FindResource("ToggleSwitchStyle"),
                IsChecked = p.Enabled
            };
            var pluginId = p.Id;
            toggle.Checked += (_, _) =>
            {
                _owner.SetPluginEnabled(pluginId, true);
                RefreshPluginsList();
                SaveStatusText.Text = $"✅ 已启用插件：{p.Name}";
            };
            toggle.Unchecked += (_, _) =>
            {
                _owner.SetPluginEnabled(pluginId, false);
                RefreshPluginsList();
                SaveStatusText.Text = $"🔇 已禁用插件：{p.Name}";
            };
            DockPanel.SetDock(toggle, Dock.Right);

            var runBtn = new System.Windows.Controls.Button
            {
                Content = "▶ 立即运行",
                Style = (Style)FindResource("SuccessBtn"),
                Padding = new Thickness(10, 4, 10, 4),
                FontSize = 11.5,
                Margin = new Thickness(0, 0, 10, 0)
            };
            runBtn.Click += (_, _) =>
            {
                bool ok = _owner.RunPluginNow(pluginId);
                SaveStatusText.Text = ok ? $"⚡ 已触发插件：{p.Name}" : $"⚠️ 无法运行插件：{p.Name}";
            };
            DockPanel.SetDock(runBtn, Dock.Right);

            var titlePanel = new StackPanel { Orientation = System.Windows.Controls.Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            titlePanel.Children.Add(new TextBlock
            {
                Text = p.Name,
                FontSize = 13.5,
                FontWeight = FontWeights.SemiBold
            });
            titlePanel.Children.Add(new TextBlock
            {
                Text = $"  v{p.Version} · {p.Id}",
                FontSize = 11,
                VerticalAlignment = VerticalAlignment.Center,
                Foreground = (System.Windows.Media.Brush)FindResource("TextMuted")
            });

            top.Children.Add(toggle);
            top.Children.Add(runBtn);
            top.Children.Add(titlePanel);

            var desc = new TextBlock
            {
                Text = p.Description,
                FontSize = 11.5,
                TextWrapping = TextWrapping.Wrap,
                Foreground = (System.Windows.Media.Brush)FindResource("TextSecondary")
            };

            stack.Children.Add(top);
            stack.Children.Add(desc);

            // Per-command startup toggle + single-command run list
            var cmdEntries = new List<(string CmdName, string Label, string Desc)>();
            if (p.Commands.Count > 0)
            {
                foreach (var c in p.Commands)
                {
                    var aliasStr = c.Aliases.Count > 0 ? $" ({string.Join(" / ", c.Aliases)})" : "";
                    cmdEntries.Add((c.Name, c.Name + aliasStr, c.Description));
                }
            }
            else
            {
                cmdEntries.Add(("", "默认入口（无斜杠命令）", ""));
            }

            var cmdContainer = new StackPanel { Margin = new Thickness(0, 8, 0, 0) };
            foreach (var entry in cmdEntries)
            {
                var cmdName = entry.CmdName;
                int orderIdx = startupList.FindIndex(x =>
                    string.Equals(x.PluginId, pluginId, StringComparison.OrdinalIgnoreCase) &&
                    string.Equals((x.Command ?? "").Trim(), cmdName, StringComparison.OrdinalIgnoreCase));
                bool isInStartup = orderIdx >= 0;

                var rowBorder = new Border
                {
                    Background = (System.Windows.Media.Brush)FindResource("InputBg"),
                    BorderBrush = (System.Windows.Media.Brush)FindResource("DividerCol"),
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(7),
                    Padding = new Thickness(9, 5, 9, 5),
                    Margin = new Thickness(0, 4, 0, 0)
                };

                var row = new DockPanel();
                var cmdRunBtn = new System.Windows.Controls.Button
                {
                    Content = "▶",
                    ToolTip = $"立即执行 {(string.IsNullOrEmpty(cmdName) ? p.Name : cmdName)}",
                    Style = (Style)FindResource("SecondaryBtn"),
                    Padding = new Thickness(8, 2, 8, 2),
                    FontSize = 11,
                    Margin = new Thickness(8, 0, 0, 0),
                    VerticalAlignment = VerticalAlignment.Center
                };
                cmdRunBtn.Click += (_, _) =>
                {
                    bool ok = _owner.RunPluginNow(pluginId, cmdName);
                    SaveStatusText.Text = ok
                        ? $"⚡ 已执行：{(string.IsNullOrEmpty(cmdName) ? p.Name : cmdName)}"
                        : $"⚠️ 执行失败：{(string.IsNullOrEmpty(cmdName) ? p.Name : cmdName)}";
                };
                DockPanel.SetDock(cmdRunBtn, Dock.Right);

                var startupChk = new System.Windows.Controls.CheckBox
                {
                    Content = isInStartup ? $"启动调用 (#{orderIdx + 1})" : "启动调用",
                    IsChecked = isInStartup,
                    IsEnabled = p.Enabled,
                    VerticalAlignment = VerticalAlignment.Center,
                    FontSize = 11.5,
                    Foreground = (System.Windows.Media.Brush)FindResource(isInStartup ? "TextPrimary" : "TextSecondary"),
                    Margin = new Thickness(10, 0, 0, 0)
                };
                startupChk.Checked += (_, _) =>
                {
                    _owner.SetStartupCommandEnabled(pluginId, cmdName, true);
                    RefreshPluginsList();
                    SaveStatusText.Text = $"🚀 已加入启动序列：{(string.IsNullOrEmpty(cmdName) ? p.Name : cmdName)}";
                };
                startupChk.Unchecked += (_, _) =>
                {
                    _owner.SetStartupCommandEnabled(pluginId, cmdName, false);
                    RefreshPluginsList();
                    SaveStatusText.Text = $"🛑 已移出启动序列：{(string.IsNullOrEmpty(cmdName) ? p.Name : cmdName)}";
                };
                DockPanel.SetDock(startupChk, Dock.Right);

                var infoStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                infoStack.Children.Add(new TextBlock
                {
                    Text = entry.Label,
                    FontSize = 12,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = (System.Windows.Media.Brush)FindResource("TextPrimary")
                });
                if (!string.IsNullOrWhiteSpace(entry.Desc))
                {
                    infoStack.Children.Add(new TextBlock
                    {
                        Text = entry.Desc,
                        FontSize = 10.5,
                        TextWrapping = TextWrapping.Wrap,
                        Foreground = (System.Windows.Media.Brush)FindResource("TextMuted")
                    });
                }

                row.Children.Add(cmdRunBtn);
                row.Children.Add(startupChk);
                row.Children.Add(infoStack);
                rowBorder.Child = row;
                cmdContainer.Children.Add(rowBorder);
            }

            stack.Children.Add(cmdContainer);
            card.Child = stack;
            PluginsListPanel.Children.Add(card);
        }
    }

    private void RefreshStartupSequencePanel(List<StartupPluginCommandItem> startupList)
    {
        if (StartupSequencePanel == null) return;
        StartupSequencePanel.Children.Clear();

        if (startupList.Count == 0)
        {
            StartupSequencePanel.Children.Add(new TextBlock
            {
                Text = "当前未配置启动自动调用命令（请在下方插件的命令列表中勾选「启动调用」）",
                FontSize = 11.5,
                Foreground = (System.Windows.Media.Brush)FindResource("TextMuted"),
                Margin = new Thickness(2, 2, 2, 0),
                TextWrapping = TextWrapping.Wrap
            });
            return;
        }

        for (int i = 0; i < startupList.Count; i++)
        {
            int idx = i;
            var item = startupList[i];
            var plugin = _owner.Plugins.Plugins.FirstOrDefault(x =>
                string.Equals(x.Id, item.PluginId, StringComparison.OrdinalIgnoreCase));
            var pluginName = plugin?.Name ?? item.PluginId;
            bool isDisabled = plugin == null || !plugin.Enabled;
            var cmdDisplay = string.IsNullOrWhiteSpace(item.Command) ? "默认入口" : item.Command;

            var rowBorder = new Border
            {
                Background = (System.Windows.Media.Brush)FindResource("InputBg"),
                BorderBrush = (System.Windows.Media.Brush)FindResource("DividerCol"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(7),
                Padding = new Thickness(9, 5, 9, 5),
                Margin = new Thickness(0, 4, 0, 0),
                Opacity = isDisabled ? 0.55 : 1.0
            };

            var row = new DockPanel();

            var delBtn = new System.Windows.Controls.Button
            {
                Content = "✕",
                ToolTip = "从启动队列移除",
                Style = (Style)FindResource("SecondaryBtn"),
                Padding = new Thickness(7, 2, 7, 2),
                FontSize = 11,
                Margin = new Thickness(4, 0, 0, 0)
            };
            delBtn.Click += (_, _) =>
            {
                _owner.RemoveStartupCommandAt(idx);
                RefreshPluginsList();
                SaveStatusText.Text = $"🗑 已从启动队列移除：{cmdDisplay}";
            };
            DockPanel.SetDock(delBtn, Dock.Right);

            var downBtn = new System.Windows.Controls.Button
            {
                Content = "↓",
                ToolTip = "下移一位",
                Style = (Style)FindResource("SecondaryBtn"),
                Padding = new Thickness(7, 2, 7, 2),
                FontSize = 11,
                Margin = new Thickness(4, 0, 0, 0),
                IsEnabled = idx < startupList.Count - 1
            };
            downBtn.Click += (_, _) =>
            {
                _owner.MoveStartupCommand(idx, +1);
                RefreshPluginsList();
                SaveStatusText.Text = $"🔽 已下移启动顺序：{cmdDisplay} → #{idx + 2}";
            };
            DockPanel.SetDock(downBtn, Dock.Right);

            var upBtn = new System.Windows.Controls.Button
            {
                Content = "↑",
                ToolTip = "上移一位",
                Style = (Style)FindResource("SecondaryBtn"),
                Padding = new Thickness(7, 2, 7, 2),
                FontSize = 11,
                Margin = new Thickness(6, 0, 0, 0),
                IsEnabled = idx > 0
            };
            upBtn.Click += (_, _) =>
            {
                _owner.MoveStartupCommand(idx, -1);
                RefreshPluginsList();
                SaveStatusText.Text = $"🔼 已上移启动顺序：{cmdDisplay} → #{idx}";
            };
            DockPanel.SetDock(upBtn, Dock.Right);

            var badge = new Border
            {
                Background = (System.Windows.Media.Brush)FindResource("Accent"),
                CornerRadius = new CornerRadius(5),
                Padding = new Thickness(6, 1, 6, 1),
                Margin = new Thickness(0, 0, 8, 0),
                VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock
                {
                    Text = $"#{idx + 1}",
                    FontSize = 11,
                    FontWeight = FontWeights.Bold,
                    Foreground = System.Windows.Media.Brushes.White
                }
            };
            DockPanel.SetDock(badge, Dock.Left);

            var textPanel = new StackPanel { Orientation = System.Windows.Controls.Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            textPanel.Children.Add(new TextBlock
            {
                Text = cmdDisplay,
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                Foreground = (System.Windows.Media.Brush)FindResource("TextPrimary")
            });
            textPanel.Children.Add(new TextBlock
            {
                Text = isDisabled ? $"  ·  {pluginName}（插件已禁用/未找到）" : $"  ·  {pluginName}",
                FontSize = 11,
                VerticalAlignment = VerticalAlignment.Center,
                Foreground = (System.Windows.Media.Brush)FindResource("TextMuted")
            });

            row.Children.Add(delBtn);
            row.Children.Add(downBtn);
            row.Children.Add(upBtn);
            row.Children.Add(badge);
            row.Children.Add(textPanel);
            rowBorder.Child = row;
            StartupSequencePanel.Children.Add(rowBorder);
        }
    }

    private void RunStartupSequence_Click(object sender, RoutedEventArgs e)
    {
        var seq = _owner.GetEffectiveStartupCommands();
        if (seq.Count == 0)
        {
            SaveStatusText.Text = "⚠️ 启动队列为空，请先勾选需要启动调用的命令";
            return;
        }
        _owner.RunStartupSequenceNow();
        SaveStatusText.Text = $"🚀 正在按序执行 {seq.Count} 条启动命令...";
    }

    private void HotReloadPlugins_Click(object sender, RoutedEventArgs e)
    {
        int count = _owner.HotReloadPlugins();
        int cmdCount = _owner.Plugins.GetActiveCommands().Count;
        RefreshPluginsList();
        SaveStatusText.Text = $"🔄 已热重载 {count} 个插件（{cmdCount} 条斜杠指令即时生效）";
    }

    private void OpenPluginsDir_Click(object sender, RoutedEventArgs e)
    {
        System.IO.Directory.CreateDirectory(PluginManager.PluginsRoot);
        System.Diagnostics.Process.Start("explorer.exe", PluginManager.PluginsRoot);
    }

    private void ThemeCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_initializing) return;
        if (ThemeCombo.SelectedItem is ComboBoxItem item && item.Tag is string key)
            ApplyTheme(key, save: true);
    }

    private void ThemeSwatch_Checked(object sender, RoutedEventArgs e)
    {
        if (_initializing) return;
        if (sender is System.Windows.Controls.RadioButton rb && rb.Tag is string key)
            ApplyTheme(key, save: true);
    }

    private void ApplyTheme(string key, bool save)
    {
        var palette = key switch
        {
            "sakura" => new Dictionary<string, string>
            {
                ["WinBg"] = "#FFF8FA", ["ChromeBg"] = "#FCEFF3", ["CardBg"] = "#FFFFFF",
                ["InputBg"] = "#FDF4F7", ["InputFocusBg"] = "#FFFFFF",
                ["BorderCol"] = "#F2DCE3", ["InputBorderCol"] = "#EBCED8", ["InputHoverBorderCol"] = "#DFAEC0", ["DividerCol"] = "#F5E2E8",
                ["TextPrimary"] = "#2F2028", ["TextSecondary"] = "#7E616F", ["TextMuted"] = "#A98D9B",
                ["Accent"] = "#EC4899", ["AccentHover"] = "#DB2777", ["AccentPressed"] = "#BE185D", ["AccentSoft"] = "#FCE7F3",
                ["NavHoverBg"] = "#F6E2EA", ["NavSelectedBg"] = "#FCE7F3",
                ["BtnBg"] = "#FAF0F4", ["BtnHoverBg"] = "#F3E1E8", ["BtnBorder"] = "#EBCED8",
                ["ToggleTrackOff"] = "#E6CED7", ["ToggleTrackOffBorder"] = "#D8BAC5", ["ToggleThumbOff"] = "#FFFFFF",
                ["SuccessBg"] = "#E8F7F0", ["SuccessFg"] = "#15803D", ["SuccessBorder"] = "#BBE7CE",
                ["DangerBg"] = "#FEECEE", ["DangerFg"] = "#DC2626", ["DangerBorder"] = "#F8C7CC"
            },
            "sky" => new Dictionary<string, string>
            {
                ["WinBg"] = "#F5F9FF", ["ChromeBg"] = "#ECF3FC", ["CardBg"] = "#FFFFFF",
                ["InputBg"] = "#F1F6FD", ["InputFocusBg"] = "#FFFFFF",
                ["BorderCol"] = "#DAE6F5", ["InputBorderCol"] = "#CDDDF1", ["InputHoverBorderCol"] = "#A8C3E6", ["DividerCol"] = "#E1EBF7",
                ["TextPrimary"] = "#182438", ["TextSecondary"] = "#5A6E8A", ["TextMuted"] = "#899BB5",
                ["Accent"] = "#3B82F6", ["AccentHover"] = "#2563EB", ["AccentPressed"] = "#1D4ED8", ["AccentSoft"] = "#EBF3FF",
                ["NavHoverBg"] = "#E1ECFA", ["NavSelectedBg"] = "#E6F0FF",
                ["BtnBg"] = "#EFF5FC", ["BtnHoverBg"] = "#E2ECF8", ["BtnBorder"] = "#CDDDF1",
                ["ToggleTrackOff"] = "#CBD8EA", ["ToggleTrackOffBorder"] = "#B8C9DF", ["ToggleThumbOff"] = "#FFFFFF",
                ["SuccessBg"] = "#E8F7F0", ["SuccessFg"] = "#15803D", ["SuccessBorder"] = "#BBE7CE",
                ["DangerBg"] = "#FEECEE", ["DangerFg"] = "#DC2626", ["DangerBorder"] = "#F8C7CC"
            },
            "sage" => new Dictionary<string, string>
            {
                ["WinBg"] = "#F4F8F6", ["ChromeBg"] = "#EAF2EE", ["CardBg"] = "#FFFFFF",
                ["InputBg"] = "#EFF5F2", ["InputFocusBg"] = "#FFFFFF",
                ["BorderCol"] = "#D6E3DC", ["InputBorderCol"] = "#C8DAD0", ["InputHoverBorderCol"] = "#A5C4B4", ["DividerCol"] = "#DEE9E3",
                ["TextPrimary"] = "#1B2A23", ["TextSecondary"] = "#587064", ["TextMuted"] = "#859C90",
                ["Accent"] = "#10B981", ["AccentHover"] = "#059669", ["AccentPressed"] = "#047857", ["AccentSoft"] = "#E6F7F0",
                ["NavHoverBg"] = "#DFECE5", ["NavSelectedBg"] = "#E4F6EE",
                ["BtnBg"] = "#EDF4F0", ["BtnHoverBg"] = "#DFECE5", ["BtnBorder"] = "#C8DAD0",
                ["ToggleTrackOff"] = "#C7D8CE", ["ToggleTrackOffBorder"] = "#B3C8BC", ["ToggleThumbOff"] = "#FFFFFF",
                ["SuccessBg"] = "#E6F7F0", ["SuccessFg"] = "#047857", ["SuccessBorder"] = "#B5E4CE",
                ["DangerBg"] = "#FEECEE", ["DangerFg"] = "#DC2626", ["DangerBorder"] = "#F8C7CC"
            },
            "dark" => new Dictionary<string, string>
            {
                ["WinBg"] = "#11141D", ["ChromeBg"] = "#0D1017", ["CardBg"] = "#161A26",
                ["InputBg"] = "#1C2131", ["InputFocusBg"] = "#21273A",
                ["BorderCol"] = "#242B3E", ["InputBorderCol"] = "#2D354C", ["InputHoverBorderCol"] = "#435073", ["DividerCol"] = "#1E2436",
                ["TextPrimary"] = "#EEF1F8", ["TextSecondary"] = "#8E98B2", ["TextMuted"] = "#646E88",
                ["Accent"] = "#6C8CFF", ["AccentHover"] = "#7E9BFF", ["AccentPressed"] = "#5374EB", ["AccentSoft"] = "#1D2642",
                ["NavHoverBg"] = "#181D2B", ["NavSelectedBg"] = "#1D2438",
                ["BtnBg"] = "#202638", ["BtnHoverBg"] = "#2A324A", ["BtnBorder"] = "#2E364E",
                ["ToggleTrackOff"] = "#2B3247", ["ToggleTrackOffBorder"] = "#39425D", ["ToggleThumbOff"] = "#C8D0E4",
                ["SuccessBg"] = "#163028", ["SuccessFg"] = "#4ADE80", ["SuccessBorder"] = "#235243",
                ["DangerBg"] = "#301A21", ["DangerFg"] = "#F87171", ["DangerBorder"] = "#522835"
            },
            _ => new Dictionary<string, string> // "cream"
            {
                ["WinBg"] = "#FBF9F5", ["ChromeBg"] = "#F4EFE6", ["CardBg"] = "#FFFFFF",
                ["InputBg"] = "#F7F4EE", ["InputFocusBg"] = "#FFFFFF",
                ["BorderCol"] = "#E6DDD0", ["InputBorderCol"] = "#DFD6C7", ["InputHoverBorderCol"] = "#C9BCAA", ["DividerCol"] = "#EAE3D7",
                ["TextPrimary"] = "#2C2520", ["TextSecondary"] = "#756A60", ["TextMuted"] = "#9E9286",
                ["Accent"] = "#E07A5F", ["AccentHover"] = "#D4684C", ["AccentPressed"] = "#C2593E", ["AccentSoft"] = "#FBECE7",
                ["NavHoverBg"] = "#ECE5DA", ["NavSelectedBg"] = "#FBECE7",
                ["BtnBg"] = "#F5F0E8", ["BtnHoverBg"] = "#EBE3D7", ["BtnBorder"] = "#DFD6C7",
                ["ToggleTrackOff"] = "#DDD5C8", ["ToggleTrackOffBorder"] = "#CEC4B5", ["ToggleThumbOff"] = "#FFFFFF",
                ["SuccessBg"] = "#E8F7F0", ["SuccessFg"] = "#15803D", ["SuccessBorder"] = "#BBE7CE",
                ["DangerBg"] = "#FEECEE", ["DangerFg"] = "#DC2626", ["DangerBorder"] = "#F8C7CC"
            }
        };

        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        var animDur = TimeSpan.FromMilliseconds(320);
        foreach (var kv in palette)
        {
            var targetColor = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString(kv.Value);
            if (save && Resources[kv.Key] is System.Windows.Media.SolidColorBrush existing)
            {
                var startColor = existing.Color;
                var animBrush = new System.Windows.Media.SolidColorBrush(startColor);
                Resources[kv.Key] = animBrush;
                try
                {
                    animBrush.BeginAnimation(System.Windows.Media.SolidColorBrush.ColorProperty,
                        new ColorAnimation(startColor, targetColor, animDur) { EasingFunction = ease });
                }
                catch
                {
                    Resources[kv.Key] = new System.Windows.Media.SolidColorBrush(targetColor);
                }
            }
            else
            {
                Resources[kv.Key] = new System.Windows.Media.SolidColorBrush(targetColor);
            }
        }

        // Sync both controls without re-triggering
        bool prevInit = _initializing;
        _initializing = true;
        foreach (ComboBoxItem item in ThemeCombo.Items)
        {
            if (string.Equals(item.Tag?.ToString(), key, StringComparison.OrdinalIgnoreCase))
            {
                ThemeCombo.SelectedItem = item;
                break;
            }
        }
        SwatchCream.IsChecked = key == "cream";
        SwatchSakura.IsChecked = key == "sakura";
        SwatchSky.IsChecked = key == "sky";
        SwatchSage.IsChecked = key == "sage";
        SwatchDark.IsChecked = key == "dark";
        _initializing = prevInit;

        if (save)
        {
            _owner.Config.SettingsTheme = key;
            _owner.SaveConfigPublic();
        }
    }
}
