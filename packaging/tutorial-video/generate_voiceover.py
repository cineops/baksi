#!/usr/bin/env python3
"""
Generates 7 Turkish voiceover segments (or ingests user-provided custom audio clips / single recording),
measures exact durations via ffprobe, and outputs a 100% studio-silent-background stereo 48kHz WAV track
plus exact frame-quantized timeline.json (24 fps).

Zero background drone/pad, zero artificial click noise, zero compressor floor boost.
"""

import asyncio
import json
import math
import struct
import subprocess
import wave
from pathlib import Path

FPS = 24
SAMPLE_RATE = 48000

REPO_ROOT = Path(__file__).resolve().parents[2]
CUSTOM_DIR = Path(__file__).resolve().parent / "custom-audio"
WORK_DIR = REPO_ROOT / "artifacts" / "tutorial-work"
CLIPS_DIR = WORK_DIR / "clips"

VOICE = "tr-TR-AhmetNeural"
FALLBACK_VOICE = "tr-TR-EmelNeural"
RATE = "+4%"

# Updated 7-scene storyboard with explicit file/folder selection dialogs
# and selecting the DCP folder BEFORE running Storage Speed Test.
SCENES = [
    {
        "id": "intro",
        "step": "01 / 07",
        "chapterTitle": "Giriş ve Genel Bakış",
        "captionTitle": "CINEOPS · BAKSI v1.1",
        "captionSub": "%100 çevrimdışı, ücretsiz ve açık kaynaklı DCP · CPL · KDM · .PEM doğrulama aracı",
        "leadIn": 1.60,
        "tailOut": 0.65,
        "narration": (
            "Merhaba. Sineops Baksı; sinema makinistleri ve teknik ekipler için geliştirilmiş, "
            "tamamen çevrimdışı çalışan ücretsiz bir DCP, KDM ve sertifika doğrulama aracıdır."
        ),
    },
    {
        "id": "simple_3way",
        "step": "02 / 07",
        "chapterTitle": "Dosya Seçimi ve 3'lü Uyumluluk",
        "captionTitle": "Basit İnceleme · CPL, KDM ve .PEM Dosya Seçimi",
        "captionSub": "Dosya Seç penceresinden CPL (.xml), KDM (.xml) ve .PEM sertifikasını seçip 3'lü uyumu doğrulayın",
        "leadIn": 0.50,
        "tailOut": 0.75,
        "narration": (
            "Basit İnceleme ekranında Dosya Seç butonuna tıklayarak filmin CPL dosyasını, "
            "KDM anahtarını ve sunucunuzun pem sertifikasını seçin. Baksı; anahtarın hem bu filme "
            "hem de doğru MediaBlock seri numarasına ait olduğunu saniyeler içinde doğrular."
        ),
    },
    {
        "id": "multi_kdm",
        "step": "03 / 07",
        "chapterTitle": "Çoklu KDM Klasörü Seçimi",
        "captionTitle": "Çoklu KDM Klasörü · Salon Bazlı Eşleşme",
        "captionSub": "Klasörden Ekle ile dağıtımcı KDM klasörünü seçin; geçerli ve uyumsuz anahtarları tek listede görün",
        "leadIn": 0.50,
        "tailOut": 0.70,
        "narration": (
            "Klasörden Ekle seçeneğiyle çoklu KDM klasörünü de tek seferde seçebilir; "
            "hangi salon anahtarının geçerli, hangisinin farklı bir filme veya cihaza ait olduğunu tek listede görebilirsiniz."
        ),
    },
    {
        "id": "speed_test",
        "step": "04 / 07",
        "chapterTitle": "DCP Klasörü Seçimi ve Ortam Hız Testi",
        "captionTitle": "Ayrıntılı İnceleme · Önce DCP Klasörü, Sonra Hız Testi",
        "captionSub": "Önce harici diskteki DCP klasörünü seçin, ardından Hız Testi ile okuma hızını ve süreyi ölçün",
        "leadIn": 0.50,
        "tailOut": 0.85,
        "narration": (
            "Ayrıntılı İnceleme sekmesinde önce DCP Klasörü Seç butonuyla filmin bulunduğu diski ve klasörü belirleyin. "
            "Ardından Hız Testi butonuna tıklayarak, o diskin gerçek okuma hızını ve doğrulamanın kaç dakika süreceğini "
            "işleme başlamadan önce ölçebilirsiniz."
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
        "narration": (
            "Doğrulamayı başlattığınızda tüm SMPTE şemaları, dijital imzalar, MXF başlıkları ve "
            "PKL SHA bir dosya bütünlüğü tek tek denetlenir. Acil durumlarda SHA bir kutusunu kapatarak "
            "birkaç saniyede hızlı yapısal kontrol de yapabilirsiniz."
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
        "narration": (
            "Raporu aldıktan sonra Ekranı Temizle butonuyla tüm alanları tek tıkla sıfırlayıp "
            "hemen bir sonraki filme geçebilirsiniz. Sineops Baksı, ücretsiz ve açık kaynak olarak hizmetinizde."
        ),
    },
]


def find_custom_scene_clip(idx: int) -> Path | None:
    """Checks if packaging/tutorial-video/custom-audio/scene_00.(wav|mp3|m4a|ogg) exists."""
    if not CUSTOM_DIR.exists():
        return None
    for stem in (f"scene_{idx:02d}", f"sahne{idx + 1}", f"sahne_{idx + 1:02d}", f"0{idx + 1}"):
        for ext in (".wav", ".mp3", ".m4a", ".ogg", ".flac", ".aac"):
            cand = CUSTOM_DIR / f"{stem}{ext}"
            if cand.exists() and cand.stat().st_size > 500:
                return cand
    return None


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


def to_clean_pcm_wav(src_path: Path, wav_path: Path) -> None:
    """Decode cleanly to 48kHz mono 16-bit PCM with zero background floor boost."""
    subprocess.run(
        [
            "ffmpeg",
            "-y",
            "-i",
            str(src_path),
            "-af",
            "aresample=48000,alimiter=limit=0.92",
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


def format_mmss(sec: float) -> str:
    s = int(round(sec))
    return f"{s // 60:02d}:{s % 60:02d}"


async def main() -> None:
    WORK_DIR.mkdir(parents=True, exist_ok=True)
    CLIPS_DIR.mkdir(parents=True, exist_ok=True)

    timeline_scenes = []
    cursor_frame = 0
    used_custom = False

    for idx, sc in enumerate(SCENES):
        wav_path = CLIPS_DIR / f"scene_{idx:02d}.wav"
        custom_clip = find_custom_scene_clip(idx)

        if custom_clip is not None:
            used_custom = True
            print(f"[AUDIO] Using custom clip for scene {idx + 1}/7: {custom_clip.name}")
            to_clean_pcm_wav(custom_clip, wav_path)
        else:
            mp3_path = CLIPS_DIR / f"scene_{idx:02d}.mp3"
            print(f"[TTS] Synthesizing scene {idx + 1}/7 ({sc['id']})...")
            await synth_one(idx, sc["narration"], mp3_path)
            to_clean_pcm_wav(mp3_path, wav_path)

        voice_dur = probe_duration(wav_path)
        # Ensure each scene has enough minimum visual time for its dialog choreography
        min_scene_sec = {
            "intro": 9.0,
            "simple_3way": 11.5,
            "multi_kdm": 9.5,
            "speed_test": 12.5,
            "deep_sha1": 11.5,
            "live_report": 11.0,
            "reset_outro": 10.0,
        }.get(sc["id"], 8.0)

        raw_dur = max(min_scene_sec, sc["leadIn"] + voice_dur + sc["tailOut"])
        frame_count = int(math.ceil(raw_dur * FPS))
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
    print(f"[MIX] Building 100% pure studio-silent-bed stereo 48kHz master: {total_sec:.2f}s ({total_frames} frames)...")

    # Pure digital silence (0.0) everywhere except the clean voiceover!
    mono_buf = [0] * total_samples

    for sc in timeline_scenes:
        samples = read_mono_s16(Path(sc["wavPath"]))
        offset = int(round((sc["startSec"] + sc["leadIn"]) * SAMPLE_RATE))
        # Tiny 15ms fade-in/out on each speech clip edge to prevent any zero-crossing click
        fade_len = min(int(0.015 * SAMPLE_RATE), max(1, len(samples) // 10))
        n_s = len(samples)
        for j, s16 in enumerate(samples):
            pos = offset + j
            if pos >= total_samples:
                break
            gain = 0.94
            if j < fade_len:
                gain *= j / fade_len
            elif j > n_s - fade_len:
                gain *= (n_s - j) / fade_len
            val = int(max(-32767, min(32767, round(s16 * gain))))
            mono_buf[pos] = val

    master_wav = WORK_DIR / "master_audio.wav"
    pcm_bytes = bytearray(total_samples * 4)
    for i, s_val in enumerate(mono_buf):
        struct.pack_into("<hh", pcm_bytes, i * 4, s_val, s_val)

    with wave.open(str(master_wav), "wb") as wf:
        wf.setnchannels(2)
        wf.setsampwidth(2)
        wf.setframerate(SAMPLE_RATE)
        wf.writeframes(pcm_bytes)

    public_scenes = [{k: v for k, v in s.items() if k != "wavPath"} for s in timeline_scenes]
    timeline = {
        "fps": FPS,
        "width": 1920,
        "height": 1080,
        "totalFrames": total_frames,
        "totalDurationSec": round(total_sec, 4),
        "totalDurationMmSs": format_mmss(total_sec),
        "voice": "custom" if used_custom else VOICE,
        "scenes": public_scenes,
    }
    timeline_path = WORK_DIR / "timeline.json"
    timeline_path.write_text(json.dumps(timeline, ensure_ascii=False, indent=2), encoding="utf-8")
    print(f"[OK] Wrote studio-silent {master_wav} and {timeline_path}")


if __name__ == "__main__":
    asyncio.run(main())
