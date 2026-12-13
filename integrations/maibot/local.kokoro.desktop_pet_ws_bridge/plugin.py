"""MaiBot 1.3.19 桌面宠物 WebSocket 桥接插件 (maibot-pet-ws/1.0)。

功能：
1. 后台长连接 Windows 端 DeskAvatar（ws://<Windows-IP>:18393/ws），断线自动重连；
2. 上行：接收桌宠 event.text_input / event.touch，经 internal_chat.send 注入 MaiBot BrainRuntime；
3. 下行：
   - 监听 ON_PLAN 自动同步 state.brain_stage ("Planner")；
   - 监听 AFTER_SEND 自动将内部会话回复推送到桌宠气泡（支持可选附带表情）；
   - 向 Planner 注册 desktop_pet_speak / desktop_pet_emote / desktop_pet_gaze 三个工具。
"""

from __future__ import annotations

import asyncio
import json
import logging
import time
import uuid
from typing import Any, Dict, List, Optional

import aiohttp
from maibot_sdk import Field, HookHandler, MaiBotPlugin, PluginConfigBase, Tool
from maibot_sdk.types import ToolParameterInfo, ToolParamType

try:
    from maibot_sdk.types import HookMode
except ImportError:
    from maibot_sdk.components import HookMode

logger = logging.getLogger("desktop_pet_ws_bridge")


class PluginSectionConfig(PluginConfigBase):
    __ui_label__ = "基础开关"
    __ui_icon__ = "package"
    __ui_order__ = 0

    enabled: bool = Field(default=True, description="是否启用桌宠 WebSocket 桥接")
    config_version: str = Field(default="1.0.0", description="配置版本")


class ConnectionConfig(PluginConfigBase):
    __ui_label__ = "连接配置"
    __ui_icon__ = "wifi"
    __ui_order__ = 1

    ws_url: str = Field(
        default="ws://100.x.x.x:18393/ws",
        description="Windows 端 DeskAvatar 的 WebSocket 地址（Tailscale 内网 IP）",
    )
    auth_token: str = Field(
        default="",
        description="鉴权 Token（与 Windows 端 pet_config.json 中的 WsToken 一致，留空不鉴权）",
    )
    reconnect_interval_sec: float = Field(
        default=5.0,
        description="断线重连间隔（秒）",
    )


class BehaviorConfig(PluginConfigBase):
    __ui_label__ = "联动行为"
    __ui_icon__ = "sparkles"
    __ui_order__ = 2

    sync_brain_stage: bool = Field(
        default=True,
        description="在 Planner 开始思考时自动通知桌宠显示思考中状态",
    )
    relay_internal_replies: bool = Field(
        default=True,
        description="将内部会话（internal_chat）的回复自动转发到桌宠气泡",
    )
    forward_touch_events: bool = Field(
        default=True,
        description="将桌宠戳一戳事件（event.touch）上报给大脑",
    )
    touch_cooldown_sec: float = Field(
        default=15.0,
        description="戳一戳上报大脑的冷却时间（秒），避免连戳刷屏",
    )


class DesktopPetWsBridgeConfig(PluginConfigBase):
    plugin: PluginSectionConfig = Field(default_factory=PluginSectionConfig)
    connection: ConnectionConfig = Field(default_factory=ConnectionConfig)
    behavior: BehaviorConfig = Field(default_factory=BehaviorConfig)


