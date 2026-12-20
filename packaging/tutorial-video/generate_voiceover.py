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

# Updated v1.3.0 8-scene storyboard covering:
# 1. Intro & 1-click Desktop Shortcut
# 2. My Screens (.PEM) & Smart .ZIP (.dcicerts.zip) Auto-Chain Selection + Plain-Text Copy
# 3. Quick Check (+ OV Seç / + VF Seç + KDM -> 4-Way Auto-Match with Saved Screen)
# 4. Multi-KDM Folder Analysis (Valid, Wrong-Version/OV-KDM Warning, Missing Screen)
# 5. Detailed Check: Selecting OV + 1st VF (Sub) + 2nd VF (Dub) & Live Storage Speed Test
# 6. Single-Pass OV + 2 VF Deep Validation & PKL SHA-1 (Shared OV MXFs Hashed Once + Fast Mode)
# 7. Instant Diskless 4-Language Live A4 Technical Report (TR / EN / DE / ES PDF & TXT)
# 8. Clear Screen (Preserving Saved Screens) & Outro (Windows + macOS)
SCENES = [
    {
        "id": "intro",
        "step": "01 / 08",
        "chapterTitle": "Giriş ve Masaüstü Kısayolu",
        "captionTitle": "CINEOPS · BAKSI v1.3.0",
        "captionSub": "%100 çevrimdışı, ücretsiz ve açık kaynaklı DCP (OV + 2 VF) · KDM · .PEM doğrulama aracı",
        "leadIn": 1.50,
        "tailOut": 0.65,
        "narration": (
            "Merhaba. Sineops Baksı; sinema makinistleri ve teknik ekipler için geliştirilmiş, "
            "tamamen çevrimdışı çalışan ücretsiz bir DCP, KDM ve sertifika doğrulama aracıdır. "
            "Sol alttaki butonla masaüstünüze tek tıkla kısayol da ekleyebilirsiniz."
        ),
    },
    {
        "id": "vault_pem_zip",
        "step": "02 / 08",
        "chapterTitle": "Salonlarım (.PEM) ve Akıllı .ZIP Seçimi",
        "captionTitle": "Salonlarım (.PEM) · Otomatik .ZIP Zincir Seçimi",
        "captionSub": "Dolby / IMS .dcicerts.zip arşivlerini açmadan yükleyin; salon bilgilerini düz metin kopyalayın",
        "leadIn": 0.45,
        "tailOut": 0.70,
        "narration": (
            "Salonlarım sekmesine her salonun sunucu sertifikasını veya üretici zip paketini açmadan doğrudan ekleyin. "
            "Baksı, çoklu zip içinden doğru sertifika zincirini otomatik seçip kaydeder; "
            "Salon Bilgilerini Kopyala butonuyla marka, model ve seri numarasını düz metin olarak kopyalar."
        ),
    },
    {
        "id": "simple_4way",
        "step": "03 / 08",
        "chapterTitle": "Basit İnceleme: OV + VF ve Salon Eşleşmesi",
        "captionTitle": "Basit İnceleme · + OV Seç, + VF Seç ve KDM Uyumu",
        "captionSub": "Ayrıca .PEM seçmeden OV ↔ VF ↔ KDM ↔ Kayıtlı Salon 4'lü uyumluluğunu saniyeler içinde doğrulayın",
        "leadIn": 0.45,
        "tailOut": 0.70,
        "narration": (
            "Basit İnceleme ekranında OV Seç ve VF Seç butonlarıyla filmin ana ve ek versiyonlarını, "
            "ardından KDM anahtarını yükleyin. Baksı; ayrıca pem seçmenize gerek kalmadan paketlerin birbirleriyle uyumunu, "
            "tarih aralığını ve anahtarın hangi kayıtlı salonunuza ait olduğunu anında doğrular."
        ),
    },
    {
        "id": "multi_kdm",
        "step": "04 / 08",
        "chapterTitle": "Çoklu KDM Klasörü Analizi",
        "captionTitle": "Çoklu KDM Klasörü · Salon ve Versiyon Kontrolü",
        "captionSub": "Dağıtımcı KDM klasörünü tek seferde tarayın; uyumlu, yanlış versiyon ve eksik salonları görün",
        "leadIn": 0.45,
        "tailOut": 0.70,
        "narration": (
            "Toplu klasör seçeneğiyle dağıtımcıdan gelen tüm salon anahtarlarını tek seferde tarayabilir; "
            "uyumlu salonları, yanlış versiyona kesilmiş anahtarları veya anahtarı eksik kalan salonları tek listede görebilirsiniz."
        ),
    },
    {
        "id": "speed_test",
        "step": "05 / 08",
        "chapterTitle": "OV + 2 VF Seçimi ve Ortam Hız Testi",
        "captionTitle": "Ayrıntılı İnceleme · OV + 1. VF + 2. VF ve Hız Testi",
        "captionSub": "Ana OV ile altyazı ve dublaj VF klasörlerini birlikte seçip gerçek MXF disk hızını ölçün",
        "leadIn": 0.45,
        "tailOut": 0.80,
        "narration": (
            "Ayrıntılı İnceleme sekmesinde ana OV klasörüyle birlikte hem altyazı hem de dublaj olmak üzere "
            "iki ayrı VF klasörünü aynı anda seçebilirsiniz. Başlamadan önce Hız Testi butonuna tıkladığınızda, "
            "Baksı gerçek MXF okuma hızını ölçer ve doğrulamanın kaç dakika süreceğini hesaplar."
        ),
    },
    {
        "id": "deep_sha1",
        "step": "06 / 08",
        "chapterTitle": "Tek Geçişte OV + 2 VF ve PKL SHA-1 Denetimi",
        "captionTitle": "Tek Geçişte OV + 2 VF Doğrulama · SMPTE & PKL SHA-1",
        "captionSub": "Ortak OV MXF dosyaları tek kez okunur; üç paketin tüm imzaları ve SHA-1 bütünlüğü doğrulanır",
        "leadIn": 0.45,
        "tailOut": 0.70,
        "narration": (
            "Doğrulamayı başlattığınızda ortak büyük OV dosyaları yalnızca bir kez okunur; "
            "üç paketin de tüm SMPTE şemaları, dijital imzaları, MXF başlıkları ve PKL SHA bir bütünlüğü tek geçişte denetlenir. "
            "Seans öncesi acil durumlarda SHA bir kutusunu kapatarak birkaç saniyede hızlı yapısal kontrol de yapabilirsiniz."
        ),
    },
    {
        "id": "live_report",
        "step": "07 / 08",
        "chapterTitle": "Tarama Tekrarlamadan 4 Dilde A4 Rapor",
        "captionTitle": "Anında 4 Dilde Canlı A4 Rapor · PDF & TXT",
        "captionSub": "Diski yeniden okumadan tek tıkla Türkçe, İngilizce, Almanca veya İspanyolca A4 rapor alın",
        "leadIn": 0.45,
        "tailOut": 0.70,
        "narration": (
            "Rapor ekranında tüm sonuçları A4 sayfa düzeninde canlı önizleyebilir; "
            "diski yeniden taramaya gerek kalmadan raporu anında Türkçe, İngilizce, Almanca veya İspanyolca dillerine çevirip "
            "PDF ya da metin olarak kaydedebilirsiniz."
        ),
    },
    {
        "id": "reset_outro",
        "step": "08 / 08",
        "chapterTitle": "Ekranı Temizle ve Yeni Filme Geçiş",
        "captionTitle": "Tek Tıkla Sıfırlama · Windows & macOS",
        "captionSub": "Kayıtlı salonlarınız korunarak oturumu sıfırlayın — www.cineops.com.tr/baksi",
        "leadIn": 0.45,
        "tailOut": 2.20,
        "narration": (
            "İşleminiz bittiğinde Ekranı Temizle butonuyla kayıtlı salonlarınız silinmeden tüm çalışma alanını sıfırlayıp "
            "hemen yeni filme geçebilirsiniz. Sineops Baksı, Windows ve Mac için ücretsiz ve açık kaynak olarak hizmetinizde."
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
            "-loglevel",
            "error",
            "-i",
            str(src_path),
            "-ar",
            str(SAMPLE_RATE),
            "-ac",
            "1",
            "-c:a",
            "pcm_s16le",
            str(wav_path),
        ],
        check=True,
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
            print(f"[AUDIO] Using custom clip for scene {idx + 1}/{len(SCENES)}: {custom_clip.name}")
            to_clean_pcm_wav(custom_clip, wav_path)
        else:
            mp3_path = CLIPS_DIR / f"scene_{idx:02d}.mp3"
            print(f"[TTS] Synthesizing scene {idx + 1}/{len(SCENES)} ({sc['id']})...")
            await synth_one(idx, sc["narration"], mp3_path)
            to_clean_pcm_wav(mp3_path, wav_path)

        voice_dur = probe_duration(wav_path)
        # Ensure each scene has enough minimum visual time for its dialog choreography
        min_scene_sec = {
            "intro": 10.0,
            "vault_pem_zip": 12.5,
            "simple_4way": 12.5,
            "multi_kdm": 10.0,
            "speed_test": 15.0,
            "deep_sha1": 13.0,
            "live_report": 11.5,
            "reset_outro": 11.0,
        }.get(sc["id"], 9.0)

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
