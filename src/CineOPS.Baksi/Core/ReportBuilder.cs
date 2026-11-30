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
            bool en = string.Equals(lang, "en", StringComparison.OrdinalIgnoreCase);
            string suffix = en ? "Technical Check" : "Teknik Kontrol";

            string film = null;
            if (deep != null && deep.Cpls != null && deep.Cpls.Count > 0)
                film = SimplifyFilmTitle(deep.Cpls[0].ContentTitle);
            else if (simple != null && simple.Cpls != null && simple.Cpls.Count > 0)
                film = SimplifyFilmTitle(simple.Cpls[0].ContentTitle);
            else if (simple != null && simple.Kdms != null && simple.Kdms.Count > 0 && !string.IsNullOrWhiteSpace(simple.Kdms[0].ContentTitle))
                film = SimplifyFilmTitle(simple.Kdms[0].ContentTitle);
            else if (deep != null && !string.IsNullOrWhiteSpace(deep.FolderName))
                film = SimplifyFilmTitle(deep.FolderName);

            string mbSerial = null;
            if (simple != null && simple.Pems != null && simple.Pems.Count > 0)
                mbSerial = simple.Pems[0].Mediablock.SerialDisplay;
            else if (simple != null && simple.Kdms != null && simple.Kdms.Count == 1)
                mbSerial = simple.Kdms[0].Mediablock.SerialDisplay;
            else if (deep != null && deep.KdmInfo != null)
                mbSerial = deep.KdmInfo.Mediablock.SerialDisplay;

            if (!string.IsNullOrWhiteSpace(mbSerial) && mbSerial != "-")
            {
                // Strip parenthetical hex/extra display if present
                int paren = mbSerial.IndexOf('(');
                if (paren > 0) mbSerial = mbSerial.Substring(0, paren).Trim();
            }
            else
            {
                mbSerial = null;
            }

            if (!string.IsNullOrWhiteSpace(film) && !string.IsNullOrWhiteSpace(mbSerial))
                return string.Format("{0} — {1} {2}", film, mbSerial, suffix);
            if (!string.IsNullOrWhiteSpace(film))
                return string.Format("{0} — {1}", film, suffix);
            if (!string.IsNullOrWhiteSpace(mbSerial))
                return string.Format("MediaBlock {0} — {1}", mbSerial, suffix);

            return en ? "DCP & KDM Technical Check" : "DCP ve KDM Teknik Kontrol";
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
            bool en = string.Equals(opts.Language, "en", StringComparison.OrdinalIgnoreCase);

            bool hasSimple = simple != null && (simple.Cpls.Count > 0 || simple.Kdms.Count > 0 || simple.Pems.Count > 0);
            bool hasDeep = deep != null && deep.Ok;

            string suggested = SuggestTitle(simple, deep, opts.Language);
            string effTitle = !string.IsNullOrWhiteSpace(opts.CustomTitle) ? opts.CustomTitle.Trim() : suggested;
            string nowStr = DateTime.Now.ToString("dd.MM.yyyy HH:mm", CultureInfo.InvariantCulture);

            // Determine overall badge
            bool anyError = false;
            if (hasDeep && (!deep.Valid || deep.ErrorCount > 0)) anyError = true;
            if (hasSimple && simple.Compatibility.Visible && simple.Compatibility.Level == "error") anyError = true;

            string badgeText = anyError
                ? (en ? "✗ ISSUE DETECTED" : "✗ UYUMSUZ / HATALI")
                : (en ? "✓ VALID & COMPATIBLE" : "✓ GEÇERLİ VE UYUMLU");
            string badgeClass = anyError ? "rpt-badge-err" : "rpt-badge-ok";

            CplAnalysisItem primaryCpl = (hasDeep && deep.Cpls.Count > 0)
                ? deep.Cpls[0]
                : (hasSimple && simple.Cpls.Count > 0 ? simple.Cpls[0] : null);

            string subtitleLine = primaryCpl != null
                ? string.Format("{0}{1}  ·  {2}",
                    primaryCpl.ContentTitle,
                    hasDeep ? ("  ·  " + deep.TotalSizeHuman) : "",
                    hasDeep ? (deep.Standard + " " + deep.PackageType) : primaryCpl.Standard)
                : (en ? "Digital Cinema Certificate / KDM Inspection" : "Dijital Sinema Sertifika / KDM İncelemesi");

            StringBuilder html = new StringBuilder();
            StringBuilder txt = new StringBuilder();

            txt.AppendLine("========================================================================");
            txt.AppendLine("CINEOPS · BAKSI v1.0.0 — " + (en ? "DCP TECHNICAL VALIDATION REPORT" : "DCP TEKNİK DOĞRULAMA RAPORU"));
            txt.AppendLine("========================================================================");
            txt.AppendLine((en ? "Report Title : " : "Rapor Başlığı: ") + effTitle);
            txt.AppendLine((en ? "Date / Time  : " : "Tarih / Saat : ") + nowStr);
            txt.AppendLine((en ? "Status       : " : "Genel Durum  : ") + badgeText);
            txt.AppendLine("------------------------------------------------------------------------");

            html.Append("<div class='a4-sheet'>");
            html.Append("<div class='a4-top'>");
            html.Append("<div class='a4-brand'>");
            if (!string.IsNullOrEmpty(logoSvgDataUri))
                html.AppendFormat("<span class='a4-logo-pill'><img src='{0}' alt='CINEOPS'/></span>", logoSvgDataUri);
            else
                html.Append("<span class='a4-logo-pill'>CINEOPS</span>");
            html.Append("<span class='a4-ver'>BAKSI v1</span></div>");
            html.AppendFormat("<div class='a4-meta'>{0}  ·  {1}</div>",
                en ? "DCP TECHNICAL VALIDATION REPORT" : "DCP TEKNİK DOĞRULAMA RAPORU",
                H(nowStr));
            html.Append("</div><div class='a4-hr'></div>");

            html.Append("<div class='a4-title-row'>");
            html.AppendFormat("<div><div class='a4-h1'>{0}</div><div class='a4-sub'>{1}</div></div>", H(effTitle), H(subtitleLine));
            html.AppendFormat("<span class='a4-status {0}'>{1}</span>", badgeClass, H(badgeText));
            html.Append("</div>");

            int secNo = 1;

            // Section: CPL & Package Summary
            if (opts.IncludeCplSummary && (primaryCpl != null || hasDeep))
            {
                string sTitle = string.Format("{0:D2}   {1}", secNo++, en ? "Package & CPL Technical Summary" : "Paket ve CPL Teknik Özeti");
                html.AppendFormat("<div class='a4-sec-title'>{0}</div>", H(sTitle));
                txt.AppendLine();
                txt.AppendLine("[" + sTitle + "]");

                string v1 = primaryCpl != null ? (primaryCpl.ResolutionText + " · " + primaryCpl.FrameRateText) : "-";
                string v2 = primaryCpl != null ? (primaryCpl.SoundText + " · " + primaryCpl.DurationText) : "-";
                string v3 = hasDeep
                    ? (deep.HashVerified
                        ? string.Format("{0}/{1} {2}", deep.Assets.Count(a => a.Ok), deep.Assets.Count, en ? "Verified" : "Doğrulandı")
                        : (en ? "Fast Structural" : "Yapısal Kontrol"))
                    : (primaryCpl != null ? primaryCpl.Standard : "-");
                string v4 = primaryCpl != null
                    ? (primaryCpl.Encrypted ? (en ? "Encrypted (KDM)" : "Şifreli (KDM Gerekli)") : (en ? "Unencrypted (Clear)" : "Şifresiz (Açık)"))
                    : "-";

                html.Append("<div class='a4-grid4'>");
                AppendCell(html, en ? "PICTURE / RATE" : "GÖRÜNTÜ / KARE", v1);
                AppendCell(html, en ? "SOUND / DURATION" : "SES / SÜRE", v2);
                AppendCell(html, hasDeep ? "PKL SHA-1 HASH" : (en ? "STANDARD" : "STANDART"), v3);
                AppendCell(html, en ? "ENCRYPTION" : "ŞİFRELEME", v4);
                html.Append("</div>");

                if (primaryCpl != null)
                {
                    txt.AppendLine("  CPL          : " + primaryCpl.ContentTitle);
                    txt.AppendLine("  CPL UUID     : " + primaryCpl.CplId);
                    txt.AppendLine("  Görüntü/Kare : " + v1);
                    txt.AppendLine("  Ses / Süre   : " + v2);
                    txt.AppendLine("  Şifreleme    : " + v4);
                }
            }

            // Section: KDM & PEM Compatibility
            if (opts.IncludeCompatibility && hasSimple && (simple.Kdms.Count > 0 || simple.Pems.Count > 0))
            {
                string sTitle = string.Format("{0:D2}   {1}", secNo++,
                    en ? "CPL ↔ KDM ↔ PEM Compatibility & Certificates" : "CPL ↔ KDM ↔ PEM Uyumluluk ve Sertifika Bilgileri");
                html.AppendFormat("<div class='a4-sec-title'>{0}</div>", H(sTitle));
                txt.AppendLine();
                txt.AppendLine("[" + sTitle + "]");

                string boxCls = (simple.Compatibility.Visible && simple.Compatibility.Level == "error") ? "a4-box-err" : "a4-box-ok";
                html.AppendFormat("<div class='{0}'>", boxCls);

                foreach (var kdm in simple.Kdms)
                {
                    string cplLine = kdm.CplMatchState == "matched"
                        ? string.Format("✓ CPL UUID ({0}) {1}", kdm.TargetCplId, en ? "matched" : "doğrulandı")
                        : (kdm.CplMatchState == "none"
                            ? ("CPL UUID: " + kdm.TargetCplId)
                            : ("✗ " + kdm.CplMatchNote + " (" + kdm.TargetCplId + ")"));

                    html.AppendFormat("<div class='a4-kv-row'><span class='a4-k'>KDM ({0}):</span><span class='a4-v'>{1} · {2} ({3}) · dnQ: {4}</span></div>",
                        H(kdm.ValidityBadgeText),
                        H(kdm.Mediablock.Manufacturer),
                        H(kdm.Mediablock.ModelLabel),
                        H(kdm.Mediablock.SerialDisplay),
                        H(kdm.Mediablock.DeviceDnQualifier));
                    html.AppendFormat("<div class='a4-kv-row'><span class='a4-k'>{0}:</span><span class='a4-v'>{1}  |  {2}</span></div>",
                        en ? "Validity & CPL" : "Tarih ve CPL",
                        H(kdm.WindowCompactText),
                        H(cplLine));

                    txt.AppendLine(string.Format("  KDM Dosyası  : {0}", kdm.FileName));
                    txt.AppendLine(string.Format("  Hedef Cihaz  : {0} | {1} | Seri No: {2}", kdm.Mediablock.Manufacturer, kdm.Mediablock.ModelLabel, kdm.Mediablock.SerialDisplay));
                    txt.AppendLine(string.Format("  Cihaz dnQ    : {0}", kdm.Mediablock.DeviceDnQualifier));
                    txt.AppendLine(string.Format("  Tarih Aralığı: {0} ({1})", kdm.WindowCompactText, kdm.ValidityBadgeText));
                    txt.AppendLine(string.Format("  CPL Uyumu    : {0}", cplLine));
                }

                foreach (var pem in simple.Pems)
                {
                    html.AppendFormat("<div class='a4-kv-row'><span class='a4-k'>PEM Sertifika:</span><span class='a4-v'>{0} · {1} · MediaBlock: {2} · Cihaz dnQ: {3} · Üretici dnQ: {4}</span></div>",
                        H(pem.Mediablock.Manufacturer),
                        H(pem.Mediablock.ModelLabel),
                        H(pem.Mediablock.SerialDisplay),
                        H(pem.Mediablock.DeviceDnQualifier),
                        H(pem.Mediablock.IssuerDnQualifier));

                    txt.AppendLine(string.Format("  PEM Dosyası  : {0} ({1})", pem.FileName, pem.ValidityBadgeText));
                    txt.AppendLine(string.Format("  PEM Cihaz    : {0} | {1} | MediaBlock: {2}", pem.Mediablock.Manufacturer, pem.Mediablock.ModelLabel, pem.Mediablock.SerialDisplay));
                    txt.AppendLine(string.Format("  PEM Cihaz dnQ: {0}", pem.Mediablock.DeviceDnQualifier));
                    txt.AppendLine(string.Format("  Üretici dnQ  : {0}", pem.Mediablock.IssuerDnQualifier));
                }

                html.Append("</div>");
            }

            // Section: Deep DCP Inspection Issues
            if (opts.IncludeDeepIssues && hasDeep)
            {
                string sTitle = string.Format("{0:D2}   {1}  ({2} {3} · {4} {5} · {6} {7})",
                    secNo++,
                    en ? "Detailed DCP Inspection Findings" : "Ayrıntılı Denetim Bulguları",
                    deep.TotalChecks, en ? "Checks" : "Kontrol",
                    deep.ErrorCount, en ? "Errors" : "Hata",
                    deep.WarningCount, en ? "Warnings" : "Uyarı");
                html.AppendFormat("<div class='a4-sec-title'>{0}</div>", H(sTitle));
                txt.AppendLine();
                txt.AppendLine("[" + sTitle + "]");

                if (deep.Issues.Count == 0)
                {
                    string okMsg = en
                        ? "✓ All SMPTE/Interop structural, MXF wrapper, and PKL SHA-1 checks passed with zero issues."
                        : "✓ Tüm SMPTE/Interop yapısal, MXF başlık ve PKL SHA-1 bütünlük kontrolleri sıfır hata/uyarı ile geçti.";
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
                        string sevTr = it.Severity == "ERROR" ? (en ? "ERROR" : "HATA") : (en ? "WARNING" : "UYARI");
                        html.AppendFormat("<div class='a4-issue-h'>{0:D2}  [{1}]  {2}  <span class='a4-code'>({3})</span></div>",
                            i + 1, H(sevTr), H(it.Title), H(it.Code));
                        html.AppendFormat("<div class='a4-issue-p'>{0} · {1}</div>", H(it.Message), H(it.PlayabilityNote));

                        txt.AppendLine(string.Format("  {0:D2}. [{1}] {2} ({3})", i + 1, sevTr, it.Title, it.Code));
                        txt.AppendLine("      " + it.Message);
                        txt.AppendLine("      Varlık: " + it.Asset + " | Not: " + it.PlayabilityNote);
                    }
                    html.Append("</div>");
                }
            }

            // Optional Passed Checks list
            if (opts.IncludePassedChecks && hasDeep && deep.PassedChecks.Count > 0)
            {
                string sTitle = string.Format("{0:D2}   {1} ({2})",
                    secNo++,
                    en ? "Passed Validation Checks" : "Başarıyla Geçen Kontroller",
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
                string emptyMsg = en
                    ? "No inspection data yet. Run Simple Inspection or Detailed DCP Inspection first to populate this live report."
                    : "Henüz incelenmiş bir dosya veya DCP paketi bulunmuyor. Rapor oluşturmak için önce Basit İnceleme veya Ayrıntılı İnceleme ekranından analiz yapın.";
                html.AppendFormat("<div class='a4-box-neutral' style='margin-top:18px'>{0}</div>", H(emptyMsg));
                txt.AppendLine(emptyMsg);
            }

            html.Append("<div class='a4-footer'>");
            html.AppendFormat("<span>{0}</span>",
                en ? "Generated by CINEOPS · BAKSI v1 DCP Analyzer." : "CINEOPS · BAKSI v1 DCP Analiz Aracı ile oluşturulmuştur.");
            html.Append("<a class='a4-link' href='https://www.cineops.com.tr'>www.cineops.com.tr</a>");
            html.Append("</div></div>");

            txt.AppendLine();
            txt.AppendLine("------------------------------------------------------------------------");
            txt.AppendLine("CINEOPS · BAKSI v1 DCP Analiz Aracı  |  https://www.cineops.com.tr");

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