class DesktopPetWsBridgePlugin(MaiBotPlugin):
    """桌面宠物 WebSocket 桥接插件"""

    config_model = DesktopPetWsBridgeConfig

    def __init__(self, *args: Any, **kwargs: Any) -> None:
        super().__init__(*args, **kwargs)
        self._ws_task: Optional[asyncio.Task[None]] = None
        self._ws: Optional[aiohttp.ClientWebSocketResponse] = None
        self._session: Optional[aiohttp.ClientSession] = None
        self._stopping: bool = False
        self._pet_state: Dict[str, Any] = {}
        self._internal_platform: str = "internal"
        self._internal_user_id: str = ""
        self._last_touch_sent_at: float = 0.0
        self._awaiting_reply: bool = False
        self._last_reply_at: float = 0.0
        self._pending_acks: Dict[str, asyncio.Future[Dict[str, Any]]] = {}

    async def on_load(self) -> None:
        self._stopping = False
        try:
            ident = await self._call_cap("internal_chat.identity", {})
            if isinstance(ident, dict):
                res = ident.get("result") or ident
                self._internal_platform = str(res.get("platform") or "internal")
                self._internal_user_id = str(res.get("user_id") or "")
        except Exception as exc:
            logger.warning("[desktop_pet_ws] 获取 internal_chat.identity 失败: %s", exc)

        if self._is_enabled():
            self._ws_task = asyncio.create_task(self._ws_loop(), name="desktop_pet_ws_loop")

    async def on_unload(self) -> None:
        self._stopping = True
        if self._ws is not None and not self._ws.closed:
            try:
                await self._ws.close()
            except Exception:
                pass
        if self._ws_task is not None:
            self._ws_task.cancel()
            try:
                await self._ws_task
            except asyncio.CancelledError:
                pass
            self._ws_task = None
        if self._session is not None and not self._session.closed:
            await self._session.close()
            self._session = None

    async def on_config_update(self, scope: str = "", config_data: Optional[Dict[str, Any]] = None, version: str = "") -> None:
        """处理 WebUI 配置热更新：按最新配置重启 WebSocket 连接。"""
        if self._ws is not None and not self._ws.closed:
            try:
                await self._ws.close()
            except Exception:
                pass
        if self._is_enabled() and (self._ws_task is None or self._ws_task.done()):
            self._stopping = False
            self._ws_task = asyncio.create_task(self._ws_loop(), name="desktop_pet_ws_loop")

    # ---- Config & Capability Helpers ----

    def _log(self) -> Any:
        return getattr(self.ctx, "logger", None) or logger

    def _is_enabled(self) -> bool:
        try:
            return bool(self.config.plugin.enabled)
        except Exception:
            return True

    async def _call_cap(self, name: str, args: Dict[str, Any]) -> Any:
        # PluginContext.call_capability(capability, timeout_ms=None, **kwargs)
        if hasattr(self.ctx, "call_capability"):
            return await self.ctx.call_capability(name, **args)
        parts = name.split(".")
        target: Any = self.ctx
        for part in parts:
            target = getattr(target, part)
        return await target(**args)

    # ---- WebSocket Client Loop ----

    async def _ws_loop(self) -> None:
        self._session = aiohttp.ClientSession()
        while not self._stopping:
            url = str(self.config.connection.ws_url or "").strip()
            token = str(self.config.connection.auth_token or "").strip()
            retry = max(1.0, float(self.config.connection.reconnect_interval_sec or 5.0))

            if not url or "100.x.x.x" in url:
                await asyncio.sleep(retry)
                continue

            headers = {"Authorization": f"Bearer {token}"} if token else {}
            try:
                async with self._session.ws_connect(url, headers=headers, heartbeat=25.0, timeout=10.0) as ws:
                    self._ws = ws
                    self._log().info("[desktop_pet_ws] 已连接桌宠: %s", url)
                    async for msg in ws:
                        if msg.type == aiohttp.WSMsgType.TEXT:
                            await self._handle_uplink(msg.data)
                        elif msg.type in (aiohttp.WSMsgType.CLOSED, aiohttp.WSMsgType.ERROR):
                            break
            except asyncio.CancelledError:
                break
            except Exception as exc:
                self._log().debug("[desktop_pet_ws] 连接断开/重试 (%ss): %s", retry, exc)
            finally:
                self._ws = None

            if not self._stopping:
                await asyncio.sleep(retry)

    async def _send_frame(self, payload: Dict[str, Any]) -> bool:
        if self._ws is None or self._ws.closed:
            return False
        try:
            await self._ws.send_str(json.dumps(payload, ensure_ascii=False))
            return True
        except Exception as exc:
            self._log().warning("[desktop_pet_ws] 下发帧失败: %s", exc)
            return False

    async def _request_cmd(self, payload: Dict[str, Any], timeout: float = 12.0) -> Optional[Dict[str, Any]]:
        if self._ws is None or self._ws.closed:
            return None
        cid = str(uuid.uuid4())[:12]
        req = dict(payload)
        req["cmd_id"] = cid
        loop = asyncio.get_running_loop()
        fut: asyncio.Future[Dict[str, Any]] = loop.create_future()
        self._pending_acks[cid] = fut
        try:
            ok = await self._send_frame(req)
            if not ok:
                return None
            return await asyncio.wait_for(fut, timeout=timeout)
        except Exception as exc:
            self._log().warning("[desktop_pet_ws] 请求指令超时或失败 (%s): %s", cid, exc)
            return None
        finally:
            self._pending_acks.pop(cid, None)

    async def _handle_uplink(self, raw: str) -> None:
        try:
            frame = json.loads(raw)
        except Exception:
            return
        if not isinstance(frame, dict):
            return

        ftype = str(frame.get("type") or "")
        data = frame.get("data") if isinstance(frame.get("data"), dict) else {}

        if ftype == "ack":
            cid = str(frame.get("cmd_id") or frame.get("id") or "")
            fut = self._pending_acks.get(cid)
            if fut is not None and not fut.done():
                fut.set_result(frame)
            return

        if ftype == "hello":
            self._pet_state = frame.get("state") or {}
            self._log().info("[desktop_pet_ws] 握手完成，可用动作数: %d", len(self._pet_state.get("motions") or []))
            return

        if ftype == "event.state_changed":
            self._pet_state = data or {}
            return

        if ftype == "event.text_input":
            text = str(data.get("text") or "").strip()
            if text:
                try:
                    self._awaiting_reply = True
                    tagged = f"[来源:桌面宠物] {text}"
                    res = await self._call_cap("internal_chat.send", {"text": tagged})
                    self._log().info("[desktop_pet_ws] 已上行投递给大脑: %s -> %s", tagged[:50], res)
                except Exception as exc:
                    self._awaiting_reply = False
                    self._log().warning("[desktop_pet_ws] internal_chat.send 失败: %s", exc)
            return

        if ftype == "event.touch":
            if not self.config.behavior.forward_touch_events:
                return
            now = time.monotonic()
            cd = max(1.0, float(self.config.behavior.touch_cooldown_sec or 15.0))
            if now - self._last_touch_sent_at < cd:
                return
            self._last_touch_sent_at = now
            summary = str(data.get("summary") or f"主人在桌宠上戳了戳我 ({data.get('zone', 'body')})")
            try:
                await self._call_cap("internal_chat.send", {"text": f"[桌宠互动] {summary}"})
                self._log().info("[desktop_pet_ws] 已上报戳一戳: %s", summary)
            except Exception as exc:
                self._log().warning("[desktop_pet_ws] 上报戳一戳失败: %s", exc)

    # ---- MaiBot Hook Handlers (Observe Mode) ----

    @HookHandler(
        "maisaka.planner.before_request",
        mode=HookMode.OBSERVE,
        description="在 Planner 开始思考时同步桌宠思考中状态",
    )
    async def on_plan_stage(self, hook_name: str = "", **kwargs: Any) -> None:
        del hook_name, kwargs
        if not self._is_enabled() or not self.config.behavior.sync_brain_stage:
            return
        # 仅在等待桌宠对话回复且未刚发完回复时推送思考态，避免第二轮 stop() 覆盖刚显示的回复气泡
        if not self._awaiting_reply or (time.monotonic() - self._last_reply_at < 6.0):
            return
        await self._send_frame({"type": "state.brain_stage", "stage": "Planner"})

    @HookHandler(
        "maisaka.planner.after_response",
        mode=HookMode.OBSERVE,
        description="当 Planner 决定结束回合（stop/wait/无工具）且未在桌宠侧回复时，自动收起桌宠思考态",
    )
    async def on_planner_after_response(
        self,
        hook_name: str = "",
        output_items: Optional[List[Dict[str, Any]]] = None,
        **kwargs: Any,
    ) -> None:
        del hook_name, kwargs
        if not self._is_enabled() or not self._awaiting_reply:
            return
        items = output_items if isinstance(output_items, list) else []
        tool_names: List[str] = []
        for it in items:
            if not isinstance(it, dict):
                continue
            itype = str(it.get("type") or it.get("item_type") or "").lower()
            name = str(
                it.get("name")
                or it.get("tool_name")
                or (it.get("function") or {}).get("name", "")
                if isinstance(it.get("function"), dict)
                else (it.get("name") or it.get("tool_name") or "")
            ).strip().lower()
            if name:
                tool_names.append(name)
            elif "tool" in itype or "call" in itype:
                tool_names.append(itype)

        # 回合结束（调用了 stop/wait 或未调用任何工具）但并未触发桌宠侧回复 -> 立即通知桌宠退出思考中
        if not tool_names or "stop" in tool_names or "wait" in tool_names:
            self._awaiting_reply = False
            await self._send_frame({"type": "state.brain_stage", "stage": "idle"})
            self._log().info("[desktop_pet_ws] Planner 静默结束回合 (%s)，已通知桌宠收起思考态", tool_names or ["no_tool"])

    @HookHandler(
        "send_service.after_send",
        mode=HookMode.OBSERVE,
        description="将内部会话（桌宠/WebUI）的回复实时转发到桌宠气泡",
    )
    async def on_after_send(
        self,
        hook_name: str = "",
        message: Optional[Dict[str, Any]] = None,
        sent: bool = True,
        **kwargs: Any,
    ) -> None:
        del hook_name, kwargs
        if not sent or not self._is_enabled() or not self.config.behavior.relay_internal_replies:
            return
        if message is None:
            return

        def _get(obj: Any, *keys: str) -> Any:
            for k in keys:
                if isinstance(obj, dict) and k in obj and obj[k] is not None:
                    return obj[k]
                if hasattr(obj, k):
                    val = getattr(obj, k)
                    if val is not None:
                        return val
            return None

        platform = str(_get(message, "platform") or "")
        if not platform:
            for sub_key in ("chat_stream", "message_info", "session", "chat_info"):
                sub = _get(message, sub_key)
                if sub is not None:
                    platform = str(_get(sub, "platform") or "")
                    if platform:
                        break
        if platform and platform != self._internal_platform:
            return

        text = str(
            _get(message, "plain_text", "processed_plain_text", "display_message", "text", "content") or ""
        ).strip()
        if not text:
            # 尝试从 raw_message / message_segment 提取文本段
            raw = _get(message, "raw_message", "message_segment")
            if isinstance(raw, dict):
                text = str(_get(raw, "data", "text") or "").strip()
            elif isinstance(raw, list):
                parts = [str(seg.get("data") or seg.get("text") or "") for seg in raw if isinstance(seg, dict) and seg.get("type") == "text"]
                text = "".join(parts).strip()

        if text:
            self._awaiting_reply = False
            self._last_reply_at = time.monotonic()
            ok = await self._send_frame({"type": "text", "text": text, "mode": "show", "tts": True})
            self._log().info("[desktop_pet_ws] 转发大脑回复到桌宠 (ok=%s): %s", ok, text[:60])

    # ---- Brain LLM Tools ----

    @Tool(
        "desktop_pet_speak",
        description="让 Windows 桌面宠物主动说话（气泡+语音）并可切换表情与动作。注意：在内部会话回复 [来源:桌面宠物] 时 reply 会自动同步到桌宠，无需重复调用本工具；本工具主要用于在 QQ 聊天或自主巡检时跨端向桌宠喊话。若主人在桌宠里要求你去 QQ 发消息，请使用 proactive_speak 选择 QQ 会话。",
        parameters=[
            ToolParameterInfo(name="text", param_type=ToolParamType.STRING, description="要在桌宠气泡里显示的话", required=True),
            ToolParameterInfo(
                name="expression",
                param_type=ToolParamType.STRING,
                description="可选表情：neutral / joy / anger / sadness / surprise / smirk / fear",
                required=False,
            ),
            ToolParameterInfo(
                name="motion",
                param_type=ToolParamType.STRING,
                description="可选动作名或子串（如 VRMA_02 或 random）",
                required=False,
            ),
        ],
    )
    async def tool_desktop_pet_speak(
        self, text: str = "", expression: str = "", motion: str = "", **kwargs: Any
    ) -> Dict[str, Any]:
        if not text.strip():
            return {"name": "desktop_pet_speak", "content": "text 不能为空"}
        items: List[Dict[str, Any]] = [{"type": "text", "text": text.strip(), "mode": "show"}]
        if expression.strip():
            items.append({"type": "expression", "name": expression.strip(), "duration_sec": 4.5})
        if motion.strip():
            items.append({"type": "motion", "name": motion.strip()})
        ok = await self._send_frame({"type": "batch", "items": items})
        return {
            "name": "desktop_pet_speak",
            "content": "已发送到桌宠显示" if ok else "桌宠当前未连接",
        }

    @Tool(
        "desktop_pet_emote",
        description="切换桌面宠物的表情或播放一套 3D/Live2D 动作。",
        parameters=[
            ToolParameterInfo(
                name="expression",
                param_type=ToolParamType.STRING,
                description="表情：neutral / joy / anger / sadness / surprise / smirk / fear",
                required=False,
            ),
            ToolParameterInfo(
                name="motion",
                param_type=ToolParamType.STRING,
                description="动作名或 random（如 VRMA_01 ~ VRMA_07）",
                required=False,
            ),
            ToolParameterInfo(
                name="duration_sec",
                param_type=ToolParamType.FLOAT,
                description="表情保持秒数，默认 4.0",
                required=False,
            ),
        ],
    )
    async def tool_desktop_pet_emote(
        self, expression: str = "", motion: str = "", duration_sec: float = 4.0, **kwargs: Any
    ) -> Dict[str, Any]:
        items: List[Dict[str, Any]] = []
        if expression.strip():
            items.append({"type": "expression", "name": expression.strip(), "duration_sec": duration_sec})
        if motion.strip():
            items.append({"type": "motion", "name": motion.strip()})
        if not items:
            return {"name": "desktop_pet_emote", "content": "至少提供 expression 或 motion"}
        ok = await self._send_frame({"type": "batch", "items": items})
        return {
            "name": "desktop_pet_emote",
            "content": "已执行桌宠表情/动作" if ok else "桌宠当前未连接",
        }

    @Tool(
        "desktop_pet_gaze",
        description="控制桌面宠物的视线/转头方向，或恢复自动跟随鼠标。",
        parameters=[
            ToolParameterInfo(name="x", param_type=ToolParamType.FLOAT, description="水平视线 -1.0(左) 到 1.0(右)", required=False),
            ToolParameterInfo(name="y", param_type=ToolParamType.FLOAT, description="垂直视线 -1.0(下) 到 1.0(上)", required=False),
            ToolParameterInfo(name="auto", param_type=ToolParamType.BOOLEAN, description="设为 true 恢复鼠标追踪", required=False),
        ],
    )
    async def tool_desktop_pet_gaze(
        self, x: float = 0.0, y: float = 0.0, auto: bool = False, **kwargs: Any
    ) -> Dict[str, Any]:
        ok = await self._send_frame({
            "type": "command",
            "action": "gaze",
            "x": x,
            "y": y,
            "auto": auto,
            "duration": 4.0,
        })
        return {
            "name": "desktop_pet_gaze",
            "content": "已更新桌宠视线" if ok else "桌宠当前未连接",
        }

    @Tool(
        "desktop_pet_screenshot",
        description="截取主人 Windows 电脑当前屏幕画面并返回图片，用于查看主人正在看什么、做什么或排查问题。默认截取主屏 (primary)。",
        parameters=[
            ToolParameterInfo(
                name="monitor",
                param_type=ToolParamType.STRING,
                description="要截取的屏幕：primary(主屏，默认) / pet(桌宠所在副屏) / all(全部屏幕合并)",
                required=False,
            ),
        ],
    )
    async def tool_desktop_pet_screenshot(self, monitor: str = "primary", **kwargs: Any) -> Dict[str, Any]:
        del kwargs
        mon = (monitor or "primary").strip().lower()
        ack = await self._request_cmd(
            {"type": "cmd.screen.capture", "monitor": mon, "max_width": 1280, "quality": 78},
            timeout=12.0,
        )
        if not ack or not ack.get("ok"):
            err = (ack or {}).get("error") or "桌宠未连接或截屏超时"
            return {"name": "desktop_pet_screenshot", "success": False, "content": f"截屏失败：{err}"}
        data = ack.get("data") if isinstance(ack.get("data"), dict) else {}
        b64 = str(data.get("image_base64") or "").strip()
        if not b64:
            return {"name": "desktop_pet_screenshot", "success": False, "content": "截屏返回空图像"}
        w = data.get("width", 0)
        h = data.get("height", 0)
        mon_label = data.get("monitor", mon)
        self._log().info("[desktop_pet_ws] 已获取屏幕截图 (%s, %sx%s, %d KB)", mon_label, w, h, len(b64) * 3 // 4096)
        return {
            "name": "desktop_pet_screenshot",
            "success": True,
            "content": f"已截取主人屏幕（{mon_label}，{w}x{h}），画面已附带在本次工具结果中。",
            "content_items": [
                {
                    "content_type": "image",
                    "data": b64,
                    "mime_type": str(data.get("mime_type") or "image/jpeg"),
                }
            ],
        }


def create_plugin() -> DesktopPetWsBridgePlugin:
    """MaiBot 插件加载器入口工厂函数。"""
    return DesktopPetWsBridgePlugin()

