#!/usr/bin/env python3
"""
Generates 7 natural Turkish neural voiceover segments (edge-tts tr-TR-AhmetNeural),
measures exact durations via ffprobe, synthesizes a subtle warm cinema ambient pad
plus soft tactile UI click ticks synchronized to each scene's click timestamps,
and outputs:
  - artifacts/tutorial-work/master_audio.wav (48 kHz, 16-bit stereo)
  - artifacts/tutorial-work/timeline.json
"""

import asyncio
import json
import math
import os
import struct
import subprocess
import wave
from pathlib import Path

FPS = 24
SAMPLE_RATE = 48000

REPO_ROOT = Path(__file__).resolve().parents[2]
WORK_DIR = REPO_ROOT / "artifacts" / "tutorial-work"
CLIPS_DIR = WORK_DIR / "clips"

VOICE = "tr-TR-AhmetNeural"
FALLBACK_VOICE = "tr-TR-EmelNeural"
RATE = "+4%"

# 7 structured tutorial scenes with Turkish narration, lower-third metadata,
# and relative click sound timestamps (seconds from scene start).
SCENES = [
    {
        "id": "intro",
        "step": "01 / 07",
        "chapterTitle": "Giriş ve Genel Bakış",
        "captionTitle": "CINEOPS · BAKSI v1.1",
        "captionSub": "%100 çevrimdışı, ücretsiz ve açık kaynaklı DCP · CPL · KDM · .PEM doğrulama aracı",
        "leadIn": 1.60,
        "tailOut": 0.65,
        "clicks": [],
        "narration": (
            "Merhaba. Sineops Baksı; sinema makinistleri ve teknik ekipler için geliştirilmiş, "
            "tamamen çevrimdışı çalışan ücretsiz bir DCP, KDM ve sertifika doğrulama aracıdır."
        ),
    },
    {
        "id": "simple_3way",
        "step": "02 / 07",
        "chapterTitle": "Basit İnceleme ve 3'lü Uyumluluk",
        "captionTitle": "Basit İnceleme · 3'lü Uyumluluk Kontrolü",
        "captionSub": "CPL (.xml), KDM (.xml) ve sunucu .PEM sertifikasını sürükleyip saniyeler içinde doğrulayın",
        "leadIn": 0.45,
        "tailOut": 0.70,
        "clicks": [1.75],
        "narration": (
            "Basit İnceleme ekranına film CPL dosyasını, KDM anahtarını ve sunucunuzun pem sertifikasını sürükleyin. "
            "Baksı; anahtarın hem bu filme hem de doğru MediaBlock seri numarasına ait olduğunu saniyeler içinde doğrular."
        ),
    },
    {
        "id": "multi_kdm",
        "step": "03 / 07",
        "chapterTitle": "Çoklu KDM Klasörü Kontrolü",
        "captionTitle": "Çoklu KDM Analizi · Salon Bazlı Eşleşme",
        "captionSub": "Klasörle gelen tüm salon anahtarlarını tek listede inceleyin; uyumsuz veya süresi dolanları anında görün",
        "leadIn": 0.45,
        "tailOut": 0.65,
        "clicks": [1.35],
        "narration": (
            "Klasörle gelen çoklu KDM dosyalarını da tek seferde ekleyebilir; "
            "hangi salon anahtarının geçerli, hangisinin uyumsuz olduğunu tek listede görebilirsiniz."
        ),
    },
    {
        "id": "speed_test",
        "step": "04 / 07",
        "chapterTitle": "Ortam Hız Testi (USB / CRU / SSD)",
        "captionTitle": "Ayrıntılı İnceleme · Ortam Hız Testi",
        "captionSub": "Doğrulama öncesinde diskin gerçek okuma hızını ve tahmini bitiş süresini ölçün",
        "leadIn": 0.45,
        "tailOut": 0.70,
        "clicks": [0.95, 2.35],
        "narration": (
            "Ayrıntılı İnceleme sekmesinde, işleme başlamadan önce Hız Testi butonuna tıklayarak "
            "diskinizin gerçek okuma hızını ve doğrulamanın kaç dakika süreceğini önceden ölçebilirsiniz."
        ),
    },
    {
        "id": "deep_sha1",
        "step": "05 / 07",
        "chapterTitle": "Tam DCP ve PKL SHA-1 Denetimi",
        "captionTitle": "Tam Paket Doğrulama · SMPTE & PKL SHA-1",
        "captionSub": "XML dijital imzalar, MXF başlıkları ve SHA-1 bütünlük kontrolü (veya hızlı yapısal mod)",
        "leadIn": 0.45,
        "tailOut": 0.70,
        "clicks": [0.80],
        "narration": (
            "Doğrulamayı başlattığınızda tüm SMPTE şemaları, dijital imzalar, MXF başlıkları ve "
            "PKL SHA bir dosya bütünlüğü tek tek denetlenir. Acil durumlarda SHA bir kutusunu kapatarak "
            "birkaç saniyede hızlı kontrol de yapabilirsiniz."
        ),
    },
    {
        "id": "live_report",
        "step": "06 / 07",
        "chapterTitle": "Canlı A4 Rapor ve 4 Dil Desteği",
        "captionTitle": "Canlı A4 Teknik Rapor · PDF & TXT Çıktısı",
        "captionSub": "Türkçe, İngilizce, Almanca veya İspanyolca A4 PDF ve metin raporu oluşturun",
        "leadIn": 0.45,
        "tailOut": 0.70,
        "clicks": [1.05, 4.10, 5.60, 7.60],
        "narration": (
            "Rapor ekranında sonuçları A4 sayfa düzeninde canlı önizleyebilir; "
            "Türkçe, İngilizce, Almanca veya İspanyolca dillerinde tek tıkla PDF ya da metin raporu olarak kaydedebilirsiniz."
        ),
    },
    {
        "id": "reset_outro",
        "step": "07 / 07",
        "chapterTitle": "Ekranı Temizle ve Yeni Filme Geçiş",
        "captionTitle": "Tek Tıkla Sıfırlama · Yeni Filme Hazır",
        "captionSub": "Ekranı Temizle ile tüm oturumu sıfırlayın — www.cineops.com.tr · github.com/cineops/baksi",
        "leadIn": 0.45,
        "tailOut": 2.20,
        "clicks": [1.35],
        "narration": (
            "Raporu aldıktan sonra Ekranı Temizle butonuyla tüm alanları tek tıkla sıfırlayıp "
            "hemen bir sonraki filme geçebilirsiniz. Sineops Baksı, ücretsiz ve açık kaynak olarak hizmetinizde."
        ),
    },
]


