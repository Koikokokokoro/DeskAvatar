# DeskAvatar 开发日志（Devlog）

> **项目定位**：面向多屏/竖屏工作流的轻量原生 Windows 透明桌宠表现层（.NET 8 WPF + WebView2），采用「**渲染前端 ⊥ 大脑后端**」彻底解耦架构，支持 Live2D / 3D VRM 双渲染引擎，既可作为远程常驻大脑（如 NUC 上 24/7 运行的 MaiBot `BrainRuntime`）的具身桌面终端，也可按需挂载本地独立 LLM。

---

## 阶段一：透明竖屏基底与交互手感（2026-12-07）

- **单屏强锁定与点击穿透**：
  - 使用 Win32 `WS_EX_TRANSPARENT` + `WS_EX_TOOLWINDOW` 实现正常模式 100% 穿透底层桌面；
  - 严格锁定目标副屏（如竖屏 `\\.\DISPLAY2`），目标屏断开自动隐藏，绝不抢占主屏；
  - 解决 WebView2 空域遮挡与多屏 DPI 坐标错位：将顶部控制栏拆为独立原生 WPF 悬浮条 `HudWindow`，通过 `SetWindowPos` 精确锚定副屏右上角。
- **实时编辑框与独立布局记忆**：
  - 支持进入编辑模式后拖动角色位置、拖拽边缘/四角等比缩放、独立拖动奶白气泡；
  - 按模型维度持久化布局到 `pet_config.json`，切换不同 Live2D / VRM 模型互不干扰。
- **悬浮对话与奶白气泡**：
  - 新增 `Alt + Q` 全局快捷键与悬浮对话框 `ChatWindow`（支持跟随鼠标 / 记忆位置、单次发送自动收起、重复按快捷键重弹新框）；
  - 气泡支持打字机流式多段输出、`思考中...` 动画、防编辑态残留。

---

## 阶段二：3D VRM 动捕、布光与交互打磨（2026-12-07 ~ 12-08）

