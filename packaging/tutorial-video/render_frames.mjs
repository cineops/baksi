import fs from "node:fs";
import path from "node:path";
import http from "node:http";
import { spawn } from "node:child_process";
import { fileURLToPath } from "node:url";

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const repoRoot = path.resolve(__dirname, "../..");
const uiDir = path.join(repoRoot, "src/CineOPS.Baksi/UI");
const workDir = path.join(repoRoot, "artifacts/tutorial-work");
const framesDir = process.env.FRAMES_DIR || "/dev/shm/baksi_frames";

const timeline = JSON.parse(fs.readFileSync(path.join(workDir, "timeline.json"), "utf8"));
const iconSvgRaw = fs.readFileSync(path.join(repoRoot, "cineops-app-icon-256.svg"), "utf8");
const logoSvgRaw = fs.readFileSync(path.join(uiDir, "cineops-logo.svg"), "utf8");
const logoDataUri = "data:image/svg+xml;base64," + Buffer.from(logoSvgRaw, "utf8").toString("base64");
const indexHtmlRaw = fs.readFileSync(path.join(uiDir, "index.html"), "utf8");

fs.rmSync(framesDir, { recursive: true, force: true });
fs.mkdirSync(framesDir, { recursive: true });

const reelOnlySvg = iconSvgRaw
  .replace(/<rect[^>]*\/>/, "")
  .replace('width="256" height="256"', 'width="100%" height="100%"');

