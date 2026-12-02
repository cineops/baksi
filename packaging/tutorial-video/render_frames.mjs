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

// ---------------- MOCK PAYLOADS FOR ALL TUTORIAL STAGES ----------------
function buildPayloads() {
  const cplItem = {
    fileName: "CPL_ANATOLIA_FTR-1_S_TR-EN_51_2K_20261128_SMPTE_OV.xml",
    cplId: "4f92a8c0-71e4-4b29-9c12-08a41d77b901",
    contentTitle: "ANATOLIA_FTR-1_S_TR-EN_51_2K_20261128_SMPTE_OV",
    contentKind: "feature",
    standard: "SMPTE",
    frameRateText: "24 fps",
    resolutionText: "2K Scope (2048×858)",
    soundText: "5.1 Surround (6ch)",
    durationText: "02:14:18",
    reelCount: 6,
    encrypted: true,
    signed: true
  };

  const mbDolby = {
    manufacturer: "Dolby / Doremi",
    modelLabel: "IMS3000",
    serialDisplay: "332183-01",
    deviceDnQualifier: "hT8kP2vN9qR4xW7mL1zB5cF0yJ6=",
    issuerDnQualifier: "DolbyRootCA-DCI-G2-88A1F4="
  };

  const simpleEmpty = {
    totalSummaryText: "0 dosya",
    bottomStatusText: "Dosya veya klasör sürükleyerek incelemeye başlayın",
    files: [],
    cpls: [],
    kdms: [],
    pems: []
  };

  const simple3Way = {
    totalSummaryText: "3 dosya  ·  1 CPL  ·  1 KDM  ·  1 PEM",
    bottomStatusText: "✓ 3'lü uyumluluk doğrulandı (CPL + KDM + MediaBlock .PEM)",
    files: [
      { kind: "CPL", fileName: cplItem.fileName, filePath: "D:\\DCP\\CPL.xml", metaSummary: "SMPTE · 2K Scope · 24 fps · 02:14:18", statusText: "Geçerli" },
      { kind: "KDM", fileName: "KDM_ANATOLIA_FTR-1_IMS3000_332183-01.xml", filePath: "D:\\KDM\\KDM.xml", metaSummary: "Dolby IMS3000 (332183-01) · 01.12.2026 – 15.12.2026", statusText: "Geçerli" },
      { kind: "PEM", fileName: "Dolby_IMS3000_332183-01_chain.pem", filePath: "D:\\PEM\\IMS.pem", metaSummary: "Dolby / Doremi · IMS3000 · S/N: 332183-01", statusText: "Geçerli" }
    ],
    compatibility: {
      visible: true,
      level: "ok",
      headline: "3'lü Uyumluluk Doğrulandı: CPL, KDM ve MediaBlock .PEM Sertifikası Tam Uyumlu",
      cplKdmState: "ok",
      cplKdmPillText: "✓  CPL ↔ KDM UUID ve Anahtarlar Eşleşti",
      kdmPemState: "ok",
      kdmPemPillText: "✓  KDM ↔ PEM Cihaz dnQualifier Eşleşti"
    },
    cpls: [cplItem],
    kdms: [{
      fileName: "KDM_ANATOLIA_FTR-1_IMS3000_332183-01.xml",
      targetCplId: cplItem.cplId,
      validityState: "active",
      validityBadgeText: "GEÇERLİ · 14 gün kaldı",
      windowCompactText: "01.12.2026 00:00  →  15.12.2026 23:59",
      cplMatchState: "matched",
      pemMatchState: "matched",
      mediablock: mbDolby
    }],
    pems: [{
      fileName: "Dolby_IMS3000_332183-01_chain.pem",
      validityState: "valid",
      validityBadgeText: "GEÇERLİ X.509 ZİNCİRİ",
      mediablock: mbDolby
    }]
  };

  const simpleMultiKdm = {
    totalSummaryText: "6 dosya  ·  1 CPL  ·  4 KDM  ·  1 PEM",
    bottomStatusText: "⚠ 4 KDM incelendi: 1 tam eşleşme (CPL+PEM), 2 diğer salon CPL uyumlu, 1 uyumsuz",
    files: [
      { kind: "CPL", fileName: cplItem.fileName, filePath: "D:\\DCP\\CPL.xml", metaSummary: "SMPTE · 2K Scope · 24 fps · 02:14:18", statusText: "Geçerli" },
      { kind: "KDM", fileName: "KDM_Salon01_Dolby_IMS3000_332183-01.xml", filePath: "D:\\KDM\\S1.xml", metaSummary: "Salon 1 · Dolby IMS3000 (332183-01)", statusText: "Tam Uyumlu" },
      { kind: "KDM", fileName: "KDM_Salon02_Sony_XCT-M10_2400007.xml", filePath: "D:\\KDM\\S2.xml", metaSummary: "Salon 2 · Sony XCT-M10 (2400007)", statusText: "CPL Uyumlu" },
      { kind: "KDM", fileName: "KDM_Salon03_Barco_Alchemy_884120.xml", filePath: "D:\\KDM\\S3.xml", metaSummary: "Salon 3 · Barco Alchemy (884120)", statusText: "CPL Uyumlu" },
      { kind: "KDM", fileName: "KDM_Salon04_GDC_SR1000_YANLIS_CPL.xml", filePath: "D:\\KDM\\S4.xml", metaSummary: "Salon 4 · GDC SR-1000 (512098)", statusText: "CPL Uyumsuz" },
      { kind: "PEM", fileName: "Dolby_IMS3000_332183-01_chain.pem", filePath: "D:\\PEM\\IMS.pem", metaSummary: "Dolby / Doremi · IMS3000 · S/N: 332183-01", statusText: "Geçerli" }
    ],
    compatibility: {
      visible: true,
      level: "warn",
      headline: "Çoklu KDM Analizi: Salon 1 (332183-01) Tam Uyumlu · 1 Anahtar Farklı CPL'e Ait",
      cplKdmState: "warn",
      cplKdmPillText: "⚠  3 / 4 KDM Bu Film (CPL) İle Eşleşti",
      kdmPemState: "ok",
      kdmPemPillText: "✓  Salon 1 (IMS3000 · 332183-01) .PEM Doğrulandı"
    },
    cpls: [cplItem],
    kdms: [
      {
        fileName: "KDM_Salon01_Dolby_IMS3000_332183-01.xml",
        targetCplId: cplItem.cplId,
        validityState: "active",
        validityBadgeText: "GEÇERLİ",
        windowCompactText: "01.12.2026 00:00  →  15.12.2026 23:59",
        cplMatchState: "matched",
        pemMatchState: "matched",
        mediablock: mbDolby
      },
      {
        fileName: "KDM_Salon02_Sony_XCT-M10_2400007.xml",
        targetCplId: cplItem.cplId,
        validityState: "active",
        validityBadgeText: "GEÇERLİ",
        windowCompactText: "01.12.2026 00:00  →  15.12.2026 23:59",
        cplMatchState: "matched",
        pemMatchState: "unmatched",
        mediablock: { manufacturer: "Sony", modelLabel: "XCT-M10", serialDisplay: "2400007", deviceDnQualifier: "sNy9X2mK4vR7qW1pZ8cT3bH6nF0=" }
      },
      {
        fileName: "KDM_Salon03_Barco_Alchemy_884120.xml",
        targetCplId: cplItem.cplId,
        validityState: "active",
        validityBadgeText: "GEÇERLİ",
        windowCompactText: "01.12.2026 00:00  →  15.12.2026 23:59",
        cplMatchState: "matched",
        pemMatchState: "unmatched",
        mediablock: { manufacturer: "Barco", modelLabel: "ICMP / Alchemy", serialDisplay: "884120", deviceDnQualifier: "bRc4L8pM2xV9kN1wQ6zT5yJ3dC7=" }
      },
      {
        fileName: "KDM_Salon04_GDC_SR1000_YANLIS_CPL.xml",
        targetCplId: "99999999-dead-beef-0000-111122223333",
        validityState: "expired",
        validityBadgeText: "UYUMSUZ",
        windowCompactText: "Farklı CPL UUID (TRL fragman anahtarı)",
        cplMatchState: "mismatch",
        pemMatchState: "mismatch",
        mediablock: { manufacturer: "GDC", modelLabel: "SR-1000 IMB", serialDisplay: "512098", deviceDnQualifier: "gDc7Q1nB5mW8xP2rK4vL9zF3tH0=" }
      }
    ],
    pems: simple3Way.pems
  };

  const speed = {
    ok: true,
    folderName: "ANATOLIA_FTR-1_S_TR-EN_51_2K_20261128_SMPTE_OV",
    totalPackageHuman: "164.2 GB",
    fileCount: 11,
    readSpeedMBps: "342.8",
    isSlowBottleneck: false,
    connectionHint: "USB 3.2 Gen 1 / Yüksek Hızlı SSD — Sinema aktarımı için ideal hız",
    estimatedFullText: "~8 dk 10 sn",
    estimatedRangeText: "7 – 9 dakika",
    fastModeRangeText: "2 – 4 saniye",
    sampleFileName: "ANATOLIA_r1_pic.mxf"
  };

  const deepResult = {
    ok: true,
    valid: true,
    standard: "SMPTE",
    packageType: "OV",
    folderName: "ANATOLIA_FTR-1_S_TR-EN_51_2K_20261128_SMPTE_OV",
    totalSizeHuman: "164.2 GB",
    fileCount: "11",
    totalChecks: 12,
    passedCount: 12,
    warningCount: 0,
    errorCount: 0,
    hashVerified: true,
    averageSpeedMBps: "342.8",
    durationSeconds: "490.4",
    cpls: [cplItem],
    kdmInfo: simple3Way.kdms[0],
    issues: [],
    passedChecks: [
      { code: "SMPTE-01", title: "SMPTE ST 429-9 ASSETMAP ve VOLINDEX", description: "XML şeması, dosya yolları ve bölüm indeksleri doğrulandı.", asset: "ASSETMAP.xml" },
      { code: "SMPTE-02", title: "SMPTE ST 429-8 PKL Varlık ve Boyut Kontrolü", description: "Paketteki 11 dosyanın tamamı diskte mevcut ve bayt boyutları birebir eşleşiyor.", asset: "PKL_4f92a8c0.xml" },
      { code: "SMPTE-03", title: "SMPTE ST 430-2 Dijital XML İmzaları", description: "RSA-SHA256 XML-DSig imzası ve 3 katmanlı DCI X.509 sertifika zinciri geçerli.", asset: "CPL_4f92a8c0.xml" },
      { code: "SMPTE-04", title: "SMPTE ST 377-1 MXF KLV Başlık Denetimi", description: "JPEG 2000 2K Scope 24fps ve 24-bit 48kHz PCM Partition Pack başlıkları doğrulandı.", asset: "ANATOLIA_r1_pic.mxf" },
      { code: "SMPTE-05", title: "PKL SHA-1 Kriptografik Özet Taraması", description: "11 / 11 varlık 342.8 MB/s hızla sıfır bozulma ile doğrulandı.", asset: "Tüm MXF ve XML Dosyaları" }
    ],
    assets: [
      { ok: true, kind: "PICTURE", fileName: "ANATOLIA_r1_pic.mxf", sizeHuman: "28.4 GB", details: "JPEG 2000 · 2048×858 · 24 fps", hashStatus: "SHA-1 OK", id: "91a4b210-1122-4c33-8899-aa0011223344" },
      { ok: true, kind: "SOUND", fileName: "ANATOLIA_r1_snd.mxf", sizeHuman: "3.9 GB", details: "PCM 24-bit · 48 kHz · 6ch (5.1)", hashStatus: "SHA-1 OK", id: "91a4b210-5566-4c33-8899-bb0011223344" }
    ]
  };

  function makeRptHtml(isEn) {
    const hdr = isEn ? "DCP TECHNICAL VALIDATION REPORT" : "DCP TEKNİK DOĞRULAMA RAPORU";
    const title = isEn ? "ANATOLIA — 332183-01 Technical Check" : "ANATOLIA — 332183-01 Teknik Kontrol";
    const badge = isEn ? "✓ VALID & COMPATIBLE" : "✓ GEÇERLİ VE UYUMLU";
    const s1 = isEn ? "01   Package & CPL Technical Summary" : "01   Paket ve CPL Teknik Özeti";
    const c1 = isEn ? ["PICTURE / RATE", "2K Scope (2048×858) · 24 fps"] : ["GÖRÜNTÜ / KARE", "2K Scope (2048×858) · 24 fps"];
    const c2 = isEn ? ["SOUND / DURATION", "5.1 Surround (6ch) · 02:14:18"] : ["SES / SÜRE", "5.1 Surround (6ch) · 02:14:18"];
    const c3 = isEn ? ["PKL SHA-1 HASH", "11/11 Verified"] : ["PKL SHA-1 HASH", "11/11 Doğrulandı"];
    const c4 = isEn ? ["ENCRYPTION", "Encrypted (KDM)"] : ["ŞİFRELEME", "Şifreli (KDM Gerekli)"];
    const s2 = isEn ? "02   CPL ↔ KDM ↔ PEM Compatibility & Certificates" : "02   CPL ↔ KDM ↔ PEM Uyumluluk ve Sertifika Bilgileri";
    const s3 = isEn ? "03   Detailed DCP Inspection Findings  (12 Checks · 0 Errors · 0 Warnings)" : "03   Ayrıntılı Denetim Bulguları  (12 Kontrol · 0 Hata · 0 Uyarı)";
    const okLine = isEn
      ? "✓ All SMPTE/Interop structural, MXF wrapper, XML-DSig, and PKL SHA-1 checks passed with zero issues."
      : "✓ Tüm SMPTE/Interop yapısal, MXF başlık, XML-DSig ve PKL SHA-1 bütünlük kontrolleri sıfır hata/uyarı ile geçti.";
    const ftr = isEn ? "Generated by CINEOPS · BAKSI v1.1 DCP Analyzer." : "CINEOPS · BAKSI v1.1 DCP Analiz Aracı ile oluşturulmuştur.";

    return `
      <div class='a4-sheet'>
        <div class='a4-top'>
          <div class='a4-brand'>
            <span class='a4-logo-pill'><img src='${logoDataUri}' alt='CINEOPS'/></span>
            <span class='a4-ver'>BAKSI v1.1</span>
          </div>
          <div class='a4-meta'>${hdr}  ·  02.12.2026 14:30</div>
        </div>
        <div class='a4-hr'></div>
        <div class='a4-title-row'>
          <div>
            <div class='a4-h1'>${title}</div>
            <div class='a4-sub'>${cplItem.contentTitle}  ·  164.2 GB  ·  SMPTE OV</div>
          </div>
          <span class='a4-status rpt-badge-ok'>${badge}</span>
        </div>
        <div class='a4-sec-title'>${s1}</div>
        <div class='a4-grid4'>
          <div class='a4-cell'><div class='a4-cell-k'>${c1[0]}</div><div class='a4-cell-v'>${c1[1]}</div></div>
          <div class='a4-cell'><div class='a4-cell-k'>${c2[0]}</div><div class='a4-cell-v'>${c2[1]}</div></div>
          <div class='a4-cell'><div class='a4-cell-k'>${c3[0]}</div><div class='a4-cell-v'>${c3[1]}</div></div>
          <div class='a4-cell'><div class='a4-cell-k'>${c4[0]}</div><div class='a4-cell-v'>${c4[1]}</div></div>
        </div>
        <div class='a4-sec-title'>${s2}</div>
        <div class='a4-box-ok'>
          <div class='a4-kv-row'><span class='a4-k'>KDM:</span><span class='a4-v'>Dolby / Doremi · IMS3000 (332183-01) · dnQ: ${mbDolby.deviceDnQualifier}</span></div>
          <div class='a4-kv-row'><span class='a4-k'>CPL UUID:</span><span class='a4-v'>01.12.2026 00:00 → 15.12.2026 23:59  |  ✓ ${cplItem.cplId}</span></div>
          <div class='a4-kv-row'><span class='a4-k'>PEM:</span><span class='a4-v'>Dolby / Doremi · IMS3000 · MediaBlock: 332183-01 · dnQ: ${mbDolby.deviceDnQualifier}</span></div>
        </div>
        <div class='a4-sec-title'>${s3}</div>
        <div class='a4-box-ok'><div class='a4-ok-line'>${okLine}</div></div>
        <div class='a4-footer'>
          <span>${ftr}</span>
          <a class='a4-link' href='https://www.cineops.com.tr'>www.cineops.com.tr</a>
        </div>
      </div>`;
  }

  return {
    simpleEmpty,
    simple3Way,
    simpleMultiKdm,
    speed,
    deepResult,
    reportTr: { suggestedTitle: "ANATOLIA — 332183-01 Teknik Kontrol", htmlPreview: makeRptHtml(false) },
    reportEn: { suggestedTitle: "ANATOLIA — 332183-01 Technical Check", htmlPreview: makeRptHtml(true) }
  };
}