- **从僵硬站桩到自然动捕**：
  - 引入 Three.js + `@pixiv/three-vrm` + `@pixiv/three-vrm-animation`，支持 `idle_loop.vrma` 待机与 `vrm\motions\` 子目录递归加载自定义 `.vrma` 动作包（如 VRoid 官方 7 种动作）；
  - **踩坑与修复**：
    - 修复头部叠加 `+=` 导致“电风扇旋转”：从 VRMA 轨道剔除 `head`/`neck`，改为指数阻尼覆盖追踪；
    - 修复动作结束闪回 T-Pose：开启 `clampWhenFinished = true` 并在动作尾段前 0.45s 提前 `crossFadeTo(idleAction, ..., false)`；
    - 修复蹲下/跳跃动作整人漂移到屏幕中央：实现**脚底锚点锁地补偿**，每帧将最低脚底骨骼反向锁回基准地面，蹲下真正向下蹲；
    - 修复高面数蒙皮网格 `Raycaster` 戳一瞬间卡顿数百毫秒：改为 **10 根人形骨骼胶囊 2D 投影碰撞检测（`< 0.05ms`）**，零卡顿且紧贴实时姿态。
- **二次元棚拍布光与多元音口型**：
  - 针对 Three.js r155+ 物理光照单位偏暗问题，配置主光 + 补光 + 轮廓光 + 半球环境光 + Khronos Neutral ToneMapping；
  - 基于 WebAudio FFT 频段能量映射 `aa / ih / ou / ee / oh` 五元音口型。
- **设置中心重构**：
  - 抛弃原生黑底白框 WPF 控件，重绘为无边框圆角侧边栏布局 + Fluent 滑动开关 + 暗/亮色自定义控件，内置 **4 套亮色主题（奶白暖阳 / 樱花粉雾 / 晴空薄荷 / 鼠尾草青）+ 1 套深夜曜黑**，支持色卡与顶栏下拉实时切换；
  - 绑定 `_settingsWin.Owner = this` 根治桌宠窗口 Z 序穿透遮挡设置页。

---

## 阶段三：轻量 WebSocket 协议与 MaiBot 大脑联调（2026-12-08）

- **双向协议 `maibot-pet-ws/1.0`**：
  - 使用 .NET 8 原生 `TcpListener` + `WebSocket.CreateFromStream` 零依赖实现本地/Tailscale 跨机 WS 服务端（免管理员 URLACL 权限），支持 `text` / `audio` / `expression` / `motion` / `command` / `state.brain_stage` / `batch` 及上行 `event.text_input` / `event.touch`；
  - 建立中立跨 Session 共享知识库 `E:\DSH\shared-kb\`（架构拓扑、职权边界、协议契约、前端插件规范 `pet-plugin-spec/1.0`、异步交接单 `HANDOFF.md`）。
- **MaiBot 1.3.19 桥接插件上线**：
  - 编写并部署 `local.kokoro.desktop_pet_ws_bridge`，通过 `send_service.after_send` 与 `maisaka.planner.before_request` / `after_response` Hook 打通实时双向联动；
  - 修复 `platform == "internal"` 强触发（免 QQ 8–12s 防抖）、补齐 `_has_recent_owner_trigger` 放行 `internal` 从而支持桌宠跨端指令让心奈去 QQ 发消息；
  - 实现 **音画同步**：收到大脑文本后先本地 0 显存合成 TTS，在 `src.start(0)` 发声同一毫秒启动打字机与口型；并在悬浮栏加入一键静音键（开启后彻底不请求 TTS）。

---

## 阶段四：离线语音唤醒、预设语音与极致资源瘦身（2026-12-08）

- **0 显存离线语音关键词唤醒**：
  - 复用本地 `sherpa-onnx` SenseVoice 量化模型 + RMS 能量门控，安静时几乎 0 CPU；
  - 支持连贯唤醒与两段唤醒（含 1.4s 防自听缓冲 + 1.5s 句中停顿防抖 + 触发词气泡回显）；
  - 为 11 句固定唤醒/戳一戳回应建立本地 `.mp3` 哈希预热缓存（`vrm\voice_cache\`），戳与唤醒零延迟开口且不再打扰大脑浪费 token。
- **全面性能与内存瘦身**：
  - WebView2 内存从 **1,522 MB / GPU 8%** 大幅压低：自动将超 1024px 的 VRM 4K 贴图降采样、锁 `pixelRatio = 1`、待机动态降 20fps、眼神追踪脏检查跳过静止帧 IPC、限制 V8 堆与渲染进程数；
  - 清理并根治 `wake_word_worker.py` 孤儿进程（新增 Win32 `WaitForSingleObject(parent_pid)` 看门狗）；
  - 新建纯前端独立 `l2d_stage.html`（直读本地 `live2dcubismcore.min.js` + 虚拟主机模型映射），彻底解耦 **渲染器（Live2D / VRM）⊥ 后端（WebSocket 大脑 / 独立 LLM）**，非独立 LLM 模式下 0 启动 `run_server.py`（再省 660 MB 内存）。

---

## 架构反思：和 Project AIRI 像不像？

- **表层相似点（渲染技术栈）**：两者都采用 Three.js + `@pixiv/three-vrm` + `.vrma` + Live2D/VRM 双支持——这属于当前 Web 3D 虚拟形象的通用基础设施（类似前端都用 Vite/React），而非产品形态雷同。
- **本质差异（核心定位完全不同）**：
  1. **单体应用 vs 具身终端**：AIRI 是以聊天与陪伴为核心的 Electron 全家桶应用，大脑、记忆、渲染耦合在桌面端内；我们走的是「**24/7 独立常驻单一大脑（NUC MaiBot）+ 轻量多端具身外壳（Windows 桌宠 / QQ / 未来 Milk-V Duo 硬件）**」，记忆和人格不在桌宠里，而在后端大脑中跨端互通。
  2. **原生 Windows 多屏桌宠工程化**：原生 WPF 点击穿透、断屏自动隐藏、光标跟随单次输入框、`0 显存` 约束（给本地生图/视频留显存）、按需启停后端，都是围绕真实桌面生产力工作流定制的。
  3. **协议优先与可扩展性**：通过 `maibot-pet-ws/1.0` 和 `pet-plugin-spec/1.0`，桌宠本身是一个可被任何 Agent / 脚本 / 硬件驱动的开放视觉与语音终端。

---

## 阶段六：实时触觉物理、动态换装隔离、MToon 光影与离线多声线 TTS（2026-12-08）

### 1. 全 VRM 通用实时触觉物理互动（`vrm/vrm_stage.html`）
* **摸头 / 撸头发 (`hair`)**：动态鼠标跟随 SpringBone 碰撞球实时拨动头发与双马尾，叠加二阶头部晃动弹簧、眯眼开心表情与爱心粒子。
* **GPU 世界空间软体捏脸 (`cheek`)**：自定义 Vertex Shader 局部外拉形变 + 眼睛/鼻子/嘴中线锁定（`sideMask * eyeMask`），仅允许向外拉长，松手欠阻尼 Q 弹回弹，并联动委屈皱眉与嘟嘴 `ou`。
* **2-Bone 解析手臂与腿部限位 IK (`arm` / `leg`)**：
  * 手部判定严格收窄至手腕末端与手掌（排除手肘误触），肩部基准生理限位（向外 34cm / 向中心 6cm / 向下 42cm / 向上 26cm）+ 胸前前推防穿模；
  * 腿部限位防扭胯，抬腿期间暂停双脚贴地锚点并在松手后指数平滑对齐，消除落地瞬移；
  * 所有二阶物理弹簧统一采用 `physDt = Math.min(dt, 0.025)` 稳定步长，杜绝桌面框选掉帧时的数值发散。
* **全胸根骨波涛回弹 (`chest`) & 尾巴/裙摆拨动 (`soft`)**：自动扫描整套骨架顶层胸骨（`Breast*`/`Bust*`/`Mune*`/`Oppai*`）驱动世界空间旋转 + 微幅位移 + 体积守恒挤压拉伸，并级联至子链 SpringBone 产生二次波浪滞后。
* **拖动与点戳严格分离 + 24 条专属随机语音**：拖动（`>= 5px`）松手绝不误触 `touch` 动作；6 大互动部位各配 4 条防连重随机台词（已纳入 `PresetPhrases` 后台预热缓存）。

### 2. 动态外挂服装隔离、动态体型预设与 MToon 5 滑块实时打光
* **按模型名分目录隔离外挂服装**：`vrm\outfits\<当前VRM模型名>\`（无 `.glb` 时置灰提示目标目录，「打开服装目录」直达当前模型专属目录）。
* **动态体型预设检测**：自动扫描当前 VRM 与外挂服装真实支持的胸围形态键（如 `Milltina` 5 档、`SvartLilja` `Small/Basis/Boost` 3 档，无对应形态键则自动隐藏）。
* **全 VRM 实时光影调节（设置页实时预览 + 自动保存）**：曝光亮度、画面对比度、轮廓边缘光（直驱 MToon `parametricRimColorFactor` 菲涅尔丝绸反光）、暗部提亮（`VrmShadowLift`）、明暗过渡（`VrmShadeShift`）。
* **VRMA 动作分类池**：自动初始化 `vrm\motions\{idle,touch,touch_head,touch_body,touch_lower,greet,talk,special}`，`special` 与未分类动作永不随机触发；支持设置页配置 `idle` 随机变体触发间隔。

### 3. 插件热重载与 AGY 额度富媒体卡片
* **`PluginManager` 零重启热重载**：`FileSystemWatcher`（450ms 防抖）+ 设置页「🔄 热重载插件」按钮。
* **`kokoro.agy_quota` 视觉卡片**：并行拉取本地 `agy usage --json`（5h + 周限额双进度条）与 `https://antigravityreset.online/api/latest.json`（全球重置信号），双向离线回退。

