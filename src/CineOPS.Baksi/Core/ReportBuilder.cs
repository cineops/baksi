using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Text;

namespace CineOPS.Baksi.Core
{
    public static class ReportBuilder
    {
        public static string SuggestTitle(SimpleAnalysisResponse simple, DeepCheckResult deep, string lang)
        {
            string suffix = Loc.Pick(lang, "Teknik Kontrol", "Technical Check", "Technische Prüfung", "Control Técnico");

            string film = null;
            if (deep != null && deep.Cpls != null && deep.Cpls.Count > 0)
                film = SimplifyFilmTitle(deep.Cpls[0].ContentTitle);
            else if (simple != null && simple.Cpls != null && simple.Cpls.Count > 0)
                film = SimplifyFilmTitle(simple.Cpls[0].ContentTitle);
            else if (simple != null && simple.Kdms != null && simple.Kdms.Count > 0 && !string.IsNullOrWhiteSpace(simple.Kdms[0].ContentTitle))
                film = SimplifyFilmTitle(simple.Kdms[0].ContentTitle);
            else if (simple != null && simple.Packages != null && simple.Packages.Count > 0 && !string.IsNullOrWhiteSpace(simple.Packages[0].FolderName))
                film = SimplifyFilmTitle(simple.Packages[0].FolderName);
            else if (deep != null && !string.IsNullOrWhiteSpace(deep.FolderName))
                film = SimplifyFilmTitle(deep.FolderName);

            string mbSerial = null;
            string screenLabel = null;
            if (simple != null && simple.Pems != null && simple.Pems.Count > 0)
            {
                mbSerial = simple.Pems[0].Mediablock.SerialDisplay;
                screenLabel = simple.Pems[0].MatchedScreenName;
            }
            else if (simple != null && simple.Kdms != null && simple.Kdms.Count == 1)
            {
                mbSerial = simple.Kdms[0].Mediablock.SerialDisplay;
                screenLabel = simple.Kdms[0].MatchedScreenName;
            }
            else if (deep != null && deep.KdmInfo != null)
            {
                mbSerial = deep.KdmInfo.Mediablock.SerialDisplay;
                screenLabel = deep.KdmInfo.MatchedScreenName;
            }

            if (!string.IsNullOrWhiteSpace(mbSerial) && mbSerial != "-")
            {
                int paren = mbSerial.IndexOf('(');
                if (paren > 0) mbSerial = mbSerial.Substring(0, paren).Trim();
            }
            else
            {
                mbSerial = null;
            }

            string targetTag = !string.IsNullOrWhiteSpace(screenLabel)
                ? (!string.IsNullOrWhiteSpace(mbSerial) ? (screenLabel + " (" + mbSerial + ")") : screenLabel)
                : mbSerial;

            if (!string.IsNullOrWhiteSpace(film) && !string.IsNullOrWhiteSpace(targetTag))
                return string.Format("{0} — {1} {2}", film, targetTag, suffix);
            if (!string.IsNullOrWhiteSpace(film))
                return string.Format("{0} — {1}", film, suffix);
            if (!string.IsNullOrWhiteSpace(targetTag))
                return string.Format("{0} — {1}", targetTag, suffix);

            return Loc.Pick(lang, "DCP ve KDM Teknik Kontrol", "DCP & KDM Technical Check", "DCP- & KDM-Prüfbericht", "Control Técnico DCP y KDM");
        }