function buildStudioHtml() {
  const payloads = buildPayloads();

  const studioHead = `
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
      /* Ensure modal backdrop sits neatly over app-shell */
      .modal-backdrop {
        z-index: 30 !important;
      }
      .toast {
        z-index: 40 !important;
        bottom: 138px !important;
      }

      /* Lower-third cinema caption bar */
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

      /* Floating file drag ghost card */
      #tutDragGhost {
        position: fixed;
        pointer-events: none;
        z-index: 75;
        background: rgba(17, 19, 28, 0.95);
        border: 1.5px solid rgba(255, 77, 42, 0.65);
        border-radius: 12px;
        padding: 12px 16px;
        color: #ffffff;
        box-shadow: 0 20px 48px rgba(0, 0, 0, 0.55);
        display: flex;
        flex-direction: column;
        gap: 6px;
        opacity: 0;
        min-width: 280px;
      }
      .dg-head {
        font-size: 12px;
        font-weight: 800;
        letter-spacing: 1px;
        color: #ff6242;
        text-transform: uppercase;
      }
      .dg-item {
        font-size: 13px;
        font-weight: 600;
        color: #e6ebf5;
        display: flex;
        align-items: center;
        gap: 8px;
      }
      .dg-tag {
        font-size: 10.5px;
        font-weight: 800;
        padding: 2px 6px;
        border-radius: 4px;
        background: rgba(255, 255, 255, 0.12);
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
        max-width: 820px;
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
    <div id="tutCaptionBar">
      <div id="tutStepPill"><span id="tutStepDot"></span><span id="tutStepNum">ADIM 01 / 07</span></div>
      <div class="tut-cap-texts">
        <div id="tutCapTitle">CINEOPS · BAKSI v1.1</div>
        <div id="tutCapSub">%100 çevrimdışı DCP, CPL, KDM ve .PEM doğrulama aracı</div>
      </div>
    </div>

    <div id="tutSpotlight"></div>

    <div id="tutDragGhost">
      <div class="dg-head">3 Dosya Sürükleniyor</div>
      <div class="dg-item"><span class="dg-tag">CPL</span> CPL_ANATOLIA_FTR-1_2K.xml</div>
      <div class="dg-item"><span class="dg-tag">KDM</span> KDM_IMS3000_332183-01.xml</div>
      <div class="dg-item"><span class="dg-tag">PEM</span> Dolby_IMS3000_332183-01.pem</div>
    </div>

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
        <span class="slate-ver">KULLANIM REHBERİ</span>
      </div>
      <div class="slate-desc">Sinema Makinistleri ve Teknik Ekipler İçin Ücretsiz, %100 Çevrimdışı DCP · CPL · KDM · .PEM Doğrulama Aracı</div>
      <div class="slate-badges">
        <span class="slate-pill">3'lü CPL + KDM + .PEM Eşleşme</span>
        <span class="slate-pill">Ortam Hız Testi</span>
        <span class="slate-pill">SMPTE &amp; PKL SHA-1 Denetimi</span>
        <span class="slate-pill">Canlı A4 PDF / TXT Rapor</span>
      </div>
    </div>

    <div class="tut-slate" id="tutOutroSlate">
      <div class="slate-icon-box">${reelOnlySvg}</div>
      <div class="slate-logo"><img src="${logoDataUri}" alt="CINEOPS" /></div>
      <div class="slate-title-row">
        <span class="slate-baksi">BAKSI</span>
        <span class="slate-ver">v1.1.0 · AÇIK KAYNAK</span>
      </div>
      <div class="slate-desc">Ücretsiz, %100 Çevrimdışı ve Veri Toplamayan Dijital Sinema Kontrol Aracı</div>
      <div class="slate-badges">
        <span class="slate-pill">Dolby / Doremi</span>
        <span class="slate-pill">Sony XCT</span>
        <span class="slate-pill">Barco Alchemy</span>
        <span class="slate-pill">GDC</span>
        <span class="slate-pill">Christie</span>
        <span class="slate-pill">Qube &amp; NEC</span>
      </div>
      <div class="slate-links">www.cineops.com.tr &nbsp;·&nbsp; github.com/cineops/baksi</div>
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

      window.__measureAllTargets = function() {
        const T = {};
        // 1. Clean simple tab
        document.querySelector('[data-tab="simple"]').click();
        window.__emitHost("simple_result", window.__P.simpleEmpty);
        T.langSwitcher = rectOf("#langSwitcher");
        T.navSimple = rectOf('[data-tab="simple"]');
        T.navDeep = rectOf('[data-tab="deep"]');
        T.navReport = rectOf('[data-tab="report"]');
        T.dropzone = rectOf("#simpleDropzone");
        T.btnPickFolder = rectOf("#btnSimplePickFolder");

        // 2. Simple 3-way result
        window.__emitHost("simple_result", window.__P.simple3Way);
        T.compatBanner = rectOf(".compat-banner");
        T.cplPill = rectOf(".compat-pill:nth-child(1)");
        T.pemPill = rectOf(".compat-pill:nth-child(2)");
        const cards = document.querySelectorAll("#simpleResultsPane .detail-card");
        T.pemCard = rectOf(cards[cards.length - 1]);

        // 3. Multi-KDM result
        window.__emitHost("simple_result", window.__P.simpleMultiKdm);
        T.kdmListCard = rectOf(".kdm-scroll-card");
        T.kdmRow1 = rectOf(".kdm-row-card:nth-child(1)");
        T.kdmRow4 = rectOf(".kdm-row-card:nth-child(4)");

        // 4. Deep tab + Speed Modal
        document.querySelector('[data-tab="deep"]').click();
        T.btnSpeedTest = rectOf("#btnDeepSpeedTest");
        T.btnDeepStart = rectOf("#btnDeepStart");
        T.chkSha1 = rectOf("#tab-deep .chk-wrap");
        T.kpiStrip = rectOf(".kpi-strip");

        document.getElementById("speedModal").classList.remove("hidden");
        window.__emitHost("speed_test_result", window.__P.speed);
        T.speedDialog = rectOf("#speedModal .modal-dialog");
        T.btnStartFromModal = rectOf("#btnStartFromSpeedModal");
        document.getElementById("speedModal").classList.add("hidden");

        // 5. Report tab
        document.querySelector('[data-tab="report"]').click();
        window.__emitHost("report_preview_result", window.__P.reportTr);
        T.a4Preview = rectOf(".report-preview-frame");
        T.selReportLang = rectOf("#selReportLang");
        T.btnReportExport = rectOf("#btnReportExport");
        T.btnResetAll = rectOf("#btnResetAll");

        // Restore clean initial state
        document.querySelector('[data-tab="simple"]').click();
        window.__emitHost("simple_result", window.__P.simpleEmpty);
        window.__emitHost("deep_cleared", {});
        return T;
      };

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
          case "simple_empty":
            document.querySelector('[data-tab="simple"]').click();
            window.__emitHost("simple_result", window.__P.simpleEmpty);
            break;

          case "simple_dragover":
            document.querySelector('[data-tab="simple"]').click();
            window.__emitHost("simple_result", window.__P.simpleEmpty);
            dz.classList.add("drag-over");
            break;

          case "simple_3way":
            document.querySelector('[data-tab="simple"]').click();
            window.__emitHost("simple_result", window.__P.simple3Way);
            break;

          case "simple_multikdm":
            document.querySelector('[data-tab="simple"]').click();
            window.__emitHost("simple_result", window.__P.simpleMultiKdm);
            break;

          case "deep_ready":
            document.querySelector('[data-tab="deep"]').click();
            window.__emitHost("deep_cleared", {});
            window.__emitHost("deep_folder_selected", {
              field: "dcp",
              path: "D:\\\\DCP_INGEST\\\\ANATOLIA_FTR-1_S_TR-EN_51_2K_20261128_SMPTE_OV"
            });
            window.__emitHost("deep_folder_selected", {
              field: "kdm",
              path: "D:\\\\KDM\\\\KDM_ANATOLIA_FTR-1_IMS3000_332183-01.xml"
            });
            break;

          case "deep_speed_modal":
            document.querySelector('[data-tab="deep"]').click();
            window.__emitHost("deep_folder_selected", {
              field: "dcp",
              path: "D:\\\\DCP_INGEST\\\\ANATOLIA_FTR-1_S_TR-EN_51_2K_20261128_SMPTE_OV"
            });
            modal.classList.remove("hidden");
            window.__emitHost("speed_test_result", window.__P.speed);
            break;

          case "deep_scanning":
            document.querySelector('[data-tab="deep"]').click();
            window.__emitHost("deep_progress", { pct: extra.pct, stage: extra.label });
            break;

          case "deep_done":
            document.querySelector('[data-tab="deep"]').click();
            document.getElementById("chkVerifySha1").checked = extra.sha1 !== false;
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

          case "report_exported":
            document.querySelector('[data-tab="report"]').click();
            document.getElementById("selReportLang").value = "tr";
            window.__emitHost("report_preview_result", window.__P.reportTr);
            toast.textContent = "✓ PDF raporu kaydedildi: ANATOLIA_332183-01_Teknik_Rapor.pdf";
            toast.classList.remove("hidden");
            break;

          case "reset_done":
            window.__emitHost("simple_result", window.__P.simpleEmpty);
            window.__emitHost("all_cleared", {});
            toast.textContent = "✓ Tüm inceleme alanları sıfırlandı — yeni film paketi için hazır.";
            toast.classList.remove("hidden");
            break;
        }
      };

      window.__applyFrame = function(f) {
        window.__setUiStage(f.stage, f.stageExtra);

        // Intro & Outro slates
        const introEl = document.getElementById("tutIntroSlate");
        const outroEl = document.getElementById("tutOutroSlate");
        introEl.style.opacity = String(f.introAlpha || 0);
        outroEl.style.opacity = String(f.outroAlpha || 0);

        // Caption bar
        const capBar = document.getElementById("tutCaptionBar");
        capBar.style.opacity = String(f.captionAlpha ?? 1);
        document.getElementById("tutStepNum").textContent = "ADIM " + f.step;
        document.getElementById("tutCapTitle").textContent = f.captionTitle;
        document.getElementById("tutCapSub").textContent = f.captionSub;

        // Cursor
        const cur = document.getElementById("tutCursor");
        cur.style.opacity = String(f.cursorAlpha ?? 1);
        cur.style.left = f.cx + "px";
        cur.style.top = f.cy + "px";

        // Drag ghost
        const dg = document.getElementById("tutDragGhost");
        if (f.dragAlpha && f.dragAlpha > 0.01) {
          dg.style.opacity = String(f.dragAlpha);
          dg.style.left = (f.cx + 22) + "px";
          dg.style.top = (f.cy + 14) + "px";
        } else {
          dg.style.opacity = "0";
        }

        // Click ripple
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

        // Spotlight box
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

/**
 * Evaluates piecewise cursor waypoints: [{ t, x, y }, ...]
 */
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
  const dur = 0.46;
  for (const c of clicksWithCoords) {
    if (t >= c.t && t <= c.t + dur) {
      return { x: c.x, y: c.y, p: round2((t - c.t) / dur) };
    }
  }
  return null;
}

function evalSpot(rect, t, tStart, tEnd) {
  if (!rect || t < tStart || t > tEnd) return null;
  const fade = 0.28;
  let alpha = 1;
  if (t < tStart + fade) alpha = (t - tStart) / fade;
  else if (t > tEnd - fade) alpha = (tEnd - t) / fade;
  return { x: rect.x, y: rect.y, w: rect.w, h: rect.h, alpha: round2(clamp01(alpha)) };
}

/**
 * Computes exact deterministic visual state for scene `sc` at scene-local time `lt` (seconds).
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
    dragAlpha: 0,
    stage: "simple_empty",
    stageExtra: null,
    cx: 960,
    cy: 500,
    ripple: null,
    spot: null
  };

  if (sc.id === "intro") {
    // 0.00 -> 1.85s: Branded Cinema Intro Slate crossfading into clean BAKSI UI
    if (lt < 1.35) base.introAlpha = 1;
    else if (lt < 2.05) base.introAlpha = round2(1 - easeInOutCubic((lt - 1.35) / 0.70));
    else base.introAlpha = 0;

    base.captionAlpha = lt < 1.50 ? 0 : round2(clamp01((lt - 1.50) / 0.45));
    base.cursorAlpha = lt < 1.80 ? 0 : round2(clamp01((lt - 1.80) / 0.35));

    const wp = [
      { t: 1.80, x: 980, y: 480 },
      { t: 3.10, x: T.langSwitcher.cx, y: T.langSwitcher.cy + 8 },
      { t: 4.50, x: T.langSwitcher.cx, y: T.langSwitcher.cy + 8 },
      { t: 5.70, x: T.navSimple.cx, y: T.navSimple.cy },
      { t: 6.70, x: T.navDeep.cx, y: T.navDeep.cy },
      { t: 7.70, x: T.navReport.cx, y: T.navReport.cy },
      { t: 8.80, x: T.dropzone.cx, y: T.dropzone.cy }
    ];
    const p = evalPath(wp, lt);
    base.cx = p.x;
    base.cy = p.y;
    base.spot = evalSpot(T.langSwitcher, lt, 3.00, 4.65);
    return base;
  }

  if (sc.id === "simple_3way") {
    // Drag 3 files into #simpleDropzone and drop at lt = 1.75s
    const wp = [
      { t: 0.00, x: 240, y: 310 },
      { t: 0.30, x: 240, y: 310 },
      { t: 1.55, x: T.dropzone.cx, y: T.dropzone.cy },
      { t: 2.30, x: T.dropzone.cx, y: T.dropzone.cy },
      { t: 3.60, x: T.cplPill.cx, y: T.cplPill.cy + 10 },
      { t: 5.30, x: T.pemPill.cx, y: T.pemPill.cy + 10 },
      { t: 7.10, x: T.pemCard.cx, y: T.pemCard.cy },
      { t: dur, x: T.pemCard.cx, y: T.pemCard.cy }
    ];
    const p = evalPath(wp, lt);
    base.cx = p.x;
    base.cy = p.y;

    if (lt < 0.95) {
      base.stage = "simple_empty";
      base.dragAlpha = round2(clamp01((lt - 0.15) / 0.30));
    } else if (lt < 1.75) {
      base.stage = "simple_dragover";
      base.dragAlpha = 1;
    } else {
      base.stage = "simple_3way";
      base.dragAlpha = 0;
    }

    base.ripple = evalRipple([{ t: 1.75, x: T.dropzone.cx, y: T.dropzone.cy }], lt);
    base.spot =
      evalSpot(T.compatBanner, lt, 2.25, 5.65) ||
      evalSpot(T.pemCard, lt, 6.80, dur - 0.35);
    return base;
  }

  if (sc.id === "multi_kdm") {
    // Click "veya klasörden ekleyin" at lt = 1.35s -> show 4-KDM multiplex list
    const wp = [
      { t: 0.00, x: T.pemCard.cx, y: T.pemCard.cy },
      { t: 1.20, x: T.btnPickFolder.cx, y: T.btnPickFolder.cy },
      { t: 1.70, x: T.btnPickFolder.cx, y: T.btnPickFolder.cy },
      { t: 2.95, x: T.kdmRow1.cx, y: T.kdmRow1.cy },
      { t: 4.60, x: T.kdmRow1.cx, y: T.kdmRow1.cy },
      { t: 5.75, x: T.kdmRow4.cx, y: T.kdmRow4.cy },
      { t: dur, x: T.kdmRow4.cx, y: T.kdmRow4.cy }
    ];
    const p = evalPath(wp, lt);
    base.cx = p.x;
    base.cy = p.y;
    base.stage = lt < 1.35 ? "simple_3way" : "simple_multikdm";
    base.ripple = evalRipple([{ t: 1.35, x: T.btnPickFolder.cx, y: T.btnPickFolder.cy }], lt);
    base.spot =
      evalSpot(T.kdmRow1, lt, 2.80, 4.75) ||
      evalSpot(T.kdmRow4, lt, 5.60, dur - 0.35);
    return base;
  }

  if (sc.id === "speed_test") {
    // Click "Ayrıntılı İnceleme" at 0.95s, then "Hız testi" at 2.35s
    const wp = [
      { t: 0.00, x: T.kdmRow4.cx, y: T.kdmRow4.cy },
      { t: 0.88, x: T.navDeep.cx, y: T.navDeep.cy },
      { t: 1.15, x: T.navDeep.cx, y: T.navDeep.cy },
      { t: 2.25, x: T.btnSpeedTest.cx, y: T.btnSpeedTest.cy },
      { t: 2.60, x: T.btnSpeedTest.cx, y: T.btnSpeedTest.cy },
      { t: 3.85, x: T.speedDialog.cx, y: T.speedDialog.cy - 20 },
      { t: 6.40, x: T.speedDialog.cx, y: T.speedDialog.cy - 20 },
      { t: 7.60, x: T.btnStartFromModal.cx, y: T.btnStartFromModal.cy }
    ];
    const p = evalPath(wp, lt);
    base.cx = p.x;
    base.cy = p.y;

    if (lt < 0.95) base.stage = "simple_multikdm";
    else if (lt < 2.35) base.stage = "deep_ready";
    else base.stage = "deep_speed_modal";

    base.ripple = evalRipple([
      { t: 0.95, x: T.navDeep.cx, y: T.navDeep.cy },
      { t: 2.35, x: T.btnSpeedTest.cx, y: T.btnSpeedTest.cy }
    ], lt);
    base.spot = evalSpot(T.speedDialog, lt, 2.75, dur - 0.30);
    return base;
  }

  if (sc.id === "deep_sha1") {
    // Click "Doğrulamayı başlat" inside speed modal at lt = 0.80s -> sweep 0..100% -> highlight SHA-1 checkbox
    const wp = [
      { t: 0.00, x: T.btnStartFromModal.cx, y: T.btnStartFromModal.cy },
      { t: 0.95, x: T.btnStartFromModal.cx, y: T.btnStartFromModal.cy },
      { t: 2.20, x: T.kpiStrip.cx, y: T.kpiStrip.cy + 10 },
      { t: 5.40, x: T.kpiStrip.cx, y: T.kpiStrip.cy + 10 },
      { t: 6.70, x: T.chkSha1.cx, y: T.chkSha1.cy },
      { t: dur, x: T.chkSha1.cx, y: T.chkSha1.cy }
    ];
    const p = evalPath(wp, lt);
    base.cx = p.x;
    base.cy = p.y;

    if (lt < 0.80) {
      base.stage = "deep_speed_modal";
    } else if (lt < 3.90) {
      const prog = clamp01((lt - 0.80) / 3.10);
      const pct = Math.min(99, Math.max(4, Math.round(prog * 100)));
      let label = "ASSETMAP ve VOLINDEX okunuyor...";
      if (pct >= 25 && pct < 50) label = "SMPTE ST 430-2 XML dijital imzalar doğrulanıyor...";
      else if (pct >= 50 && pct < 75) label = "SMPTE ST 377-1 MXF KLV başlıkları denetleniyor...";
      else if (pct >= 75) label = `PKL SHA-1 bütünlük taraması (%${pct} · 342.8 MB/s)...`;
      base.stage = "deep_scanning";
      base.stageExtra = { pct, label };
    } else {
      base.stage = "deep_done";
      base.stageExtra = { sha1: true };
    }

    base.ripple = evalRipple([{ t: 0.80, x: T.btnStartFromModal.cx, y: T.btnStartFromModal.cy }], lt);
    base.spot =
      evalSpot(T.kpiStrip, lt, 4.00, 5.80) ||
      evalSpot(T.chkSha1, lt, 6.50, dur - 0.35);
    return base;
  }

  if (sc.id === "live_report") {
    // Click Rapor (1.05s) -> Lang EN (4.10s) -> Lang TR (5.60s) -> Export PDF (7.60s)
    const wp = [
      { t: 0.00, x: T.chkSha1.cx, y: T.chkSha1.cy },
      { t: 0.98, x: T.navReport.cx, y: T.navReport.cy },
      { t: 1.30, x: T.navReport.cx, y: T.navReport.cy },
      { t: 2.50, x: T.a4Preview.cx, y: T.a4Preview.cy - 40 },
      { t: 3.15, x: T.a4Preview.cx, y: T.a4Preview.cy - 40 },
      { t: 4.00, x: T.selReportLang.cx, y: T.selReportLang.cy },
      { t: 5.75, x: T.selReportLang.cx, y: T.selReportLang.cy },
      { t: 7.45, x: T.btnReportExport.cx, y: T.btnReportExport.cy },
      { t: dur, x: T.btnReportExport.cx, y: T.btnReportExport.cy }
    ];
    const p = evalPath(wp, lt);
    base.cx = p.x;
    base.cy = p.y;

    if (lt < 1.05) {
      base.stage = "deep_done";
      base.stageExtra = { sha1: true };
    } else if (lt < 4.10) {
      base.stage = "report_tr";
    } else if (lt < 5.60) {
      base.stage = "report_en";
    } else if (lt < 7.60) {
      base.stage = "report_tr";
    } else {
      base.stage = "report_exported";
    }

    base.ripple = evalRipple([
      { t: 1.05, x: T.navReport.cx, y: T.navReport.cy },
      { t: 4.10, x: T.selReportLang.cx, y: T.selReportLang.cy },
      { t: 5.60, x: T.selReportLang.cx, y: T.selReportLang.cy },
      { t: 7.60, x: T.btnReportExport.cx, y: T.btnReportExport.cy }
    ], lt);
    base.spot =
      evalSpot(T.selReportLang, lt, 3.85, 5.95) ||
      evalSpot(T.btnReportExport, lt, 7.25, dur - 0.30);
    return base;
  }

  // Scene 7: reset_outro — click "Ekranı temizle" at 1.35s, then fade to Outro Slate
  const outroStart = Math.max(4.30, dur - 3.20);
  const wp = [
    { t: 0.00, x: T.btnReportExport.cx, y: T.btnReportExport.cy },
    { t: 1.25, x: T.btnResetAll.cx, y: T.btnResetAll.cy },
    { t: 1.75, x: T.btnResetAll.cx, y: T.btnResetAll.cy },
    { t: 3.10, x: T.dropzone.cx, y: T.dropzone.cy }
  ];
  const p = evalPath(wp, lt);
  base.cx = p.x;
  base.cy = p.y;
  base.stage = lt < 1.35 ? "report_exported" : "reset_done";
  base.ripple = evalRipple([{ t: 1.35, x: T.btnResetAll.cx, y: T.btnResetAll.cy }], lt);
  base.spot = evalSpot(T.btnResetAll, lt, 0.85, 1.55);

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

    // Measure exact pixel coordinates of every target element across tabs
    const meas = await cdp.send("Runtime.evaluate", {
      expression: "window.__measureAllTargets()",
      returnByValue: true
    });
    const T = meas.result.value;
    console.log("[UI] Measured target coordinates:", Object.keys(T).length, "controls");

    // Save high-resolution 1920x1080 video poster PNG (Scene 2 hero state)
    const posterState = buildSceneState(timeline.scenes[1], 3.80, T);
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

    // Render all frames at 24 fps with lossless hardlink deduplication on identical hold frames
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
        `[SCENE ${sc.index + 1}/7] ${sc.id} rendered (${sc.frameCount} frames, unique so far: ${uniqueCaptures})`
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