// ---------------- MOCK PAYLOADS FOR ALL 8 v1.3.0 TUTORIAL STAGES ----------------
function buildPayloads() {
  const cplOvItem = {
    fileName: "CPL_ANATOLIA_FTR-1_S_EN-XX_51_2K_20261128_SMPTE_OV.xml",
    cplId: "4f92a8c0-71e4-4b29-9c12-08a41d77b901",
    contentTitle: "ANATOLIA_FTR-1_S_EN-XX_51_2K_20261128_SMPTE_OV",
    contentKind: "feature",
    packageType: "OV",
    standard: "SMPTE",
    frameRateText: "24 kare/sn",
    resolutionText: "2K Scope (2048×858)",
    soundText: "5.1 Surround (6ch)",
    durationText: "02:14:18",
    reelCount: 6,
    encrypted: true,
    signed: true
  };

  const cplVf1Item = {
    fileName: "CPL_ANATOLIA_FTR-1_S_EN-TR_51_2K_20261130_SMPTE_VF.xml",
    cplId: "624cac5c-2212-48a6-8759-f06b371d20e7",
    contentTitle: "ANATOLIA_FTR-1_S_EN-TR_51_2K_20261130_SMPTE_VF",
    contentKind: "feature",
    packageType: "VF",
    standard: "SMPTE",
    frameRateText: "24 kare/sn",
    resolutionText: "2K Scope (2048×858)",
    soundText: "5.1 Surround (6ch)",
    durationText: "02:14:18",
    reelCount: 6,
    encrypted: true,
    signed: true,
    ovLinkState: "ok",
    ovLinkNote: "✓ Ana OV ile uyumlu: ANATOLIA_FTR-1_S_EN-XX_51_2K_20261128_SMPTE_OV (6/6 dış varlık eşleşti)"
  };

  const cplVf2DeepItem = {
    ...cplVf1Item,
    cplId: "74133e00-db74-42de-ac25-14cd0f54a2e5",
    contentTitle: "ANATOLIA_FTR-1_S_TR-XX_51_2K_20261201_SMPTE_VF2",
    packageType: "VF 2"
  };

  const mbCat862 = {
    manufacturer: "Dolby",
    modelLabel: "CAT862",
    serialDisplay: "623132",
    deviceDnQualifier: "76Orfc3tcYrlSwaSe7V2WP3xvqM="
  };

  const mbDolby = {
    manufacturer: "Dolby / Doremi",
    modelLabel: "IMS3000",
    serialDisplay: "332183-01",
    deviceDnQualifier: "hT8kP2vN9qR4xW7mL1zB5cF0yJ6=",
    issuerDnQualifier: "DolbyRootCA-DCI-G2-88A1F4="
  };

  const mbSony = {
    manufacturer: "Sony",
    modelLabel: "XCT-M10",
    serialDisplay: "2400238",
    deviceDnQualifier: "uZlLRzrqX2Vyo9vAIeRryCkUQ9k="
  };

  const mbBarco = {
    manufacturer: "Barco",
    modelLabel: "ICMP",
    serialDisplay: "1894022",
    deviceDnQualifier: "kP9mW4xR2tY7vL5nQ1zC8bF3jH0="
  };

  const screen1 = {
    id: "s1",
    screenName: "Salon 1",
    originalFileName: "cert_chain_Dolby256-CAT862-623132.pem",
    addedAtText: "20.12.2026 14:10",
    validityState: "valid",
    validityBadgeText: "Sertifika Geçerli · Bitiş: 2035",
    mediablock: mbCat862
  };
  const screen2 = {
    id: "s2",
    screenName: "Salon 2",
    originalFileName: "Dolby-IMS3000-332183-01.chain.sha256.pem",
    addedAtText: "20.12.2026 14:12",
    validityState: "valid",
    validityBadgeText: "Sertifika Geçerli · Bitiş: 2038",
    mediablock: mbDolby
  };
  const screen3 = {
    id: "s3",
    screenName: "Salon 3",
    originalFileName: "Salon03_Sony_XCT-M10_2400238.pem",
    addedAtText: "20.12.2026 14:13",
    validityState: "valid",
    validityBadgeText: "Sertifika Geçerli · Bitiş: 2044",
    mediablock: mbSony
  };
  const screen4 = {
    id: "s4",
    screenName: "Salon 4",
    originalFileName: "Barco-ICMP-1894022.chain.sha256.pem",
    addedAtText: "20.12.2026 14:15",
    validityState: "valid",
    validityBadgeText: "Sertifika Geçerli · Bitiş: 2038",
    mediablock: mbBarco
  };

  const vaultInitial = {
    summaryText: "3 salon sertifikası kayıtlı · KDM kontrollerinde otomatik eşleştirilir",
    screens: [screen1, screen3, screen4]
  };

  const vaultFull = {
    summaryText: "4 salon sertifikası kayıtlı · KDM kontrollerinde otomatik eşleştirilir",
    screens: [screen1, screen2, screen3, screen4]
  };

  const simpleEmpty = {
    totalSummaryText: "0 dosya",
    bottomStatusText: "Dosya veya OV / VF klasörü seçerek incelemeye başlayın",
    vaultScreenCount: 4,
    files: [],
    cpls: [],
    kdms: [],
    pems: []
  };

  const simple4Way = {
    totalSummaryText: "3 dosya  ·  2 CPL (OV+VF)  ·  1 KDM",
    bottomStatusText: "✓ OV + VF + KDM seti kayıtlı Salon 2 sertifikası ile eşleşti (Salonlarım .PEM)",
    vaultScreenCount: 4,
    files: [
      { kind: "CPL", fileName: cplOvItem.fileName, filePath: "D:\\DCP\\OV\\CPL_OV.xml", metaSummary: "OV · SMPTE · 2K Scope · 24 kare/sn", statusText: "Geçerli" },
      { kind: "CPL", fileName: cplVf1Item.fileName, filePath: "D:\\DCP\\VF\\CPL_VF.xml", metaSummary: "VF · SMPTE · 2K Scope · 24 kare/sn", statusText: "Geçerli" },
      { kind: "KDM", fileName: "KDM_ANATOLIA_VF_IMS3000_332183-01.xml", filePath: "D:\\KDM\\KDM_VF.xml", metaSummary: "Salon 2 · Dolby IMS3000 (332183-01)", statusText: "Geçerli" }
    ],
    compatibility: {
      visible: true,
      level: "ok",
      headline: "4'lü Uyumluluk Doğrulandı: OV + VF CPL, KDM ve Kayıtlı Salon .PEM Tam Uyumlu",
      ovVfState: "ok",
      ovVfPillText: "✓  OV ↔ VF : Paket Varlık Bağlantıları Uyumlu",
      cplKdmState: "ok",
      cplKdmPillText: "✓  VF CPL ↔ KDM UUID ve Anahtarlar Eşleşti",
      kdmPemState: "ok",
      kdmPemPillText: "✓  KDM ↔ Salon 2 (332183-01) dnQualifier Eşleşti"
    },
    cpls: [cplVf1Item, cplOvItem],
    kdms: [{
      fileName: "KDM_ANATOLIA_VF_IMS3000_332183-01.xml",
      targetCplId: cplVf1Item.cplId,
      validityState: "active",
      validityBadgeText: "GEÇERLİ · 14 gün kaldı",
      windowCompactText: "01.12.2026 00:00  →  15.12.2026 23:59",
      cplMatchState: "matched",
      pemMatchState: "matched",
      pemMatchSource: "vault",
      matchedScreenId: "s2",
      matchedScreenName: "Salon 2",
      mediablock: mbDolby
    }],
    pems: []
  };

  const simpleMultiKdm = {
    totalSummaryText: "5 dosya  ·  2 CPL (OV+VF)  ·  3 KDM",
    bottomStatusText: "⚠ 3 KDM incelendi: Salon 2 ve Salon 1 VF uyumlu · Salon 3 yanlış versiyon · Salon 4 KDM eksik!",
    vaultScreenCount: 4,
    files: [
      { kind: "CPL", fileName: cplOvItem.fileName, filePath: "D:\\DCP\\OV\\CPL_OV.xml", metaSummary: "OV · SMPTE · 2K Scope · 24 kare/sn", statusText: "Geçerli" },
      { kind: "CPL", fileName: cplVf1Item.fileName, filePath: "D:\\DCP\\VF\\CPL_VF.xml", metaSummary: "VF · SMPTE · 2K Scope · 24 kare/sn", statusText: "Geçerli" },
      { kind: "KDM", fileName: "KDM_Salon02_VF_IMS3000_332183-01.xml", filePath: "D:\\KDM\\S2.xml", metaSummary: "Salon 2 · Dolby IMS3000 (332183-01)", statusText: "Tam Uyumlu" },
      { kind: "KDM", fileName: "KDM_Salon01_VF_CAT862_623132.xml", filePath: "D:\\KDM\\S1.xml", metaSummary: "Salon 1 · Dolby CAT862 (623132)", statusText: "Tam Uyumlu" },
      { kind: "KDM", fileName: "KDM_Salon03_YANLIS_CPL_Sony_2400238.xml", filePath: "D:\\KDM\\S3.xml", metaSummary: "Salon 3 · Sony XCT-M10 (2400238)", statusText: "CPL Uyumsuz" }
    ],
    compatibility: {
      visible: true,
      level: "warn",
      headline: "Çoklu KDM Analizi: 2 Salon Tam Uyumlu · Salon 3 Yanlış Versiyon · Salon 4 Anahtarı Eksik",
      ovVfState: "ok",
      ovVfPillText: "✓  OV ↔ VF : Paket Bağlantıları Uyumlu",
      cplKdmState: "warn",
      cplKdmPillText: "⚠  2 / 3 KDM Seçili VF Kurgusu İle Eşleşti",
      kdmPemState: "warn",
      kdmPemPillText: "⚠  KDM Çıkmayan Kayıtlı Salon: Salon 4 (Barco ICMP)"
    },
    cpls: [cplVf1Item],
    kdms: [
      {
        fileName: "KDM_Salon02_VF_IMS3000_332183-01.xml",
        targetCplId: cplVf1Item.cplId,
        validityState: "active",
        validityBadgeText: "GEÇERLİ",
        windowCompactText: "01.12.2026 00:00  →  15.12.2026 23:59",
        cplMatchState: "matched",
        pemMatchState: "matched",
        matchedScreenName: "Salon 2",
        mediablock: mbDolby
      },
      {
        fileName: "KDM_Salon01_VF_CAT862_623132.xml",
        targetCplId: cplVf1Item.cplId,
        validityState: "active",
        validityBadgeText: "GEÇERLİ",
        windowCompactText: "01.12.2026 00:00  →  15.12.2026 23:59",
        cplMatchState: "matched",
        pemMatchState: "matched",
        matchedScreenName: "Salon 1",
        mediablock: mbCat862
      },
      {
        fileName: "KDM_Salon03_YANLIS_CPL_Sony_2400238.xml",
        targetCplId: "99999999-dead-beef-0000-111122223333",
        validityState: "expired",
        validityBadgeText: "YANLIŞ VERSİYON",
        windowCompactText: "Farklı CPL UUID (Fragman / Yanlış Versiyon KDM)",
        cplMatchState: "mismatch",
        pemMatchState: "matched",
        matchedScreenName: "Salon 3",
        mediablock: mbSony
      }
    ],
    pems: []
  };

  const speed = {
    ok: true,
    folderName: "ANATOLIA (OV + 2 VF · 3 Paket)",
    totalPackageHuman: "172.6 GB",
    fileCount: 21,
    readSpeedMBps: "342.8",
    isSlowBottleneck: false,
    connectionHint: "Harici_DCP_Disk (D:) · USB 3.2 Gen 1 / Yüksek Hızlı SSD — İdeal hız",
    estimatedFullText: "~8 dk 35 sn",
    estimatedRangeText: "8 – 9 dakika",
    fastModeRangeText: "2 – 4 saniye",
    sampleFileName: "ANATOLIA_r1_pic.mxf"
  };

  const deepResult = {
    ok: true,
    valid: true,
    standard: "SMPTE",
    packageType: "OV + 2 VF",
    folderName: "ANATOLIA_FTR-1_S_EN-TR_51_2K_20261130_SMPTE_VF + VF2",
    ovFolderName: "ANATOLIA_FTR-1_S_EN-XX_51_2K_20261128_SMPTE_OV",
    totalSizeHuman: "172.6 GB",
    fileCount: "21",
    totalChecks: 14,
    passedCount: 14,
    warningCount: 0,
    errorCount: 0,
    hashVerified: true,
    averageSpeedMBps: "342.8",
    durationSeconds: "515.2",
    cpls: [
      { ...cplVf1Item, packageType: "VF 1" },
      cplVf2DeepItem,
      { ...cplOvItem, packageType: "OV" }
    ],
    kdmInfo: simple4Way.kdms[0],
    issues: [],
    passedChecks: [
      { code: "SMPTE-01", title: "SMPTE ST 429-9 ASSETMAP ve VOLINDEX (OV + 2 VF)", description: "Üç paketin de XML şeması, dosya yolları ve bölüm indeksleri doğrulandı.", asset: "ASSETMAP.xml" },
      { code: "SMPTE-02", title: "OV ↔ 1. VF ve 2. VF Paket Varlık Bağlantıları", description: "Altyazı (1. VF) ve Dublaj (2. VF) paketlerinin tüm dış makara referansları Ana OV'de doğrulandı.", asset: "CPL_VF1 & CPL_VF2" },
      { code: "SMPTE-03", title: "SMPTE ST 430-2 Dijital XML İmzaları", description: "6 imzalı CPL/PKL dosyasının RSA-SHA256 XML-DSig imzaları ve DCI X.509 zincirleri geçerli.", asset: "Tüm CPL & PKL XML" },
      { code: "SMPTE-04", title: "SMPTE ST 377-1 MXF KLV Başlık Denetimi", description: "JPEG 2000 2K Scope 24 kare/sn, 24-bit 48kHz PCM ve Altyazı MXF başlıkları doğrulandı.", asset: "ANATOLIA_r1_pic.mxf" },
      { code: "SMPTE-05", title: "Tek Geçişli PKL SHA-1 Kriptografik Özet Taraması", description: "15 / 15 benzersiz varlık (172.6 GB) 342.8 MB/s hızla doğrulandı — ortak OV MXF'leri tek kez tarandı.", asset: "OV + VF1 + VF2 Varlıkları" }
    ],
    assets: Array.from({ length: 15 }, (_, i) => ({
      ok: true,
      kind: i < 6 ? "PICTURE" : (i < 12 ? "SOUND" : "SUBTITLE"),
      sourcePackage: i < 12 ? "OV" : (i < 14 ? "VF 1" : "VF 2"),
      fileName: `ANATOLIA_r${(i % 6) + 1}_${i < 6 ? "pic" : (i < 12 ? "snd" : "sub")}.mxf`,
      sizeHuman: i < 6 ? "24.8 GB" : "3.9 GB",
      details: "JPEG 2000 · 2048×858 · 24 kare/sn",
      hashStatus: "SHA-1 OK",
      id: `91a4b210-1122-4c33-8899-aa00112233${String(i).padStart(2, "0")}`
    }))
  };

  const RPT_LANGS = {
    tr: {
      suggested: "ANATOLIA (OV + 2 VF) — Salon 2 (332183-01) Teknik Kontrol",
      hdr: "DCP TEKNİK DOĞRULAMA RAPORU",
      badge: "✓ GEÇERLİ VE UYUMLU",
      s1: "01   Paket ve CPL Teknik Özeti (OV + 2 VF)",
      c1: ["GÖRÜNTÜ / KARE", "2K Scope (2048×858) · 24 kare/sn"],
      c2: ["SES / SÜRE", "5.1 Surround (6ch) · 02:14:18"],
      c3: ["PKL SHA-1 HASH", "15/15 Doğrulandı"],
      c4: ["ŞİFRELEME", "Şifreli (KDM Gerekli)"],
      fps: "24 kare/sn",
      s2: "02   OV ↔ VF ↔ KDM ↔ PEM Uyumluluk ve Sertifika Bilgileri",
      hall: "Salon 2",
      s3: "03   Ayrıntılı Denetim Bulguları  (14 Kontrol · 0 Hata · 0 Uyarı)",
      ok: "✓ Tüm SMPTE/Interop yapısal, OV + 2 VF paket bağlantıları, MXF başlık, XML-DSig ve PKL SHA-1 kontrolleri sıfır hata ile geçti.",
      ftr: "CINEOPS · BAKSI v1.3.0 DCP Analiz Aracı ile oluşturulmuştur."
    },
    en: {
      suggested: "ANATOLIA (OV + 2 VF) — Screen 2 (332183-01) Technical Check",
      hdr: "DCP TECHNICAL VALIDATION REPORT",
      badge: "✓ VALID & COMPATIBLE",
      s1: "01   Package & CPL Technical Summary (OV + 2 VF)",
      c1: ["PICTURE / RATE", "2K Scope (2048×858) · 24 fps"],
      c2: ["SOUND / DURATION", "5.1 Surround (6ch) · 02:14:18"],
      c3: ["PKL SHA-1 HASH", "15/15 Verified"],
      c4: ["ENCRYPTION", "Encrypted (KDM)"],
      fps: "24 fps",
      s2: "02   OV ↔ VF ↔ KDM ↔ PEM Compatibility & Certificates",
      hall: "Screen 2",
      s3: "03   Detailed DCP Inspection Findings  (14 Checks · 0 Errors · 0 Warnings)",
      ok: "✓ All SMPTE/Interop structural, OV + 2 VF cross-package links, MXF wrapper, XML-DSig, and PKL SHA-1 checks passed with zero issues.",
      ftr: "Generated by CINEOPS · BAKSI v1.3.0 DCP Analyzer."
    },
    de: {
      suggested: "ANATOLIA (OV + 2 VF) — Saal 2 (332183-01) Technische Prüfung",
      hdr: "TECHNISCHER DCP-PRÜFBERICHT",
      badge: "✓ GÜLTIG & KOMPATIBEL",
      s1: "01   Paket- und CPL-Übersicht (OV + 2 VF)",
      c1: ["BILD / RATE", "2K Scope (2048×858) · 24 BpS"],
      c2: ["TON / DAUER", "5.1 Surround (6ch) · 02:14:18"],
      c3: ["PKL SHA-1 HASH", "15/15 Geprüft"],
      c4: ["VERSCHLÜSSELUNG", "Verschlüsselt (KDM)"],
      fps: "24 BpS",
      s2: "02   OV ↔ VF ↔ KDM ↔ PEM Kompatibilität & Zertifikate",
      hall: "Saal 2",
      s3: "03   Detaillierte DCP-Prüfergebnisse  (14 Prüfungen · 0 Fehler · 0 Warnungen)",
      ok: "✓ Alle SMPTE/Interop-Struktur-, OV + 2 VF-Verknüpfungs-, MXF-Header-, XML-DSig- und PKL-SHA-1-Prüfungen fehlerfrei bestanden.",
      ftr: "Erstellt mit CINEOPS · BAKSI v1.3.0 DCP-Analysewerkzeug."
    },
    es: {
      suggested: "ANATOLIA (OV + 2 VF) — Sala 2 (332183-01) Control Técnico",
      hdr: "INFORME DE VALIDACIÓN TÉCNICA DCP",
      badge: "✓ VÁLIDO Y COMPATIBLE",
      s1: "01   Resumen Técnico del Paquete y CPL (OV + 2 VF)",
      c1: ["IMAGEN / FPS", "2K Scope (2048×858) · 24 fps"],
      c2: ["SONIDO / DURACIÓN", "5.1 Surround (6ch) · 02:14:18"],
      c3: ["PKL SHA-1 HASH", "15/15 Verificado"],
      c4: ["CIFRADO", "Cifrado (KDM)"],
      fps: "24 fps",
      s2: "02   Compatibilidad OV ↔ VF ↔ KDM ↔ PEM y Certificados",
      hall: "Sala 2",
      s3: "03   Resultados Detallados de DCP  (14 Controles · 0 Errores · 0 Avisos)",
      ok: "✓ Todas las comprobaciones estructurales SMPTE/Interop, enlaces OV + 2 VF, cabeceras MXF, XML-DSig y PKL SHA-1 superadas sin errores.",
      ftr: "Generado con CINEOPS · BAKSI v1.3.0 Analizador DCP."
    }
  };

  function makeRpt(code) {
    const L = RPT_LANGS[code];
    const htmlPreview = `
      <div class='a4-sheet'>
        <div class='a4-top'>
          <div class='a4-brand'>
            <span class='a4-logo-pill'><img src='${logoDataUri}' alt='CINEOPS'/></span>
            <span class='a4-ver'>BAKSI v1.3.0</span>
          </div>
          <div class='a4-meta'>${L.hdr}  ·  20.12.2026 16:45</div>
        </div>
        <div class='a4-hr'></div>
        <div class='a4-title-row'>
          <div>
            <div class='a4-h1'>${L.suggested}</div>
            <div class='a4-sub'>${cplVf1Item.contentTitle} + VF2 + OV  ·  172.6 GB  ·  SMPTE OV + 2 VF</div>
          </div>
          <span class='a4-status rpt-badge-ok'>${L.badge}</span>
        </div>
        <div class='a4-sec-title'>${L.s1}</div>
        <div class='a4-grid4'>
          <div class='a4-cell'><div class='a4-cell-k'>${L.c1[0]}</div><div class='a4-cell-v'>${L.c1[1]}</div></div>
          <div class='a4-cell'><div class='a4-cell-k'>${L.c2[0]}</div><div class='a4-cell-v'>${L.c2[1]}</div></div>
          <div class='a4-cell'><div class='a4-cell-k'>${L.c3[0]}</div><div class='a4-cell-v'>${L.c3[1]}</div></div>
          <div class='a4-cell'><div class='a4-cell-k'>${L.c4[0]}</div><div class='a4-cell-v'>${L.c4[1]}</div></div>
        </div>
        <div class='a4-box' style='margin-bottom:8px; padding:7px 10px;'>
          <div class='a4-kv-row'><span class='a4-k'>[VF 1]</span><span class='a4-v'>ANATOLIA_FTR-1_S_EN-TR_51_2K_20261130_SMPTE_VF  (2K Scope · ${L.fps} · 5.1)</span></div>
          <div class='a4-kv-row'><span class='a4-k'>[VF 2]</span><span class='a4-v'>ANATOLIA_FTR-1_S_TR-XX_51_2K_20261201_SMPTE_VF2  (2K Scope · ${L.fps} · 5.1)</span></div>
          <div class='a4-kv-row'><span class='a4-k'>[OV]</span><span class='a4-v'>ANATOLIA_FTR-1_S_EN-XX_51_2K_20261128_SMPTE_OV  (2K Scope · ${L.fps} · 5.1)</span></div>
        </div>
        <div class='a4-sec-title'>${L.s2}</div>
        <div class='a4-box-ok'>
          <div class='a4-kv-row'><span class='a4-k'>KDM:</span><span class='a4-v'>Dolby / Doremi · IMS3000 (332183-01) · ${L.hall} · dnQ: ${mbDolby.deviceDnQualifier}</span></div>
          <div class='a4-kv-row'><span class='a4-k'>CPL UUID:</span><span class='a4-v'>01.12.2026 00:00 → 15.12.2026 23:59  |  ✓ ${cplVf1Item.cplId}</span></div>
          <div class='a4-kv-row'><span class='a4-k'>PEM (${L.hall}):</span><span class='a4-v'>Dolby / Doremi · IMS3000 · MediaBlock: 332183-01 · dnQ: ${mbDolby.deviceDnQualifier}</span></div>
        </div>
        <div class='a4-sec-title'>${L.s3}</div>
        <div class='a4-box-ok'><div class='a4-ok-line'>${L.ok}</div></div>
        <div class='a4-footer'>
          <span>${L.ftr}</span>
          <a class='a4-link' href='https://www.cineops.com.tr'>www.cineops.com.tr</a>
        </div>
      </div>`;
    return { suggestedTitle: L.suggested, htmlPreview };
  }

  return {
    vaultInitial,
    vaultFull,
    simpleEmpty,
    simple4Way,
    simpleMultiKdm,
    speed,
    deepResult,
    reportTr: makeRpt("tr"),
    reportEn: makeRpt("en"),
    reportDe: makeRpt("de"),
    reportEs: makeRpt("es")
  };
}

