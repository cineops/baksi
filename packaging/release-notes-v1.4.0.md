## What's New in CINEOPS · BAKSI `v1.4.0` (English)

> *In ancient Turkic tradition, the **Baksı** is a keen observer who reads hidden signs and diagnoses issues at their root. CineOPS BAKSI applies the same clarity to your digital cinema files.*

- **4-Pillar Quick DCP Structure & Multi-CPL Verification:** Instantly checks the existence, XML schema/UUIDs, `SMPTE ST 430-2` X.509 digital signatures, cross-registration, and disk byte-size coherence of **`ASSETMAP`**, **`VOLINDEX`**, **`PKL`**, and **`CPL`** in milliseconds (across both folder DCPs and `.ZIP` DCP archives), plus adds per-CPL matched KDM counters (`✓ X KDM`), click-to-filter Multi-CPL KDM lists, and full Multi-CPL reporting.
- **Multi-Cinema Chain Vault (`My Cinemas & Screens .PEM`):** Organize multi-location cinema chains under dedicated branch tabs with city & KDM e-mail metadata, auto-create branches by dropping a master folder tree (`Cinemas/BranchA/*.pem`), and export/import full `.cineops.json` chain backups.
- **1-Click `CINEOPS · MERKÜT (.ZIP)` Ecosystem Import:** Drop `.ZIP` readiness bundles scanned on-site by **CineOPS MERKÜT** directly into BAKSI—automatically creating the cinema branch with its KDM e-mail, auditorium numbers, `.PEM` certificates, and technical badges (`Atmos · 3D · Seats · Projector`).
- **Branch-Filtered KDM Coverage & Failure Pinpointing:** Select a target cinema or click any branch row in *Cinema & Screen KDM Coverage* to filter *KDM Details* exclusively to that branch. Expired, CPL-mismatched, or missing-KDM screens automatically float to the top in red with exact failure reasons, plus 1-click plain-text `Missing KDM` copy.
- **Cross-Branch Hardware Relocation (`⇄ Move Device`) & Duplicate `.PEM` Guard:** Move repaired or swapped MediaBlocks across cinemas (as a new screen or overwriting an existing screen) with automatic duplicate `.PEM` conflict detection across your entire chain.
- **Dolby `IMS3000` (`_CID*_SMPTE`) Certificate Parser Fix:** Preserves `IMS3000` model and true hardware serial number on certificates carrying intermediate `_CID1002_SMPTE-<SN>` subject identifiers.
- **Full HD (`1920×1080`) High-DPI Fit, New Stone-Carved Baksı Emblem & Security Patch:** Added adaptive Windows Taskbar-safe window bounds (`100% / 125% / 150%` DPI), updated Win32, Microsoft Store `MSIX`, and macOS Retina icons, added 4-language (`TR / EN / DE / ES`) Turkic heritage story in *Help / About*, packaged Portable Windows release as a single clean `BAKSI.exe` with zero extra files, and upgraded `System.Security.Cryptography.Xml` to `10.0.16`.

---

## CINEOPS · BAKSI `v1.4.0` Yenilikleri (Türkçe)

> *Eski Türk kültüründe **Baksı**, gizli işaretleri okuyan, sorunu kaynağında tespit eden bilge gözlemcidir. CineOPS BAKSI, aynı ilkeyle dijital sinema dosyalarınızın yapısını şeffaf biçimde ortaya koyar.*

- **4 Omurga Hızlı DCP (`ASSETMAP` · `VOLINDEX` · `PKL` · `CPL`) & Multi-CPL Doğrulaması:** Basit İnceleme ekranında `ASSETMAP`, `VOLINDEX`, `PKL` ve `CPL` dosyalarının varlığını, XML şemasını, X.509 dijital imzalarını ve disk boyut tutarlılığını milisaniyeler içinde denetler (klasör ve `.ZIP` DCP paketleri dahil); çoklu kurgu (`Multi-CPL`) paketlerde her CPL kartında eşleşen KDM sayısını gösterir ve tıklayarak KDM listesini filtreler.
- **Çoklu Sinema Zinciri Yönetimi (`Sinemalarım & Salonlar .PEM`):** Birden fazla sineması olan sinema gruplarını ayrı şube sekmeleri altında toplayın; şehir ve KDM e-posta bilgilerini saklayın, üst klasör sürükleyerek alt klasörlerden otomatik şube açın ve tüm zinciri tek `.cineops.json` dosyasıyla yedekleyin.
- **Tek Tıkla `CINEOPS · MERKÜT (.ZIP)` Sinema İçe Aktarımı:** Sahada **CineOPS MERKÜT** ile taranan `.ZIP` paketlerini doğrudan BAKSI'ye bırakarak sinema adını, KDM e-postasını, salonları, `.PEM` sertifikalarını ve teknik rozetleri (`Atmos · 3D · Koltuk · Projektör`) otomatik içeri alın.
- **Şube Bazlı KDM Filtreleme ve Hatalı/Eksik Salon Tespiti:** `KDM Hedef Sinema` menüsünden veya `Sinema & Salon KDM Kapsama Durumu` listesinden bir şubeye tıkladığınızda sağ alttaki `KDM Ayrıntıları` yalnızca seçili şubeyi listeler; KDM'i eksik, süresi dolmuş veya CPL uyumsuz salonlar en üstte kırmızı olarak nedeni ile vurgulanır.
- **Sinemalar Arası Cihaz Taşıma (`⇄ Cihaz Taşı`) & Çapraz `.PEM` Çakışma Koruması:** Tamirden dönen veya şube değiştiren MediaBlock cihazlarını başka bir sinemaya (yeni salon olarak ya da mevcut salonun üzerine yazarak) güvenle taşıyın; başka şubede kayıtlı bir `.PEM` yanlışlıkla eklendiğinde otomatik taşıma/üzerine yazma uyarısı alın.
- **Dolby `IMS3000` (`_CID*_SMPTE`) Sertifika Okuma Düzeltmesi:** `IMS3000_CID1002_SMPTE-388828` biçimli sertifikalarda model (`IMS3000`) ve gerçek seri numarası (`388828`) ayrıştırması düzeltildi.
- **Full HD (`1920×1080`) Görev Çubuğu Uyumu, Yeni Taş Kabartma Baksı İkonu & Güvenlik Yaması:** `%100 / %125 / %150` DPI ölçekli Full HD ekranlarda Taskbar altında kalmayı önleyen dinamik pencere sığdırma eklendi; tüm Windows, Microsoft Store `MSIX` ve macOS Retina ikonları yenilendi, *Yardım / Hakkında* bölümüne 4 dilde Baksı'nın Türk kültüründeki yeri eklendi, Portable sürüm yan dosyalar olmadan tek `BAKSI.exe` haline getirildi ve `System.Security.Cryptography.Xml` `10.0.16` sürümüne yükseltildi.

**Full Changelog**: https://github.com/cineops/baksi/compare/v1.3.0...v1.4.0
