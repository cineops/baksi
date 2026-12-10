# Privacy Policy — CineOPS BAKSI (Gizlilik Politikası)

**Last Updated:** December 2026  
**Publisher:** CineOPS ([https://www.cineops.com.tr/baksi/](https://www.cineops.com.tr/baksi/))

## English

**CineOPS BAKSI** (`CINEOPS BAKSI`) is a 100% offline Windows desktop application for inspecting and validating Digital Cinema Packages (DCP), Composition Playlists (CPL), Key Delivery Messages (KDM), and X.509 DCI MediaBlock certificates (`.pem`).

- **No Personal Data Collection or Telemetry:** This application does **not** collect, store, sell, transmit, or share any personal information, user identifiers, usage analytics, crash telemetry, DCP media/metadata, KDM cryptographic keys, or device certificates.
- **Local File Processing Only (`runFullTrust`):** Files and folders selected or dragged into the application by the user are read strictly locally in memory on the user's device to perform SMPTE/Interop XML, X.509 certificate, MXF header, and SHA-1 integrity checks, and to save user-requested PDF/TXT reports locally.
- **No Background Network Activity:** This program does **not** transfer any information to networked systems unless explicitly initiated by the user:
  1. Clicking **"Check for updates"** performs a single read-only `HTTPS GET` request to GitHub's public Releases API (`https://api.github.com/repos/cineops/baksi/releases/latest`) to check the latest release version (standard HTTP request metadata such as IP address is processed by GitHub under GitHub's Privacy Statement).
  2. Clicking external website links opens them in the user's default browser.
- **Contact:** For any privacy questions, please visit [https://www.cineops.com.tr/baksi/en/](https://www.cineops.com.tr/baksi/en/) or open an issue at [https://github.com/cineops/baksi/issues](https://github.com/cineops/baksi/issues).

---

## Türkçe

**CineOPS BAKSI**, tamamen çevrimdışı (offline) çalışan bir Dijital Sinema Paketi (DCP), CPL, KDM ve DCI Cihaz Sertifikası (`.pem`) analiz ve doğrulama uygulamasıdır.

- **Kişisel Veri Toplama veya Telemetri Yoktur:** Uygulama hiçbir kişisel veriyi, kullanım istatistiğini, DCP içeriğini, KDM anahtarını veya `.pem` sertifikasını toplamaz, saklamaz ve hiçbir uzak sunucuya göndermez; tüm dosya kontrolleri yalnızca kullanıcının kendi bilgisayarında yerel olarak yürütülür.
- **Arka Plan Ağ Bağlantısı Yoktur:** Kullanıcı açıkça talep etmedikçe başka hiçbir ağ sistemine bilgi aktarılmaz. Yalnızca kullanıcı kendi isteğiyle *"Güncellemeleri kontrol et"* butonuna tıkladığında GitHub Releases API üzerinden son sürüm numarası sorgulanır.
- **İletişim:** Gizlilik politikasıyla ilgili sorularınız için [https://www.cineops.com.tr/baksi/](https://www.cineops.com.tr/baksi/) adresini ziyaret edebilirsiniz.
