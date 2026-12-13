"""Offline zero-VRAM Sherpa-ONNX TTS helper for DeskAvatar."""
import argparse
import os
import sys
import wave
import numpy as np
import sherpa_onnx


def find_model_files(model_dir: str):
    onnx_file = None
    lexicon_file = None
    tokens_file = None
    dict_dir = ""
    rule_fsts = []
    for name in os.listdir(model_dir):
        full = os.path.join(model_dir, name)
        low = name.lower()
        if low.endswith(".onnx") and os.path.isfile(full):
            if onnx_file is None or "int8" in low:
                onnx_file = full
        elif low == "lexicon.txt":
            lexicon_file = full
        elif low == "tokens.txt":
            tokens_file = full
        elif low == "dict" and os.path.isdir(full):
            dict_dir = full
        elif low.endswith(".fst") and os.path.isfile(full):
            rule_fsts.append(full)
    if not onnx_file or not tokens_file:
        raise FileNotFoundError(f"Missing .onnx or tokens.txt in {model_dir}")
    return onnx_file, lexicon_file or "", tokens_file, dict_dir, ",".join(sorted(rule_fsts))


def synthesize(text: str, out_wav: str, model_dir: str, sid: int = 0, speed: float = 1.0):
    onnx_file, lexicon_file, tokens_file, dict_dir, rule_fsts = find_model_files(model_dir)
    vits_cfg = sherpa_onnx.OfflineTtsVitsModelConfig(
        model=onnx_file,
        lexicon=lexicon_file,
        tokens=tokens_file,
        dict_dir=dict_dir,
    )
    model_cfg = sherpa_onnx.OfflineTtsModelConfig(
        vits=vits_cfg,
        provider="cpu",
        num_threads=2,
        debug=False,
    )
    tts_cfg = sherpa_onnx.OfflineTtsConfig(
        model=model_cfg,
        rule_fsts=rule_fsts,
        max_num_sentences=1,
    )
    tts = sherpa_onnx.OfflineTts(tts_cfg)
    audio = tts.generate(text, sid=int(sid), speed=float(speed))
    samples = np.asarray(audio.samples, dtype=np.float32)
    if samples.size == 0:
        raise RuntimeError("Sherpa-ONNX returned empty audio")
    pcm16 = np.clip(samples, -1.0, 1.0)
    pcm16 = (pcm16 * 32767.0).astype(np.int16)
    os.makedirs(os.path.dirname(os.path.abspath(out_wav)), exist_ok=True)
    with wave.open(out_wav, "wb") as wf:
        wf.setnchannels(1)
        wf.setsampwidth(2)
        wf.setframerate(int(audio.sample_rate))
        wf.writeframes(pcm16.tobytes())


def main():
    p = argparse.ArgumentParser()
    p.add_argument("--text", required=True)
    p.add_argument("--out", required=True)
    p.add_argument("--model-dir", required=True)
    p.add_argument("--sid", type=int, default=0)
    p.add_argument("--speed", type=float, default=1.0)
    args = p.parse_args()
    synthesize(args.text, args.out, args.model_dir, args.sid, args.speed)


if __name__ == "__main__":
    main()
