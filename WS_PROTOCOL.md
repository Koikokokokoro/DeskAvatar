# DeskAvatar 轻量 WebSocket 协议规范 (`maibot-pet-ws/1.0`)

面向后端大脑 LLM（如 NUC 上运行的 **MaiBot `BrainRuntime` / `EdgeDeviceService`** 或任意 Agent）的轻量双向 WebSocket 协议，用于驱动桌面宠物的文本气泡、语音口型、表情、动作、视线与控制指令，并将桌面端交互事件（戳一戳、文本输入、状态变更）实时上行反馈给大脑。

---

## 1. 连接与鉴权

- **默认地址**：`ws://127.0.0.1:18393/ws`（健康检查：`GET http://127.0.0.1:18393/health`）
- **配置项**（`pet_config.json`）：
  - `WsHost`：默认 `"127.0.0.1"`（跨 Tailscale 直连时可改为本机 Tailscale IP 或 `"0.0.0.0"`）
  - `WsPort`：默认 `18393`
  - `WsToken`：默认 `""`（非空时，客户端需在 URL 附带 `?token=<token>` 或 Header `Authorization: Bearer <token>`）
- **连接握手**：客户端连上后，桌宠立即推送一帧 `hello`：

```json
{
  "type": "hello",
  "protocol": "maibot-pet-ws/1.0",
  "device": "DeskAvatar",
  "capabilities": ["text", "audio", "expression", "motion", "gaze", "touch", "chat", "brain_stage"],
  "state": {
    "mode": "vrm",
    "model": "vrm:lulum_1.04.vrm",
    "topmost": false,
    "click_through": true,
    "gaze_enabled": true,
    "edit_mode": false,
    "mic_active": false,
    "motions": ["VRMA_MotionPack/vrma/VRMA_01.vrma", "..."],
    "expressions": ["neutral", "joy", "anger", "sadness", "surprise", "smirk", "fear"]
  }
}
```

- **回执格式**：下行消息可携带 `id` 或 `cmd_id`（兼容 MaiBot `EdgeDevice`），桌宠统一返回：

```json
{ "type": "ack", "id": "req-1", "cmd_id": "req-1", "ok": true, "success": true, "data": { ... } }
```

---

## 2. 下行协议（大脑 LLM → 桌宠）

同时支持**轻量扁平格式**与 **MaiBot `EdgeDevice` 风格点分帧名**。

### 2.1 文本气泡 (`text` / `cmd.screen.display`)
```json
{ "type": "text", "id": "1", "text": "刚才群里聊得好热闹呀~", "mode": "show", "expression": "joy", "duration_sec": 4.0 }
```
- `mode`: `"show"`（覆盖显示，默认）| `"append"`（流式追加）| `"thinking"`（显示 `思考中...` 动画）| `"clear"`（隐藏气泡）
- `expression`（可选）：同时切换表情；`duration_sec`（可选）：表情自动回正秒数。

### 2.2 音频 + 实时口型 (`audio` / `cmd.speak` / `cmd.speaker.speak`)
```json
{
  "type": "audio",
  "cmd_id": "spk-1",
  "data": "<base64 wav/mp3/ogg>",
  "url": "",
  "text": "主人，该休息一下啦！",
  "expression": "joy",
  "motion": "VRMA_02"
}
```
- 也支持直接发送 **WebSocket Binary Frame**（原始 wav/mp3/ogg 字节流），桌宠自动解码播放并驱动 3D VRM 多元音口型（`aa/ih/ou/ee/oh`）。
- 仅传 `text` 不传音频时，自动降级为纯文本气泡 + 表情/动作。

### 2.3 表情 (`expression` / `cmd.expression`)
```json
{ "type": "expression", "name": "joy", "duration_sec": 3.5 }
```
- 支持标准名及别名：`neutral`、`joy`/`happy`、`anger`/`angry`、`sadness`/`sad`、`surprise`/`surprised`、`smirk`/`relaxed`、`fear`。