function buildStudioHtml() {
  const payloads = buildPayloads();

  const studioHead = `
    <link rel="preconnect" href="https://fonts.googleapis.com" />
    <link rel="preconnect" href="https://fonts.gstatic.com" crossorigin />
    <link href="https://fonts.googleapis.com/css2?family=Inter:wght@400;500;600;700;800&display=swap" rel="stylesheet" />
    <style>
      *, *::before, *::after {
        transition: none !important;
        animation: none !important;
      }
      html, body {
        width: 1920px !important;
        height: 1080px !important;
        margin: 0 !important;
        padding: 0 !important;
        overflow: hidden !important;
        font-family: "Inter", "Noto Sans", "Segoe UI", system-ui, -apple-system, sans-serif !important;
        background:
          radial-gradient(900px 520px at 50% 38%, rgba(255, 40, 0, 0.08) 0%, transparent 65%),
          radial-gradient(1350px 800px at 50% 42%, #1c2030 0%, #0d0f17 68%, #08090e 100%) !important;
      }
      .app-shell {
        position: fixed !important;
        left: 90px !important;
        top: 28px !important;
        width: 1740px !important;
        height: 924px !important;
        background: #f5f7fb !important;
        border-radius: 12px !important;
        overflow: hidden !important;
        box-shadow: 0 32px 90px rgba(0, 0, 0, 0.68), 0 0 0 1px rgba(255, 255, 255, 0.12) !important;
        z-index: 2 !important;
      }
      .modal-backdrop {
        z-index: 30 !important;
      }
      .toast {
        z-index: 40 !important;
        bottom: 186px !important;
      }

      /* ---------------- WINDOWS 11 FILE / FOLDER EXPLORER DIALOG ---------------- */
      #winPickerBackdrop {
        position: fixed;
        left: 90px;
        top: 28px;
        width: 1740px;
        height: 924px;
        border-radius: 12px;
        background: rgba(15, 23, 42, 0.34);
        display: none;
        align-items: center;
        justify-content: center;
        z-index: 45;
      }
      #winPickerBackdrop.open {
        display: flex;
      }
      .wp-window {
        width: 920px;
        height: 540px;
        background: #ffffff;
        border-radius: 10px;
        border: 1px solid #cbd5e1;
        box-shadow: 0 32px 84px rgba(15, 23, 42, 0.50);
        display: flex;
        flex-direction: column;
        overflow: hidden;
        color: #0f172a;
      }
      .wp-titlebar {
        height: 38px;
        background: #f1f5f9;
        border-bottom: 1px solid #e2e8f0;
        padding: 0 14px;
        display: flex;
        align-items: center;
        justify-content: space-between;
        font-size: 13px;
        font-weight: 600;
        color: #1e293b;
      }
      .wp-tb-left {
        display: flex;
        align-items: center;
        gap: 8px;
      }
      .wp-folder-ico {
        display: inline-block;
        width: 16px;
        height: 13px;
        border-radius: 3px;
        background: #f59e0b;
        position: relative;
      }
      .wp-tb-close {
        font-size: 18px;
        color: #64748b;
        font-weight: 400;
      }
      .wp-addrbar {
        height: 44px;
        background: #f8fafc;
        border-bottom: 1px solid #e2e8f0;
        padding: 0 12px;
        display: flex;
        align-items: center;
        gap: 10px;
      }
      .wp-nav-arrows {
        font-size: 14px;
        color: #64748b;
        letter-spacing: 6px;
        padding: 0 4px;
      }
      .wp-breadcrumb {
        flex: 1;
        height: 30px;
        background: #ffffff;
        border: 1px solid #cbd5e1;
        border-radius: 6px;
        padding: 0 12px;
        display: flex;
        align-items: center;
        font-size: 12.5px;
        font-weight: 500;
        color: #334155;
      }
      .wp-search {
        width: 180px;
        height: 30px;
        background: #ffffff;
        border: 1px solid #cbd5e1;
        border-radius: 6px;
        padding: 0 10px;
        display: flex;
        align-items: center;
        font-size: 12px;
        color: #94a3b8;
      }
      .wp-body {
        flex: 1;
        display: grid;
        grid-template-columns: 215px 1fr;
        min-height: 0;
      }
      .wp-sidebar {
        background: #f8fafc;
        border-right: 1px solid #e2e8f0;
        padding: 12px 8px;
        display: flex;
        flex-direction: column;
        gap: 4px;
      }
      .wp-side-item {
        padding: 7px 10px;
        border-radius: 6px;
        font-size: 12.5px;
        font-weight: 500;
        color: #334155;
        display: flex;
        align-items: center;
        gap: 8px;
      }
      .wp-side-item.active {
        background: #dbeafe;
        color: #1d4ed8;
        font-weight: 700;
      }
      .wp-side-dot {
        width: 8px;
        height: 8px;
        border-radius: 2px;
        background: #94a3b8;
      }
      .wp-side-item.active .wp-side-dot {
        background: #2563eb;
      }
      .wp-list-pane {
        background: #ffffff;
        padding: 0;
        display: flex;
        flex-direction: column;
      }
      .wp-cols-head {
        height: 32px;
        border-bottom: 1px solid #e2e8f0;
        padding: 0 16px;
        display: grid;
        grid-template-columns: 1fr 185px 95px;
        align-items: center;
        font-size: 11.5px;
        font-weight: 700;
        color: #64748b;
        background: #fcfdff;
      }
      .wp-rows {
        padding: 8px 10px;
        display: flex;
        flex-direction: column;
        gap: 5px;
      }
      .wp-row {
        height: 44px;
        padding: 0 10px;
        border-radius: 7px;
        border: 1px solid transparent;
        display: grid;
        grid-template-columns: 1fr 185px 95px;
        align-items: center;
        font-size: 13px;
        color: #0f172a;
      }
      .wp-row.selected {
        background: #dbeafe;
        border-color: #60a5fa;
      }
      .wp-row.muted-sub {
        height: 34px;
        background: #f8fafc;
        color: #64748b;
        font-size: 12px;
      }
      .wp-name-cell {
        display: flex;
        align-items: center;
        gap: 10px;
        font-weight: 600;
        min-width: 0;
        overflow: hidden;
        white-space: nowrap;
        text-overflow: ellipsis;
      }
      .wp-chk {
        width: 18px;
        height: 18px;
        border-radius: 4px;
        border: 1.5px solid #cbd5e1;
        background: #ffffff;
        display: inline-flex;
        align-items: center;
        justify-content: center;
        font-size: 11px;
        font-weight: 800;
        color: transparent;
        flex-shrink: 0;
      }
      .wp-row.selected .wp-chk {
        background: #2563eb;
        border-color: #2563eb;
        color: #ffffff;
      }
      .wp-badge {
        padding: 2px 7px;
        border-radius: 4px;
        font-size: 10.5px;
        font-weight: 800;
        flex-shrink: 0;
      }
      .wp-b-cpl { background: #fee2e2; color: #b91c1c; }
      .wp-b-kdm { background: #dcfce7; color: #15803d; }
      .wp-b-pem { background: #dbeafe; color: #1d4ed8; }
      .wp-b-dir { background: #fef3c7; color: #b45309; }
      .wp-type-cell {
        font-size: 12px;
        color: #475569;
      }
      .wp-size-cell {
        font-size: 12px;
        font-weight: 600;
        color: #334155;
        text-align: right;
      }
      .wp-footer {
        height: 86px;
        background: #f8fafc;
        border-top: 1px solid #e2e8f0;
        padding: 10px 16px;
        display: flex;
        flex-direction: column;
        justify-content: space-between;
      }
      .wp-foot-top {
        display: flex;
        align-items: center;
        gap: 10px;
      }
      .wp-lbl {
        font-size: 12.5px;
        font-weight: 600;
        color: #475569;
        width: 76px;
      }
      .wp-input {
        flex: 1;
        height: 30px;
        background: #ffffff;
        border: 1px solid #94a3b8;
        border-radius: 5px;
        padding: 0 10px;
        display: flex;
        align-items: center;
        font-size: 12.5px;
        font-weight: 500;
        color: #0f172a;
        overflow: hidden;
        white-space: nowrap;
      }
      .wp-filter {
        width: 225px;
        height: 30px;
        background: #ffffff;
        border: 1px solid #cbd5e1;
        border-radius: 5px;
        padding: 0 10px;
        display: flex;
        align-items: center;
        font-size: 12px;
        color: #475569;
      }
      .wp-foot-btns {
        display: flex;
        justify-content: flex-end;
        gap: 10px;
      }
      .wp-btn-primary {
        min-width: 112px;
        height: 32px;
        padding: 0 18px;
        border-radius: 6px;
        background: #2563eb;
        color: #ffffff;
        font-size: 13px;
        font-weight: 700;
        display: inline-flex;
        align-items: center;
        justify-content: center;
      }
      .wp-btn-cancel {
        min-width: 88px;
        height: 32px;
        padding: 0 14px;
        border-radius: 6px;
        background: #ffffff;
        border: 1px solid #cbd5e1;
        color: #334155;
        font-size: 13px;
        font-weight: 600;
        display: inline-flex;
        align-items: center;
        justify-content: center;
      }

      /* ---------------- LOWER-THIRD CINEMA CAPTION BAR ---------------- */
      #tutCaptionBar {
        position: fixed;
        left: 50%;
        bottom: 22px;
        transform: translateX(-50%);
        width: 1560px;
        height: 82px;
        border-radius: 14px;
        background: rgba(13, 15, 23, 0.92);
        border: 1px solid rgba(255, 255, 255, 0.13);
        box-shadow: 0 16px 44px rgba(0, 0, 0, 0.55);
        display: flex;
        align-items: center;
        gap: 20px;
        padding: 0 26px;
        z-index: 50;
        color: #f4f6fb;
      }
      #tutStepPill {
        flex-shrink: 0;
        display: inline-flex;
        align-items: center;
        gap: 9px;
        background: rgba(255, 40, 0, 0.15);
        border: 1px solid rgba(255, 40, 0, 0.45);
        color: #ff5b3b;
        font-size: 14px;
        font-weight: 800;
        letter-spacing: 1.4px;
        padding: 9px 16px;
        border-radius: 999px;
      }
      #tutStepDot {
        width: 8px;
        height: 8px;
        border-radius: 50%;
        background: #ff2800;
        box-shadow: 0 0 10px #ff2800;
      }
      .tut-cap-texts {
        display: flex;
        flex-direction: column;
        gap: 3px;
        min-width: 0;
      }
      #tutCapTitle {
        font-size: 18px;
        font-weight: 700;
        color: #ffffff;
        letter-spacing: 0.2px;
      }
      #tutCapSub {
        font-size: 14.5px;
        font-weight: 500;
        color: #aab4ca;
      }

      /* Spotlight callout ring */
      #tutSpotlight {
        position: fixed;
        pointer-events: none;
        border: 2.5px solid #ff2800;
        border-radius: 10px;
        box-shadow: 0 0 0 4px rgba(255, 40, 0, 0.18), 0 8px 28px rgba(255, 40, 0, 0.25);
        z-index: 60;
        opacity: 0;
      }

      /* Click ripple */
      #tutRipple {
        position: fixed;
        pointer-events: none;
        width: 64px;
        height: 64px;
        margin-left: -32px;
        margin-top: -32px;
        border-radius: 50%;
        border: 3px solid #ff2800;
        background: rgba(255, 40, 0, 0.16);
        z-index: 78;
        opacity: 0;
      }

      /* High-contrast studio cursor */
      #tutCursor {
        position: fixed;
        left: 960px;
        top: 540px;
        width: 34px;
        height: 34px;
        pointer-events: none;
        z-index: 80;
        filter: drop-shadow(0 6px 14px rgba(0, 0, 0, 0.55));
      }

      /* Full-screen Intro & Outro Cinema Slates */
      .tut-slate {
        position: fixed;
        inset: 0;
        z-index: 90;
        background:
          radial-gradient(760px 460px at 50% 42%, rgba(255, 40, 0, 0.14) 0%, transparent 68%),
          radial-gradient(1400px 900px at 50% 45%, #161925 0%, #090b10 76%);
        display: flex;
        flex-direction: column;
        align-items: center;
        justify-content: center;
        text-align: center;
        color: #ffffff;
        pointer-events: none;
        opacity: 0;
      }
      .slate-icon-box {
        width: 152px;
        height: 152px;
        border-radius: 36px;
        background: #13151e;
        border: 1.5px solid #2d3142;
        box-shadow: 0 24px 70px rgba(0, 0, 0, 0.65), 0 0 70px rgba(255, 40, 0, 0.18);
        display: flex;
        align-items: center;
        justify-content: center;
        margin-bottom: 34px;
      }
      .slate-icon-box svg {
        width: 122px;
        height: 122px;
      }
      .slate-logo {
        width: 340px;
        margin-bottom: 18px;
      }
      .slate-logo img {
        width: 100%;
        height: auto;
        display: block;
      }
      .slate-title-row {
        display: flex;
        align-items: center;
        gap: 14px;
        margin-bottom: 18px;
      }
      .slate-baksi {
        font-size: 38px;
        font-weight: 800;
        letter-spacing: 7px;
        color: #f4f6fb;
      }
      .slate-ver {
        font-size: 15px;
        font-weight: 800;
        letter-spacing: 1.8px;
        padding: 6px 14px;
        border-radius: 999px;
        background: rgba(255, 40, 0, 0.16);
        border: 1px solid rgba(255, 40, 0, 0.45);
        color: #ff5938;
      }
      .slate-desc {
        font-size: 21px;
        font-weight: 500;
        color: #b5bfd4;
        max-width: 860px;
        line-height: 1.5;
        margin-bottom: 28px;
      }
      .slate-badges {
        display: flex;
        gap: 12px;
        flex-wrap: wrap;
        justify-content: center;
      }
      .slate-pill {
        padding: 8px 18px;
        border-radius: 999px;
        background: rgba(255, 255, 255, 0.05);
        border: 1px solid rgba(255, 255, 255, 0.11);
        font-size: 14px;
        font-weight: 600;
        letter-spacing: 0.6px;
        color: #dfe5f2;
      }
      .slate-links {
        margin-top: 28px;
        font-size: 16px;
        font-weight: 600;
        letter-spacing: 1px;
        color: #ff684b;
      }
    </style>
    <script>
      localStorage.setItem("baksi_lang", "tr");
      window.__listeners = [];
      window.chrome = {
        webview: {
          postMessage() {},
          postMessageWithAdditionalObjects() {},
          addEventListener(type, fn) { if (type === "message") window.__listeners.push(fn); }
        }
      };
      window.__emitHost = function(type, payload) {
        window.__listeners.forEach(fn => fn({ data: { type, payload } }));
      };
    </script>`;

  const studioOverlays = `
    <!-- WINDOWS 11 NATIVE FILE / FOLDER PICKER SIMULATION -->
    <div id="winPickerBackdrop">
      <div class="wp-window" id="winPickerWindow">
        <div class="wp-titlebar">
          <div class="wp-tb-left">
            <span class="wp-folder-ico"></span>
            <span id="wpTitle">Dosya Aç — CINEOPS · BAKSI</span>
          </div>
          <span class="wp-tb-close">×</span>
        </div>
        <div class="wp-addrbar">
          <span class="wp-nav-arrows">← ↑</span>
          <div class="wp-breadcrumb" id="wpBreadcrumb">Bu Bilgisayar  ›  Masaüstü  ›  Seans_Kontrol</div>
          <div class="wp-search">Ara...</div>
        </div>
        <div class="wp-body">
          <div class="wp-sidebar">
            <div class="wp-side-item" id="wpSideDesktop"><span class="wp-side-dot"></span>Masaüstü</div>
            <div class="wp-side-item" id="wpSideDownloads"><span class="wp-side-dot"></span>İndirilenler</div>
            <div class="wp-side-item" id="wpSideC"><span class="wp-side-dot"></span>Yerel Disk (C:)</div>
            <div class="wp-side-item" id="wpSideD"><span class="wp-side-dot"></span>Harici_DCP_Disk (D:)</div>
          </div>
          <div class="wp-list-pane">
            <div class="wp-cols-head">
              <span>Ad</span>
              <span>Tür</span>
              <span style="text-align:right;">Boyut</span>
            </div>
            <div class="wp-rows" id="wpRowsContainer">
              <div class="wp-row" id="wpRow1"></div>
              <div class="wp-row" id="wpRow2"></div>
              <div class="wp-row" id="wpRow3"></div>
            </div>
          </div>
        </div>
        <div class="wp-footer">
          <div class="wp-foot-top">
            <span class="wp-lbl" id="wpInputLbl">Dosya adı:</span>
            <div class="wp-input" id="wpInputVal"></div>
            <div class="wp-filter" id="wpFilterVal">Sinema Dosyaları (*.xml; *.pem; *.zip)</div>
          </div>
          <div class="wp-foot-btns">
            <div class="wp-btn-primary" id="wpConfirmBtn">Aç</div>
            <div class="wp-btn-cancel">İptal</div>
          </div>
        </div>
      </div>
    </div>

    <div id="tutCaptionBar">
      <div id="tutStepPill"><span id="tutStepDot"></span><span id="tutStepNum">ADIM 01 / 08</span></div>
      <div class="tut-cap-texts">
        <div id="tutCapTitle">CINEOPS · BAKSI v1.3.0</div>
        <div id="tutCapSub">%100 çevrimdışı DCP (OV + 2 VF), KDM ve .PEM doğrulama aracı</div>
      </div>
    </div>

    <div id="tutSpotlight"></div>
    <div id="tutRipple"></div>

    <div id="tutCursor">
      <svg viewBox="0 0 32 32" width="34" height="34" fill="none" xmlns="http://www.w3.org/2000/svg">
        <path d="M5.5 3.2L26.2 14.6C27.4 15.2 27.1 17.0 25.8 17.3L16.6 19.3L12.2 27.6C11.6 28.8 9.8 28.5 9.5 27.2L4.0 4.8C3.7 3.5 4.9 2.6 5.5 3.2Z"
              fill="#11131A" stroke="#FFFFFF" stroke-width="2.2" stroke-linejoin="round"/>
        <circle cx="9.5" cy="9.5" r="2.2" fill="#FF2800"/>
      </svg>
    </div>

    <div class="tut-slate" id="tutIntroSlate">
      <div class="slate-icon-box">${reelOnlySvg}</div>
      <div class="slate-logo"><img src="${logoDataUri}" alt="CINEOPS" /></div>
      <div class="slate-title-row">
        <span class="slate-baksi">BAKSI</span>
        <span class="slate-ver">v1.3.0 · KULLANIM REHBERİ</span>
      </div>
      <div class="slate-desc">Sinema Makinistleri ve Teknik Ekipler İçin Ücretsiz, %100 Çevrimdışı DCP (OV + 2 VF) · KDM · .PEM Doğrulama Aracı</div>
      <div class="slate-badges">
        <span class="slate-pill">Salonlarım (.PEM) &amp; Akıllı .ZIP</span>
        <span class="slate-pill">OV + VF + KDM 4'lü Uyumluluk</span>
        <span class="slate-pill">Tek Geçişte OV + 2 VF &amp; SHA-1</span>
        <span class="slate-pill">Tarama Tekrarlamadan 4 Dilde A4 Rapor</span>
      </div>
    </div>

    <div class="tut-slate" id="tutOutroSlate">
      <div class="slate-icon-box">${reelOnlySvg}</div>
      <div class="slate-logo"><img src="${logoDataUri}" alt="CINEOPS" /></div>
      <div class="slate-title-row">
        <span class="slate-baksi">BAKSI</span>
        <span class="slate-ver">v1.3.0 · WINDOWS &amp; macOS</span>
      </div>
      <div class="slate-desc">Ücretsiz, Açık Kaynaklı ve %100 Çevrimdışı Dijital Sinema Kontrol Aracı</div>
      <div class="slate-badges">
        <span class="slate-pill">Microsoft Store (Windows 10/11)</span>
        <span class="slate-pill">macOS .DMG (Apple Silicon &amp; Intel)</span>
        <span class="slate-pill">Windows Portable (.ZIP)</span>
        <span class="slate-pill">Dolby · Sony · Barco · GDC · Christie</span>
      </div>
      <div class="slate-links">www.cineops.com.tr/baksi &nbsp;·&nbsp; github.com/cineops/baksi</div>
    </div>

    <script>
      window.__P = ${JSON.stringify(payloads)};
      window.__currentStageKey = "";

      function rectOf(sel) {
        const el = typeof sel === "string" ? document.querySelector(sel) : sel;
        if (!el) return { cx: 960, cy: 490, x: 920, y: 470, w: 80, h: 40 };
        const r = el.getBoundingClientRect();
        return {
          cx: Math.round(r.left + r.width / 2),
          cy: Math.round(r.top + r.height / 2),
          x: Math.round(r.left),
          y: Math.round(r.top),
          w: Math.round(r.width),
          h: Math.round(r.height)
        };
      }

      window.__renderWinPicker = function(cfg) {
        const bd = document.getElementById("winPickerBackdrop");
        if (!cfg) {
          bd.classList.remove("open");
          return;
        }
        bd.classList.add("open");

        document.getElementById("wpSideDesktop").classList.toggle("active", cfg.mode === "simple_4way");
        document.getElementById("wpSideDownloads").classList.toggle("active", cfg.mode === "vault_zip" || cfg.mode === "folder_multikdm");
        document.getElementById("wpSideC").classList.remove("active");
        document.getElementById("wpSideD").classList.toggle("active", cfg.mode === "folder_ov_2vf");

        const rowsEl = document.getElementById("wpRowsContainer");
        const sel = cfg.sel || 0;

        if (cfg.mode === "vault_zip") {
          document.getElementById("wpTitle").textContent = "Sunucu Sertifikası veya Üretici .ZIP Seç — Salonlarım (.PEM)";
          document.getElementById("wpBreadcrumb").textContent = "Bu Bilgisayar  ›  İndirilenler  ›  Sunucu_Sertifikalari";
          document.getElementById("wpInputLbl").textContent = "Dosya adı:";
          document.getElementById("wpFilterVal").textContent = "Sertifika & ZIP (*.pem; *.zip)";
          document.getElementById("wpConfirmBtn").textContent = "Aç";
          document.getElementById("wpInputVal").textContent = sel >= 1 ? '"Dolby-IMS3000-332183-01.dcicerts.zip"' : "";

          rowsEl.innerHTML = \`
            <div class="wp-row \${sel >= 1 ? "selected" : ""}" id="wpRow1">
              <div class="wp-name-cell"><span class="wp-chk">✓</span><span class="wp-badge wp-b-pem">ZIP</span><span>Dolby-IMS3000-332183-01.dcicerts.zip</span></div>
              <div class="wp-type-cell">IMS Sertifika Arşivi (6 dosya)</div>
              <div class="wp-size-cell">28 KB</div>
            </div>
            <div class="wp-row muted-sub" id="wpRow2">
              <div class="wp-name-cell"><span>↳ BAKSI otomatik seçer: Dolby-IMS3000-332183-01.chain.sha256.pem (SMS / MPEG / CA elenir)</span></div>
              <div class="wp-type-cell">SHA-256 X.509 Zinciri</div>
              <div class="wp-size-cell">Otomatik</div>
            </div>
            <div class="wp-row" id="wpRow3">
              <div class="wp-name-cell"><span class="wp-chk">✓</span><span class="wp-badge wp-b-pem">ZIP</span><span>cert_Dolby256-CAT862-623132.zip</span></div>
              <div class="wp-type-cell">Dolby Sertifika Arşivi (3 dosya)</div>
              <div class="wp-size-cell">16 KB</div>
            </div>
          \`;
        } else if (cfg.mode === "simple_4way") {
          document.getElementById("wpTitle").textContent = "OV, VF ve KDM Seç — Basit İnceleme";
          document.getElementById("wpBreadcrumb").textContent = "Bu Bilgisayar  ›  Masaüstü  ›  Seans_Kontrol";
          document.getElementById("wpInputLbl").textContent = "Seçilenler:";
          document.getElementById("wpFilterVal").textContent = "CPL, KDM & Klasörler (*.xml; *.zip)";
          document.getElementById("wpConfirmBtn").textContent = "Aç";

          const names = [];
          if (sel >= 1) names.push('"CPL_ANATOLIA_OV.xml"');
          if (sel >= 2) names.push('"CPL_ANATOLIA_TR_VF.xml"');
          if (sel >= 3) names.push('"KDM_ANATOLIA_VF_IMS3000.xml"');
          document.getElementById("wpInputVal").textContent = names.join(" ");

          rowsEl.innerHTML = [
            { id: "wpRow1", on: sel >= 1, bCls: "wp-b-cpl", bTxt: "OV CPL", name: "CPL_ANATOLIA_FTR-1_S_EN-XX_51_2K_20261128_SMPTE_OV.xml", type: "Ana OV CPL (.xml)", size: "48 KB" },
            { id: "wpRow2", on: sel >= 2, bCls: "wp-b-cpl", bTxt: "VF CPL", name: "CPL_ANATOLIA_FTR-1_S_EN-TR_51_2K_20261130_SMPTE_VF.xml", type: "TR Altyazı VF CPL (.xml)", size: "52 KB" },
            { id: "wpRow3", on: sel >= 3, bCls: "wp-b-kdm", bTxt: "KDM", name: "KDM_ANATOLIA_VF_IMS3000_332183-01.xml", type: "SMPTE KDM Anahtarı (.xml)", size: "14 KB" }
          ].map(r => \`
            <div class="wp-row \${r.on ? "selected" : ""}" id="\${r.id}">
              <div class="wp-name-cell"><span class="wp-chk">✓</span><span class="wp-badge \${r.bCls}">\${r.bTxt}</span><span>\${r.name}</span></div>
              <div class="wp-type-cell">\${r.type}</div>
              <div class="wp-size-cell">\${r.size}</div>
            </div>
          \`).join("");
        } else if (cfg.mode === "folder_multikdm") {
          document.getElementById("wpTitle").textContent = "Klasör Seç — Dağıtımcı Çoklu KDM Klasörü";
          document.getElementById("wpBreadcrumb").textContent = "Bu Bilgisayar  ›  İndirilenler  ›  Dagitim_Anahtarlari";
          document.getElementById("wpInputLbl").textContent = "Klasör:";
          document.getElementById("wpFilterVal").textContent = "KDM Klasörü";
          document.getElementById("wpConfirmBtn").textContent = "Klasör Seç";
          document.getElementById("wpInputVal").textContent = sel >= 1 ? "KDM_ANATOLIA_Tum_Salonlar" : "";

          rowsEl.innerHTML = \`
            <div class="wp-row \${sel >= 1 ? "selected" : ""}" id="wpRow1">
              <div class="wp-name-cell"><span class="wp-chk">✓</span><span class="wp-badge wp-b-dir">KLASÖR</span><span>KDM_ANATOLIA_Tum_Salonlar</span></div>
              <div class="wp-type-cell">Dosya Klasörü (3 KDM)</div>
              <div class="wp-size-cell">42 KB</div>
            </div>
            <div class="wp-row muted-sub" id="wpRow2">
              <div class="wp-name-cell"><span>↳ İçerik: Salon 2 (IMS3000) · Salon 1 (CAT862) · Salon 3 (Sony XCT-M10)</span></div>
              <div class="wp-type-cell">Kayıtlı Salonlarla Eşleşir</div>
              <div class="wp-size-cell">3 dosya</div>
            </div>
          \`;
        } else if (cfg.mode === "folder_ov_2vf") {
          document.getElementById("wpTitle").textContent = "DCP Klasörlerini Seç — Ana OV + 1. VF (Altyazı) + 2. VF (Dublaj)";
          document.getElementById("wpBreadcrumb").textContent = "Bu Bilgisayar  ›  Harici_DCP_Disk (D:)  ›  ANATOLIA_PAKET";
          document.getElementById("wpInputLbl").textContent = "Klasörler:";
          document.getElementById("wpFilterVal").textContent = "SMPTE / Interop DCP Klasörleri";
          document.getElementById("wpConfirmBtn").textContent = "Klasör Seç";

          const dNames = [];
          if (sel >= 1) dNames.push('"ANATOLIA_SMPTE_OV"');
          if (sel >= 2) dNames.push('"ANATOLIA_EN-TR_SMPTE_VF"');
          if (sel >= 3) dNames.push('"ANATOLIA_TR-XX_SMPTE_VF2"');
          document.getElementById("wpInputVal").textContent = dNames.join(" ");

          rowsEl.innerHTML = [
            { id: "wpRow1", on: sel >= 1, bTxt: "ANA OV", name: "ANATOLIA_FTR-1_S_EN-XX_51_2K_20261128_SMPTE_OV", type: "Ana OV Paketi (Görüntü + Ses)", size: "164.2 GB" },
            { id: "wpRow2", on: sel >= 2, bTxt: "1. VF", name: "ANATOLIA_FTR-1_S_EN-TR_51_2K_20261130_SMPTE_VF", type: "1. VF Paketi (Türkçe Altyazı)", size: "42 MB" },
            { id: "wpRow3", on: sel >= 3, bTxt: "2. VF", name: "ANATOLIA_FTR-1_S_TR-XX_51_2K_20261201_SMPTE_VF2", type: "2. VF Paketi (Türkçe Dublaj 5.1)", size: "8.4 GB" }
          ].map(r => \`
            <div class="wp-row \${r.on ? "selected" : ""}" id="\${r.id}">
              <div class="wp-name-cell"><span class="wp-chk">✓</span><span class="wp-badge wp-b-dir">\${r.bTxt}</span><span>\${r.name}</span></div>
              <div class="wp-type-cell">\${r.type}</div>
              <div class="wp-size-cell">\${r.size}</div>
            </div>
          \`).join("");
        }
      };

      window.__measureAllTargets = function() {
        const T = {};
        window.__emitHost("app_init", { appVersion: "v1.3.0", hasDesktopShortcut: false });
        window.__emitHost("vault_result", window.__P.vaultFull);

        // 1. Clean simple tab & sidebar
        document.querySelector('[data-tab="simple"]').click();
        window.__emitHost("simple_result", window.__P.simpleEmpty);
        T.langSwitcher = rectOf("#langSwitcher");
        T.navSimple = rectOf('[data-tab="simple"]');
        T.navDeep = rectOf('[data-tab="deep"]');
        T.navHalls = rectOf('[data-tab="halls"]');
        T.navReport = rectOf('[data-tab="report"]');
        T.btnSidebarShortcut = rectOf("#btnSidebarShortcut");
        T.dropzone = rectOf("#simpleDropzone");
        T.btnPickFiles = rectOf("#btnSimplePickFiles");
        T.btnSimplePickOv = rectOf("#btnSimplePickOv");
        T.btnSimplePickVf = rectOf("#btnSimplePickVf");
        T.btnPickFolder = rectOf("#btnSimplePickFolder");

        // Measure Windows 11 Picker controls
        window.__renderWinPicker({ mode: "simple_4way", sel: 0 });
        T.wpWindow = rectOf("#winPickerWindow");
        T.wpRow1 = rectOf("#wpRow1");
        T.wpRow2 = rectOf("#wpRow2");
        T.wpRow3 = rectOf("#wpRow3");
        T.wpConfirmBtn = rectOf("#wpConfirmBtn");
        window.__renderWinPicker(null);

        // 2. My Screens (.PEM) vault tab
        document.querySelector('[data-tab="halls"]').click();
        window.__emitHost("vault_result", window.__P.vaultFull);
        T.btnVaultPickFiles = rectOf("#btnVaultPickFiles");
        const vCards = document.querySelectorAll("#vaultCardsGrid .vault-card");
        T.vaultCard2 = rectOf(vCards[1] || vCards[0]);
        const copyBtns = document.querySelectorAll("#vaultCardsGrid .btn-copy-hall");
        T.btnCopyHall2 = rectOf(copyBtns[1] || copyBtns[0]);

        // 3. Simple 4-way result
        document.querySelector('[data-tab="simple"]').click();
        window.__emitHost("simple_result", window.__P.simple4Way);
        T.compatBanner = rectOf(".compat-banner");
        const sCards = document.querySelectorAll("#simpleResultsPane .detail-card");
        T.kdmSingleCard = rectOf(sCards[sCards.length - 1]);

        // 4. Multi-KDM result
        window.__emitHost("simple_result", window.__P.simpleMultiKdm);
        T.multiCompatBanner = rectOf(".compat-banner");
        T.kdmRow1 = rectOf(".kdm-row-card:nth-child(1)");
        T.kdmRow3 = rectOf(".kdm-row-card:nth-child(3)");

        // 5. Deep tab (empty -> 3 slots -> speed modal)
        document.querySelector('[data-tab="deep"]').click();
        window.__emitHost("deep_cleared", {});
        T.btnPickOvSlot = rectOf("#btnDeepPickOvSlot");
        T.deepSlotsCard = rectOf("#deepDropzone");
        T.btnSpeedTest = rectOf("#btnDeepSpeedTest");
        T.btnDeepStart = rectOf("#btnDeepStart");
        T.chkSha1 = rectOf("#tab-deep .chk-wrap");
        T.kpiStrip = rectOf(".kpi-strip");

        document.getElementById("speedModal").classList.remove("hidden");
        window.__emitHost("speed_test_result", window.__P.speed);
        T.speedDialog = rectOf("#speedModal .modal-dialog");
        T.btnStartFromModal = rectOf("#btnStartFromSpeedModal");
        document.getElementById("speedModal").classList.add("hidden");

        // 6. Report tab
        document.querySelector('[data-tab="report"]').click();
        window.__emitHost("report_preview_result", window.__P.reportTr);
        T.a4Preview = rectOf(".report-preview-frame");
        T.selReportLang = rectOf("#selReportLang");
        T.btnReportExport = rectOf("#btnReportExport");
        T.btnResetAll = rectOf("#btnResetAll");

        // Restore clean initial state
        document.querySelector('[data-tab="simple"]').click();
        window.__emitHost("app_init", { appVersion: "v1.3.0", hasDesktopShortcut: false });
        window.__emitHost("vault_result", window.__P.vaultInitial);
        window.__emitHost("simple_result", window.__P.simpleEmpty);
        window.__emitHost("deep_cleared", {});
        return T;
      };

      function emit3DeepSlots() {
        window.__emitHost("deep_slots_dropped", {
          ovPath: "D:\\\\ANATOLIA_PAKET\\\\ANATOLIA_FTR-1_S_EN-XX_51_2K_20261128_SMPTE_OV",
          vfPath: "D:\\\\ANATOLIA_PAKET\\\\ANATOLIA_FTR-1_S_EN-TR_51_2K_20261130_SMPTE_VF",
          vf2Path: "D:\\\\ANATOLIA_PAKET\\\\ANATOLIA_FTR-1_S_TR-XX_51_2K_20261201_SMPTE_VF2",
          ovAutoDetected: false,
          kdmPath: "D:\\\\KDM\\\\KDM_ANATOLIA_VF_IMS3000_332183-01.xml"
        });
      }

      window.__setUiStage = function(stage, extra) {
        const key = stage + ":" + JSON.stringify(extra || {});
        if (window.__currentStageKey === key) return;
        window.__currentStageKey = key;

        const dz = document.getElementById("simpleDropzone");
        const modal = document.getElementById("speedModal");
        const toast = document.getElementById("toastBox");
        dz.classList.remove("drag-over");
        modal.classList.add("hidden");
        toast.classList.add("hidden");

        switch (stage) {
          case "intro_base":
            window.__emitHost("shortcut_result", { exists: false });
            window.__emitHost("vault_result", window.__P.vaultInitial);
            document.querySelector('[data-tab="simple"]').click();
            window.__emitHost("simple_result", window.__P.simpleEmpty);
            break;

          case "intro_shortcut_done":
            window.__emitHost("shortcut_result", { exists: true });
            window.__emitHost("vault_result", window.__P.vaultInitial);
            document.querySelector('[data-tab="simple"]').click();
            window.__emitHost("simple_result", window.__P.simpleEmpty);
            toast.textContent = "✓ Masaüstüne kısayol eklendi: CineOPS BAKSI";
            toast.classList.remove("hidden");
            break;

          case "vault_initial":
            window.__emitHost("shortcut_result", { exists: true });
            window.__emitHost("vault_result", window.__P.vaultInitial);
            document.querySelector('[data-tab="halls"]').click();
            break;

          case "vault_added":
            window.__emitHost("vault_result", window.__P.vaultFull);
            document.querySelector('[data-tab="halls"]').click();
            toast.textContent = "✓ .ZIP içinden resmi SHA-256 zinciri seçildi: Salon 2 (IMS3000 · 332183-01) kaydedildi";
            toast.classList.remove("hidden");
            break;

          case "vault_copied":
            window.__emitHost("vault_result", window.__P.vaultFull);
            document.querySelector('[data-tab="halls"]').click();
            toast.textContent = "✓ Düz metin kopyalandı: Salon 2 — Dolby / Doremi IMS3000 — MediaBlock: 332183-01";
            toast.classList.remove("hidden");
            break;

          case "simple_empty":
            window.__emitHost("vault_result", window.__P.vaultFull);
            document.querySelector('[data-tab="simple"]').click();
            window.__emitHost("simple_result", window.__P.simpleEmpty);
            break;

          case "simple_4way":
            window.__emitHost("vault_result", window.__P.vaultFull);
            document.querySelector('[data-tab="simple"]').click();
            window.__emitHost("simple_result", window.__P.simple4Way);
            break;

          case "simple_multikdm":
            window.__emitHost("vault_result", window.__P.vaultFull);
            document.querySelector('[data-tab="simple"]').click();
            window.__emitHost("simple_result", window.__P.simpleMultiKdm);
            break;

          case "deep_empty":
            document.querySelector('[data-tab="deep"]').click();
            window.__emitHost("deep_cleared", {});
            break;

          case "deep_selected":
            document.querySelector('[data-tab="deep"]').click();
            window.__emitHost("deep_cleared", {});
            emit3DeepSlots();
            toast.classList.add("hidden");
            break;

          case "deep_speed_measuring": {
            document.querySelector('[data-tab="deep"]').click();
            emit3DeepSlots();
            toast.classList.add("hidden");
            modal.classList.remove("hidden");
            const badgeEl = modal.querySelector(".modal-header-left .pill");
            if (badgeEl) {
              badgeEl.className = "pill pill-amber";
              badgeEl.textContent = "ÖLÇÜM YAPILIYOR";
            }
            document.getElementById("btnRetestSpeed").style.opacity = "0.45";
            document.getElementById("btnStartFromSpeedModal").style.opacity = "0.45";
            const pct = extra.pct || 10;
            const mbDone = Math.round((pct / 100) * 256);
            document.getElementById("speedModalBody").innerHTML = \`
              <div class="speed-dcp-strip">
                <div>
                  <div class="kv-lbl">TEST EDİLEN DCP PAKETİ</div>
                  <div class="kv-val">ANATOLIA (OV + 2 VF · 3 Paket)</div>
                </div>
                <div class="kv-val" style="color:#3768e8;">172.6 GB · 21 Dosya</div>
              </div>
              <div style="background:#f8fafd; border:1px solid #dce4f2; border-radius:10px; padding:26px 22px; margin:14px 0; text-align:center;">
                <div style="font-size:14px; font-weight:700; color:#1e293b; margin-bottom:8px;">
                  Örnek MXF bloğu üzerinden okuma ve SHA-1 hızı ölçülüyor, lütfen bekleyin...
                </div>
                <div style="font-size:12px; color:#64748b; margin-bottom:16px;">
                  Hedef varlık: ANATOLIA_r1_pic.mxf &nbsp;·&nbsp; Okunan blok: \${mbDone} MB / 256 MB (%\${pct})
                </div>
                <div class="prog-track" style="height:10px; max-width:460px; margin:0 auto;">
                  <div class="prog-fill" style="width:\${pct}%;"></div>
                </div>
              </div>
              <div style="font-size:11px; color:#68768d; text-align:center;">
                ⓘ Ortak OV MXF dosyaları tek kez sayılır; gerçek okuma hızı ve toplam doğrulama süresi hesaplanıyor.
              </div>
            \`;
            break;
          }

          case "deep_speed_modal": {
            document.querySelector('[data-tab="deep"]').click();
            emit3DeepSlots();
            toast.classList.add("hidden");
            modal.classList.remove("hidden");
            const badgeEl2 = modal.querySelector(".modal-header-left .pill");
            if (badgeEl2) {
              badgeEl2.className = "pill pill-blue";
              badgeEl2.textContent = "HIZ TESTİ SONUCU";
            }
            document.getElementById("btnRetestSpeed").style.opacity = "1";
            document.getElementById("btnStartFromSpeedModal").style.opacity = "1";
            window.__emitHost("speed_test_result", window.__P.speed);
            break;
          }

          case "deep_scanning":
            document.querySelector('[data-tab="deep"]').click();
            emit3DeepSlots();
            toast.classList.add("hidden");
            window.__emitHost("deep_progress", { pct: extra.pct, stage: extra.label });
            break;

          case "deep_done":
            document.querySelector('[data-tab="deep"]').click();
            emit3DeepSlots();
            toast.classList.add("hidden");
            document.getElementById("chkVerifySha1").checked = extra && extra.sha1 === false ? false : true;
            window.__emitHost("deep_result", window.__P.deepResult);
            break;

          case "report_tr":
            document.querySelector('[data-tab="report"]').click();
            document.getElementById("selReportLang").value = "tr";
            window.__emitHost("report_preview_result", window.__P.reportTr);
            break;

          case "report_en":
            document.querySelector('[data-tab="report"]').click();
            document.getElementById("selReportLang").value = "en";
            window.__emitHost("report_preview_result", window.__P.reportEn);
            break;

          case "report_de":
            document.querySelector('[data-tab="report"]').click();
            document.getElementById("selReportLang").value = "de";
            window.__emitHost("report_preview_result", window.__P.reportDe);
            break;

          case "report_es":
            document.querySelector('[data-tab="report"]').click();
            document.getElementById("selReportLang").value = "es";
            window.__emitHost("report_preview_result", window.__P.reportEs);
            break;

          case "report_exported":
            document.querySelector('[data-tab="report"]').click();
            document.getElementById("selReportLang").value = "tr";
            window.__emitHost("report_preview_result", window.__P.reportTr);
            toast.textContent = "✓ A4 PDF raporu kaydedildi: ANATOLIA_OV_2VF_Salon2_332183-01.pdf";
            toast.classList.remove("hidden");
            break;

          case "reset_done":
            window.__emitHost("vault_result", window.__P.vaultFull);
            window.__emitHost("simple_result", window.__P.simpleEmpty);
            window.__emitHost("all_cleared", {});
            toast.textContent = "✓ Çalışma alanı sıfırlandı (4 kayıtlı salon korundu) — yeni film paketi için hazır.";
            toast.classList.remove("hidden");
            break;
        }
      };

      window.__applyFrame = function(f) {
        window.__setUiStage(f.stage, f.stageExtra);
        window.__renderWinPicker(f.picker);

        document.getElementById("tutIntroSlate").style.opacity = String(f.introAlpha || 0);
        document.getElementById("tutOutroSlate").style.opacity = String(f.outroAlpha || 0);

        const capBar = document.getElementById("tutCaptionBar");
        capBar.style.opacity = String(f.captionAlpha ?? 1);
        document.getElementById("tutStepNum").textContent = "ADIM " + f.step;
        document.getElementById("tutCapTitle").textContent = f.captionTitle;
        document.getElementById("tutCapSub").textContent = f.captionSub;

        const cur = document.getElementById("tutCursor");
        cur.style.opacity = String(f.cursorAlpha ?? 1);
        cur.style.left = f.cx + "px";
        cur.style.top = f.cy + "px";

        const rip = document.getElementById("tutRipple");
        if (f.ripple && f.ripple.p >= 0 && f.ripple.p <= 1) {
          const p = f.ripple.p;
          const sc = (0.35 + p * 1.35).toFixed(3);
          const op = (1 - p).toFixed(3);
          rip.style.left = f.ripple.x + "px";
          rip.style.top = f.ripple.y + "px";
          rip.style.transform = "scale(" + sc + ")";
          rip.style.opacity = op;
        } else {
          rip.style.opacity = "0";
        }

        const sp = document.getElementById("tutSpotlight");
        if (f.spot && f.spot.alpha > 0.01) {
          sp.style.left = (f.spot.x - 6) + "px";
          sp.style.top = (f.spot.y - 6) + "px";
          sp.style.width = (f.spot.w + 12) + "px";
          sp.style.height = (f.spot.h + 12) + "px";
          sp.style.opacity = String(f.spot.alpha);
        } else {
          sp.style.opacity = "0";
        }
        return true;
      };

      window.addEventListener("load", () => {
        window.__TUT_READY = true;
      });
    </script>`;

  return indexHtmlRaw
    .replace("</head>", studioHead + "\n</head>")
    .replace("</body>", studioOverlays + "\n</body>");
}

