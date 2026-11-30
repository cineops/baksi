# CINEOPS · BAKSI v1 — Açık Kaynak DCP, KDM ve Sertifika Analiz Aracı

**BAKSI**, sinema makinistleri, teknik operasyon ekipleri, post-prodüksiyon stüdyoları ve dağıtımcılar için **CINEOPS** ([www.cineops.com.tr](https://www.cineops.com.tr)) tarafından geliştirilmiş **%100 açık kaynaklı, çevrimdışı (offline)** bir Dijital Sinema Paketi (DCP), KDM ve DCI Cihaz Sertifikası (`.pem`) analiz ve doğrulama uygulamasıdır.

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

### 3. Canlı A4 Raporlama (`PDF` & `TXT`)
- `Film Adı — MediaBlock_No Teknik Kontrol` biçiminde otomatik başlıklandırma, Türkçe / İngilizce dil seçeneği, tek tıkla panoya metin özeti kopyalama ve doğrudan vektörel **A4 PDF** veya **TXT** dışa aktarma.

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

Derlenen uygulama `publish\BAKSI-win-x64\BAKSI.exe` (veya tek parça taşınabilir `publish\BAKSI-win-x64-standalone\BAKSI.exe`) konumunda oluşturulur.

---

## Kod İmzalama ve Açık Kaynak Lisansı

- Bu proje **MIT Lisansı** altında açık kaynak olarak sunulmaktadır — ayrıntılar için [`LICENSE`](LICENSE) ve kullanılan açık kaynak bileşen bildirimleri için [`THIRD-PARTY-NOTICES.md`](THIRD-PARTY-NOTICES.md) dosyalarına bakabilirsiniz.
- *Free code signing on Windows provided by [SignPath.io](https://signpath.io), certificate by [SignPath Foundation](https://signpath.org).*
