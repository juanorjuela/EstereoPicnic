#!/usr/bin/env python3
"""Procedurally generate ambient / footstep / jump WAV then OGG (ffmpeg).
License: original generated audio — CC0 / public domain equivalent for this demo.
"""
from __future__ import annotations

import math
import os
import random
import struct
import subprocess
import wave
from pathlib import Path

OUT = Path(__file__).resolve().parents[1] / "public" / "assets" / "audio"
RATE = 22050


def write_wav(path: Path, samples: list[float], rate: int = RATE) -> None:
    with wave.open(str(path), "w") as w:
        w.setnchannels(1)
        w.setsampwidth(2)
        w.setframerate(rate)
        frames = b"".join(
            struct.pack("<h", max(-32767, min(32767, int(s * 32767)))) for s in samples
        )
        w.writeframes(frames)


def ambient(dur: float = 8.0) -> list[float]:
    n = int(RATE * dur)
    out: list[float] = []
    for i in range(n):
        t = i / RATE
        s = 0.12 * math.sin(2 * math.pi * 110 * t)
        s += 0.08 * math.sin(2 * math.pi * 165 * t)
        s += 0.05 * math.sin(2 * math.pi * 220 * t + 0.3 * math.sin(2 * math.pi * 0.2 * t))
        s += 0.03 * math.sin(2 * math.pi * 330 * t)
        s += 0.015 * (random.random() * 2 - 1)
        fade = min(1.0, t * 2, (dur - t) * 2)
        out.append(s * fade * 0.7)
    return out


def footstep() -> list[float]:
    out: list[float] = []
    for i in range(int(RATE * 0.12)):
        t = i / RATE
        env = math.exp(-t * 40)
        s = env * (0.5 * (random.random() * 2 - 1) + 0.3 * math.sin(2 * math.pi * 80 * t))
        out.append(s * 0.5)
    return out


def jump() -> list[float]:
    out: list[float] = []
    for i in range(int(RATE * 0.25)):
        t = i / RATE
        env = math.exp(-t * 8)
        freq = 420 - 180 * t
        out.append(env * math.sin(2 * math.pi * freq * t) * 0.45)
    return out


def to_ogg(wav: Path, ogg: Path) -> None:
    subprocess.run(
        ["ffmpeg", "-y", "-i", str(wav), "-c:a", "libvorbis", "-q:a", "3", str(ogg)],
        check=True,
        stdout=subprocess.DEVNULL,
        stderr=subprocess.DEVNULL,
    )
    wav.unlink(missing_ok=True)


def main() -> None:
    OUT.mkdir(parents=True, exist_ok=True)
    mapping = {
        "ambient": ambient(),
        "footstep": footstep(),
        "jump": jump(),
    }
    for name, samples in mapping.items():
        wav = OUT / f"{name}.wav"
        ogg = OUT / f"{name}.ogg"
        write_wav(wav, samples)
        to_ogg(wav, ogg)
        print(name, ogg.stat().st_size)
    print("audio written to", OUT)


if __name__ == "__main__":
    main()