async def synth_one(idx: int, text: str, out_mp3: Path) -> None:
    import edge_tts

    for voice in (VOICE, FALLBACK_VOICE):
        try:
            comm = edge_tts.Communicate(text, voice=voice, rate=RATE)
            await comm.save(str(out_mp3))
            if out_mp3.exists() and out_mp3.stat().st_size > 1000:
                return
        except Exception as exc:
            print(f"[WARN] edge-tts failed with {voice} on scene {idx}: {exc}")

    # Emergency fallback using gTTS if edge endpoint is transiently unavailable
    from gtts import gTTS
    tts = gTTS(text=text, lang="tr", slow=False)
    tts.save(str(out_mp3))


def probe_duration(path: Path) -> float:
    out = subprocess.check_output(
        [
            "ffprobe",
            "-v",
            "error",
            "-show_entries",
            "format=duration",
            "-of",
            "default=noprint_wrappers=1:nokey=1",
            str(path),
        ],
        text=True,
    ).strip()
    return float(out)


def mp3_to_pcm_wav(mp3_path: Path, wav_path: Path) -> None:
    # Convert to mono 48kHz PCM with gentle broadcast highpass & loudness normalization
    subprocess.run(
        [
            "ffmpeg",
            "-y",
            "-i",
            str(mp3_path),
            "-af",
            "highpass=f=85,acompressor=threshold=-18dB:ratio=2.5:attack=10:release=120,alimiter=limit=0.88",
            "-ar",
            str(SAMPLE_RATE),
            "-ac",
            "1",
            "-c:a",
            "pcm_s16le",
            str(wav_path),
        ],
        check=True,
        stdout=subprocess.DEVNULL,
        stderr=subprocess.DEVNULL,
    )


