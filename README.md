# CINEOPS · BAKSI v1.1 — Açık Kaynak DCP, KDM ve Sertifika Analiz Aracı

[![Get it from Microsoft Store](https://get.microsoft.com/images/en-us%20dark.svg)](https://apps.microsoft.com/detail/9NS2619HRM2T)

> **English / Deutsch / Español:** **CINEOPS BAKSI** (`v1.1.0`) is a free, 100% offline, open-source Windows desktop tool (`MIT License`, officially available on [**Microsoft Store**](https://apps.microsoft.com/detail/9NS2619HRM2T)) with native **4-language support (`Türkçe`, `English`, `Deutsch`, `Español`)** for cinema projectionists, post-production labs, and distributors to inspect and cross-validate Digital Cinema Packages (**DCP**), Composition Playlists (**CPL**), Key Delivery Messages (**KDM**), and X.509 DCI MediaBlock certificates (**`.pem`**), including full SMPTE/Interop structure, MXF KLV header, and PKL SHA-1 integrity verification.

**BAKSI**, sinema makinistleri, teknik operasyon ekipleri, post-prodüksiyon stüdyoları ve dağıtımcılar için **CINEOPS** ([www.cineops.com.tr](https://www.cineops.com.tr)) tarafından geliştirilmiş **%100 açık kaynaklı, çevrimdışı (offline)** bir Dijital Sinema Paketi (DCP), KDM ve DCI Cihaz Sertifikası (`.pem`) analiz ve doğrulama uygulamasıdır.

---

## Download (İndir)

Windows 10 ve Windows 11 (x64) için tek tıkla resmi **Microsoft Store** üzerinden kurabilir veya çevrimdışı kabin bilgisayarları için [GitHub Releases](https://github.com/cineops/baksi/releases) paketlerini indirebilirsiniz:

- 🟢 **[Microsoft Store — CineOPS BAKSI (Önerilen Resmi Kurulum)](https://apps.microsoft.com/detail/9NS2619HRM2T)** *(SmartScreen uyarısız tek tıkla kurulum ve otomatik güncelleme)*
- **[CINEOPS BAKSI v1.1.0 — Portable Windows x64 (.zip)](https://github.com/cineops/baksi/releases/latest)** *(USB bellek ve çevrimdışı kabinler için — ek `.NET` kurulumu gerektirmez)*
- **[CINEOPS BAKSI v1.1.0 — Standard Windows x64 (.zip)](https://github.com/cineops/baksi/releases/latest)** *(`.NET 8 Desktop Runtime` kullanan hafif paket)*
- **[CINEOPS BAKSI v1.1.0 — Microsoft Store Package (.msix)](https://github.com/cineops/baksi/releases/latest)** *(Doğrudan MSIX kurulum paketi)*
- 🎬 **[4 Dilli Sesli Kullanım Rehberi (TR / EN / DE / ES)](https://www.cineops.com.tr/baksi/)** *(1080p adım adım video ve görsel kılavuz)*

---

## v1.1.0 Yenilikleri

- **4 Dil Desteği (`TR · EN · DE · ES`):** Tüm arayüz, teknik doğrulama bulguları, ortam hız testi uyarıları ve canlı **A4 PDF / TXT** raporları tek tıkla **Türkçe**, **English**, **Deutsch** ve **Español** dillerinde anında görüntülenir ve dışa aktarılır.
- **Tek Tıkla Ekranı Temizle (`Tam Sıfırlama`):** Hem inceleme ekranlarından hem Rapor alt barından hem de PDF/TXT kaydı sonrasındaki bildirim çubuğundan tüm inceleme oturumunu (*Basit İnceleme*, *Ayrıntılı İnceleme OV/KDM/Denetçi* ve *Rapor*) tek tıkla sıfırlayarak yeni pakete hazırlar.
- **Resmi Microsoft Store Yayını (`MSIX`):** 4 dilli `PRI` kaynak indeksli Windows 10/11 `MSIX` paketi Microsoft Store sertifikasyonundan geçerek resmi mağazada yayına alındı ([`apps.microsoft.com/detail/9NS2619HRM2T`](https://apps.microsoft.com/detail/9NS2619HRM2T)).

---

## Temel Özellikler

### 1. Basit İnceleme (Saniyeler İçinde CPL · KDM · PEM Analizi ve 3’lü Uyumluluk)
- **CPL Analizi:** `SMPTE` / `Interop` standardı, kare hızı (`24 / 25 / 48 fps`), çözünürlük ve görüntü oranı (`2K / 4K`, `Flat / Scope / Full`), ses kanal yapısı (`5.1 / 7.1 / Atmos`), süre, makara (`Reel`) sayısı, şifreleme durumu (`Şifreli / Şifresiz`) ve `CPL UUID`.
- **KDM Analizi (Çoklu KDM Destekli):** Hedef CPL UUID, başlangıç–bitiş geçerlilik penceresi, üreticiye özel MediaBlock marka/model/seri numarası ayrıştırma (*Dolby/Doremi `-01` alt birim koruması, Sony, Barco, GDC, Christie, Qube, NEC*) ve hedef `dnQualifier`.
- **`.PEM / .CER / .CRT` Sertifika Analizi:** X.509 ASN.1 DER sertifika zincirinden yaprak MediaBlock sertifikasını bularak **Marka, Model, MediaBlock Seri No, Cihaz `dnQualifier` (OID `2.5.4.46`) ve Üretici CA `dnQualifier`** değerlerini okur.
- **3’lü Uyumluluk Kontrolü (`CPL ↔ KDM ↔ PEM`):** Üç dosya aynı anda sürüklendiğinde KDM’in hem ilgili **CPL** anahtarlarını açıp açmadığını hem de ilgili **`.PEM` sertifikasındaki MediaBlock** cihazına ait olup olmadığını anında doğrular.

### 2. Ayrıntılı İnceleme (Tam DCP Paket Doğrulama ve Ortam Hız Testi)
- **Tam Paket Denetimi:** `ASSETMAP`, `VOLINDEX`, `PKL` ve `CPL` yapısal kontrolleri, `SMPTE ST 430-2` dijital XML-DSig imza doğrulaması, `SMPTE ST 377-1` MXF ikili KLV başlık denetimi, `ISDCF` isimlendirme kuralları ve `OV / VF` paket bağlantıları.
- **PKL SHA-1 Bütünlük Taraması:** Yüzlerce GB büyüklüğündeki görüntü ve ses `.mxf` dosyalarının `SHA-1` özetlerini gerçek zamanlı `MB/sn` hız göstergesiyle doğrular; acil durumlarda tek tıkla kapatılarak birkaç saniyede hızlı yapısal kontrol yapılabilir.
- **Ortam Hız Testi Modalı:** Doğrulamaya başlamadan önce paketin bulunduğu diskin (USB 2.0 / USB 3.0 / CRU / SSD / NAS) gerçek okuma + SHA-1 hızını ölçerek ortalama test süresini hesaplar ve USB 2.0 darboğazlarını uyarır.

### 3. Canlı A4 Raporlama (`PDF` & `TXT`) ve Ekranı Temizle
- `Film Adı — MediaBlock_No Teknik Kontrol` biçiminde otomatik başlıklandırma, **Türkçe / English / Deutsch / Español** rapor dili seçeneği, tek tıkla panoya metin özeti kopyalama, vektörel **A4 PDF** veya **TXT** dışa aktarma ve rapor sonrası tek tıkla **Ekranı Temizle** akışı.

---

## %100 Çevrimdışı Gizlilik ve Temiz Mimari

- **Tamamen Çevrimdışı:** İncelenen DCP paketleri, KDM anahtarları ve `.pem` sertifikaları hiçbir uzak sunucuya gönderilmez. Yalnızca kullanıcı *Yardım / Hakkında* ekranındaki **"Güncellemeleri kontrol et"** butonuna kendi isteğiyle tıkladığında GitHub Releases sürüm etiketi sorgulanır.
- **Sıfır Gömülü Üçüncü Parti `.exe`:** Tüm XML, ASN.1 X.509, XML-DSig, MXF KLV ve SHA-1 motorları saf C# (`.NET 8`) ile yazılmıştır; çalışma zamanında dışarıya imzasız ikili dosya çıkarmaz.

---

## Kaynak Koddan Derleme (Windows 10 / 11 x64)

Bilgisayarınızda [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0) kurulu olmalıdır:

```powershell
git clone https://github.com/cineops/baksi.git
cd baksi
.\build_windows.ps1
```

Derlenen uygulama `publish\BAKSI-win-x64\BAKSI.exe` (veya tek parça taşınabilir `publish\BAKSI-win-x64-standalone\BAKSI.exe`) konumunda oluşturulur. Microsoft Store uyumlu `.msix` paketi üretmek için `.\packaging\msix\build_msix.ps1` betiğini çalıştırabilirsiniz.

---

## Privacy & Open-Source Governance

- **Project Roles (GitHub Organization [`@cineops`](https://github.com/cineops)):**
  - *Committers, Reviewers & Approvers:* [Tuğushan Özdener (`@tugushan-DC`)](https://github.com/tugushan-DC)
- **Privacy & Network Policy:** This program will not transfer any information to other networked systems unless specifically requested by the user or the person installing or operating it. See [`PRIVACY.md`](PRIVACY.md) for the full privacy policy.
- **License & Third-Party Notices:** Released under the **MIT License** ([`LICENSE`](LICENSE)). Third-party open-source component attributions are documented in [`THIRD-PARTY-NOTICES.md`](THIRD-PARTY-NOTICES.md).
