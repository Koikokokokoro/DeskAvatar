"""Offline CPU-only (0 VRAM) voice keyword wakeup worker using sherpa-onnx SenseVoice + RMS VAD.

Reads microphone audio via sounddevice, runs SenseVoice only on detected speech segments,
and emits newline-delimited JSON events to stdout:
  {"event": "ready", "device": "...", "keywords": [...]}
  {"event": "wake", "keyword": "心奈", "raw": "心奈"}
  {"event": "command", "keyword": "心奈", "text": "今天天气怎么样", "raw": "心奈今天天气怎么样"}
  {"event": "error", "message": "..."}
"""

from __future__ import annotations

import argparse
import collections
import ctypes
import json
import os
import queue
import re
import sys
import threading
import time
from typing import List, Optional

import numpy as np
import sherpa_onnx
import sounddevice as sd


def emit(obj: dict) -> None:
    sys.stdout.write(json.dumps(obj, ensure_ascii=False) + "\n")
    sys.stdout.flush()


def find_device_index(preferred_name: str) -> Optional[int]:
    if not preferred_name or preferred_name.strip() in ("", "系统默认麦克风"):
        return None
    target = preferred_name.strip().lower()[:14]
    try:
        for idx, dev in enumerate(sd.query_devices()):
            if dev.get("max_input_channels", 0) > 0:
                name = str(dev.get("name") or "").lower()
                if target in name:
                    return idx
    except Exception:
        pass
    return None


def normalize_text(text: str) -> str:
    # Remove punctuation & whitespace for reliable wake-word matching
    return re.sub(r"[\s，。！？、,.!?;；:：\"'“”‘’\-~～]+", "", text).lower()


def match_keyword(raw_text: str, keywords: List[str]) -> Optional[tuple[str, str]]:
    """Return (matched_keyword, remainder_text) if any keyword appears in raw_text."""
    norm_raw = normalize_text(raw_text)
    if not norm_raw:
        return None
    for kw in keywords:
        norm_kw = normalize_text(kw)
        if not norm_kw:
            continue
        if norm_kw in norm_raw:
            # Strip the first occurrence of the keyword + leading punctuation from raw_text
            idx = raw_text.lower().find(kw.lower())
            if idx >= 0:
                remainder = raw_text[idx + len(kw):].lstrip(" ，。！？、,.!?;；:：~～")
            else:
                remainder = ""
            return kw, remainder.strip()
    return None


