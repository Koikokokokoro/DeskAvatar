# DeskAvatar

[![License: MIT](https://img.shields.io/badge/License-MIT-blue.svg)](LICENSE)

> [中文](README.md) | **English**

**A native Windows transparent desktop avatar plugin frontend built primarily for [MaiBot](https://github.com/MaiM-with-u/MaiBot)** (**\.NET 8 WPF + WebView2**), crafted for multi-monitor and vertical-display workflows.

The primary goal of **DeskAvatar** is to serve as an **embodied external plugin & visual shell for MaiBot**—connecting to a local or remote 24/7 MaiBot brain (`BrainRuntime`) over a lightweight bidirectional WebSocket protocol (`maibot-pet-ws/1.0`) to bring MaiBot onto your desktop with 3D VRM / Live2D rendering, real-time lip-synced voice, expressions, motions, and tactile physics. Following a strict **"Rendering Shell ⊥ AI Brain"** decoupled design, it also optionally supports connecting directly to any OpenAI-compatible LLM.

---

## Key Features

### 1. Native Windows Transparent Multi-Monitor Shell
- **Monitor Lock & Click-Through**: Uses Win32 `WS_EX_TRANSPARENT` + `WS_EX_TOOLWINDOW` for 100% click-through in normal mode. Strictly locks to a target monitor (e.g. a secondary vertical screen) and hides automatically if that display disconnects—never hijacking your main screen.
- **Floating Control Bar & Global Hotkey**: Press `Alt + Q` to summon a floating chat box (cursor-following or remembered position). A separate native WPF `HudWindow` anchors to the top-right corner of the target monitor for one-click mute, edit mode, settings, and always-on-top.
- **Chat-Style Stacked Speech Bubbles**: Cream-white bubble queue where new messages (startup progress, streamed replies, touch reactions, rich status cards) pop in smoothly below existing ones and glide upward as upper bubbles expire. Includes max-count & viewport-bottom auto-eviction and per-zone deduplication for repeated touches.
- **Per-Model Layout Persistence**: Edit mode lets you drag the character, resize proportionally from edges/corners, and reposition the bubble queue anchor independently. Layouts are persisted per model in `pet_config.json`.

### 2. 3D VRM Stage, Motion Capture & Real-Time Tactile Physics (`vrm/vrm_stage.html`)
- **Zero-T-Pose Entrance & Categorized VRMA Pools**: Smooth fade-in after pose/shader warmup; supports `idle_loop.vrma` plus categorized motion folders under `vrm/motions/{idle,touch,touch_head,touch_body,touch_lower,greet,talk,special}`, foot-grounding anchor compensation, and seamless pre-end `crossFade`.
- **Real-Time Tactile Physics** (universal across VRM models):
  - **Headpat / Hair Rub**: Mouse-following SpringBone collider dynamically brushes hair & twintails, layered with a second-order head sway spring and happy squinting eyes.
  - **GPU Soft-Body Cheek Pinch**: Custom world-space vertex shader pulls cheeks outward while locking eyes, nose, and mouth centerline, with underdamped elastic bounce-back and pout/blush expressions.
  - **2-Bone Analytical Arm & Leg IK**: Physiological joint limits prevent self-clipping and hip twisting, with smooth return on release.
  - **XPBD Proxy Skirt Cloth**: CPU 24×11 proxy cloth cage bound to multi-layer skirt meshes via GPU `DataTexture`, enforcing strict `leg > skirt > hand` collision priority with fast upward tracking on quick leg lifts and smooth twitch-free settling.
  - **Chest Bounce & Tail/Soft-Body Sway**: Automatically discovers root bust bones (`Breast*`/`Bust*`/`Mune*`/`Oppai*`) for rotation, micro-translation, squash/stretch, and cascading SpringBone lag.
- **Real-Time MToon Lighting & Per-Model Outfits**: 5-slider studio lighting in Settings (exposure, contrast, Fresnel rim light, shadow lift, shade shift). External `.glb` outfits are isolated per model in `vrm/outfits/<ModelName>/`, and body presets dynamically detect supported morph targets.

### 3. Live2D Stage (`vrm/l2d_stage.html`)
- Standalone pure-frontend stage powered by local `live2dcubismcore.min.js` + PixiJS v7 + Cubism 5-compatible rendering (`MOC3 v5`, `MultiplyColor` / `ScreenColor`, and real-time lip-sync).

### 4. 0-VRAM Offline Wake-Word, Multi-Engine TTS & Bilingual Bypass Translation
- **Offline Wake-Word**: Uses local quantized `sherpa-onnx` SenseVoice with RMS energy gating (~0% CPU when quiet, 0 VRAM) and a Win32 parent-process watchdog to prevent orphan workers.
- **Multi-Engine TTS**: Supports **Edge TTS** (with `-20Hz ~ +45Hz` pitch control), **Sherpa-ONNX offline Chinese TTS** (0 VRAM, 187 speakers), and OpenAI-compatible TTS. Preset wake/touch phrases are hash-cached locally for instant lip-synced playback.
- **Bypass TTS Translation**: Supports bilingual "Chinese bubble + foreign-language voice" by translating TTS text via a selected local LLM profile without polluting the main brain's conversation context.

### 5. Open Protocol & Hot-Reload Plugins
- **Bidirectional WebSocket Protocol** (`maibot-pet-ws/1.0`, default `ws://127.0.0.1:18393/ws`): Supports text bubbles, audio + lip-sync, expressions, motions, thinking state indicators, and upstream text/touch events. See [WS_PROTOCOL.md](WS_PROTOCOL.md).
- **Zero-Restart Plugin Hot-Reload**: `plugins/` is watched via `FileSystemWatcher` for instant hot-reloading of custom desktop commands and rich status card plugins.

---

## Project Structure

```text
DeskAvatar/
├── MainWindow.xaml(.cs)       # Transparent click-through host, hotkeys, WebView2 bridge & tray
├── SettingsWindow.xaml(.cs)   # Settings UI (models, lighting, TTS, wake-word, brain, plugins, themes)
├── ChatWindow.xaml(.cs)       # Alt+Q floating input window
├── HudWindow.xaml(.cs)        # Native top-right floating HUD bar on target monitor
├── BubbleWindow.xaml(.cs)     # Auxiliary bubble window
├── PetWsServer.cs             # Zero-dependency .NET 8 WebSocket server (maibot-pet-ws/1.0)
├── DirectLlmClient.cs         # Standalone OpenAI-compatible LLM client
├── VtuberConfigHelper.cs      # TTS synthesis/caching, bypass translation & config persistence
├── WakeWordService.cs         # Offline wake-word worker manager
├── PluginManager.cs           # Plugin loader & hot-reload watcher
├── vrm/
│   ├── vrm_stage.html         # 3D VRM stage (Three.js + three-vrm + XPBD skirt + tactile physics)
│   ├── l2d_stage.html         # Live2D stage (PixiJS v7 + Cubism 5)
│   ├── idle_loop.vrma         # Default idle animation
│   ├── live2dcubismcore.min.js
│   └── wake_word_worker.py    # Offline wake-word worker
├── runtime/
│   └── sherpa_tts_synth.py    # Sherpa-ONNX offline TTS synthesis helper
├── integrations/
│   └── maibot/                # MaiBot WebSocket bridge plugin (local.kokoro.desktop_pet_ws_bridge)
├── plugins/                   # Hot-reloadable frontend plugins
├── tools/vrc_to_pet/          # VRChat/Unity outfit-to-VRM/GLB conversion pipeline
├── docs/                      # Engineering & physics notes
├── WS_PROTOCOL.md             # WebSocket protocol specification
└── DEVLOG.md                  # Full development log
```

---

## Requirements & Build

- **OS**: Windows 10 / 11 (with Microsoft Edge WebView2 Runtime installed)
- **SDK**: [.NET 8.0 SDK](https://dotnet.microsoft.com/download/dotnet/8.0)
- **Optional (Offline Wake-Word / Offline TTS / Plugins)**: Python 3.10+ (recommended at `runtime/.venv`)

```powershell
# Build Release
dotnet build DeskAvatar.csproj -c Release

# Launch
.\bin\Release\net8.0-windows\DeskAvatar.exe
```

---

## Quick Setup

1. **Models & Assets**:
   - **VRM**: Add model scan folders in Settings or set a `.vrm` path in `pet_config.json`.
   - **External Outfits (optional)**: Place `.glb` outfits under `vrm/outfits/<ModelName>/`.
   - **Motions (optional)**: Place `.vrma` clips under `vrm/motions/{idle,touch_head,touch_body,touch_lower,greet,talk,special}/`.
   - **Live2D**: Place Live2D model folders under `assets/live2d-models/` and switch render mode in Settings.
2. **Connect to MaiBot (Primary Use) or Standalone LLM**:
   - **MaiBot External Plugin Mode (Recommended)**: Copy [integrations/maibot/local.kokoro.desktop_pet_ws_bridge/](integrations/maibot/local.kokoro.desktop_pet_ws_bridge/) into your MaiBot `plugins/` folder and configure `ws_url` / `auth_token` (see its [README.md](integrations/maibot/local.kokoro.desktop_pet_ws_bridge/README.md) and [WS_PROTOCOL.md](WS_PROTOCOL.md)).
   - **Standalone LLM Mode (Optional)**: Configure an OpenAI-compatible API Base URL, API key, and model in Settings to chat without MaiBot.
3. **Custom Plugins (Optional)**:
   - Drop Python plugins following `pet-plugin-spec/1.0` into `plugins/` for automatic hot-reload. Local `config.json` files are gitignored by default.

---

## Documentation

- [WS_PROTOCOL.md](WS_PROTOCOL.md) — `maibot-pet-ws/1.0` bidirectional protocol spec
- [DEVLOG.md](DEVLOG.md) — Milestone devlog & technical deep dives
- [tools/vrc_to_pet/README.md](tools/vrc_to_pet/README.md) — VRChat/Unity avatar & outfit conversion guide

---

## License & Third-Party Notices

- Original source code in this repository is licensed under the **[MIT License](LICENSE)**.
- **Third-Party Components**:
  - `vrm/live2dcubismcore.min.js` is proprietary software owned by Live2D Inc. and is subject to the [Live2D Proprietary Software License Agreement](https://www.live2d.com/eula/live2d-proprietary-software-license-agreement_en.html) (not covered by the MIT License).
  - Uses open-source libraries including Three.js, `@pixiv/three-vrm`, PixiJS, and `sherpa-onnx`, each governed by their respective licenses.