### 4. 离线 0 显存 Sherpa-ONNX TTS + Edge TTS 音调调节
* **新增 `sherpa_tts` 本地离线引擎**（`runtime\sherpa_tts_synth.py` + `vits-zh-hf-fanchen-C`）：纯 CPU 0 显存，内置 187 个中文声线（`Speaker ID 0~186`）与语速调节。
* **Edge TTS 音调滑块 (`EdgePitchHz`)**：支持 `-20Hz ~ +45Hz` 实时调音，默认优先推荐 `zh-CN-XiaoyiNeural` / `zh-TW-HsiaoChenNeural`。
* **语音缓存严格隔离**：固定语音缓存键包含 `引擎 | 音色 | 音调/SpeakerID | 语速`，切换设置保存后自动后台预热新音色缓存。

---

## 阶段七：XPBD 裙摆物理、Cubism 5 兼容、队列式气泡与开源整理（2026-12-13 ~ 12-14）

### 1. Live2D Cubism 5 兼容升级（`vrm/l2d_stage.html`）
* 升级至 `pixi.js@7.4.2` + `pixi-live2d-display-lipsyncpatch/dist/cubism4.min.js` + `Live2DModel.registerTicker`，修复 Cubism 5 (`MOC3 v5`) 模型在 `MultiplyColor` / `ScreenColor` 与蒙版渲染下的面部/鼻部异常。

### 2. XPBD 代理布料裙摆 & 严格「腿 > 裙子 > 手」碰撞体系（`vrm/vrm_stage.html`）
* **24×11 CPU XPBD 代理布料笼 + `DataTexture` GPU 多层裙摆绑定**：替代旧版纹理拉伸着色器，内外层裙摆/围裙同步形变不穿层；加入非弹性碰撞阻尼、空间拉普拉斯平滑与**非对称时间低通滤波**（快抬腿紧跟 `tAlphaUp`、回落丝滑防抽搐 `tAlphaDown`）。
* **严格优先级与肩部外展避让**：将裙摆/围裙 SpringBone 与手部碰撞球彻底解耦（防止拖胸掀飞裙子），待机/移动时改为绕肩关节平滑外展避让裙摆，保留手肘原始自然姿态。
* **根治每 ~10 秒手臂弹成类 A-Pose 的 Bug**：通过 Playwright 截帧 + 骨骼遥测定位根因——Three.js `PropertyMixer` 在 `idle_loop.vrma`（10.38s）循环接缝处跳过写入静止骨骼，导致原地叠加的外展四元数连续累加。新增 `restorePassiveArmSkirtAvoidance` 在 `mixer.update(dt)` 前还原原始四元数，跨接缝跳变实测归零；并过滤 `motions/idle/` 中 `duration < 0.35s` 的静态姿势文件。
* **零 T-Pose 渐显入场**：模型先完成姿势/光影/SpringBone 预热后再淡入舞台，后台异步加载扩展 `.vrma` 不阻塞首帧。