// ---------------- MATH & CHOREOGRAPHY HELPERS ----------------
function clamp01(x) {
  return x < 0 ? 0 : x > 1 ? 1 : x;
}

function easeInOutCubic(t) {
  const x = clamp01(t);
  return x < 0.5 ? 4 * x * x * x : 1 - Math.pow(-2 * x + 2, 3) / 2;
}

function roundHalf(v) {
  return Math.round(v * 2) / 2;
}

function round2(v) {
  return Math.round(v * 100) / 100;
}

function evalPath(waypoints, t) {
  if (t <= waypoints[0].t) return { x: waypoints[0].x, y: waypoints[0].y };
  for (let i = 0; i < waypoints.length - 1; i++) {
    const a = waypoints[i];
    const b = waypoints[i + 1];
    if (t <= b.t) {
      const span = Math.max(0.0001, b.t - a.t);
      const k = easeInOutCubic((t - a.t) / span);
      return {
        x: roundHalf(a.x + (b.x - a.x) * k),
        y: roundHalf(a.y + (b.y - a.y) * k)
      };
    }
  }
  const last = waypoints[waypoints.length - 1];
  return { x: last.x, y: last.y };
}

function evalRipple(clicksWithCoords, t) {
  const dur = 0.44;
  for (const c of clicksWithCoords) {
    if (t >= c.t && t <= c.t + dur) {
      return { x: c.x, y: c.y, p: round2((t - c.t) / dur) };
    }
  }
  return null;
}

