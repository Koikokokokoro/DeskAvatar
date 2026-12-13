# MaiBot 桌面宠物 WebSocket 桥接插件 (`local.kokoro.desktop_pet_ws_bridge`)

将本目录复制到 MaiBot 的 `plugins/` 目录即可对接 Windows 端 **DeskAvatar**（协议 `maibot-pet-ws/1.0`）。

## 1. DeskAvatar（Windows 端）配置监听

在 DeskAvatar 设置中心 → 大脑连接（或运行目录下的 `pet_config.json`）配置监听参数：

```json
{
  "WsHost": "127.0.0.1",
  "WsPort": 18393,
  "WsToken": ""
}
```

- **同机部署**：保持 `WsHost = "127.0.0.1"` 即可。
- **跨机部署（如局域网 / Tailscale）**：将 `WsHost` 设为 Windows 端的内网或 Tailscale IP（如 `100.x.x.x`），并设置 `WsToken` 鉴权密钥。

## 2. 安装到 MaiBot

1. 将本目录 `local.kokoro.desktop_pet_ws_bridge/` 复制到 `<MaiBot>/plugins/`。
2. 复制 `config.example.toml` 为 `config.toml`（或在 MaiBot WebUI → 插件管理 → `桌面宠物 WebSocket 桥接 (DeskAvatar)` 中配置）：
   - `ws_url`: `ws://127.0.0.1:18393/ws`（跨机时填 `ws://<Windows-IP>:18393/ws`）
   - `auth_token`: 与 DeskAvatar 的 `WsToken` 保持一致（留空表示不鉴权）
3. 重启 MaiBot 或重载插件，插件会自动连接并在断线后重连。

## 3. 提供的双向能力

- **上行（DeskAvatar → MaiBot）**：
  - `event.text_input`（桌宠 `Alt+Q` 输入 / 语音唤醒）→ 通过 `internal_chat.send` 注入大脑
  - `event.touch`（桌宠戳一戳，带可配置冷却）→ 通过 `internal_chat.send` 注入大脑
- **下行（MaiBot → DeskAvatar）**：
  - `ON_PLAN` → 推送 `state.brain_stage: Planner`（桌宠显示思考中）
  - `AFTER_SEND` → 自动将内部会话回复同步至桌宠气泡与语音口型
  - 暴露给 Planner 的主动工具：`desktop_pet_speak`、`desktop_pet_emote`、`desktop_pet_gaze`