### 2.4 动作 (`motion` / `cmd.motion`)
```json
{ "type": "motion", "name": "VRMA_03", "fade": 0.35 }
```
- **VRM 模式**：`name` 支持文件名/子串匹配或 `"random"`，也可传数字 `index`（对应 `hello.state.motions` 下标），播放结束自动平滑 `crossFade` 回待机无 T-Pose。
- **Live2D 模式**：`group` / `name` 对应动作组（如 `"TapBody"`），可选 `index`。

### 2.5 大脑思考阶段同步 (`state.brain_stage`)
直接对接 MaiBot `EdgeDeviceService.notify_stage()`：
```json
{ "type": "state.brain_stage", "stage": "Planner", "detail": "正在思考..." }
```
- `stage` 含 `Planner` / `工具` / `think` → 气泡进入 `思考中...`；
- `stage` 为 `空闲` / `idle` / `等待` → 若当前仍在 `思考中...` 则自动收起。

### 2.6 控制指令 (`command` / `cmd.gimbal.move`)
| `action` | 参数 | 说明 |
|---|---|---|
| `poke` | `zone` (`head`/`body`/`lower`), `x?`, `y?` | 触发指定部位戳一戳粒子与反应 |
| `gaze` | `x` (`-1..1`), `y` (`-1..1`), `duration?` 或 `auto: true` | 临时接管视线/转头，或恢复鼠标追踪（也兼容 `cmd.gimbal.move` 的 `pan`/`tilt`） |
| `transform` | `scale?`, `x?`, `y?` 或 `reset: true` | 调整或重置角色缩放与位置 |
| `set_mode` | `mode` (`vrm`/`live2d`), `model?` | 切换渲染引擎或模型 |
| `set_options` | `topmost?`, `click_through?`, `gaze_enabled?` | 修改窗口交互选项 |
| `edit_mode` | `enabled` (`true`/`false`) | 进入或退出编辑框模式 |
| `chat` | `text` | 代用户发送对话文本 |
| `reload` | — | 重载当前舞台 |

### 2.7 批量执行 / 心跳 / 查询状态
- `batch`: `{ "type": "batch", "items": [ { "type": "expression", ... }, { "type": "motion", ... } ] }`
- `ping`: `{ "type": "ping" }` → `{ "type": "ack", "ok": true, "data": { "pong": true, "ts": ... } }`
- `state` / `get_state`: 返回当前完整 `state` 对象。

---

## 3. 上行事件（桌宠 → 大脑 LLM）

可直接接入 MaiBot `BrainRuntime.ingest_perception_event()`：

1. **触摸/戳一戳 (`event.touch`)**：
```json
{
  "type": "event.touch",
  "ts": 1796699900000,
  "data": { "source": "touch", "zone": "head", "x": 480.0, "y": 260.0, "summary": "主人在桌宠上摸了摸我的头" }
}
```
2. **桌宠输入框发言 (`event.text_input`)**：
```json
{
  "type": "event.text_input",
  "ts": 1796699912000,
  "data": { "source": "desktop_pet", "text": "帮我看看今天有什么日程" }
}
```
3. **状态变更 (`event.state_changed`)**：切换模式或窗口选项时推送最新 `state`。

---

## 4. Python 快速接入示例

```python
import asyncio, json, websockets

async def main():
    async with websockets.connect("ws://127.0.0.1:18393/ws") as ws:
        hello = json.loads(await ws.recv())
        print("Connected:", hello["state"]["motions"])

        # 同步大脑思考态 -> 展示文本 + 表情 + 动作
        await ws.send(json.dumps({"type": "state.brain_stage", "stage": "Planner"}))
        await asyncio.sleep(1.0)
        await ws.send(json.dumps({
            "type": "batch",
            "id": "demo-1",
            "items": [
                {"type": "expression", "name": "joy", "duration_sec": 4},
                {"type": "motion", "name": "VRMA_02"},
                {"type": "text", "text": "心奈大脑已通过 WebSocket 连上桌宠啦！"}
            ]
        }))
        print("Ack:", await ws.recv())

asyncio.run(main())
```