### 3. 聊天队列式气泡与双语旁路 TTS（VRM & Live2D 双端同步）
* **气泡信息流**：将单气泡升级为垂直堆叠队列（启动加载进度并入信息流），采用原生 `@keyframes bubblePopIn`（0.52s）与高度折叠退场（0.46s），每条独立计时到期后整体平滑上移；内置 `MAX_BUBBLES = 4` 与视口底边防出屏自动回收。
* **多部位叠加 + 同部位去重**：支持不同身体部位连续触摸叠加弹出，同时按部位标识去重（同部位已在队列中时仅刷新留存时间，不重复弹窗/播报），并修复静音模式下 `text` 协议分支漏判 `is_poke` 导致的双份气泡。
* **双语旁路语音翻译**：支持“中文气泡 + 外语语音”，通过独立读取本地已配置 LLM Profile 在 TTS 合成前完成旁路翻译，不污染大脑上下文。

### 4. 更名 DeskAvatar、开源规范与 MaiBot 桥接归档
* 全量重命名为 **DeskAvatar**（`DeskAvatar.csproj`、命名空间、XAML、协议 `device` 字段与文档），新增 MIT `LICENSE` 与第三方组件授权声明、中英文 `README.md` / `README.en.md`；将 MaiBot 端桥接插件脱敏整理归档至 `integrations/maibot/local.kokoro.desktop_pet_ws_bridge/`，并推送至 GitHub。

---

## 阶段八：外挂短裙适配、全相对坐标系 IK、插件启动队列与界面动效打磨（2026-12-14）

### 1. 3D 物理与外挂服装精细化（`vrm/vrm_stage.html`）
* **外挂服装按骨架自动判定裙笼**：新增 `meshHasLowerSkirtBones()`，仅在 `.glb` 服装真实包含下身裙摆骨时挂载 XPBD 代理裙笼；无裙骨的短裙/睡衣（直接蒙皮于 `UpperLeg`）跳过代理笼并同步暂停肩部外展避让，消除臀后二次形变与扯角。
* **全实时骨骼相对坐标系**：`getLegFrame()` 改为读取当前帧 `hips` / `chest` 骨骼世界旋转，加载时自动探测 `_vrmLocalFwdSign`（100% 兼容 VRM 0.x `rotateVRM0` 与 VRM 1.0）；手臂/腿部拖动限位、膝盖/手肘极点与抬脚垂脚背（跖屈）全部基于角色实时朝向求解，转身/背对动作下拖动绝不反折。
* **小腿角度与松手防滑移**：收敛膝盖侧向极点并优化第一段屈膝角（`θ * 0.90`），待机态 `X/Z` 锚定 `baseVrmPos`、`Y` 持续跟随支撑脚，消除抬腿松手后的整人左右位移。

### 2. 插件管理按注册命令粒度启动队列（`PluginManager.cs` / `MainWindow.xaml.cs` / `SettingsWindow`）
* 新增 `StartupPluginCommands` 有序序列与串行调度器：支持在插件管理页为每条注册命令单独勾选「启动调用」、在顶部队列卡片中 `↑/↓/✕` 调整先后顺序，以及一键「按序测试全部」。

### 3. 品牌视觉统一与全面过渡动效（`SettingsWindow` / `vrm_stage.html` / `l2d_stage.html`）
* **高对比度极简图标 & 全量名称收口**：制作高饱和双色扁平猫耳气泡图标（`assets/app_icon.ico` / `app_icon.png`），统一接入 exe、托盘、设置页顶栏及全部子窗口，收口所有残留旧标题为 **DeskAvatar**。
* **全链路过渡动画 & 脏状态保存/取消栏**：修复气泡退场过渡（`@keyframes bubblePopOut` + 高度折叠）；为设置中心补齐打开/关闭缩放淡入淡出、左侧栏滑动指示条 + 页面切入、无崩溃 `ColorAnimation` 主题色渐变，以及自动检测未保存更改的底栏 **「↩ 取消更改 / 💾 保存更改」**。

---
