

<div align="center">

<img src="src/CineOPS.Baksi/UI/baksi-icon-256.png" width="92" height="92" alt="CINEOPS BAKSI Stone Emblem" />

# CINEOPS · BAKSI

**Free, 100% Offline, Open-Source DCP, KDM & MediaBlock `.PEM` Analyzer for Digital Cinema**

> *In ancient Turkic tradition, the **Baksı** is a keen observer who reads hidden signs and diagnoses issues at their root. CineOPS BAKSI applies the same clarity to your digital cinema files.*

[![Get it from Microsoft Store](https://get.microsoft.com/images/en-us%20dark.svg)](https://apps.microsoft.com/detail/9NS2619HRM2T)

[![Latest Release](https://img.shields.io/github/v/release/cineops/baksi?label=Release&color=2563eb)](https://github.com/cineops/baksi/releases/latest)
[![License: MIT](https://img.shields.io/badge/License-MIT-blue.svg)](LICENSE)
[![Platform: Windows 10 / 11 x64](https://img.shields.io/badge/Platform-Windows%2010%20%2F%2011%20(x64)-0078D4.svg)](https://apps.microsoft.com/detail/9NS2619HRM2T)
[![Platform: macOS 11+ (Apple Silicon & Intel)](https://img.shields.io/badge/macOS-Apple%20Silicon%20%26%20Intel-111111.svg?logo=apple&logoColor=white)](https://github.com/cineops/baksi/releases/latest)
[![Languages: EN · TR · DE · ES](https://img.shields.io/badge/Languages-EN%20%C2%B7%20TR%20%C2%B7%20DE%20%C2%B7%20ES-FF2800.svg)](#localized-documentation--screenshots)
[![Privacy: 100% Offline](https://img.shields.io/badge/Booth%20Safe-100%25%20Offline-16a34a.svg)](PRIVACY.md)

[**Download**](#download) · [**Video Walkthrough**](#video-walkthrough) · [**Screenshots**](#screenshots) · [**Key Features**](#key-features) · [**🇹🇷 Türkçe**](#turkce) · [**🇩🇪 Deutsch**](#deutsch) · [**🇪🇸 Español**](#espanol) · [**cineops.com.tr/baksi**](https://www.cineops.com.tr/baksi/en/)

</div>

---

**CINEOPS · BAKSI** (`v1.4.0`) is a zero-telemetry, **100% offline** desktop utility for **Windows 10 / 11** and **macOS 11+ (`Apple Silicon` & `Intel`)** engineered by [**CINEOPS**](https://www.cineops.com.tr/baksi/en/) for cinema projectionists, multi-cinema chains, field engineers, post-production laboratories, and theatrical distributors. Built natively in pure C# (`.NET 8`, `WebView2` on Windows, native `AppKit + WKWebView` on macOS) with instant **4-language switching (`English`, `Türkçe`, `Deutsch`, `Español`)**, it cross-validates Digital Cinema Packages (**DCP** — including single-pass **`OV + VF 1 + VF 2`** multi-version checks), Composition Playlists (**CPL**), Key Delivery Messages (**KDM**), and X.509 DCI MediaBlock server certificates (**`.pem / .cer / .crt / .zip`**) in seconds before showtime—featuring multi-branch **`My Cinemas & Screens (.PEM)`** chain management, 1-click **`MERKÜT (.ZIP)`** cinema ecosystem import, cross-branch **`⇄ Move Device`** transfer, and 1-click **Desktop Shortcut** creation.

---

## Download

Install with one click via the official **Microsoft Store** on Windows 10 & Windows 11, or grab standalone archives from [**GitHub Releases**](https://github.com/cineops/baksi/releases/latest) for air-gapped projection booth PCs:

| Edition | Best For | Link |
| :--- | :--- | :--- |
| 🟢 **Microsoft Store (Windows Recommended)** | Official 1-click install on Windows 10/11 — zero SmartScreen prompts & automatic updates | [**Get it on Microsoft Store →**](https://apps.microsoft.com/detail/9NS2619HRM2T) |
| 🍎 **macOS Apple Silicon (`.dmg`)** | Modern Macs (`M1 / M2 / M3 / M4`, macOS 11+) — self-contained native `WKWebView` bundle | [**Download `macos-arm64.dmg` →**](https://github.com/cineops/baksi/releases/latest) |
| 🍎 **macOS Intel (`.dmg`)** | Intel-based MacBook Pro, iMac & booth Mac mini (`x86_64`, macOS 11+) | [**Download `macos-x64.dmg` →**](https://github.com/cineops/baksi/releases/latest) |
| 📦 **Portable Windows x64 (`.zip`)** | USB flash drives & isolated booth PCs — self-contained, no `.NET` installation required | [**Download Portable `.zip` →**](https://github.com/cineops/baksi/releases/latest) |
| ⚡ **Standard Windows x64 (`.zip`)** | Lightweight package using the system `.NET 8 Desktop Runtime` | [**Download Standard `.zip` →**](https://github.com/cineops/baksi/releases/latest) |
| 🪟 **Direct `.MSIX` Package** | Offline enterprise / sideload deployment of the signed Store package layout | [**Download `.msix` →**](https://github.com/cineops/baksi/releases/latest) |

> **macOS First-Launch Note (Unsigned Open-Source Build):** After dragging **CineOPS BAKSI** into `/Applications`, clear the download quarantine flag once in Terminal before opening:
> ```bash
> xattr -cr "/Applications/CineOPS BAKSI.app"
> ```

**Quick CLI Install via Windows Package Manager (`winget`):**

```powershell
winget install 9NS2619HRM2T --source msstore
```

---

## Video Walkthrough

<p align="center">
  <a href="https://www.cineops.com.tr/baksi/en/#video-rehber">
    <img src="docs/screenshots/baksi-video-poster-v1.4.0.png" width="88%" alt="Watch CINEOPS BAKSI v1.4.0 Video Walkthrough (1080p · 02:36 · EN / DE / ES / TR Subtitles)" />
  </a>
</p>

<p align="center">
  <strong>🎬 <a href="https://www.cineops.com.tr/baksi/en/#video-rehber">Watch Interactive 8-Chapter Video Walkthrough on cineops.com.tr/baksi (02:36 · 1080p · EN / DE / ES / TR CC)</a></strong><br/>
  <sub>Localized step-by-step guides &amp; players: <a href="https://www.cineops.com.tr/baksi/en/">English</a> · <a href="https://www.cineops.com.tr/baksi/">Türkçe</a> · <a href="https://www.cineops.com.tr/baksi/de/">Deutsch</a> · <a href="https://www.cineops.com.tr/baksi/es/">Español</a></sub>
</p>

---

## Screenshots

<table>
  <tr>
    <td width="50%">
      <a href="docs/screenshots/en/01-Simple-Check-3Way-Compatibility.png">
        <img src="docs/screenshots/en/01-Simple-Check-3Way-Compatibility.png" alt="Quick Check — Branch-Filtered KDM Coverage" />
      </a>
      <p align="center"><sub><strong>01 · Quick Check:</strong> Branch-filtered KDM coverage matrix, <code>+ Select OV / + Select VF</code> &amp; 4-way match</sub></p>
    </td>
    <td width="50%">
      <a href="docs/screenshots/en/05-My-Screens-PEM-Vault.png">
        <img src="docs/screenshots/en/05-My-Screens-PEM-Vault.png" alt="My Cinemas & Screens (.PEM) Chain Vault" />
      </a>
      <p align="center"><sub><strong>02 · My Cinemas &amp; .PEM:</strong> Multi-branch tabs, 1-click <code>MERKÜT (.ZIP)</code> import, <code>⇄ Move Device</code> &amp; smart <code>.ZIP</code> picker</sub></p>
    </td>
  </tr>
  <tr>
    <td width="50%">
      <a href="docs/screenshots/en/03-Storage-Speed-Benchmark.png">
        <img src="docs/screenshots/en/03-Storage-Speed-Benchmark.png" alt="Live MXF Storage Speed Benchmark" />
      </a>
      <p align="center"><sub><strong>03 · Storage Benchmark:</strong> Combined <code>OV + 2 VF</code> live MXF block read + SHA-1 throughput test &amp; ETA</sub></p>
    </td>
    <td width="50%">
      <a href="docs/screenshots/en/02-Detailed-DCP-Validation-SHA1.png">
        <img src="docs/screenshots/en/02-Detailed-DCP-Validation-SHA1.png" alt="Deep DCP & PKL SHA-1 Validation" />
      </a>
      <p align="center"><sub><strong>04 · Detailed Check:</strong> Single-pass <code>OV + 1st VF + 2nd VF</code> check (shared OV MXFs hashed once), XML-DSig &amp; PKL SHA-1</sub></p>
    </td>
  </tr>
  <tr>
    <td width="50%">
      <a href="docs/screenshots/en/04-Live-A4-Technical-Report.png">
        <img src="docs/screenshots/en/04-Live-A4-Technical-Report.png" alt="Live Multilingual Vector A4 Report" />
      </a>
      <p align="center"><sub><strong>05 · Live A4 Technical Report:</strong> Branch &amp; screen header with instant diskless 4-language (<code>EN · TR · DE · ES</code>) PDF &amp; TXT</sub></p>
    </td>
    <td width="50%">
      <a href="docs/screenshots/en/06-Help-About-Turkic-Mythology-Baksi.png">
        <img src="docs/screenshots/en/06-Help-About-Turkic-Mythology-Baksi.png" alt="Help / About — Baksı in Turkic Mythology" />
      </a>
      <p align="center"><sub><strong>06 · Help / About:</strong> Baksı in Turkic Mythology, 100% offline booth guarantee &amp; 1-click Desktop Shortcut</sub></p>
    </td>
  </tr>
</table>

---

## Key Features

### 0. Multi-Cinema Chain Management, 4-Pillar DCP Quick Check & `MERKÜT (.ZIP)` Import (`New in v1.4.0`)
- **4-Pillar DCP Structure & Multi-CPL Quick Check (`ASSETMAP` · `VOLINDEX` · `PKL` · `CPL`):** Instantly audits the existence, XML schema/UUIDs, `SMPTE ST 430-2` X.509 digital signatures, cross-registration, and disk byte-sizes of all 4 core DCP pillars in `<15 ms` (folder & `.ZIP` DCPs), plus displays per-CPL matched KDM counters (`✓ X KDM`) with click-to-filter Multi-CPL support and Full HD (`1920×1080` high-DPI) Taskbar-safe window bounds.
- **Multi-Branch Cinema Tabs (`My Cinemas & Screens .PEM`):** Organize multi-location cinema chains under dedicated branch tabs with city & KDM e-mail metadata, auto-create branches by dropping a master folder tree (`Cinemas/BranchA/*.pem`), and back up or share your entire chain in one `.cineops.json` file.
- **1-Click `CINEOPS · MERKÜT (.ZIP)` Import:** Drop `.ZIP` readiness bundles scanned on-site by **CineOPS MERKÜT** directly into BAKSI—automatically importing the cinema name, KDM e-mail, auditorium numbers, `.PEM` certificates, and auditorium format badges (`Atmos · 3D · Seats · Projector`).
- **Branch-Filtered KDM Coverage & Failure Pinpointing:** Click any branch in *Cinema & Screen KDM Coverage* (or choose a target branch) to filter *KDM Details* exclusively to that cinema, floating expired, mismatched, or missing-KDM screens to the top in red and copying a ready-to-send `Missing KDM` request in 1 click.
- **Cross-Branch Hardware Relocation (`⇄ Move Device`) & Duplicate Conflict Guard:** Relocate repaired/swapped MediaBlocks across branches (as a new screen or overwriting an existing screen) with automatic cross-cinema duplicate `.PEM` detection.

### 1. Single-Pass `OV + VF 1 + VF 2` Validation & In-App Desktop Shortcut (`v1.3.0`)
- **3-Slot Multi-Package Deep Validation (`OV` + `VF 1` + `VF 2`):** Validate a Base **Original Version (`OV`)** alongside up to **two supplemental Version Files (`VF 1` e.g. subtitled + `VF 2` e.g. dubbed)** in a single pass. Every package undergoes full `ASSETMAP`, `VOLINDEX`, `PKL`, `SMPTE ST 430-2` X.509 signature, `CPL` reel sync/ISDCF, `OV ↔ VF` external asset linkage, and `MXF KLV` + `PKL SHA-1` verification—while deduplicating shared `OV` MXF essences so 150+ GB base files are hashed **only once**. Automatically ignores inline SMPTE ST 429-7 / ST 429-16 CPL metadata pseudo-assets (`MainMarkers`, `CompositionMetadataAsset`).
- **4-Way Quick Check (`OV ↔ VF ↔ KDM ↔ My Screens .PEM`):** Dedicated **`+ Select OV`** and **`+ Select VF`** folder pickers verify supplemental VF-to-OV asset references (including virtual multi-reel split VFs) and warn whenever a KDM unlocks only the Base OV instead of a loaded encrypted VF cut.
- **Instant Diskless 4-Language Report & Findings Switching:** Switch live A4 PDF/TXT reports or Detailed Check findings across **English, Türkçe, Deutsch, and Español** in `<1 ms` without re-scanning or keeping the external DCP drive plugged in.
- **1-Click Desktop Shortcut Creator:** Built-in **`⊞ Desktop shortcut`** button creates an update-proof `shell:AppsFolder` shortcut for Microsoft Store `MSIX` installs, a direct `.lnk` for Portable Windows `.exe`, or a Finder Alias on macOS.

### 2. `My Screens (.PEM)` Local Vault & Smart `.ZIP` Certificate Selection
- **Save Auditorium Certificates Once:** Register each auditorium's MediaBlock certificate (`Screen 1`, `Screen 2`, `IMAX`, `VIP`, etc.) in the local **`My Screens (.PEM)`** vault (`%LocalAppData%\CINEOPS\BAKSI\screens_vault.json`). Whenever you load single or batch KDMs in *Quick Check* or *Detailed Check*, BAKSI automatically highlights which auditorium each KDM belongs to (`✓ Compatible: Screen 2`) and flags saved screens missing a KDM.
- **Direct Manufacturer `.ZIP` / `.dcicerts.zip` Import (Zero Unzipping Required):** Drop raw certificate `.zip` archives downloaded straight from Dolby (`cert_Dolby256-CAT862-*.zip`), Dolby/Doremi (`*.dcicerts.zip` with 6 files), Barco, or GDC. BAKSI automatically filters out standalone Root/Intermediate CAs, non-KDM `SMS` management certs, and legacy `MPEG-2` certs, selecting the official **SHA-256 full X.509 certificate chain (`.pem`)** automatically.
- **1-Click Plain-Text Screen Info Copy & Dynamic Localization:** Copy `Screen | Brand | Model | MediaBlock S/N` cleanly as unformatted plain text for distributor KDM requests; standard auditorium names (`Screen 1 ↔ Salon 1 ↔ Saal 1 ↔ Sala 1`) automatically adapt when switching languages.

### 3. Instant 3-Way & 4-Way Hardware Match (`OV / VF CPL ↔ KDM ↔ .PEM`)
- **CPL Metadata Inspection:** Parses `SMPTE` / `Interop` packaging standard, edit rate (`24 / 25 / 48 fps`), picture resolution & aspect ratio (`2K / 4K`, `Flat / Scope / Full`), audio channel configuration (`5.1 / 7.1 / Dolby Atmos`), reel count, encryption status, and `CPL UUID`.
- **Single & Batch KDM Folder Analysis:** Inspects individual KDMs or entire multi-screen distributor folders at once—verifying target `CPL UUID`, exact local/UTC validity windows, target device `dnQualifier`, and server serial numbers.
- **X.509 DCI MediaBlock Certificate Parser (`.pem / .cer / .crt`):** Native ASN.1 DER chain reader extracting the leaf MediaBlock certificate, device `dnQualifier` (`OID 2.5.4.46`), manufacturer root/CA `dnQualifier`, brand, model, and hardware serial across all major DCI ecosystems:
  - **Dolby / Doremi:** `IMS1000 / IMS2000 / IMS3000` (with `-01` sub-unit preservation), `DSS100 / DSS200 / DSS220` (`CAT745 / CAT862` hex-to-decimal serial decoding), `DCP2000`, `ShowVault`
  - **Sony:** `XCT-S10 / XCT-M10`, `LMT-300 (SSP-27)`
  - **Barco:** `ICMP / Alchemy`
  - **GDC:** `SR-1000`, `SX-2000 / SX-3000 / SX-4000`, `SA-2100`, `Espedeo`
  - **Christie:** `IMB-S2 / IMB-S3 / IMB-S4`, `CineLife`
  - **Qube & NEC:** `XP-I / XP-D`, `NC-Series`

### 4. Deep DCP Package Validation & Live Storage Speed Benchmark
- **Full SMPTE & Interop Compliance:** Audits `ASSETMAP`, `VOLINDEX`, `PKL`, and `CPL` structure, `SMPTE ST 430-2` XML digital signatures (`XML-DSig`), `SMPTE ST 377-1` binary `MXF KLV` essence headers, `ISDCF` naming conventions, and `OV + VF 1 + VF 2` supplemental package linkage.
- **PKL SHA-1 Integrity Engine & Fast Structural Mode:** Verifies multi-hundred-GB `.mxf` essence hashes with live `MB/s` throughput telemetry—or uncheck *PKL SHA-1* right before a tight showtime for a 3-second structural & cryptographic audit.
- **Pre-Ingest Drive Speed Benchmark:** Measures sequential read + SHA-1 speed over an actual `256 MB` MXF slice across combined `OV + VF` packages on external CRU, SSD, USB 3.x, or NAS media, flagging USB 2.0 bottlenecks (`< 45 MB/s`) and predicting exact full-scan duration.

### 5. Live Multilingual A4 Reports (`PDF` & `TXT`)
- Real-time A4 print sheet preview (`Feature Title — Screen X (MediaBlock_Serial) Technical Check`) switchable on the fly between **English, Türkçe, Deutsch, and Español** without re-hashing—ideal for sending standardized technical diagnostics to international distributors and mastering labs.
- **One-Click Clear Screen:** Resets Quick Check, Detailed Check, and Report workspaces cleanly for the next feature film.

### 6. 100% Offline & Pure C# Architecture
- **Zero Data Transmission:** No CPLs, KDM keys, file names, or `.pem` certificates ever leave your machine. Network access occurs *only* if you manually click **"Check for updates"** in *Help / About* to query GitHub Releases.
- **Zero Bundled Third-Party `.exe` Binaries:** Every XML, ASN.1 DER X.509, XML-DSig, MXF KLV, and SHA-1 parser is implemented natively in managed C# (`.NET 8`).

---

## Localized Documentation & Screenshots

> *Click a language below to expand localized guides and full UI screenshots:*

<a id="turkce"></a>
<details>
<summary><strong>🇹🇷 Türkçe Dokümantasyon ve Ekran Görüntüleri (Turkish)</strong></summary>
<br/>

> *Eski Türk kültüründe **Baksı**, gizli işaretleri okuyan, sorunu kaynağında tespit eden bilge gözlemcidir. CineOPS BAKSI, aynı ilkeyle dijital sinema dosyalarınızın yapısını şeffaf biçimde ortaya koyar.*

**CINEOPS · BAKSI (`v1.4.0`)**, sinema makinistleri, sinema zincirleri, teknik operasyon ekipleri, post-prodüksiyon stüdyoları ve dağıtımcılar için [**CINEOPS**](https://www.cineops.com.tr/baksi/) tarafından geliştirilmiş **%100 çevrimdışı (offline), ücretsiz ve MIT açık kaynak lisanslı** bir DCP, CPL, KDM ve DCI MediaBlock sertifikası (`.pem / .zip`) analiz uygulamasıdır. `v1.4.0` ile **Çoklu Sinema Zinciri (`Sinemalarım & Salonlar .PEM`)**, sahada taranan **`MERKÜT (.ZIP)` paketlerini tek tıkla sinema olarak içeri alma**, şube bazlı KDM kapsama/filtreleme ve sinemalar arası **`⇄ Cihaz Taşı`** eklendi.

- 🟢 [**Microsoft Store'dan İndir (Windows 10 / 11 Resmi Kurulum)**](https://apps.microsoft.com/detail/9NS2619HRM2T)
- 🍎 [**macOS İndir (`.DMG` — Apple Silicon M1–M4 & Intel Mac)**](https://github.com/cineops/baksi/releases/latest) *(İlk açılışta Terminal'de bir kez `xattr -cr "/Applications/CineOPS BAKSI.app"` çalıştırın)*
- 🎬 [**Sesli 1080p Türkçe Kullanım Videosu ve Adım Adım Rehber (`cineops.com.tr/baksi`)**](https://www.cineops.com.tr/baksi/)
- 📦 [**Taşınabilir Windows (`Portable .zip`) İndir — USB Bellek & Çevrimdışı Kabinler İçin**](https://github.com/cineops/baksi/releases/latest)

<table>
  <tr>
    <td width="50%">
      <a href="docs/screenshots/tr/01-Simple-Check-3Way-Compatibility.png"><img src="docs/screenshots/tr/01-Simple-Check-3Way-Compatibility.png" alt="Basit İnceleme — Şube Filtreli KDM Kapsama Durumu" /></a>
      <p align="center"><sub><strong>01 · Basit İnceleme:</strong> Şube filtreli KDM kapsama durumu, <code>+ OV Seç / + VF Seç</code> ve 4'lü uyumluluk</sub></p>
    </td>
    <td width="50%">
      <a href="docs/screenshots/tr/05-My-Screens-PEM-Vault.png"><img src="docs/screenshots/tr/05-My-Screens-PEM-Vault.png" alt="Sinemalarım ve Salonlar (.PEM) Zincir Kasası" /></a>
      <p align="center"><sub><strong>02 · Sinemalar &amp; .PEM:</strong> Şube sekmeleri, tek tıkla <code>MERKÜT (.ZIP)</code> içe aktarma ve <code>⇄ Cihaz Taşı</code></sub></p>
    </td>
  </tr>
  <tr>
    <td width="50%">
      <a href="docs/screenshots/tr/03-Storage-Speed-Benchmark.png"><img src="docs/screenshots/tr/03-Storage-Speed-Benchmark.png" alt="Ortam Hız Testi" /></a>
      <p align="center"><sub><strong>03 · Ortam Hız Testi:</strong> Birleşik <code>OV + 2 VF</code> canlı MXF okuma hızı ve tahmini süre hesabı</sub></p>
    </td>
    <td width="50%">
      <a href="docs/screenshots/tr/02-Detailed-DCP-Validation-SHA1.png"><img src="docs/screenshots/tr/02-Detailed-DCP-Validation-SHA1.png" alt="Ayrıntılı DCP ve PKL SHA-1 Denetimi" /></a>
      <p align="center"><sub><strong>04 · Ayrıntılı İnceleme:</strong> Tek geçişte <code>OV + 1. VF + 2. VF</code> doğrulama (ortak OV MXF tek kez okunur)</sub></p>
    </td>
  </tr>
  <tr>
    <td width="50%">
      <a href="docs/screenshots/tr/04-Live-A4-Technical-Report.png"><img src="docs/screenshots/tr/04-Live-A4-Technical-Report.png" alt="Canlı A4 Teknik Rapor" /></a>
      <p align="center"><sub><strong>05 · Canlı A4 Rapor:</strong> Şube ve salon başlıklı, tarama tekrarlamadan 4 dilde PDF / TXT çıktısı</sub></p>
    </td>
    <td width="50%">
      <a href="docs/screenshots/tr/06-Help-About-Turkic-Mythology-Baksi.png"><img src="docs/screenshots/tr/06-Help-About-Turkic-Mythology-Baksi.png" alt="Yardım / Hakkında — Türk Mitolojisinde Baksı" /></a>
      <p align="center"><sub><strong>06 · Yardım / Hakkında:</strong> Türk Mitolojisinde Baksı, %100 çevrimdışı garanti ve Masaüstü Kısayolu</sub></p>
    </td>
  </tr>
</table>

</details>

<a id="deutsch"></a>
<details>
<summary><strong>🇩🇪 Deutsche Programmoberfläche &amp; Kurzübersicht (German)</strong></summary>
<br/>

> *In der alttürkischen Tradition ist der **Baksı** ein scharfsinniger Beobachter, der verborgene Zeichen deutet und Fehler an der Wurzel erkennt. CineOPS BAKSI bringt dieselbe Transparenz in Ihre digitalen Kinodateien.*

**CINEOPS · BAKSI (`v1.4.0`)** ist ein kostenloses, quelloffenes (`MIT-Lizenz`) und zu **100 % offline** arbeitendes Prüfwerkzeug für Windows & macOS zur schnellen Validierung von **DCPs** (inklusive kombinierter **`OV + 1. VF + 2. VF`**-Prüfung in einem Durchgang), **CPLs**, **KDM-Schlüsseln** und **X.509-MediaBlock-Zertifikaten (`.pem / .zip`)** – mit Multi-Kino-Zertifikatsspeicher (`Meine Kinos & Säle`), direktem **`MERKÜT (.ZIP)`**-Import, standortbezogener KDM-Filterung, **`⇄ Gerät verschieben`** und 1-Klick-Desktop-Verknüpfung.

- 🟢 [**Aus dem Microsoft Store laden (Windows 10 / 11)**](https://apps.microsoft.com/detail/9NS2619HRM2T)
- 🎬 [**Interaktive Schritt-für-Schritt-Anleitung auf Deutsch (`cineops.com.tr/baksi/de`)**](https://www.cineops.com.tr/baksi/de/)

<table>
  <tr>
    <td width="50%">
      <a href="docs/screenshots/de/01-Simple-Check-3Way-Compatibility.png"><img src="docs/screenshots/de/01-Simple-Check-3Way-Compatibility.png" alt="Schnellprüfung — Standortgefilterte KDM-Abdeckung" /></a>
      <p align="center"><sub><strong>01 · Schnellprüfung:</strong> Standortgefilterte KDM-Abdeckung &amp; 4-Wege-Abgleich <code>OV ↔ VF ↔ KDM ↔ .PEM</code></sub></p>
    </td>
    <td width="50%">
      <a href="docs/screenshots/de/05-My-Screens-PEM-Vault.png"><img src="docs/screenshots/de/05-My-Screens-PEM-Vault.png" alt="Meine Kinos & Säle (.PEM)" /></a>
      <p align="center"><sub><strong>02 · Kinos &amp; .PEM:</strong> Standort-Tabs, 1-Klick-<code>MERKÜT (.ZIP)</code>-Import &amp; <code>⇄ Gerät verschieben</code></sub></p>
    </td>
  </tr>
  <tr>
    <td width="50%">
      <a href="docs/screenshots/de/03-Storage-Speed-Benchmark.png"><img src="docs/screenshots/de/03-Storage-Speed-Benchmark.png" alt="Laufwerks-Geschwindigkeitstest" /></a>
      <p align="center"><sub><strong>03 · Geschwindigkeitstest:</strong> Reale MXF-Leserate &amp; Zeitprognose</sub></p>
    </td>
    <td width="50%">
      <a href="docs/screenshots/de/02-Detailed-DCP-Validation-SHA1.png"><img src="docs/screenshots/de/02-Detailed-DCP-Validation-SHA1.png" alt="Detailprüfung & PKL-SHA-1" /></a>
      <p align="center"><sub><strong>04 · Detailprüfung:</strong> <code>OV + 1. VF + 2. VF</code> in einem Durchgang, XML-Signaturen &amp; PKL-SHA-1</sub></p>
    </td>
  </tr>
  <tr>
    <td width="50%">
      <a href="docs/screenshots/de/04-Live-A4-Technical-Report.png"><img src="docs/screenshots/de/04-Live-A4-Technical-Report.png" alt="Live-A4-Bericht" /></a>
      <p align="center"><sub><strong>05 · Live-A4-Bericht:</strong> Druckfertiger PDF- und TXT-Export in 4 Sprachen ohne Neuscan</sub></p>
    </td>
    <td width="50%">
      <a href="docs/screenshots/de/06-Help-About-Turkic-Mythology-Baksi.png"><img src="docs/screenshots/de/06-Help-About-Turkic-Mythology-Baksi.png" alt="Hilfe / Info — Baksı in der türkischen Mythologie" /></a>
      <p align="center"><sub><strong>06 · Hilfe / Info:</strong> Baksı in der türkischen Mythologie, 100 % Offline-Schutz &amp; Desktopverknüpfung</sub></p>
    </td>
  </tr>
</table>

</details>

<a id="espanol"></a>
<details>
<summary><strong>🇪🇸 Interfaz en Español y Resumen (Spanish)</strong></summary>
<br/>

> *En la tradición túrquica antigua, el **Baksı** es el observador sabio que lee lo oculto y detecta cualquier anomalía en su raíz. CineOPS BAKSI ofrece esa misma claridad sobre tus archivos de cine digital.*

**CINEOPS · BAKSI (`v1.4.0`)** es una herramienta gratuita, de código abierto (`Licencia MIT`) y **100 % sin conexión (offline)** para Windows y macOS que permite validar paquetes **DCP** (incluyendo validación conjunta **`OV + VF 1 + VF 2`** en una sola pasada), **CPL**, llaves **KDM** y certificados **MediaBlock X.509 (`.pem / .zip`)** en segundos — con gestión multicines (`Mis Cines y Salas .PEM`), importación directa de paquetes **`MERKÜT (.ZIP)`**, filtrado de KDM por sucursal, **`⇄ Mover dispositivo`** y acceso directo en el escritorio.

- 🟢 [**Obtener en Microsoft Store (Windows 10 / 11)**](https://apps.microsoft.com/detail/9NS2619HRM2T)
- 🎬 [**Guía Interactiva Paso a Paso en Español (`cineops.com.tr/baksi/es`)**](https://www.cineops.com.tr/baksi/es/)

<table>
  <tr>
    <td width="50%">
      <a href="docs/screenshots/es/01-Simple-Check-3Way-Compatibility.png"><img src="docs/screenshots/es/01-Simple-Check-3Way-Compatibility.png" alt="Inspección Rápida — Cobertura KDM por Sucursal" /></a>
      <p align="center"><sub><strong>01 · Inspección Rápida:</strong> Cobertura KDM filtrada por sucursal y validación <code>OV ↔ VF ↔ KDM ↔ .PEM</code></sub></p>
    </td>
    <td width="50%">
      <a href="docs/screenshots/es/05-My-Screens-PEM-Vault.png"><img src="docs/screenshots/es/05-My-Screens-PEM-Vault.png" alt="Mis Cines y Salas (.PEM)" /></a>
      <p align="center"><sub><strong>02 · Cines y .PEM:</strong> Pestañas multicines, importación <code>MERKÜT (.ZIP)</code> en 1 clic y <code>⇄ Mover dispositivo</code></sub></p>
    </td>
  </tr>
  <tr>
    <td width="50%">
      <a href="docs/screenshots/es/03-Storage-Speed-Benchmark.png"><img src="docs/screenshots/es/03-Storage-Speed-Benchmark.png" alt="Prueba de Velocidad MXF" /></a>
      <p align="center"><sub><strong>03 · Prueba de Velocidad:</strong> Lectura MXF en vivo y detección USB 2.0</sub></p>
    </td>
    <td width="50%">
      <a href="docs/screenshots/es/02-Detailed-DCP-Validation-SHA1.png"><img src="docs/screenshots/es/02-Detailed-DCP-Validation-SHA1.png" alt="Validación Profunda DCP y PKL SHA-1" /></a>
      <p align="center"><sub><strong>04 · Inspección Detallada:</strong> <code>OV + 1.ª VF + 2.ª VF</code> en una pasada, firmas XML y PKL SHA-1</sub></p>
    </td>
  </tr>
  <tr>
    <td width="50%">
      <a href="docs/screenshots/es/04-Live-A4-Technical-Report.png"><img src="docs/screenshots/es/04-Live-A4-Technical-Report.png" alt="Informe Técnico A4 en Vivo" /></a>
      <p align="center"><sub><strong>05 · Informe Técnico A4:</strong> Exportación vectorial PDF / TXT en 4 idiomas sin reescanear</sub></p>
    </td>
    <td width="50%">
      <a href="docs/screenshots/es/06-Help-About-Turkic-Mythology-Baksi.png"><img src="docs/screenshots/es/06-Help-About-Turkic-Mythology-Baksi.png" alt="Ayuda / Acerca de — El Baksı en la Mitología Túrquica" /></a>
      <p align="center"><sub><strong>06 · Ayuda / Acerca de:</strong> Legado del Baksı en la mitología túrquica, garantía 100 % offline y acceso directo</sub></p>
    </td>
  </tr>
</table>

</details>

---

## Building from Source (Windows 10/11 & macOS 11+)

Requires the [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0) (plus Xcode Command Line Tools on macOS):

```powershell
# Windows 10 / 11 (x64 + MSIX)
git clone https://github.com/cineops/baksi.git
cd baksi
.\build_windows.ps1
.\packaging\msix\build_msix.ps1
```

```bash
# macOS 11+ (Apple Silicon arm64 or Intel x64 .app + .dmg)
./packaging/macos/build_macos_dmg.sh v1.4.0 arm64
./packaging/macos/build_macos_dmg.sh v1.4.0 x64
```

---

## Privacy & Open-Source Governance

- **Organization & Maintainers ([`@cineops`](https://github.com/cineops)):** [Tuğushan Özdener (`@tugushan-DC`)](https://github.com/tugushan-DC)
- **Privacy Policy:** This application operates strictly offline and does not transmit any user or cinema data over the network unless an update check is explicitly triggered by the user. See [`PRIVACY.md`](PRIVACY.md).
- **License & Third-Party Notices:** Released under the [**MIT License**](LICENSE). Third-party runtime attributions are listed in [`THIRD-PARTY-NOTICES.md`](THIRD-PARTY-NOTICES.md).