function evalSpot(rect, t, tStart, tEnd) {
  if (!rect || t < tStart || t > tEnd) return null;
  const fade = 0.25;
  let alpha = 1;
  if (t < tStart + fade) alpha = (t - tStart) / fade;
  else if (t > tEnd - fade) alpha = (tEnd - t) / fade;
  return { x: rect.x, y: rect.y, w: rect.w, h: rect.h, alpha: round2(clamp01(alpha)) };
}

/**
 * Computes exact deterministic visual state for scene `sc` at scene-local time `lt` (seconds),
 * synchronized directly to BAKSI_v1.3.0_SES.wav word boundaries.
 */
function buildSceneState(sc, lt, T) {
  const dur = sc.durationSec;
  const base = {
    step: sc.step,
    captionTitle: sc.captionTitle,
    captionSub: sc.captionSub,
    captionAlpha: 1,
    introAlpha: 0,
    outroAlpha: 0,
    cursorAlpha: 1,
    stage: "simple_empty",
    stageExtra: null,
    picker: null,
    cx: 960,
    cy: 500,
    ripple: null,
    spot: null
  };

  // ---------------- SCENE 1: INTRO & DESKTOP SHORTCUT (17.42s) ----------------
  if (sc.id === "intro") {
    if (lt < 1.35) base.introAlpha = 1;
    else if (lt < 2.05) base.introAlpha = round2(1 - easeInOutCubic((lt - 1.35) / 0.70));
    else base.introAlpha = 0;

    base.captionAlpha = lt < 1.50 ? 0 : round2(clamp01((lt - 1.50) / 0.45));
    base.cursorAlpha = lt < 1.80 ? 0 : round2(clamp01((lt - 1.80) / 0.35));
    base.stage = lt < 14.30 ? "intro_base" : "intro_shortcut_done";

    const wp = [
      { t: 1.80, x: 980, y: 480 },
      { t: 3.40, x: T.langSwitcher.cx, y: T.langSwitcher.cy + 8 },
      { t: 5.00, x: T.langSwitcher.cx, y: T.langSwitcher.cy + 8 },
      { t: 6.60, x: T.navSimple.cx, y: T.navSimple.cy },
      { t: 8.10, x: T.navDeep.cx, y: T.navDeep.cy },
      { t: 9.60, x: T.navHalls.cx, y: T.navHalls.cy },
      { t: 11.10, x: T.navReport.cx, y: T.navReport.cy },
      { t: 12.60, x: T.btnSidebarShortcut.cx, y: T.btnSidebarShortcut.cy },
      { t: dur, x: T.btnSidebarShortcut.cx, y: T.btnSidebarShortcut.cy }
    ];
    const p = evalPath(wp, lt);
    base.cx = p.x;
    base.cy = p.y;
    base.ripple = evalRipple([{ t: 14.30, x: T.btnSidebarShortcut.cx, y: T.btnSidebarShortcut.cy }], lt);
    base.spot =
      evalSpot(T.langSwitcher, lt, 3.20, 5.10) ||
      evalSpot(T.btnSidebarShortcut, lt, 12.20, dur - 0.35);
    return base;
  }

  // ---------------- SCENE 2: SALONLARIM (.PEM) & SMART .ZIP (17.83s) ----------------
  if (sc.id === "vault_pem_zip") {
    const wp = [
      { t: 0.00, x: T.btnSidebarShortcut.cx, y: T.btnSidebarShortcut.cy },
      { t: 0.85, x: T.navHalls.cx, y: T.navHalls.cy },
      { t: 1.15, x: T.navHalls.cx, y: T.navHalls.cy },
      { t: 2.15, x: T.btnVaultPickFiles.cx, y: T.btnVaultPickFiles.cy },
      { t: 2.45, x: T.btnVaultPickFiles.cx, y: T.btnVaultPickFiles.cy },
      { t: 3.90, x: T.wpRow1.cx - 70, y: T.wpRow1.cy },
      { t: 4.80, x: T.wpRow1.cx - 70, y: T.wpRow1.cy },
      { t: 5.75, x: T.wpConfirmBtn.cx, y: T.wpConfirmBtn.cy },
      { t: 6.05, x: T.wpConfirmBtn.cx, y: T.wpConfirmBtn.cy },
      { t: 7.40, x: T.vaultCard2.cx, y: T.vaultCard2.cy - 20 },
      { t: 11.10, x: T.vaultCard2.cx, y: T.vaultCard2.cy - 20 },
      { t: 12.40, x: T.btnCopyHall2.cx, y: T.btnCopyHall2.cy },
      { t: dur, x: T.btnCopyHall2.cx, y: T.btnCopyHall2.cy }
    ];
    const p = evalPath(wp, lt);
    base.cx = p.x;
    base.cy = p.y;

    if (lt < 0.90) {
      base.stage = "intro_shortcut_done";
    } else if (lt < 2.25) {
      base.stage = "vault_initial";
    } else if (lt < 5.90) {
      base.stage = "vault_initial";
      base.picker = { mode: "vault_zip", sel: lt >= 4.00 ? 1 : 0 };
    } else if (lt < 13.00) {
      base.stage = "vault_added";
    } else {
      base.stage = "vault_copied";
    }

    base.ripple = evalRipple([
      { t: 0.90, x: T.navHalls.cx, y: T.navHalls.cy },
      { t: 2.25, x: T.btnVaultPickFiles.cx, y: T.btnVaultPickFiles.cy },
      { t: 4.00, x: T.wpRow1.cx - 70, y: T.wpRow1.cy },
      { t: 5.90, x: T.wpConfirmBtn.cx, y: T.wpConfirmBtn.cy },
      { t: 13.00, x: T.btnCopyHall2.cx, y: T.btnCopyHall2.cy }
    ], lt);

    base.spot =
      evalSpot(T.btnVaultPickFiles, lt, 1.25, 2.20) ||
      evalSpot(T.vaultCard2, lt, 6.20, 11.20) ||
      evalSpot(T.btnCopyHall2, lt, 11.55, dur - 0.35);
    return base;
  }

  // ---------------- SCENE 3: BASİT İNCELEME (+ OV SEÇ / + VF SEÇ / 4-WAY MATCH) (19.21s) ----------------
  if (sc.id === "simple_4way") {
    const wp = [
      { t: 0.00, x: T.btnCopyHall2.cx, y: T.btnCopyHall2.cy },
      { t: 0.80, x: T.navSimple.cx, y: T.navSimple.cy },
      { t: 1.05, x: T.navSimple.cx, y: T.navSimple.cy },
      { t: 1.85, x: T.btnSimplePickOv.cx, y: T.btnSimplePickOv.cy },
      { t: 2.65, x: T.btnSimplePickVf.cx, y: T.btnSimplePickVf.cy },
      { t: 3.10, x: T.btnSimplePickVf.cx, y: T.btnSimplePickVf.cy },
      { t: 4.20, x: T.wpRow1.cx - 80, y: T.wpRow1.cy },
      { t: 5.50, x: T.wpRow2.cx - 80, y: T.wpRow2.cy },
      { t: 6.85, x: T.wpRow3.cx - 80, y: T.wpRow3.cy },
      { t: 8.05, x: T.wpConfirmBtn.cx, y: T.wpConfirmBtn.cy },
      { t: 8.35, x: T.wpConfirmBtn.cx, y: T.wpConfirmBtn.cy },
      { t: 10.00, x: T.compatBanner.cx, y: T.compatBanner.cy + 8 },
      { t: 13.40, x: T.compatBanner.cx, y: T.compatBanner.cy + 8 },
      { t: 14.80, x: T.kdmSingleCard.cx, y: T.kdmSingleCard.cy },
      { t: dur, x: T.kdmSingleCard.cx, y: T.kdmSingleCard.cy }
    ];
    const p = evalPath(wp, lt);
    base.cx = p.x;
    base.cy = p.y;

    if (lt < 0.85) {
      base.stage = "vault_copied";
    } else if (lt < 3.00) {
      base.stage = "simple_empty";
    } else if (lt < 8.20) {
      base.stage = "simple_empty";
      let sel = 0;
      if (lt >= 4.30) sel = 1;
      if (lt >= 5.60) sel = 2;
      if (lt >= 6.95) sel = 3;
      base.picker = { mode: "simple_4way", sel };
    } else {
      base.stage = "simple_4way";
    }

    const ovVfButtonsRect = {
      x: T.btnSimplePickOv.x,
      y: T.btnSimplePickOv.y,
      w: (T.btnSimplePickVf.x + T.btnSimplePickVf.w) - T.btnSimplePickOv.x,
      h: T.btnSimplePickOv.h
    };

    base.ripple = evalRipple([
      { t: 0.85, x: T.navSimple.cx, y: T.navSimple.cy },
      { t: 1.90, x: T.btnSimplePickOv.cx, y: T.btnSimplePickOv.cy },
      { t: 2.95, x: T.btnSimplePickVf.cx, y: T.btnSimplePickVf.cy },
      { t: 4.30, x: T.wpRow1.cx - 80, y: T.wpRow1.cy },
      { t: 5.60, x: T.wpRow2.cx - 80, y: T.wpRow2.cy },
      { t: 6.95, x: T.wpRow3.cx - 80, y: T.wpRow3.cy },
      { t: 8.20, x: T.wpConfirmBtn.cx, y: T.wpConfirmBtn.cy }
    ], lt);

    base.spot =
      evalSpot(ovVfButtonsRect, lt, 1.25, 2.95) ||
      evalSpot(T.compatBanner, lt, 8.50, 13.60) ||
      evalSpot(T.kdmSingleCard, lt, 14.00, dur - 0.35);
    return base;
  }

  // ---------------- SCENE 4: MULTI-KDM FOLDER PICKER (12.92s) ----------------
  if (sc.id === "multi_kdm") {
    const wp = [
      { t: 0.00, x: T.kdmSingleCard.cx, y: T.kdmSingleCard.cy },
      { t: 1.05, x: T.btnPickFolder.cx, y: T.btnPickFolder.cy },
      { t: 1.35, x: T.btnPickFolder.cx, y: T.btnPickFolder.cy },
      { t: 2.35, x: T.wpRow1.cx - 60, y: T.wpRow1.cy },
      { t: 2.95, x: T.wpRow1.cx - 60, y: T.wpRow1.cy },
      { t: 3.95, x: T.wpConfirmBtn.cx, y: T.wpConfirmBtn.cy },
      { t: 4.20, x: T.wpConfirmBtn.cx, y: T.wpConfirmBtn.cy },
      { t: 5.40, x: T.kdmRow1.cx, y: T.kdmRow1.cy },
      { t: 7.30, x: T.kdmRow1.cx, y: T.kdmRow1.cy },
      { t: 8.40, x: T.kdmRow3.cx, y: T.kdmRow3.cy },
      { t: 10.20, x: T.kdmRow3.cx, y: T.kdmRow3.cy },
      { t: 11.10, x: T.multiCompatBanner.cx, y: T.multiCompatBanner.cy },
      { t: dur, x: T.multiCompatBanner.cx, y: T.multiCompatBanner.cy }
    ];
    const p = evalPath(wp, lt);
    base.cx = p.x;
    base.cy = p.y;

    if (lt < 1.20) {
      base.stage = "simple_4way";
    } else if (lt < 4.10) {
      base.stage = "simple_4way";
      base.picker = { mode: "folder_multikdm", sel: lt >= 2.45 ? 1 : 0 };
    } else {
      base.stage = "simple_multikdm";
    }

    base.ripple = evalRipple([
      { t: 1.20, x: T.btnPickFolder.cx, y: T.btnPickFolder.cy },
      { t: 2.45, x: T.wpRow1.cx - 60, y: T.wpRow1.cy },
      { t: 4.05, x: T.wpConfirmBtn.cx, y: T.wpConfirmBtn.cy }
    ], lt);

    base.spot =
      evalSpot(T.btnPickFolder, lt, 0.35, 1.15) ||
      evalSpot(T.kdmRow1, lt, 4.70, 7.40) ||
      evalSpot(T.kdmRow3, lt, 7.75, 10.25) ||
      evalSpot(T.multiCompatBanner, lt, 10.45, dur - 0.30);
    return base;
  }

  // ---------------- SCENE 5: OV + 1. VF + 2. VF SELECTION & LIVE SPEED TEST (17.92s) ----------------
  if (sc.id === "speed_test") {
    const wp = [
      { t: 0.00, x: T.multiCompatBanner.cx, y: T.multiCompatBanner.cy },
      { t: 0.80, x: T.navDeep.cx, y: T.navDeep.cy },
      { t: 1.05, x: T.navDeep.cx, y: T.navDeep.cy },
      { t: 1.95, x: T.btnPickOvSlot.cx, y: T.btnPickOvSlot.cy },
      { t: 2.25, x: T.btnPickOvSlot.cx, y: T.btnPickOvSlot.cy },
      { t: 3.15, x: T.wpRow1.cx - 60, y: T.wpRow1.cy },
      { t: 4.35, x: T.wpRow2.cx - 60, y: T.wpRow2.cy },
      { t: 5.55, x: T.wpRow3.cx - 60, y: T.wpRow3.cy },
      { t: 6.75, x: T.wpConfirmBtn.cx, y: T.wpConfirmBtn.cy },
      { t: 7.05, x: T.wpConfirmBtn.cx, y: T.wpConfirmBtn.cy },
      { t: 8.10, x: T.deepSlotsCard.cx - 80, y: T.deepSlotsCard.cy },
      { t: 9.40, x: T.deepSlotsCard.cx - 80, y: T.deepSlotsCard.cy },
      { t: 10.20, x: T.btnSpeedTest.cx, y: T.btnSpeedTest.cy },
      { t: 10.55, x: T.btnSpeedTest.cx, y: T.btnSpeedTest.cy },
      { t: 11.80, x: T.speedDialog.cx + 170, y: T.speedDialog.cy + 10 },
      { t: 13.80, x: T.speedDialog.cx + 170, y: T.speedDialog.cy + 10 },
      { t: 14.90, x: T.speedDialog.cx - 80, y: T.speedDialog.cy - 15 },
      { t: dur - 0.90, x: T.speedDialog.cx - 80, y: T.speedDialog.cy - 15 },
      { t: dur - 0.20, x: T.btnStartFromModal.cx, y: T.btnStartFromModal.cy }
    ];
    const p = evalPath(wp, lt);
    base.cx = p.x;
    base.cy = p.y;

    if (lt < 0.85) {
      base.stage = "simple_multikdm";
    } else if (lt < 2.05) {
      base.stage = "deep_empty";
    } else if (lt < 6.90) {
      base.stage = "deep_empty";
      let sel = 0;
      if (lt >= 3.25) sel = 1;
      if (lt >= 4.45) sel = 2;
      if (lt >= 5.65) sel = 3;
      base.picker = { mode: "folder_ov_2vf", sel };
    } else if (lt < 10.35) {
      base.stage = "deep_selected";
    } else if (lt < 13.85) {
      const mProg = clamp01((lt - 10.35) / 3.50);
      const pct = Math.min(99, Math.max(5, Math.round(mProg * 100)));
      base.stage = "deep_speed_measuring";
      base.stageExtra = { pct };
    } else {
      base.stage = "deep_speed_modal";
    }

    base.ripple = evalRipple([
      { t: 0.85, x: T.navDeep.cx, y: T.navDeep.cy },
      { t: 2.05, x: T.btnPickOvSlot.cx, y: T.btnPickOvSlot.cy },
      { t: 3.25, x: T.wpRow1.cx - 60, y: T.wpRow1.cy },
      { t: 4.45, x: T.wpRow2.cx - 60, y: T.wpRow2.cy },
      { t: 5.65, x: T.wpRow3.cx - 60, y: T.wpRow3.cy },
      { t: 6.85, x: T.wpConfirmBtn.cx, y: T.wpConfirmBtn.cy },
      { t: 10.35, x: T.btnSpeedTest.cx, y: T.btnSpeedTest.cy }
    ], lt);

    base.spot =
      evalSpot(T.btnPickOvSlot, lt, 1.15, 2.00) ||
      evalSpot(T.deepSlotsCard, lt, 7.10, 9.55) ||
      evalSpot(T.btnSpeedTest, lt, 9.65, 10.30) ||
      evalSpot(T.speedDialog, lt, 13.95, dur - 0.25);
    return base;
  }

  // ---------------- SCENE 6: SINGLE-PASS OV + 2 VF DEEP VALIDATION & PKL SHA-1 (21.21s) ----------------
  if (sc.id === "deep_sha1") {
    const wp = [
      { t: 0.00, x: T.btnStartFromModal.cx, y: T.btnStartFromModal.cy },
      { t: 1.00, x: T.btnStartFromModal.cx, y: T.btnStartFromModal.cy },
      { t: 2.60, x: T.kpiStrip.cx, y: T.kpiStrip.cy + 10 },
      { t: 13.50, x: T.kpiStrip.cx, y: T.kpiStrip.cy + 10 },
      { t: 14.90, x: T.chkSha1.cx - 40, y: T.chkSha1.cy },
      { t: dur, x: T.chkSha1.cx - 40, y: T.chkSha1.cy }
    ];
    const p = evalPath(wp, lt);
    base.cx = p.x;
    base.cy = p.y;

    if (lt < 0.85) {
      base.stage = "deep_speed_modal";
    } else if (lt < 7.40) {
      const prog = clamp01((lt - 0.85) / 6.55);
      const pct = Math.min(99, Math.max(4, Math.round(prog * 100)));
      let label = "ASSETMAP ve VOLINDEX okunuyor (Ana OV + 1. VF + 2. VF)...";
      if (pct >= 24 && pct < 48) label = "6 imzalı CPL/PKL için SMPTE ST 430-2 X.509 zinciri doğrulanıyor...";
      else if (pct >= 48 && pct < 72) label = "OV ↔ 1. VF ve 2. VF makara bağlantıları ve MXF KLV başlıkları denetleniyor...";
      else if (pct >= 72) label = `Tek geçişli PKL SHA-1 taraması — ortak OV MXF'leri tek kez okunuyor (%${pct} · 342.8 MB/s)...`;
      base.stage = "deep_scanning";
      base.stageExtra = { pct, label };
    } else if (lt >= 16.40 && lt < 19.30) {
      base.stage = "deep_done";
      base.stageExtra = { sha1: false };
    } else {
      base.stage = "deep_done";
      base.stageExtra = { sha1: true };
    }

    base.ripple = evalRipple([
      { t: 0.85, x: T.btnStartFromModal.cx, y: T.btnStartFromModal.cy },
      { t: 16.40, x: T.chkSha1.cx - 40, y: T.chkSha1.cy },
      { t: 19.30, x: T.chkSha1.cx - 40, y: T.chkSha1.cy }
    ], lt);

    base.spot =
      evalSpot(T.kpiStrip, lt, 7.55, 13.70) ||
      evalSpot(T.chkSha1, lt, 14.30, dur - 0.35);
    return base;
  }

  // ---------------- SCENE 7: DISKLESS 4-LANGUAGE LIVE A4 REPORT (14.75s) ----------------
  if (sc.id === "live_report") {
    const wp = [
      { t: 0.00, x: T.chkSha1.cx - 40, y: T.chkSha1.cy },
      { t: 0.90, x: T.navReport.cx, y: T.navReport.cy },
      { t: 1.20, x: T.navReport.cx, y: T.navReport.cy },
      { t: 2.50, x: T.a4Preview.cx, y: T.a4Preview.cy - 30 },
      { t: 4.10, x: T.a4Preview.cx, y: T.a4Preview.cy - 30 },
      { t: 5.05, x: T.selReportLang.cx, y: T.selReportLang.cy },
      { t: 10.90, x: T.selReportLang.cx, y: T.selReportLang.cy },
      { t: 11.95, x: T.btnReportExport.cx, y: T.btnReportExport.cy },
      { t: dur, x: T.btnReportExport.cx, y: T.btnReportExport.cy }
    ];
    const p = evalPath(wp, lt);
    base.cx = p.x;
    base.cy = p.y;

    if (lt < 0.95) {
      base.stage = "deep_done";
      base.stageExtra = { sha1: true };
    } else if (lt < 5.65) {
      base.stage = "report_tr";
    } else if (lt < 7.35) {
      base.stage = "report_en";
    } else if (lt < 9.05) {
      base.stage = "report_de";
    } else if (lt < 10.75) {
      base.stage = "report_es";
    } else if (lt < 12.15) {
      base.stage = "report_tr";
    } else {
      base.stage = "report_exported";
    }

    base.ripple = evalRipple([
      { t: 0.95, x: T.navReport.cx, y: T.navReport.cy },
      { t: 5.65, x: T.selReportLang.cx, y: T.selReportLang.cy },
      { t: 7.35, x: T.selReportLang.cx, y: T.selReportLang.cy },
      { t: 9.05, x: T.selReportLang.cx, y: T.selReportLang.cy },
      { t: 10.75, x: T.selReportLang.cx, y: T.selReportLang.cy },
      { t: 12.15, x: T.btnReportExport.cx, y: T.btnReportExport.cy }
    ], lt);

    base.spot =
      evalSpot(T.selReportLang, lt, 4.75, 11.10) ||
      evalSpot(T.btnReportExport, lt, 11.40, dur - 0.30);
    return base;
  }

  // ---------------- SCENE 8: CLEAR SCREEN (PRESERVING SAVED HALLS) & OUTRO (16.75s) ----------------
  const outroStart = 9.20;
  const wp = [
    { t: 0.00, x: T.btnReportExport.cx, y: T.btnReportExport.cy },
    { t: 2.00, x: T.btnResetAll.cx, y: T.btnResetAll.cy },
    { t: 2.45, x: T.btnResetAll.cx, y: T.btnResetAll.cy },
    { t: 4.10, x: T.navHalls.cx + 40, y: T.navHalls.cy },
    { t: 7.30, x: T.dropzone.cx, y: T.dropzone.cy }
  ];
  const p = evalPath(wp, lt);
  base.cx = p.x;
  base.cy = p.y;
  base.stage = lt < 2.20 ? "report_exported" : "reset_done";
  base.ripple = evalRipple([{ t: 2.20, x: T.btnResetAll.cx, y: T.btnResetAll.cy }], lt);
  base.spot =
    evalSpot(T.btnResetAll, lt, 1.25, 2.18) ||
    evalSpot(T.navHalls, lt, 3.60, 7.10);

  if (lt >= outroStart) {
    const k = easeInOutCubic((lt - outroStart) / 0.75);
    base.outroAlpha = round2(k);
    base.captionAlpha = round2(1 - k);
    base.cursorAlpha = round2(1 - k);
  }
  return base;
}