def main() -> None:
    parser = argparse.ArgumentParser()
    parser.add_argument("--model-dir", required=True)
    parser.add_argument("--keywords", default="心奈,日和")
    parser.add_argument("--mic", default="")
    parser.add_argument("--threshold", type=float, default=0.018)
    parser.add_argument("--awake-sec", type=float, default=14.0)
    parser.add_argument("--parent-pid", type=int, default=0)
    args = parser.parse_args()

    # Watchdog: if parent DeskAvatar.exe dies (even via taskkill /F), self-exit immediately!
    if args.parent_pid > 0:
        def _watch_parent(ppid: int) -> None:
            SYNCHRONIZE = 0x00100000
            kernel32 = ctypes.windll.kernel32
            h = kernel32.OpenProcess(SYNCHRONIZE, False, ppid)
            if not h:
                os._exit(0)
            kernel32.WaitForSingleObject(h, 0xFFFFFFFF)
            kernel32.CloseHandle(h)
            os._exit(0)
        threading.Thread(target=_watch_parent, args=(args.parent_pid,), daemon=True).start()

    keywords = [k.strip() for k in re.split(r"[,，;；\n]+", args.keywords) if k.strip()]
    if not keywords:
        keywords = ["心奈", "日和"]

    model_path = os.path.join(args.model_dir, "model.int8.onnx")
    tokens_path = os.path.join(args.model_dir, "tokens.txt")
    if not os.path.isfile(model_path) or not os.path.isfile(tokens_path):
        emit({"event": "error", "message": f"未找到 SenseVoice 模型: {args.model_dir}"})
        sys.exit(1)

    try:
        recognizer = sherpa_onnx.OfflineRecognizer.from_sense_voice(
            model=model_path,
            tokens=tokens_path,
            num_threads=2,
            use_itn=True,
            language="auto",
        )
    except Exception as exc:
        emit({"event": "error", "message": f"SenseVoice 加载失败: {exc}"})
        sys.exit(1)

    sample_rate = 16000
    block_size = 1600  # 100ms
    audio_q: queue.Queue[np.ndarray] = queue.Queue(maxsize=60)

    def callback(indata: np.ndarray, frames: int, time_info, status) -> None:
        del frames, time_info, status
        try:
            audio_q.put_nowait(indata[:, 0].copy())
        except queue.Full:
            pass

    dev_idx = find_device_index(args.mic)
    dev_label = args.mic if dev_idx is not None else "系统默认麦克风"

    try:
        stream = sd.InputStream(
            samplerate=sample_rate,
            channels=1,
            dtype="float32",
            blocksize=block_size,
            device=dev_idx,
            callback=callback,
        )
        stream.start()
    except Exception as exc:
        emit({"event": "error", "message": f"麦克风打开失败: {exc}"})
        sys.exit(1)

    emit({"event": "ready", "device": dev_label, "keywords": keywords})

    pre_roll: collections.deque[np.ndarray] = collections.deque(maxlen=4)  # 0.4s pre-roll
    recording = False
    chunks: List[np.ndarray] = []
    silence_blocks = 0
    awake_until = 0.0
    ignore_until = 0.0  # Post-wake debounce/echo guard so user can react & pet doesn't hear itself
    last_kw = keywords[0]

    try:
        while True:
            chunk = audio_q.get()
            now_loop = time.monotonic()
            if now_loop < ignore_until:
                pre_roll.clear()
                recording = False
                chunks = []
                silence_blocks = 0
                continue

            rms = float(np.sqrt(np.mean(chunk * chunk)))
            is_awake = now_loop < awake_until

            if not recording:
                pre_roll.append(chunk)
                if rms >= args.threshold:
                    recording = True
                    chunks = list(pre_roll)
                    silence_blocks = 0
            else:
                chunks.append(chunk)
                if rms < args.threshold * 0.75:
                    silence_blocks += 1
                else:
                    silence_blocks = 0

                # Generous 1.5s silence debounce when awake so user can pause to think; 0.8s when idle
                need_silence = 15 if is_awake else 8
                max_blocks = 120 if is_awake else 80
                if silence_blocks >= need_silence or len(chunks) >= max_blocks:
                    recording = False
                    audio = np.concatenate(chunks)
                    chunks = []
                    pre_roll.clear()

                    if len(audio) < int(sample_rate * 0.35):
                        continue

                    s = recognizer.create_stream()
                    s.accept_waveform(sample_rate, audio)
                    recognizer.decode_stream(s)
                    raw_text = str(s.result.text or "").strip()
                    if not raw_text:
                        continue

                    now = time.monotonic()
                    matched = match_keyword(raw_text, keywords)
                    if matched is not None:
                        kw, remainder = matched
                        last_kw = kw
                        if remainder:
                            awake_until = 0.0
                            ignore_until = now + 1.2
                            emit({"event": "command", "keyword": kw, "text": remainder, "raw": raw_text})
                        else:
                            # Hold mic 1.4s while preset wake voice plays & user gets ready, then listen 14s
                            ignore_until = now + 1.4
                            awake_until = now + 1.4 + max(5.0, args.awake_sec)
                            emit({"event": "wake", "keyword": kw, "raw": raw_text})
                    elif now < awake_until:
                        awake_until = 0.0
                        ignore_until = now + 1.0
                        emit({"event": "command", "keyword": last_kw, "text": raw_text, "raw": raw_text})
    except KeyboardInterrupt:
        pass
    finally:
        try:
            stream.stop()
            stream.close()
        except Exception:
            pass


if __name__ == "__main__":
    main()
