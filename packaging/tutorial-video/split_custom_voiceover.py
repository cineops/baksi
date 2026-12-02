#!/usr/bin/env python3
"""
Splits a single continuous 7-paragraph Turkish voiceover audio file (.mp3/.wav/.m4a)
into packaging/tutorial-video/custom-audio/scene_00.wav .. scene_06.wav by detecting
the 6 longest inter-paragraph silence gaps, and trims leading/trailing silence cleanly.
"""

import math
import struct
import subprocess
import sys
import wave
from pathlib import Path

SAMPLE_RATE = 48000
EXPECTED_SCENES = 7


def decode_to_wav(src: Path, dst: Path) -> None:
    subprocess.run(
        [
            "ffmpeg",
            "-y",
            "-i",
            str(src),
            "-ar",
            str(SAMPLE_RATE),
            "-ac",
            "1",
            "-c:a",
            "pcm_s16le",
            str(dst),
        ],
        check=True,
        stdout=subprocess.DEVNULL,
        stderr=subprocess.DEVNULL,
    )


def main() -> None:
    if len(sys.argv) < 2:
        print("Usage: split_custom_voiceover.py <input_audio_file>")
        sys.exit(1)

    src = Path(sys.argv[1]).resolve()
    out_dir = Path(__file__).resolve().parent / "custom-audio"
    out_dir.mkdir(parents=True, exist_ok=True)
    tmp_wav = out_dir / "_full_input.wav"
    decode_to_wav(src, tmp_wav)

    with wave.open(str(tmp_wav), "rb") as wf:
        n = wf.getnframes()
        samples = struct.unpack(f"<{n}h", wf.readframes(n))

    # Compute RMS in 20ms windows (960 samples @ 48kHz)
    win = 960
    n_wins = n // win
    rms = []
    for i in range(n_wins):
        chunk = samples[i * win : (i + 1) * win]
        mean_sq = sum(s * s for s in chunk) / win
        rms.append(math.sqrt(mean_sq))

    peak = max(rms) if rms else 1.0
    thresh = max(120.0, peak * 0.025)

    # Find contiguous silent runs (excluding leading & trailing silence)
    first_voice = next((i for i, v in enumerate(rms) if v > thresh), 0)
    last_voice = len(rms) - 1 - next((i for i, v in enumerate(reversed(rms)) if v > thresh), 0)

    gaps = []
    in_gap = False
    g_start = 0
    for i in range(first_voice, last_voice + 1):
        if rms[i] <= thresh:
            if not in_gap:
                in_gap = True
                g_start = i
        else:
            if in_gap:
                g_len = i - g_start
                if g_len >= 22:  # >= 0.44s pause
                    gaps.append((g_len, g_start, i))
                in_gap = False

    if len(gaps) < EXPECTED_SCENES - 1:
        raise RuntimeError(
            f"Found only {len(gaps)} silence gaps >= 0.44s; expected at least {EXPECTED_SCENES - 1}."
        )

    # Pick the 6 longest pauses and sort chronologically
    chosen = sorted(gaps, key=lambda x: x[0], reverse=True)[: EXPECTED_SCENES - 1]
    chosen.sort(key=lambda x: x[1])

    cut_wins = [first_voice]
    for _, gs, ge in chosen:
        mid = (gs + ge) // 2
        cut_wins.append(mid)
    cut_wins.append(last_voice + 1)

    for idx in range(EXPECTED_SCENES):
        w0 = cut_wins[idx]
        w1 = cut_wins[idx + 1]
        # Trim silence inside each segment leaving 60ms natural breath margin
        while w0 < w1 and rms[w0] <= thresh:
            w0 += 1
        while w1 > w0 and rms[w1 - 1] <= thresh:
            w1 -= 1
        s0 = max(0, (w0 - 3) * win)
        s1 = min(n, (w1 + 4) * win)
        seg = samples[s0:s1]

        seg_path = out_dir / f"scene_{idx:02d}.wav"
        with wave.open(str(seg_path), "wb") as wf:
            wf.setnchannels(1)
            wf.setsampwidth(2)
            wf.setframerate(SAMPLE_RATE)
            wf.writeframes(struct.pack(f"<{len(seg)}h", *seg))
        print(f"[SPLIT] scene_{idx:02d}.wav -> {len(seg) / SAMPLE_RATE:.2f}s")

    tmp_wav.unlink(missing_ok=True)


if __name__ == "__main__":
    main()