// ---------------- HTTP SERVER & HEADLESS CHROME CDP ----------------
const MIME = {
  ".html": "text/html; charset=utf-8",
  ".css": "text/css; charset=utf-8",
  ".js": "application/javascript; charset=utf-8",
  ".svg": "image/svg+xml",
  ".png": "image/png"
};

function startServer() {
  const studioHtml = buildStudioHtml();
  return new Promise(resolve => {
    const srv = http.createServer((req, res) => {
      const u = new URL(req.url, "http://127.0.0.1");
      if (u.pathname === "/__studio") {
        res.writeHead(200, { "Content-Type": "text/html; charset=utf-8" });
        res.end(studioHtml);
        return;
      }
      const safeRel = path.normalize(u.pathname).replace(/^(\.\.[/\\])+/, "");
      const fp = path.join(uiDir, safeRel);
      if (fs.existsSync(fp) && fs.statSync(fp).isFile()) {
        res.writeHead(200, { "Content-Type": MIME[path.extname(fp)] || "application/octet-stream" });
        res.end(fs.readFileSync(fp));
      } else {
        res.writeHead(404);
        res.end("Not found");
      }
    });
    srv.listen(0, "127.0.0.1", () => resolve({ srv, port: srv.address().port }));
  });
}

function findBrowserExe() {
  const candidates = [
    "/usr/bin/google-chrome",
    "/usr/bin/google-chrome-stable",
    "/usr/bin/chromium",
    "/usr/bin/chromium-browser",
    "C:\\Program Files\\Google\\Chrome\\Application\\chrome.exe",
    "C:\\Program Files (x86)\\Microsoft\\Edge\\Application\\msedge.exe"
  ];
  for (const c of candidates) {
    if (fs.existsSync(c)) return c;
  }
  throw new Error("No Chrome/Chromium binary found");
}

