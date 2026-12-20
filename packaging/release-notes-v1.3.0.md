## What's New in CINEOPS · BAKSI `v1.3.0` (English)

- **Single-Pass `OV + 1st VF + 2nd VF` Full DCP Validation:** Validate a Base **Original Version (`OV`)** together with up to **two supplemental Version Files (`1st VF` e.g. Subtitled + `2nd VF` e.g. Dubbed)** in a single pass. Shared multi-gigabyte `OV` MXF track files are `PKL SHA-1` hashed **only once**, while all three packages undergo full `ASSETMAP`, `VOLINDEX`, `PKL`, `SMPTE ST 430-2` XML-DSig X.509 signature, `MXF KLV`, and cross-package `OV ↔ VF` dependency checks.
- **SMPTE ST 429-7 / ST 429-16 Inline CPL Metadata Support:** Automatically skips inline non-file CPL `<AssetList>` blocks (`MainMarkers`, `Markers`, `CompositionMetadataAsset`) so SMPTE features never trigger false missing-asset errors or false `VF` classifications.
- **Quick Check `+ Select OV` & `+ Select VF` (4-Way Match):** Verify `OV ↔ VF ↔ KDM ↔ Saved Auditorium (.PEM)` compatibility in seconds—including virtual multi-reel split `OV/VF` matching, `4K` `MainPictureStoredArea` resolution parsing, and clear warnings when an OV-only KDM is loaded instead of a required VF KDM.
- **Instant Diskless 4-Language UI & A4 Report Switching (`EN / TR / DE / ES`):** Switch UI or A4 PDF/TXT report language instantaneously (`< 1 ms`) in memory without re-reading or re-hashing the DCP drive.
- **1-Click Desktop Shortcut Creator (`⊞ Desktop shortcut`):** Creates an update-proof `shell:AppsFolder` shortcut for Microsoft Store `MSIX` installations, a direct `.lnk` for Portable Windows `.exe`, or a Finder Alias on macOS.
- **🎬 Updated 1080p Interactive Video Guide (`02:18`, 8 Chapters, 4-Language Subtitles):** https://www.cineops.com.tr/baksi/en/

---

## CINEOPS · BAKSI `v1.3.0` Yenilikleri (Türkçe)

- **Tek Geçişte `OV + 1. VF + 2. VF` Tam Paket Denetimi:** Ana `OV` klasörüyle birlikte aynı anda iki ayrı `VF` klasörünü (ör. Türkçe Altyazı `1. VF` + Türkçe Dublaj `2. VF`) tek seferde doğrulayın. Ortak büyük `OV` MXF dosyalarının `PKL SHA-1` özeti **yalnızca bir kez** okunur; üç paketin de tüm XML imzaları, MXF KLV başlıkları ve OV/VF bağlantıları eksiksiz denetlenir.
- **SMPTE Satır İçi `MainMarkers` / `CompositionMetadataAsset` Desteği:** Dosya tabanlı olmayan gömülü CPL etiketleri otomatik tanınarak yanlış pozitif eksik varlık uyarıları giderildi.
- **Basit İnceleme'de `+ OV Seç` ve `+ VF Seç` (4'lü Uyumluluk):** `OV ↔ VF ↔ KDM ↔ Salonlarım (.PEM)` eşleşmesi, sanal çok makaralı OV/VF uyumu ve yanlışlıkla VF yerine OV KDM yüklenmesi uyarıları eklendi.
- **Diski Yeniden Taramadan 4 Dilde Anında A4 Rapor (`TR / EN / DE / ES`):** Tarama tamamlandıktan sonra harici diski tekrar okumadan tek tıkla rapor ve arayüz dilini anında değiştirin.
- **Tek Tıkla Masaüstü Kısayolu (`⊞ Masaüstü kısayolu`):** Sol menüden tek tıkla hem Microsoft Store `MSIX`, hem Portable `.exe`, hem de macOS kurulumları için masaüstü kısayolu oluşturun.
- **🎬 Yeni Sesli 1080p Kullanım Videosu (`02:18`, 8 Bölüm, 4 Dil Altyazılı):** https://www.cineops.com.tr/baksi/

**Full Changelog**: https://github.com/cineops/baksi/compare/v1.2.0...v1.3.0
