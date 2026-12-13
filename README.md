# DeskAvatar

[![License: MIT](https://img.shields.io/badge/License-MIT-blue.svg)](LICENSE)

> **中文** | [English](README.en.md)

**专为 [MaiBot](https://github.com/MaiM-with-u/MaiBot) 打造的原生 Windows 透明桌面宠物外挂前端**（**.NET 8 WPF + WebView2**），面向多屏 / 竖屏桌面工作流。

本项目的主要开发目的是作为 **MaiBot 的具身外挂插件与桌面表现层**——通过轻量双向 WebSocket 协议（`maibot-pet-ws/1.0`）与远程或本地常驻的 MaiBot 大脑（`BrainRuntime`）实时联动，让 MaiBot 在桌面上拥有可视化的 3D VRM / Live2D 形象、实时口型语音、表情动作与触觉互动；同时保持「**渲染外壳 ⊥ 大脑后端**」彻底解耦，也支持按需独立直连任意 OpenAI 兼容 LLM。

---

## 核心特性

### 1. 原生 Windows 透明多屏外壳
- **单屏强锁定 & 点击穿透**：基于 Win32 `WS_EX_TRANSPARENT` + `WS_EX_TOOLWINDOW`，正常模式下 100% 穿透底层窗口；锁定目标显示器（如副屏/竖屏），断屏自动隐藏不抢主屏。
- **独立悬浮控制栏 & 快捷键**：`Alt + Q` 呼出悬浮输入框（支持跟随光标 / 记忆位置），顶部原生 `HudWindow` 控制栏支持一键静音、编辑模式、设置中心与置顶切换。
- **队列式聊天气泡**：奶白风格气泡队列，新消息（含启动进度、对话分段、触摸反应、富媒体卡片）从下方平滑弹出，每条独立计时到期后向上平滑折叠；内置最大条数与底边防出屏自动回收，同部位重复触摸自动去重。
- **按模型记忆布局**：编辑模式下可拖动角色位置、拖拽边缘/四角等比缩放、独立拖动气泡队列锚点，按模型维度自动持久化至 `pet_config.json`。

### 2. 3D VRM 渲染、动捕与实时触觉物理（`vrm/vrm_stage.html`）
- **零 T-Pose 平滑入场 & VRMA 动作分类池**：支持 `idle_loop.vrma` 待机与 `vrm/motions/{idle,touch,touch_head,touch_body,touch_lower,greet,talk,special}` 自动扫描，支持脚底锁地锚点与动作尾段无缝 `crossFade`。
- **实时触觉物理互动**（全 VRM 通用）：
  - **摸头 / 撸发**：鼠标跟随 SpringBone 碰撞球实时拨动头发与双马尾，联动二阶晃动弹簧与眯眼表情。
  - **GPU 软体捏脸**：Vertex Shader 局部外拉形变 + 眼鼻嘴中线锚定，松手欠阻尼 Q 弹回弹并联动嘟嘴/腮红表情。
  - **2-Bone 解析手臂 / 腿部限位 IK**：生理限位防穿模与防扭胯，松手平滑归位。
  - **XPBD 代理布料裙摆**：CPU 24×11 代理布料笼 + `DataTexture` GPU 多层裙摆绑定，严格遵循 `腿 > 裙子 > 手` 碰撞优先级，支持快抬腿高速跟手与丝滑回落。
  - **胸部波涛回弹 & 尾巴/软体拨动**：自动扫描顶层胸骨驱动旋转/微位移/挤压拉伸并级联至子链 SpringBone。
- **MToon 实时打光 & 换装隔离**：设置页提供 5 滑块实时棚拍调光（曝光、对比度、边缘轮廓光、暗部提亮、明暗过渡）；外挂 `.glb` 服装按 `vrm/outfits/<模型名>/` 隔离，体型预设自动探测当前模型形态键。

### 3. Live2D 渲染（`vrm/l2d_stage.html`）
- 独立纯前端舞台，内置本地 `live2dcubismcore.min.js` + PixiJS v7 + Cubism 5 兼容渲染层（支持 `MOC3 v5`、`MultiplyColor` / `ScreenColor` 与实时嘴型驱动）。

### 4. 0 显存语音唤醒、多引擎 TTS 与双语旁路翻译
- **离线关键词唤醒**：复用本地 `sherpa-onnx` SenseVoice 量化模型 + RMS 能量门控（静默期近 0 CPU，0 显存），带父进程退出看门狗防止孤儿进程。
- **多引擎 TTS**：支持 **Edge TTS**（带音调调节 `-20Hz ~ +45Hz`）、**Sherpa-ONNX 离线中文 TTS**（0 显存，内置 187 个声线）、OpenAI 兼容 TTS；常用触摸/唤醒语音自动本地哈希缓存，零延迟音画同步。
- **旁路语音翻译**：支持“中文气泡 + 外语配音”双语解耦（读取本地已保存 LLM Profile 独立翻译，不污染大脑对话上下文）。

### 5. 开放协议与热重载插件
- **双向 WebSocket 协议**（`maibot-pet-ws/1.0`，默认 `ws://127.0.0.1:18393/ws`）：支持文本气泡、音频+口型、表情、动作、思考状态推送及上行文本/触摸事件，详见 [WS_PROTOCOL.md](WS_PROTOCOL.md)。
- **插件热重载**：`plugins/` 目录支持 `FileSystemWatcher` 零重启热重载，可按需扩展自定义桌面指令与富媒体状态卡片插件。

---

## 目录结构

```text
DeskAvatar/
├── MainWindow.xaml(.cs)       # 主透明穿透窗口、热键、WebView2 桥接与托盘
├── SettingsWindow.xaml(.cs)   # 设置中心（模型、光影、TTS、唤醒、大脑、插件、主题）
├── ChatWindow.xaml(.cs)       # Alt+Q 悬浮输入框
├── HudWindow.xaml(.cs)        # 副屏右上角原生悬浮控制栏
├── BubbleWindow.xaml(.cs)     # 独立气泡辅助窗口
├── PetWsServer.cs             # 零依赖 .NET 8 WebSocket 服务端 (maibot-pet-ws/1.0)
├── DirectLlmClient.cs         # 本地独立 OpenAI 兼容 LLM 客户端
├── VtuberConfigHelper.cs      # TTS 合成/缓存、旁路翻译与配置管理
├── WakeWordService.cs         # 离线语音唤醒守护进程管理
├── PluginManager.cs           # 插件加载与热重载
├── vrm/
│   ├── vrm_stage.html         # 3D VRM 舞台（Three.js + three-vrm + XPBD 裙摆 + 触觉物理）
│   ├── l2d_stage.html         # Live2D 舞台（PixiJS v7 + Cubism 5）
│   ├── idle_loop.vrma         # 默认待机动作
│   ├── live2dcubismcore.min.js
│   └── wake_word_worker.py    # 离线唤醒 Worker
├── runtime/
│   └── sherpa_tts_synth.py    # Sherpa-ONNX 离线 TTS 合成脚本
├── integrations/
│   └── maibot/                # MaiBot 端 WebSocket 桥接插件 (local.kokoro.desktop_pet_ws_bridge)
├── plugins/                   # 可热重载前端插件
├── tools/vrc_to_pet/          # VRChat/Unity 服装转 VRM/GLB 管线工具
├── docs/                      # 设计与调试笔记
├── WS_PROTOCOL.md             # WebSocket 协议规范
└── DEVLOG.md                  # 完整开发日志
```

---

## 环境要求与构建

- **系统**：Windows 10 / 11（需已安装 Microsoft Edge WebView2 Runtime）
- **SDK**：[.NET 8.0 SDK](https://dotnet.microsoft.com/download/dotnet/8.0)
- **可选（离线唤醒 / 离线 TTS / 插件）**：Python 3.10+（推荐放置于 `runtime/.venv`）

```powershell
# 编译 Release 版本
dotnet build DeskAvatar.csproj -c Release

# 运行产物
.\bin\Release\net8.0-windows\DeskAvatar.exe
```

---

## 快速配置

1. **放置模型**：
   - VRM 模型：在设置页添加模型扫描目录，或在 `pet_config.json` 中指定 `.vrm` 路径。
   - 外挂服装（可选）：将对应 `.glb` 放入 `vrm/outfits/<模型名>/`。
   - 动作包（可选）：将 `.vrma` 放入 `vrm/motions/{idle,touch_head,touch_body,touch_lower,greet,talk,special}/`。
   - Live2D 模型：放入 `assets/live2d-models/` 后在设置页切换渲染模式。
2. **接入 MaiBot（主要用途）或独立 LLM**：
   - **MaiBot 外挂模式（推荐）**：将 [integrations/maibot/local.kokoro.desktop_pet_ws_bridge/](integrations/maibot/local.kokoro.desktop_pet_ws_bridge/) 复制到 MaiBot 的 `plugins/` 目录，参考其 [README.md](integrations/maibot/local.kokoro.desktop_pet_ws_bridge/README.md) 配置 `ws_url` 与 `auth_token` 即可自动连接（协议详见 [WS_PROTOCOL.md](WS_PROTOCOL.md)）。
   - **独立 LLM 模式（可选）**：在设置页配置 OpenAI 兼容 API Base URL、Key 与模型名即可脱离 MaiBot 直接对话。
3. **自定义插件扩展（可选）**：
   - 将符合 `pet-plugin-spec/1.0` 规范的 Python 插件放入 `plugins/` 目录即可自动热加载，敏感配置请写入 `config.json`（已默认加入 `.gitignore`）。

---

## 相关文档

- [WS_PROTOCOL.md](WS_PROTOCOL.md) — `maibot-pet-ws/1.0` 双向协议文档
- [DEVLOG.md](DEVLOG.md) — 阶段开发日志与踩坑记录
- [tools/vrc_to_pet/README.md](tools/vrc_to_pet/README.md) — VRC/Unity 模型与外挂服装转换指南

---

## 开源协议与第三方声明

- 本项目原创源码采用 **[MIT License](LICENSE)** 开源。
- **第三方组件**：
  - `vrm/live2dcubismcore.min.js` 归 Live2D Inc. 所有，遵循 [Live2D Proprietary Software License Agreement](https://www.live2d.com/eula/live2d-proprietary-software-license-agreement_en.html)（仅随软件分发使用，不适用 MIT 协议）。
  - 渲染与语音生态使用了 Three.js、@pixiv/three-vrm、PixiJS、sherpa-onnx 等优秀开源项目，版权分别归其原作者所有。