async function waitForJson(url, timeoutMs = 15000) {
  const t0 = Date.now();
  while (Date.now() - t0 < timeoutMs) {
    try {
      const r = await fetch(url);
      if (r.ok) return await r.json();
    } catch (_) {}
    await new Promise(r => setTimeout(r, 120));
  }
  throw new Error("Timed out waiting for CDP: " + url);
}

class CdpSession {
  constructor(wsUrl) {
    this.ws = new WebSocket(wsUrl);
    this.seq = 0;
    this.pending = new Map();
  }
  async connect() {
    await new Promise((resolve, reject) => {
      this.ws.addEventListener("open", resolve, { once: true });
      this.ws.addEventListener("error", reject, { once: true });
    });
    this.ws.addEventListener("message", ev => {
      const msg = JSON.parse(String(ev.data));
      if (msg.id && this.pending.has(msg.id)) {
        const { resolve, reject } = this.pending.get(msg.id);
        this.pending.delete(msg.id);
        if (msg.error) reject(new Error(msg.error.message));
        else resolve(msg.result);
      }
    });
  }
  send(method, params = {}) {
    const id = ++this.seq;
    this.ws.send(JSON.stringify({ id, method, params }));
    return new Promise((resolve, reject) => this.pending.set(id, { resolve, reject }));
  }
  close() {
    this.ws.close();
  }
}