def read_mono_s16(wav_path: Path) -> list[int]:
    with wave.open(str(wav_path), "rb") as wf:
        n = wf.getnframes()
        raw = wf.readframes(n)
    return list(struct.unpack(f"<{n}h", raw))


def build_ui_click_samples() -> list[float]:
    """Soft, modern tactile UI click (~32ms filtered sine-decay)."""
    n = int(SAMPLE_RATE * 0.032)
    out = []
    for i in range(n):
        t = i / SAMPLE_RATE
        env = math.exp(-t * 170.0)
        sig = 0.65 * math.sin(2.0 * math.pi * 1150.0 * t) + 0.35 * math.sin(2.0 * math.pi * 2400.0 * t)
        out.append(sig * env * 0.11)
    return out


def format_mmss(sec: float) -> str:
    s = int(round(sec))
    return f"{s // 60:02d}:{s % 60:02d}"


async def main() -> None:
    WORK_DIR.mkdir(parents=True, exist_ok=True)
    CLIPS_DIR.mkdir(parents=True, exist_ok=True)

    timeline_scenes = []
    cursor_frame = 0

    for idx, sc in enumerate(SCENES):
        mp3_path = CLIPS_DIR / f"scene_{idx:02d}.mp3"
        wav_path = CLIPS_DIR / f"scene_{idx:02d}.wav"
        print(f"[TTS] Synthesizing scene {idx + 1}/7 ({sc['id']})...")
        await synth_one(idx, sc["narration"], mp3_path)
        mp3_to_pcm_wav(mp3_path, wav_path)
        voice_dur = probe_duration(wav_path)

        raw_dur = sc["leadIn"] + voice_dur + sc["tailOut"]
        # Quantize scene duration to exact integer frames at 24 fps so audio & video never drift
        frame_count = max(int(math.ceil(raw_dur * FPS)), int(6.5 * FPS))
        exact_dur = frame_count / FPS
        start_sec = cursor_frame / FPS

        scene_entry = {
            "index": idx,
            "id": sc["id"],
            "step": sc["step"],
            "chapterTitle": sc["chapterTitle"],
            "captionTitle": sc["captionTitle"],
            "captionSub": sc["captionSub"],
            "narration": sc["narration"],
            "leadIn": sc["leadIn"],
            "voiceDuration": round(voice_dur, 4),
            "durationSec": round(exact_dur, 4),
            "startSec": round(start_sec, 4),
            "startMmSs": format_mmss(start_sec),
            "startFrame": cursor_frame,
            "frameCount": frame_count,
            "endFrame": cursor_frame + frame_count,
            "clicks": sc["clicks"],
            "wavPath": str(wav_path),
        }
        timeline_scenes.append(scene_entry)
        cursor_frame += frame_count
        print(
            f"      voice={voice_dur:.2f}s -> total={exact_dur:.2f}s "
            f"({frame_count} frames @ {scene_entry['startMmSs']})"
        )

    total_frames = cursor_frame
    total_sec = total_frames / FPS
    total_samples = int(round(total_sec * SAMPLE_RATE))
    print(f"[MIX] Building stereo 48kHz master track: {total_sec:.2f}s ({total_frames} frames)...")

    left_buf = [0.0] * total_samples
    right_buf = [0.0] * total_samples

    # 1. Subtle warm ambient cinema pad (-31 dB, D2 + A2 + F#3 warm fifth/major tenth)
    fade_in_samples = int(1.2 * SAMPLE_RATE)
    fade_out_samples = int(2.0 * SAMPLE_RATE)
    freqs_l = (73.42, 146.83, 220.00, 369.99)
    freqs_r = (73.42, 146.95, 220.12, 370.15)
    amps = (0.42, 0.28, 0.18, 0.12)
    base_gain = 0.022  # ~ -33 dBFS subtle studio bed

    two_pi_sr = 2.0 * math.pi / SAMPLE_RATE
    for i in range(total_samples):
        lfo = 0.85 + 0.15 * math.sin(two_pi_sr * 0.14 * i)
        env = base_gain * lfo
        if i < fade_in_samples:
            env *= i / fade_in_samples
        elif i > total_samples - fade_out_samples:
            env *= (total_samples - i) / fade_out_samples

        sl = (
            amps[0] * math.sin(two_pi_sr * freqs_l[0] * i)
            + amps[1] * math.sin(two_pi_sr * freqs_l[1] * i)
            + amps[2] * math.sin(two_pi_sr * freqs_l[2] * i)
            + amps[3] * math.sin(two_pi_sr * freqs_l[3] * i)
        )
        sr = (
            amps[0] * math.sin(two_pi_sr * freqs_r[0] * i)
            + amps[1] * math.sin(two_pi_sr * freqs_r[1] * i)
            + amps[2] * math.sin(two_pi_sr * freqs_r[2] * i)
            + amps[3] * math.sin(two_pi_sr * freqs_r[3] * i)
        )
        left_buf[i] = sl * env
        right_buf[i] = sr * env

    # 2. Overlay voiceover clips centered in stereo
    click_wave = build_ui_click_samples()
    for sc in timeline_scenes:
        samples = read_mono_s16(Path(sc["wavPath"]))
        offset = int(round((sc["startSec"] + sc["leadIn"]) * SAMPLE_RATE))
        for j, s16 in enumerate(samples):
            pos = offset + j
            if pos >= total_samples:
                break
            v = (s16 / 32768.0) * 0.92
            left_buf[pos] += v
            right_buf[pos] += v

        # 3. Overlay soft UI click ticks at exact scene click offsets
        for clk_rel in sc["clicks"]:
            c_off = int(round((sc["startSec"] + clk_rel) * SAMPLE_RATE))
            for j, cv in enumerate(click_wave):
                pos = c_off + j
                if 0 <= pos < total_samples:
                    left_buf[pos] += cv
                    right_buf[pos] += cv

    # Write 16-bit stereo WAV
    master_wav = WORK_DIR / "master_audio.wav"
    pcm_bytes = bytearray(total_samples * 4)
    for i in range(total_samples):
        lv = max(-0.98, min(0.98, left_buf[i]))
        rv = max(-0.98, min(0.98, right_buf[i]))
        struct.pack_into("<hh", pcm_bytes, i * 4, int(lv * 32767), int(rv * 32767))

    with wave.open(str(master_wav), "wb") as wf:
        wf.setnchannels(2)
        wf.setsampwidth(2)
        wf.setframerate(SAMPLE_RATE)
        wf.writeframes(pcm_bytes)

    # Strip internal wavPath from exported timeline.json
    public_scenes = [{k: v for k, v in s.items() if k != "wavPath"} for s in timeline_scenes]
    timeline = {
        "fps": FPS,
        "width": 1920,
        "height": 1080,
        "totalFrames": total_frames,
        "totalDurationSec": round(total_sec, 4),
        "totalDurationMmSs": format_mmss(total_sec),
        "voice": VOICE,
        "scenes": public_scenes,
    }
    timeline_path = WORK_DIR / "timeline.json"
    timeline_path.write_text(json.dumps(timeline, ensure_ascii=False, indent=2), encoding="utf-8")
    print(f"[OK] Wrote {master_wav} and {timeline_path}")


if __name__ == "__main__":
    asyncio.run(main())