        private static string SimplifyFilmTitle(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return "";
            string[] parts = raw.Split(new char[] { '_' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length >= 2)
                return parts[0].Replace('-', ' ').Trim();
            return raw.Trim();
        }

        public static ReportPreviewResponse Build(
            SimpleAnalysisResponse simple,
            DeepCheckResult deep,
            ReportOptions opts,
            string logoSvgDataUri)
        {
            opts = opts ?? new ReportOptions();
            string lang = Loc.Normalize(opts.Language);

            bool hasSimplePackages = simple != null && simple.Packages != null && simple.Packages.Count > 0;
            bool hasSimple = simple != null && (hasSimplePackages || simple.Cpls.Count > 0 || simple.Kdms.Count > 0 || simple.Pems.Count > 0);
            bool hasDeep = deep != null && deep.Ok;

            string suggested = SuggestTitle(simple, deep, lang);
            string effTitle = !string.IsNullOrWhiteSpace(opts.CustomTitle) ? opts.CustomTitle.Trim() : suggested;
            string nowStr = DateTime.Now.ToString("dd.MM.yyyy HH:mm", CultureInfo.InvariantCulture);

            bool anyError = false;
            if (hasDeep && (!deep.Valid || deep.ErrorCount > 0)) anyError = true;
            if (hasSimple && simple.Compatibility.Visible && simple.Compatibility.Level == "error") anyError = true;
            if (hasSimplePackages && simple.Packages.Any(p => !p.Valid)) anyError = true;

            string badgeText = anyError
                ? Loc.Pick(lang, "✗ UYUMSUZ / HATALI", "✗ ISSUE DETECTED", "✗ FEHLER ERKANNT", "✗ ERROR / INCOMPATIBLE")
                : Loc.Pick(lang, "✓ GEÇERLİ VE UYUMLU", "✓ VALID & COMPATIBLE", "✓ GÜLTIG & KOMPATIBEL", "✓ VÁLIDO Y COMPATIBLE");
            string badgeClass = anyError ? "rpt-badge-err" : "rpt-badge-ok";

            List<CplAnalysisItem> activeCpls = (hasDeep && deep.Cpls != null && deep.Cpls.Count > 0)
                ? deep.Cpls
                : (hasSimple && simple.Cpls != null ? simple.Cpls : new List<CplAnalysisItem>());
            CplAnalysisItem primaryCpl = activeCpls.Count > 0 ? activeCpls[0] : null;

            bool hasDeepVf = hasDeep && !string.IsNullOrEmpty(deep.PackageType) && deep.PackageType.Contains("VF");
            string subtitleLine = primaryCpl != null
                ? string.Format("{0}{1}  ·  {2}{3}",
                    primaryCpl.ContentTitle,
                    hasDeep ? ("  ·  " + deep.TotalSizeHuman) : "",
                    hasDeep ? (deep.Standard + " " + deep.PackageType) : (primaryCpl.Standard + " " + (primaryCpl.PackageType ?? "OV")),
                    (hasDeepVf && !string.IsNullOrWhiteSpace(deep.OvFolderName))
                        ? ("  ·  OV: " + deep.OvFolderName)
                        : "")
                : Loc.Pick(lang, "Dijital Sinema Sertifika / KDM İncelemesi", "Digital Cinema Certificate / KDM Inspection", "Digitale Kino-Zertifikats- / KDM-Prüfung", "Inspección de Certificado / KDM de Cine Digital");

            string reportHeaderTitle = Loc.Pick(lang,
                "DCP TEKNİK DOĞRULAMA RAPORU",
                "DCP TECHNICAL VALIDATION REPORT",
                "TECHNISCHER DCP-PRÜFBERICHT",
                "INFORME DE VALIDACIÓN TÉCNICA DCP");

            StringBuilder html = new StringBuilder();
            StringBuilder txt = new StringBuilder();

            txt.AppendLine("========================================================================");
            txt.AppendLine("CINEOPS · BAKSI v1.4.0 — " + reportHeaderTitle);
            txt.AppendLine("========================================================================");
            txt.AppendLine(Loc.Pick(lang, "Rapor Başlığı: ", "Report Title : ", "Berichtstitel: ", "Título       : ") + effTitle);
            txt.AppendLine(Loc.Pick(lang, "Tarih / Saat : ", "Date / Time  : ", "Datum / Zeit : ", "Fecha / Hora : ") + nowStr);
            txt.AppendLine(Loc.Pick(lang, "Genel Durum  : ", "Status       : ", "Gesamtstatus : ", "Estado       : ") + badgeText);
            txt.AppendLine("------------------------------------------------------------------------");

            html.Append("<div class='a4-sheet'>");
            html.Append("<div class='a4-top'>");
            html.Append("<div class='a4-brand'>");
            if (!string.IsNullOrEmpty(logoSvgDataUri))
                html.AppendFormat("<span class='a4-logo-pill'><img src='{0}' alt='CINEOPS'/></span>", logoSvgDataUri);
            else
                html.Append("<span class='a4-logo-pill'>CINEOPS</span>");
            html.Append("<span class='a4-ver'>BAKSI v1.4.0</span></div>");
            html.AppendFormat("<div class='a4-meta'>{0}  ·  {1}</div>", H(reportHeaderTitle), H(nowStr));
            html.Append("</div><div class='a4-hr'></div>");

            html.Append("<div class='a4-title-row'>");
            html.AppendFormat("<div><div class='a4-h1'>{0}</div><div class='a4-sub'>{1}</div></div>", H(effTitle), H(subtitleLine));
            html.AppendFormat("<span class='a4-status {0}'>{1}</span>", badgeClass, H(badgeText));
            html.Append("</div>");

            int secNo = 1;

            if (hasSimplePackages && !hasDeep)
            {
                string sTitle = string.Format("{0:D2}   {1}", secNo++,
                    Loc.Pick(lang,
                        "DCP Paket Yapısı Kontrolü (ASSETMAP · VOLINDEX · PKL · CPL)",
                        "DCP Package Structure Check (ASSETMAP · VOLINDEX · PKL · CPL)",
                        "DCP-Paketstrukturprüfung (ASSETMAP · VOLINDEX · PKL · CPL)",
                        "Control de Estructura DCP (ASSETMAP · VOLINDEX · PKL · CPL)"));
                html.AppendFormat("<div class='a4-sec-title'>{0}</div>", H(sTitle));
                txt.AppendLine();
                txt.AppendLine("[" + sTitle + "]");

                foreach (var pkg in simple.Packages)
                {
                    string boxCls = !pkg.Valid ? "a4-box-err" : (pkg.HasWarnings ? "a4-box-warn" : "a4-box-ok");
                    html.AppendFormat("<div class='{0}' style='margin-bottom:8px;'>", boxCls);
                    html.AppendFormat("<div class='a4-kv-row'><span class='a4-k'>{0}:</span><span class='a4-v'><strong>{1}</strong>  ·  {2}</span></div>",
                        H(Loc.Pick(lang, "DCP Klasörü", "DCP Folder", "DCP-Ordner", "Carpeta DCP")),
                        H(pkg.FolderName),
                        H(pkg.StatusBadgeText));

                    html.Append("<div class='a4-grid4' style='margin-top:6px;'>");
                    AppendCell(html, "ASSETMAP", pkg.AssetMap.BadgeText + " · " + pkg.AssetMap.FileName);
                    AppendCell(html, "VOLINDEX", pkg.VolIndex.BadgeText + " · " + pkg.VolIndex.FileName);
                    AppendCell(html, "PKL", pkg.Pkl.BadgeText + " · " + pkg.Pkl.FileName);
                    AppendCell(html, "CPL", pkg.Cpl.BadgeText + " · " + pkg.Cpl.FileName);
                    html.Append("</div>");

                    foreach (string err in pkg.Errors)
                        html.AppendFormat("<div class='a4-issue-p' style='margin-top:5px;color:#96271b;font-weight:600;'>✗ {0}</div>", H(err));
                    foreach (string wrn in pkg.Warnings)
                        html.AppendFormat("<div class='a4-issue-p' style='margin-top:4px;color:#9a5b08;'>⚠ {0}</div>", H(wrn));
                    html.Append("</div>");

                    txt.AppendLine(string.Format("  DCP Package  : {0} ({1})", pkg.FolderName, pkg.StatusBadgeText));
                    txt.AppendLine(string.Format("  ASSETMAP     : {0} ({1} — {2})", pkg.AssetMap.BadgeText, pkg.AssetMap.FileName, pkg.AssetMap.SummaryText));
                    txt.AppendLine(string.Format("  VOLINDEX     : {0} ({1} — {2})", pkg.VolIndex.BadgeText, pkg.VolIndex.FileName, pkg.VolIndex.SummaryText));
                    txt.AppendLine(string.Format("  PKL          : {0} ({1} — {2})", pkg.Pkl.BadgeText, pkg.Pkl.FileName, pkg.Pkl.SummaryText));
                    txt.AppendLine(string.Format("  CPL          : {0} ({1} — {2})", pkg.Cpl.BadgeText, pkg.Cpl.FileName, pkg.Cpl.SummaryText));
                    foreach (string err in pkg.Errors)
                        txt.AppendLine("  [ERROR]      : " + err);
                    foreach (string wrn in pkg.Warnings)
                        txt.AppendLine("  [WARN]       : " + wrn);
                }
            }

            if (opts.IncludeCplSummary && (primaryCpl != null || hasDeep))
            {
                string sTitle = string.Format("{0:D2}   {1}", secNo++,
                    Loc.Pick(lang, "Paket ve CPL Teknik Özeti", "Package & CPL Technical Summary", "Paket- und CPL-Übersicht", "Resumen Técnico del Paquete y CPL"));
                html.AppendFormat("<div class='a4-sec-title'>{0}</div>", H(sTitle));
                txt.AppendLine();
                txt.AppendLine("[" + sTitle + "]");

                string v1 = primaryCpl != null ? (primaryCpl.ResolutionText + " · " + primaryCpl.FrameRateText) : "-";
                string v2 = primaryCpl != null ? (primaryCpl.SoundText + " · " + primaryCpl.DurationText) : "-";
                string v3 = hasDeep
                    ? (deep.HashVerified
                        ? string.Format("{0}/{1} {2}", deep.Assets.Count(a => a.Ok), deep.Assets.Count, Loc.Pick(lang, "Doğrulandı", "Verified", "Geprüft", "Verificado"))
                        : Loc.Pick(lang, "Yapısal Kontrol", "Fast Structural", "Strukturprüfung", "Control estructural"))
                    : (primaryCpl != null ? primaryCpl.Standard : "-");
                string v4 = primaryCpl != null
                    ? (primaryCpl.Encrypted
                        ? Loc.Pick(lang, "Şifreli (KDM Gerekli)", "Encrypted (KDM)", "Verschlüsselt (KDM)", "Cifrado (KDM)")
                        : Loc.Pick(lang, "Şifresiz (Açık)", "Unencrypted (Clear)", "Unverschlüsselt", "Sin cifrar"))
                    : "-";

                html.Append("<div class='a4-grid4'>");
                AppendCell(html, Loc.Pick(lang, "GÖRÜNTÜ / KARE", "PICTURE / RATE", "BILD / RATE", "IMAGEN / FPS"), v1);
                AppendCell(html, Loc.Pick(lang, "SES / SÜRE", "SOUND / DURATION", "TON / DAUER", "SONIDO / DURACIÓN"), v2);
                AppendCell(html, hasDeep ? "PKL SHA-1 HASH" : Loc.Pick(lang, "STANDART", "STANDARD", "STANDARD", "ESTÁNDAR"), v3);
                AppendCell(html, Loc.Pick(lang, "ŞİFRELEME", "ENCRYPTION", "VERSCHLÜSSELUNG", "CIFRADO"), v4);
                html.Append("</div>");

                if (hasDeepVf)
                {
                    string ovStatusHtml = !string.IsNullOrWhiteSpace(deep.OvFolderName)
                        ? string.Format("<strong>✓ {0}</strong> ({1} {2})",
                            H(deep.OvFolderName),
                            deep.ExternalOvAssetCount,
                            H(Loc.Pick(lang, "dış OV varlığı doğrulandı", "external OV assets verified", "externe OV-Medien geprüft", "activos OV externos verificados")))
                        : H(Loc.Pick(lang, "Seçilmedi (Yalnız VF incelendi)", "Not selected (VF checked standalone)", "Nicht gewählt (VF einzeln geprüft)", "No seleccionado (VF analizado por separado)"));
                    html.AppendFormat("<div class='a4-box-neutral' style='margin-top:8px;padding:7px 11px;font-size:10.5px;'><strong>{0}:</strong> {1}</div>",
                        H(Loc.Pick(lang, "Bağlı Ana OV Paketi", "Linked Base OV Package", "Verknüpftes Basis-OV-Paket", "Paquete OV Base Vinculado")),
                        ovStatusHtml);
                }

                if (activeCpls.Count > 1)
                {
                    html.Append("<div class='a4-box-neutral' style='margin-top:6px;padding:7px 11px;font-size:10px;'>");
                    foreach (var dc in activeCpls)
                    {
                        string kdmCntNote = (!hasDeep && simple != null && simple.Kdms.Count > 0)
                            ? string.Format("  ·  <strong>{0} KDM</strong>", dc.MatchedKdmCount)
                            : "";
                        html.AppendFormat("<div style='margin:2px 0;'><strong>[{0}]</strong> {1} <span style='color:#6b7a90;'>({2} · {3} · UUID: {4})</span>{5}</div>",
                            H(dc.PackageType ?? "CPL"), H(dc.ContentTitle), H(dc.ResolutionText), H(dc.SoundText), H(dc.CplId), kdmCntNote);
                    }
                    html.Append("</div>");
                }

                if (primaryCpl != null)
                {
                    if (activeCpls.Count > 1)
                    {
                        foreach (var dc in activeCpls)
                        {
                            string kdmTxtNote = (!hasDeep && simple != null && simple.Kdms.Count > 0)
                                ? string.Format(" [{0} KDM]", dc.MatchedKdmCount)
                                : "";
                            txt.AppendLine(string.Format("  CPL [{0}]    : {1} ({2}, {3}, UUID: {4}){5}",
                                dc.PackageType ?? "CPL", dc.ContentTitle, dc.ResolutionText, dc.SoundText, dc.CplId, kdmTxtNote));
                        }
                    }
                    else
                    {
                        txt.AppendLine("  CPL          : " + primaryCpl.ContentTitle);
                        txt.AppendLine("  CPL UUID     : " + primaryCpl.CplId);
                    }
                    txt.AppendLine("  Package Type : " + (hasDeep ? (deep.Standard + " " + deep.PackageType) : (primaryCpl.Standard + " " + (primaryCpl.PackageType ?? "OV"))));
                    if (hasDeepVf)
                    {
                        txt.AppendLine("  Linked OV    : " + (!string.IsNullOrWhiteSpace(deep.OvFolderName)
                            ? (deep.OvFolderName + " (" + deep.ExternalOvAssetCount + " OV assets)")
                            : Loc.Pick(lang, "Seçilmedi (Yalnız VF)", "Not selected (VF only)", "Nicht gewählt (nur VF)", "No seleccionado (solo VF)")));
                    }
                    txt.AppendLine("  Picture/Rate : " + v1);
                    txt.AppendLine("  Sound/Dur.   : " + v2);
                    txt.AppendLine("  Encryption   : " + v4);
                }
            }

            if (opts.IncludeCompatibility && hasSimple && (simple.Kdms.Count > 0 || simple.Pems.Count > 0))
            {
                string sTitle = string.Format("{0:D2}   {1}", secNo++,
                    Loc.Pick(lang,
                        "CPL ↔ KDM ↔ PEM Uyumluluk ve Sertifika Bilgileri",
                        "CPL ↔ KDM ↔ PEM Compatibility & Certificates",
                        "CPL ↔ KDM ↔ PEM Kompatibilität & Zertifikate",
                        "Compatibilidad CPL ↔ KDM ↔ PEM y Certificados"));
                html.AppendFormat("<div class='a4-sec-title'>{0}</div>", H(sTitle));
                txt.AppendLine();
                txt.AppendLine("[" + sTitle + "]");

                string boxCls = (simple.Compatibility.Visible && simple.Compatibility.Level == "error") ? "a4-box-err" : "a4-box-ok";
                html.AppendFormat("<div class='{0}'>", boxCls);

                foreach (var kdm in simple.Kdms)
                {
                    string matchedTitleSuffix = (!string.IsNullOrEmpty(kdm.MatchedCplTitle) && activeCpls.Count > 1)
                        ? (" [" + kdm.MatchedCplTitle + "]")
                        : "";
                    string cplLine = kdm.CplMatchState == "matched"
                        ? string.Format("✓ CPL UUID ({0}) {1}{2}", kdm.TargetCplId, Loc.Pick(lang, "doğrulandı", "matched", "bestätigt", "verificado"), matchedTitleSuffix)
                        : (kdm.CplMatchState == "none"
                            ? ("CPL UUID: " + kdm.TargetCplId)
                            : ("✗ " + kdm.CplMatchNote + " (" + kdm.TargetCplId + ")"));

                    string hallNote = !string.IsNullOrEmpty(kdm.MatchedScreenName)
                        ? string.Format("<strong>✓ {0}</strong> · ", H(kdm.MatchedScreenName))
                        : "";
                    html.AppendFormat("<div class='a4-kv-row'><span class='a4-k'>KDM ({0}):</span><span class='a4-v'>{1}{2} · {3} ({4}) · dnQ: {5}</span></div>",
                        H(kdm.ValidityBadgeText),
                        hallNote,
                        H(kdm.Mediablock.Manufacturer),
                        H(kdm.Mediablock.ModelLabel),
                        H(kdm.Mediablock.SerialDisplay),
                        H(kdm.Mediablock.DeviceDnQualifier));
                    html.AppendFormat("<div class='a4-kv-row'><span class='a4-k'>{0}:</span><span class='a4-v'>{1}  |  {2}</span></div>",
                        Loc.Pick(lang, "Tarih ve CPL", "Validity & CPL", "Zeitfenster & CPL", "Validez y CPL"),
                        H(kdm.WindowCompactText),
                        H(cplLine));

                    txt.AppendLine(string.Format("  KDM File     : {0}", kdm.FileName));
                    if (!string.IsNullOrEmpty(kdm.MatchedScreenName))
                        txt.AppendLine(string.Format("  Screen Match : ✓ {0}", kdm.MatchedScreenName));
                    txt.AppendLine(string.Format("  Target Device: {0} | {1} | S/N: {2}", kdm.Mediablock.Manufacturer, kdm.Mediablock.ModelLabel, kdm.Mediablock.SerialDisplay));
                    txt.AppendLine(string.Format("  Device dnQ   : {0}", kdm.Mediablock.DeviceDnQualifier));
                    txt.AppendLine(string.Format("  Window       : {0} ({1})", kdm.WindowCompactText, kdm.ValidityBadgeText));
                    txt.AppendLine(string.Format("  CPL Match    : {0}", cplLine));
                }

                foreach (var pem in simple.Pems)
                {
                    html.AppendFormat("<div class='a4-kv-row'><span class='a4-k'>PEM:</span><span class='a4-v'>{0} · {1} · MediaBlock: {2} · dnQ: {3} · CA dnQ: {4}</span></div>",
                        H(pem.Mediablock.Manufacturer),
                        H(pem.Mediablock.ModelLabel),
                        H(pem.Mediablock.SerialDisplay),
                        H(pem.Mediablock.DeviceDnQualifier),
                        H(pem.Mediablock.IssuerDnQualifier));

                    txt.AppendLine(string.Format("  PEM File     : {0} ({1})", pem.FileName, pem.ValidityBadgeText));
                    txt.AppendLine(string.Format("  PEM Device   : {0} | {1} | MediaBlock: {2}", pem.Mediablock.Manufacturer, pem.Mediablock.ModelLabel, pem.Mediablock.SerialDisplay));
                    txt.AppendLine(string.Format("  Device dnQ   : {0}", pem.Mediablock.DeviceDnQualifier));
                    txt.AppendLine(string.Format("  Issuer dnQ   : {0}", pem.Mediablock.IssuerDnQualifier));
                }

                html.Append("</div>");
            }

            if (opts.IncludeDeepIssues && hasDeep)
            {
                string sTitle = string.Format("{0:D2}   {1}  ({2} {3} · {4} {5} · {6} {7})",
                    secNo++,
                    Loc.Pick(lang, "Ayrıntılı Denetim Bulguları", "Detailed DCP Inspection Findings", "Detaillierte DCP-Prüfergebnisse", "Resultados Detallados de DCP"),
                    deep.TotalChecks, Loc.Pick(lang, "Kontrol", "Checks", "Prüfungen", "Controles"),
                    deep.ErrorCount, Loc.Pick(lang, "Hata", "Errors", "Fehler", "Errores"),
                    deep.WarningCount, Loc.Pick(lang, "Uyarı", "Warnings", "Warnungen", "Avisos"));
                html.AppendFormat("<div class='a4-sec-title'>{0}</div>", H(sTitle));
                txt.AppendLine();
                txt.AppendLine("[" + sTitle + "]");

                if (deep.Issues.Count == 0)
                {
                    string okMsg = Loc.Pick(lang,
                        "✓ Tüm SMPTE/Interop yapısal, MXF başlık ve PKL SHA-1 bütünlük kontrolleri sıfır hata/uyarı ile geçti.",
                        "✓ All SMPTE/Interop structural, MXF wrapper, and PKL SHA-1 checks passed with zero issues.",
                        "✓ Alle SMPTE/Interop-Struktur-, MXF-Header- und PKL-SHA-1-Prüfungen ohne Fehler bestanden.",
                        "✓ Todas las comprobaciones estructurales SMPTE/Interop, MXF y PKL SHA-1 se superaron sin errores.");
                    html.AppendFormat("<div class='a4-box-ok'><div class='a4-ok-line'>{0}</div></div>", H(okMsg));
                    txt.AppendLine("  " + okMsg);
                }
                else
                {
                    string boxCls = deep.ErrorCount > 0 ? "a4-box-err" : "a4-box-warn";
                    html.AppendFormat("<div class='{0}'>", boxCls);
                    for (int i = 0; i < deep.Issues.Count; i++)
                    {
                        var it = deep.Issues[i];
                        if (i > 0) html.Append("<div class='a4-inner-hr'></div>");
                        string sevTr = it.Severity == "ERROR"
                            ? Loc.Pick(lang, "HATA", "ERROR", "FEHLER", "ERROR")
                            : Loc.Pick(lang, "UYARI", "WARNING", "WARNUNG", "AVISO");
                        html.AppendFormat("<div class='a4-issue-h'>{0:D2}  [{1}]  {2}  <span class='a4-code'>({3})</span></div>",
                            i + 1, H(sevTr), H(it.Title), H(it.Code));
                        html.AppendFormat("<div class='a4-issue-p'>{0} · {1}</div>", H(it.Message), H(it.PlayabilityNote));

                        txt.AppendLine(string.Format("  {0:D2}. [{1}] {2} ({3})", i + 1, sevTr, it.Title, it.Code));
                        txt.AppendLine("      " + it.Message);
                        txt.AppendLine("      Asset: " + it.Asset + " | " + it.PlayabilityNote);
                    }
                    html.Append("</div>");
                }
            }

            if (opts.IncludePassedChecks && hasDeep && deep.PassedChecks.Count > 0)
            {
                string sTitle = string.Format("{0:D2}   {1} ({2})",
                    secNo++,
                    Loc.Pick(lang, "Başarıyla Geçen Kontroller", "Passed Validation Checks", "Bestandene Prüfungen", "Controles Superados"),
                    deep.PassedChecks.Count);
                html.AppendFormat("<div class='a4-sec-title'>{0}</div><div class='a4-box-neutral'>", H(sTitle));
                txt.AppendLine();
                txt.AppendLine("[" + sTitle + "]");
                foreach (var p in deep.PassedChecks)
                {
                    html.AppendFormat("<div class='a4-pass-row'>✓  <strong>{0}</strong> — {1}</div>", H(p.Title), H(p.Description));
                    txt.AppendLine(string.Format("  ✓ {0} — {1}", p.Title, p.Description));
                }
                html.Append("</div>");
            }

            if (!hasSimple && !hasDeep)
            {
                string emptyMsg = Loc.Pick(lang,
                    "Henüz incelenmiş bir dosya veya DCP paketi bulunmuyor. Rapor oluşturmak için önce Basit İnceleme veya Ayrıntılı İnceleme ekranından analiz yapın.",
                    "No inspection data yet. Run Simple Inspection or Detailed DCP Inspection first to populate this live report.",
                    "Noch keine Prüfdaten vorhanden. Führen Sie zuerst eine Einfache oder Detaillierte Prüfung durch.",
                    "Aún no hay datos analizados. Ejecute primero una Inspección Simple o Detallada para generar el informe.");
                html.AppendFormat("<div class='a4-box-neutral' style='margin-top:18px'>{0}</div>", H(emptyMsg));
                txt.AppendLine(emptyMsg);
            }

            html.Append("<div class='a4-footer'>");
            html.AppendFormat("<span>{0}</span>",
                Loc.Pick(lang,
                    "CINEOPS · BAKSI v1.4.0 DCP Analiz Aracı ile oluşturulmuştur.",
                    "Generated by CINEOPS · BAKSI v1.4.0 DCP Analyzer.",
                    "Erstellt mit CINEOPS · BAKSI v1.4.0 DCP-Analysewerkzeug.",
                    "Generado con CINEOPS · BAKSI v1.4.0 Analizador DCP."));
            html.Append("<a class='a4-link' href='https://www.cineops.com.tr'>www.cineops.com.tr</a>");
            html.Append("</div></div>");

            txt.AppendLine();
            txt.AppendLine("------------------------------------------------------------------------");
            txt.AppendLine("CINEOPS · BAKSI v1.4.0  |  https://www.cineops.com.tr");

            return new ReportPreviewResponse
            {
                SuggestedTitle = suggested,
                EffectiveTitle = effTitle,
                HtmlPreview = html.ToString(),
                PlainText = txt.ToString(),
                HasAnyData = hasSimple || hasDeep
            };
        }

        private static void AppendCell(StringBuilder sb, string k, string v)
        {
            sb.AppendFormat("<div class='a4-cell'><div class='a4-cell-k'>{0}</div><div class='a4-cell-v'>{1}</div></div>", H(k), H(v));
        }

        private static string H(string s)
        {
            return WebUtility.HtmlEncode(s ?? "");
        }
    }
}