async function main() {
  const { srv, port } = await startServer();
  const browserExe = findBrowserExe();
  const userDataDir = path.join(workDir, "chrome-profile");
  fs.rmSync(userDataDir, { recursive: true, force: true });
  fs.mkdirSync(userDataDir, { recursive: true });

  const cdpPort = 9335;
  const proc = spawn(browserExe, [
    "--headless=new",
    "--no-sandbox",
    "--disable-dev-shm-usage",
    `--remote-debugging-port=${cdpPort}`,
    `--user-data-dir=${userDataDir}`,
    "--no-first-run",
    "--no-default-browser-check",
    "--disable-gpu",
    "--hide-scrollbars",
    "--force-device-scale-factor=1",
    "--window-size=1920,1080",
    "about:blank"
  ], { stdio: "ignore" });

  try {
    const targets = await waitForJson(`http://127.0.0.1:${cdpPort}/json/list`);
    const pageTarget = targets.find(t => t.type === "page");
    const cdp = new CdpSession(pageTarget.webSocketDebuggerUrl);
    await cdp.connect();
    await cdp.send("Page.enable");
    await cdp.send("Runtime.enable");
    await cdp.send("Emulation.setDeviceMetricsOverride", {
      width: 1920,
      height: 1080,
      deviceScaleFactor: 1,
      mobile: false
    });

    await cdp.send("Page.navigate", { url: `http://127.0.0.1:${port}/__studio` });
    for (let i = 0; i < 50; i++) {
      const ev = await cdp.send("Runtime.evaluate", {
        expression: "window.__TUT_READY === true",
        returnByValue: true
      });
      if (ev?.result?.value === true) break;
      await new Promise(r => setTimeout(r, 100));
    }
    await new Promise(r => setTimeout(r, 250));

    const meas = await cdp.send("Runtime.evaluate", {
      expression: "window.__measureAllTargets()",
      returnByValue: true
    });
    const T = meas.result.value;
    console.log("[UI] Measured target coordinates:", Object.keys(T).length, "controls");

    // Save high-resolution 1920x1080 video poster PNG (Scene 3 post-selection 4-way OV+VF+KDM+Salon2 match state)
    const posterState = buildSceneState(timeline.scenes[2], 11.20, T);
    await cdp.send("Runtime.evaluate", {
      expression: `window.__applyFrame(${JSON.stringify(posterState)})`,
      returnByValue: true
    });
    const posterShot = await cdp.send("Page.captureScreenshot", {
      format: "png",
      clip: { x: 0, y: 0, width: 1920, height: 1080, scale: 1 }
    });
    const posterPath = path.join(workDir, "baksi-poster.png");
    fs.writeFileSync(posterPath, Buffer.from(posterShot.data, "base64"));
    console.log(`[POSTER] Wrote ${posterPath}`);

    // Render all frames at 24 fps
    const totalFrames = timeline.totalFrames;
    const fps = timeline.fps;
    let prevKey = "";
    let prevFramePath = "";
    let uniqueCaptures = 0;
    let linkedFrames = 0;
    const t0 = Date.now();

    for (const sc of timeline.scenes) {
      for (let f = sc.startFrame; f < sc.endFrame; f++) {
        const lt = (f - sc.startFrame) / fps;
        const st = buildSceneState(sc, lt, T);
        const stateKey = JSON.stringify(st);
        const framePath = path.join(framesDir, `frame_${String(f).padStart(5, "0")}.jpg`);

        if (stateKey === prevKey && prevFramePath) {
          fs.linkSync(prevFramePath, framePath);
          linkedFrames++;
        } else {
          await cdp.send("Runtime.evaluate", {
            expression: `window.__applyFrame(${stateKey})`,
            returnByValue: true
          });
          const shot = await cdp.send("Page.captureScreenshot", {
            format: "jpeg",
            quality: 94,
            clip: { x: 0, y: 0, width: 1920, height: 1080, scale: 1 }
          });
          fs.writeFileSync(framePath, Buffer.from(shot.data, "base64"));
          prevKey = stateKey;
          prevFramePath = framePath;
          uniqueCaptures++;
        }
      }
      console.log(
        `[SCENE ${sc.index + 1}/${timeline.scenes.length}] ${sc.id} rendered (${sc.frameCount} frames, unique so far: ${uniqueCaptures})`
      );
    }

    const elapsed = ((Date.now() - t0) / 1000).toFixed(1);
    console.log(
      `[DONE] Total frames: ${totalFrames} (${uniqueCaptures} captured + ${linkedFrames} linked) in ${elapsed}s`
    );
    cdp.close();
  } finally {
    proc.kill();
    srv.close();
  }
}

main().catch(err => {
  console.error(err);
  process.exit(1);
});
