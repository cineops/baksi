using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using CineOPS.Baksi.Core;

namespace CineOPS.Baksi.Mac
{
    public static class Program
    {
        public const string APP_VERSION = "1.4.0";
        public const string GITHUB_REPO_URL = "https://github.com/cineops/baksi";
        public const string GITHUB_API_LATEST = "https://api.github.com/repos/cineops/baksi/releases/latest";

        private static readonly object _stdoutLock = new object();
        private static readonly ScreenPemVault _screenVault = new ScreenPemVault();
        private static readonly SimpleAnalyzer _simpleAnalyzer = new SimpleAnalyzer();
        private static readonly JsonSerializerOptions _jsonOpts = new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            PropertyNameCaseInsensitive = true
        };

        private static DeepCheckResult _lastDeepResult;
        private static CancellationTokenSource _activeWorkCts;
        private static string _logoDataUri = "";
        private static string _thirdPartyPath = "";
        private static string _uiLang = "tr";

        public static void Main(string[] args)
        {
            Console.InputEncoding = new UTF8Encoding(false);
            Console.OutputEncoding = new UTF8Encoding(false);

            _simpleAnalyzer.SetVault(_screenVault);

            string resRoot = ResolveResourcesDirectory();
            string svgPath = Path.Combine(resRoot, "UI", "cineops-logo.svg");
            if (File.Exists(svgPath))
            {
                try
                {
                    _logoDataUri = "data:image/svg+xml;base64," + Convert.ToBase64String(File.ReadAllBytes(svgPath));
                }
                catch { }
            }
            _thirdPartyPath = Path.Combine(resRoot, "THIRD-PARTY-NOTICES.md");

            List<string> initialFiles = new List<string>();
            if (args != null)
            {
                foreach (string a in args)
                {
                    if (!string.IsNullOrWhiteSpace(a) && !a.StartsWith("-psn_", StringComparison.Ordinal) && (File.Exists(a) || Directory.Exists(a)))
                        initialFiles.Add(a);
                }
            }

            string line;
            while ((line = Console.ReadLine()) != null)
            {
                if (string.IsNullOrWhiteSpace(line)) continue;
                string captured = line;
                string[] initCopy = initialFiles.ToArray();
                initialFiles.Clear();
                _ = HandleMessageAsync(captured, initCopy);
            }

            CancelActiveWork();
        }

        private static string ResolveResourcesDirectory()
        {
            string baseDir = AppContext.BaseDirectory;
            // Inside CineOPS BAKSI.app/Contents/MacOS/ -> ../Resources/
            string macBundleRes = Path.GetFullPath(Path.Combine(baseDir, "..", "Resources"));
            if (Directory.Exists(Path.Combine(macBundleRes, "UI")))
                return macBundleRes;
            if (Directory.Exists(Path.Combine(baseDir, "UI")))
                return baseDir;
            return baseDir;
        }

        private static async Task HandleMessageAsync(string rawJson, string[] initialArgs)
        {
            try
            {
                using (JsonDocument doc = JsonDocument.Parse(rawJson))
                {
                    JsonElement root = doc.RootElement;
                    string action = root.TryGetProperty("action", out JsonElement aEl) ? (aEl.GetString() ?? "") : "";
                    if (root.TryGetProperty("lang", out JsonElement lEl) && lEl.ValueKind == JsonValueKind.String)
                        _uiLang = Loc.Normalize(lEl.GetString());

                    switch (action)
                    {
                        case "ui_ready":
                            PostToHost("app_init", new { appVersion = "v" + APP_VERSION });
                            PostToHost("vault_result", _screenVault.BuildResponse(_uiLang));
                            if (initialArgs != null && initialArgs.Length > 0)
                                PostToHost("simple_result", _simpleAnalyzer.AddPaths(initialArgs, _uiLang));
                            else
                                PostToHost("simple_result", _simpleAnalyzer.GetCurrent(_uiLang));
                            break;

                        case "set_lang":
                            PostToHost("vault_result", _screenVault.BuildResponse(_uiLang));
                            PostToHost("simple_result", _simpleAnalyzer.GetCurrent(_uiLang));
                            if (_lastDeepResult != null && _lastDeepResult.Ok)
                            {
                                _lastDeepResult = _lastDeepResult.ForLanguage(_uiLang);
                                PostToHost("deep_localized", _lastDeepResult);
                            }
                            break;

                        case "mac_drop_paths":
                            {
                                string mode = root.TryGetProperty("mode", out JsonElement mEl) ? (mEl.GetString() ?? "simple") : "simple";
                                string[] paths = ReadPathsArray(root);
                                if (paths.Length > 0)
                                {
                                    if (mode == "vault")
                                    {
                                        ImportIntoVaultAndNotify(paths);
                                    }
                                    else if (mode == "deep_vf" || mode == "deep_vf2")
                                    {
                                        string first = paths[0];
                                        string dir = Directory.Exists(first) ? first : Path.GetDirectoryName(first);
                                        if (!string.IsNullOrWhiteSpace(dir))
                                        {
                                            var vfProbe = DeepDcpValidator.ProbeDcpFolderQuick(dir, true);
                                            PostToHost("deep_slot_selected", new
                                            {
                                                slot = mode == "deep_vf2" ? "vf2" : "vf",
                                                path = vfProbe.Ok ? vfProbe.Path : dir,
                                                probe = vfProbe,
                                                suggestedOvPath = vfProbe.SuggestedOvPath ?? ""
                                            });
                                        }
                                    }
                                    else if (mode == "deep")
                                    {
                                        string ovSlot, vfSlot, vf2Slot, kdmXml;
                                        bool autoOv;
                                        DeepDcpValidator.ClassifyDroppedDeepInputs(paths, out ovSlot, out vfSlot, out vf2Slot, out kdmXml, out autoOv);
                                        PostToHost("deep_slots_dropped", new
                                        {
                                            ovPath = ovSlot,
                                            vfPath = vfSlot,
                                            vf2Path = vf2Slot,
                                            kdmPath = kdmXml,
                                            ovAutoDetected = autoOv
                                        });
                                    }
                                    else
                                    {
                                        PostToHost("simple_result", _simpleAnalyzer.AddPaths(paths, _uiLang));
                                    }
                                }
                            }
                            break;

                        case "deep_probe_picked":
                            {
                                string slot = root.TryGetProperty("slot", out JsonElement fEl) ? (fEl.GetString() ?? "ov") : "ov";
                                string picked = root.TryGetProperty("path", out JsonElement pEl) ? (pEl.GetString() ?? "") : "";
                                if (!string.IsNullOrWhiteSpace(picked))
                                {
                                    var pProbe = DeepDcpValidator.ProbeDcpFolderQuick(picked, true);
                                    PostToHost("deep_slot_selected", new
                                    {
                                        slot,
                                        path = pProbe.Ok ? pProbe.Path : picked,
                                        probe = pProbe,
                                        suggestedOvPath = pProbe.SuggestedOvPath ?? ""
                                    });
                                }
                            }
                            break;

                        case "simple_add_paths":
                            {
                                string[] paths = ReadPathsArray(root);
                                bool forceDcp = root.TryGetProperty("forceDcp", out JsonElement fdEl) && fdEl.ValueKind == JsonValueKind.True;
                                if (paths.Length > 0)
                                    PostToHost("simple_result", _simpleAnalyzer.AddPaths(paths, _uiLang, forceDcp));
                            }
                            break;

                        case "simple_remove_file":
                            {
                                string remPath = root.TryGetProperty("path", out JsonElement rp) ? rp.GetString() : "";
                                PostToHost("simple_result", _simpleAnalyzer.RemoveFile(remPath, _uiLang));
                            }
                            break;

                        case "simple_clear":
                            PostToHost("simple_result", _simpleAnalyzer.Clear(_uiLang));
                            break;

                        case "vault_add_paths":
                            {
                                string[] paths = ReadPathsArray(root);
                                string targetCid = root.TryGetProperty("cinemaId", out JsonElement vcEl) ? vcEl.GetString() : null;
                                if (paths.Length > 0)
                                    ImportIntoVaultAndNotify(paths, targetCid);
                            }
                            break;

                        case "vault_save_loaded_pem":
                            {
                                string pemPath = root.TryGetProperty("path", out JsonElement pp) ? pp.GetString() : "";
                                string targetCid = root.TryGetProperty("cinemaId", out JsonElement vcEl) ? vcEl.GetString() : null;
                                if (!string.IsNullOrWhiteSpace(pemPath))
                                    ImportIntoVaultAndNotify(new[] { pemPath }, targetCid);
                            }
                            break;

                        case "vault_set_active_cinema":
                            {
                                string cid = root.TryGetProperty("cinemaId", out JsonElement cidEl) ? cidEl.GetString() : ScreenPemVault.ALL_CINEMAS_ID;
                                PostToHost("vault_result", _screenVault.SetActiveCinema(cid, _uiLang));
                                PostToHost("simple_result", _simpleAnalyzer.GetCurrent(_uiLang));
                            }
                            break;

                        case "vault_create_cinema":
                            {
                                string cName = root.TryGetProperty("cinemaName", out JsonElement cnEl) ? cnEl.GetString() : "";
                                string city = root.TryGetProperty("city", out JsonElement ctEl) ? ctEl.GetString() : "";
                                string mail = root.TryGetProperty("kdmEmail", out JsonElement kmEl) ? kmEl.GetString() : "";
                                string createdId;
                                var vRes = _screenVault.CreateCinema(cName, city, mail, _uiLang, out createdId);
                                PostToHost("vault_result", vRes);
                                PostToHost("simple_result", _simpleAnalyzer.GetCurrent(_uiLang));
                            }
                            break;

                        case "vault_update_cinema":
                            {
                                string cid = root.TryGetProperty("cinemaId", out JsonElement cidEl) ? cidEl.GetString() : "";
                                string cName = root.TryGetProperty("cinemaName", out JsonElement cnEl) ? cnEl.GetString() : null;
                                string city = root.TryGetProperty("city", out JsonElement ctEl) ? ctEl.GetString() : null;
                                string mail = root.TryGetProperty("kdmEmail", out JsonElement kmEl) ? kmEl.GetString() : null;
                                PostToHost("vault_result", _screenVault.UpdateCinemaMeta(cid, cName, city, mail, _uiLang));
                                PostToHost("simple_result", _simpleAnalyzer.GetCurrent(_uiLang));
                            }
                            break;

                        case "vault_delete_cinema":
                            {
                                string cid = root.TryGetProperty("cinemaId", out JsonElement cidEl) ? cidEl.GetString() : "";
                                PostToHost("vault_result", _screenVault.DeleteCinema(cid, _uiLang));
                                PostToHost("simple_result", _simpleAnalyzer.GetCurrent(_uiLang));
                            }
                            break;

                        case "vault_export_chain_path":
                            {
                                string cid = root.TryGetProperty("cinemaId", out JsonElement cidEl) ? cidEl.GetString() : ScreenPemVault.ALL_CINEMAS_ID;
                                string outPath = root.TryGetProperty("path", out JsonElement opEl) ? opEl.GetString() : "";
                                if (!string.IsNullOrWhiteSpace(outPath))
                                {
                                    File.WriteAllText(outPath, _screenVault.ExportChainBackupJson(cid), new UTF8Encoding(false));
                                    PostToHost("toast", new
                                    {
                                        message = Loc.Pick(_uiLang,
                                            "✓ Sinema zinciri yedeği kaydedildi: ",
                                            "✓ Cinema chain backup saved: ",
                                            "✓ Kinoketten-Backup gespeichert: ",
                                            "✓ Respaldo de cines guardado: ") + Path.GetFileName(outPath)
                                    });
                                }
                            }
                            break;

                        case "vault_rename":
                            {
                                string vid = root.TryGetProperty("id", out JsonElement idEl) ? idEl.GetString() : "";
                                string sName = root.TryGetProperty("screenName", out JsonElement snEl) ? snEl.GetString() : "";
                                PostToHost("vault_result", _screenVault.RenameScreen(vid, sName, _uiLang));
                                PostToHost("simple_result", _simpleAnalyzer.GetCurrent(_uiLang));
                            }
                            break;

                        case "vault_replace_pem_path":
                            {
                                string vid = root.TryGetProperty("id", out JsonElement idEl) ? idEl.GetString() : "";
                                string filePath = root.TryGetProperty("path", out JsonElement fpEl) ? fpEl.GetString() : "";
                                if (!string.IsNullOrWhiteSpace(vid) && !string.IsNullOrWhiteSpace(filePath))
                                {
                                    bool replaced, hasConflict;
                                    var vRes = _screenVault.ReplaceScreenPem(vid, filePath, _uiLang, out replaced, out hasConflict);
                                    PostToHost("vault_result", vRes);
                                    PostToHost("simple_result", _simpleAnalyzer.GetCurrent(_uiLang));
                                    if (!hasConflict)
                                    {
                                        PostToHost("toast", new
                                        {
                                            message = replaced
                                                ? Loc.Pick(_uiLang, "Salon sertifikası güncellendi.", "Screen certificate updated.", "Saal-Zertifikat aktualisiert.", "Certificado de sala actualizado.")
                                                : Loc.Pick(_uiLang, "Geçerli bir X.509 .PEM sertifikası okunamadı.", "Could not parse a valid X.509 .PEM certificate.", "Kein gültiges X.509-.PEM-Zertifikat erkannt.", "No se pudo leer un certificado X.509 .PEM válido.")
                                        });
                                    }
                                }
                            }
                            break;

                        case "vault_move_device":
                            {
                                string srcScreenId = root.TryGetProperty("sourceScreenId", out JsonElement ssEl) ? ssEl.GetString() : "";
                                string dstCinemaId = root.TryGetProperty("targetCinemaId", out JsonElement tcEl) ? tcEl.GetString() : "";
                                string dstScreenId = root.TryGetProperty("targetScreenId", out JsonElement tsEl) ? tsEl.GetString() : "";
                                string newScrName = root.TryGetProperty("newScreenName", out JsonElement nsEl) ? nsEl.GetString() : "";
                                string optCertB64 = root.TryGetProperty("incomingRawCertBase64", out JsonElement cbEl) ? cbEl.GetString() : "";
                                string optFileName = root.TryGetProperty("incomingFileName", out JsonElement fnEl) ? fnEl.GetString() : "";

                                if (string.Equals(dstCinemaId, "__NEW__", StringComparison.OrdinalIgnoreCase))
                                {
                                    string newCinName = root.TryGetProperty("newCinemaName", out JsonElement ncEl) ? ncEl.GetString() : "";
                                    _screenVault.CreateCinema(newCinName, "", "", _uiLang, out dstCinemaId);
                                    dstScreenId = "NEW";
                                }

                                bool moved;
                                string moveMsg;
                                var vRes = _screenVault.MoveOrTransferDevice(
                                    srcScreenId, dstCinemaId, dstScreenId, newScrName, optCertB64, optFileName, _uiLang, out moved, out moveMsg);
                                PostToHost("vault_result", vRes);
                                PostToHost("simple_result", _simpleAnalyzer.GetCurrent(_uiLang));
                                if (!string.IsNullOrEmpty(moveMsg))
                                    PostToHost("toast", new { message = moveMsg });
                            }
                            break;

                        case "vault_remove":
                            {
                                string vid = root.TryGetProperty("id", out JsonElement idEl) ? idEl.GetString() : "";
                                PostToHost("vault_result", _screenVault.RemoveScreen(vid, _uiLang));
                                PostToHost("simple_result", _simpleAnalyzer.GetCurrent(_uiLang));
                            }
                            break;

                        case "vault_clear_all":
                            PostToHost("vault_result", _screenVault.ClearAll(_uiLang));
                            PostToHost("simple_result", _simpleAnalyzer.GetCurrent(_uiLang));
                            PostToHost("toast", new
                            {
                                message = Loc.Pick(_uiLang,
                                    "Kayıtlı tüm salon sertifikaları temizlendi.",
                                    "All saved screen certificates cleared.",
                                    "Alle gespeicherten Saal-Zertifikate gelöscht.",
                                    "Todos los certificados de sala guardados se han eliminado.")
                            });
                            break;

                        case "copy_text":
                            {
                                string txtCopy = root.TryGetProperty("text", out JsonElement ctEl) ? ctEl.GetString() : "";
                                if (!string.IsNullOrEmpty(txtCopy))
                                {
                                    PostToHost("mac_set_clipboard", new
                                    {
                                        text = txtCopy,
                                        toast = Loc.Pick(_uiLang,
                                            "Salon bilgileri düz metin (Text) olarak kopyalandı.",
                                            "Screen details copied as plain text.",
                                            "Saaldaten als Klartext kopiert.",
                                            "Datos de sala copiados como texto sin formato.")
                                    });
                                }
                            }
                            break;

                        case "reset_all":
                            CancelActiveWork();
                            _lastDeepResult = null;
                            PostToHost("simple_result", _simpleAnalyzer.Clear(_uiLang));
                            PostToHost("all_cleared", new
                            {
                                message = Loc.Pick(_uiLang,
                                    "Tüm inceleme ekranları sıfırlandı — yeni analize hazır.",
                                    "All inspection screens cleared — ready for a new check.",
                                    "Alle Prüfansichten zurückgesetzt — bereit für neue Analyse.",
                                    "Todas las pantallas se han limpiado — listo para nuevo análisis.")
                            });
                            break;

                        case "deep_speed_test":
                            {
                                string ovPath = root.TryGetProperty("ovPath", out JsonElement op) ? op.GetString() : "";
                                string vfPath = root.TryGetProperty("vfPath", out JsonElement vp) ? vp.GetString() : "";
                                string vf2Path = root.TryGetProperty("vf2Path", out JsonElement v2p) ? v2p.GetString() : "";
                                string primary = !string.IsNullOrWhiteSpace(ovPath) ? ovPath : (!string.IsNullOrWhiteSpace(vfPath) ? vfPath : vf2Path);
                                CancelActiveWork();
                                _activeWorkCts = new CancellationTokenSource();
                                CancellationToken ct = _activeWorkCts.Token;
                                SpeedTestResult stRes = await Task.Run(() => SpeedBenchmark.Run(primary, _uiLang, ct, ovPath, vfPath, vf2Path), ct);
                                PostToHost("speed_test_result", stRes);
                            }
                            break;

                        case "deep_start":
                            {
                                string ovPath = root.TryGetProperty("ovPath", out JsonElement op) ? op.GetString() : "";
                                string vfPath = root.TryGetProperty("vfPath", out JsonElement vp) ? vp.GetString() : "";
                                string vf2Path = root.TryGetProperty("vf2Path", out JsonElement v2p) ? v2p.GetString() : "";
                                string kdmPath = root.TryGetProperty("kdmPath", out JsonElement kp) ? kp.GetString() : "";
                                bool sha1 = !root.TryGetProperty("verifySha1", out JsonElement sp) || sp.GetBoolean();
                                string runLang = _uiLang;

                                CancelActiveWork();
                                _activeWorkCts = new CancellationTokenSource();
                                CancellationToken ct = _activeWorkCts.Token;

                                PostToHost("deep_progress", new
                                {
                                    pct = 1.0,
                                    stage = Loc.Pick(runLang,
                                        "Ayrıntılı DCP doğrulaması başlatılıyor...",
                                        "Starting detailed DCP validation...",
                                        "Detaillierte DCP-Prüfung wird gestartet...",
                                        "Iniciando validación detallada del DCP...")
                                });

                                var vaultSnapshot = _screenVault.GetViews(runLang, ScreenPemVault.ALL_CINEMAS_ID);
                                DeepCheckResult dRes = await Task.Run(() => DeepDcpValidator.ValidateSlots(
                                    ovPath,
                                    vfPath,
                                    vf2Path,
                                    kdmPath,
                                    sha1,
                                    runLang,
                                    (pct, stage) => PostToHost("deep_progress", new { pct, stage }),
                                    ct,
                                    vaultSnapshot,
                                    _screenVault));

                                if (dRes.Ok)
                                {
                                    dRes = dRes.ForLanguage(_uiLang);
                                    _lastDeepResult = dRes;
                                }
                                PostToHost("deep_result", dRes);
                            }
                            break;

                        case "deep_cancel":
                            CancelActiveWork();
                            break;

                        case "deep_clear":
                            CancelActiveWork();
                            _lastDeepResult = null;
                            PostToHost("deep_cleared", new { });
                            break;

                        case "report_preview":
                            {
                                ReportOptions rOpts = root.TryGetProperty("options", out JsonElement oEl)
                                    ? JsonSerializer.Deserialize<ReportOptions>(oEl.GetRawText(), _jsonOpts)
                                    : new ReportOptions { Language = _uiLang };
                                string rLang = Loc.Normalize(rOpts.Language);
                                var deepForPreview = _lastDeepResult != null ? _lastDeepResult.ForLanguage(rLang) : null;
                                var preview = ReportBuilder.Build(_simpleAnalyzer.GetCurrent(rLang), deepForPreview, rOpts, _logoDataUri);
                                PostToHost("report_preview_result", preview);
                            }
                            break;

                        case "report_copy":
                            {
                                ReportOptions rOpts = root.TryGetProperty("options", out JsonElement oEl)
                                    ? JsonSerializer.Deserialize<ReportOptions>(oEl.GetRawText(), _jsonOpts)
                                    : new ReportOptions { Language = _uiLang };
                                string rLang = Loc.Normalize(rOpts.Language);
                                var deepForCopy = _lastDeepResult != null ? _lastDeepResult.ForLanguage(rLang) : null;
                                var preview = ReportBuilder.Build(_simpleAnalyzer.GetCurrent(rLang), deepForCopy, rOpts, _logoDataUri);
                                PostToHost("mac_set_clipboard", new
                                {
                                    text = preview.PlainText,
                                    toast = Loc.Pick(_uiLang,
                                        "Rapor metin özeti panoya kopyalandı.",
                                        "Report summary copied to clipboard.",
                                        "Berichtszusammenfassung in die Zwischenablage kopiert.",
                                        "Resumen del informe copiado al portapapeles.")
                                });
                            }
                            break;

                        case "report_export":
                            {
                                ReportOptions rOpts = root.TryGetProperty("options", out JsonElement oEl)
                                    ? JsonSerializer.Deserialize<ReportOptions>(oEl.GetRawText(), _jsonOpts)
                                    : new ReportOptions { Language = _uiLang };
                                string rLang = Loc.Normalize(rOpts.Language);
                                var deepForExport = _lastDeepResult != null ? _lastDeepResult.ForLanguage(rLang) : null;
                                var built = ReportBuilder.Build(_simpleAnalyzer.GetCurrent(rLang), deepForExport, rOpts, _logoDataUri);
                                bool isPdf = !string.Equals(rOpts.Format, "TXT", StringComparison.OrdinalIgnoreCase);
                                string safeBase = MakeSafeFileName(built.EffectiveTitle);
                                PostToHost("mac_save_report", new
                                {
                                    isPdf,
                                    fileName = safeBase + (isPdf ? ".pdf" : ".txt"),
                                    plainText = built.PlainText,
                                    htmlPreview = built.HtmlPreview,
                                    lang = _uiLang
                                });
                            }
                            break;

                        case "show_licenses":
                            {
                                string txt = File.Exists(_thirdPartyPath)
                                    ? File.ReadAllText(_thirdPartyPath, Encoding.UTF8)
                                    : "MIT License — CINEOPS · BAKSI v" + APP_VERSION;
                                PostToHost("licenses_content", new { text = txt });
                            }
                            break;

                        case "check_updates":
                            {
                                UpdateCheckResponse upd = await CheckGitHubReleaseAsync(_uiLang);
                                PostToHost("update_result", upd);
                            }
                            break;
                    }
                }
            }
            catch (Exception ex)
            {
                PostToHost("toast", new { message = ex.Message });
            }
        }

        private static string[] ReadPathsArray(JsonElement root)
        {
            if (root.TryGetProperty("paths", out JsonElement pArr) && pArr.ValueKind == JsonValueKind.Array)
            {
                var list = JsonSerializer.Deserialize<string[]>(pArr.GetRawText(), _jsonOpts);
                return list ?? Array.Empty<string>();
            }
            return Array.Empty<string>();
        }

        private static string MakeSafeFileName(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return "BAKSI_Report";
            StringBuilder sb = new StringBuilder();
            char[] invalid = Path.GetInvalidFileNameChars();
            foreach (char ch in name)
            {
                if (ch == '/' || ch == ':' || Array.IndexOf(invalid, ch) >= 0) sb.Append('_');
                else sb.Append(ch);
            }
            return sb.ToString().Trim();
        }

        private static void ImportIntoVaultAndNotify(IEnumerable<string> paths, string targetCinemaId = null)
        {
            int added, updated, importedCinemas;
            var vRes = _screenVault.ImportPaths(paths, targetCinemaId, _uiLang, out added, out updated, out importedCinemas);
            PostToHost("vault_result", vRes);
            PostToHost("simple_result", _simpleAnalyzer.GetCurrent(_uiLang));

            string msg;
            int conflictCnt = vRes.Conflicts != null ? vRes.Conflicts.Count : 0;
            if (added == 0 && updated == 0 && importedCinemas == 0)
            {
                if (conflictCnt > 0)
                    return;
                msg = Loc.Pick(_uiLang,
                    "Geçerli bir X.509 .PEM sertifikası veya MERKÜT sinema paketi bulunamadı.",
                    "No valid X.509 .PEM certificate or MERKÜT cinema package found.",
                    "Kein gültiges X.509-.PEM-Zertifikat oder MERKÜT-Kinopaket gefunden.",
                    "No se encontró ningún certificado X.509 .PEM o paquete MERKÜT válido.");
            }
            else if (importedCinemas > 0)
            {
                msg = string.Format(
                    Loc.Pick(_uiLang,
                        "✓ {0} sinema içeri alındı ({1} salon eklendi, {2} güncellendi).",
                        "✓ {0} cinema(s) imported ({1} screen(s) added, {2} updated).",
                        "✓ {0} Kino(s) importiert ({1} Saal/Säle neu, {2} aktualisiert).",
                        "✓ {0} cine(s) importados ({1} salas nuevas, {2} actualizadas)."),
                    importedCinemas, added, updated);
            }
            else
            {
                msg = string.Format(
                    Loc.Pick(_uiLang,
                        "✓ Salonlarım güncellendi ({0} yeni eklendi, {1} güncellendi).",
                        "✓ My Screens updated ({0} added, {1} updated).",
                        "✓ Meine Säle aktualisiert ({0} neu, {1} aktualisiert).",
                        "✓ Mis Salas actualizadas ({0} nuevas, {1} actualizadas)."),
                    added, updated);
            }

            PostToHost("toast", new { message = msg });
        }

        private static async Task<UpdateCheckResponse> CheckGitHubReleaseAsync(string lang)
        {
            try
            {
                using (HttpClient http = new HttpClient { Timeout = TimeSpan.FromSeconds(4) })
                {
                    http.DefaultRequestHeaders.UserAgent.ParseAdd("CINEOPS-BAKSI-MAC/" + APP_VERSION);
                    HttpResponseMessage resp = await http.GetAsync(GITHUB_API_LATEST);
                    if ((int)resp.StatusCode == 404)
                    {
                        return new UpdateCheckResponse
                        {
                            State = "up_to_date",
                            CurrentVersion = "v" + APP_VERSION,
                            LatestVersion = "v" + APP_VERSION,
                            ReleaseUrl = GITHUB_REPO_URL,
                            Message = Loc.Pick(lang,
                                "En güncel sürümü (v" + APP_VERSION + ") kullanıyorsunuz.",
                                "You are using the latest version (v" + APP_VERSION + ").",
                                "Sie verwenden die aktuellste Version (v" + APP_VERSION + ").",
                                "Está utilizando la versión más reciente (v" + APP_VERSION + ").")
                        };
                    }
                    resp.EnsureSuccessStatusCode();
                    string json = await resp.Content.ReadAsStringAsync();
                    using (JsonDocument doc = JsonDocument.Parse(json))
                    {
                        string tag = doc.RootElement.TryGetProperty("tag_name", out JsonElement tEl) ? tEl.GetString() : ("v" + APP_VERSION);
                        string url = doc.RootElement.TryGetProperty("html_url", out JsonElement uEl) ? uEl.GetString() : GITHUB_REPO_URL;
                        string cleanTag = (tag ?? "").TrimStart('v', 'V');

                        Version curV, remoteV;
                        if (Version.TryParse(APP_VERSION, out curV) && Version.TryParse(cleanTag, out remoteV) && remoteV > curV)
                        {
                            return new UpdateCheckResponse
                            {
                                State = "update_available",
                                CurrentVersion = "v" + APP_VERSION,
                                LatestVersion = tag,
                                ReleaseUrl = url,
                                Message = string.Format(
                                    Loc.Pick(lang, "Yeni sürüm mevcut ({0})!", "New version available ({0})!", "Neue Version verfügbar ({0})!", "¡Nueva versión disponible ({0})!"),
                                    tag)
                            };
                        }

                        return new UpdateCheckResponse
                        {
                            State = "up_to_date",
                            CurrentVersion = "v" + APP_VERSION,
                            LatestVersion = tag,
                            ReleaseUrl = url,
                            Message = Loc.Pick(lang,
                                "En güncel sürümü (v" + APP_VERSION + ") kullanıyorsunuz.",
                                "You are using the latest version (v" + APP_VERSION + ").",
                                "Sie verwenden die aktuellste Version (v" + APP_VERSION + ").",
                                "Está utilizando la versión más reciente (v" + APP_VERSION + ").")
                        };
                    }
                }
            }
            catch
            {
                return new UpdateCheckResponse
                {
                    State = "offline",
                    CurrentVersion = "v" + APP_VERSION,
                    LatestVersion = "-",
                    ReleaseUrl = GITHUB_REPO_URL,
                    Message = Loc.Pick(lang,
                        "İnternet bağlantısı bulunamadı (Çevrimdışı kabin modu).",
                        "No internet connection (Offline booth mode).",
                        "Keine Internetverbindung (Offline-Kabinenmodus).",
                        "Sin conexión a internet (Modo cabina sin conexión).")
                };
            }
        }

        private static void CancelActiveWork()
        {
            try { _activeWorkCts?.Cancel(); } catch { }
        }

        private static void PostToHost(string type, object payload)
        {
            string line = JsonSerializer.Serialize(new { type, payload }, _jsonOpts);
            lock (_stdoutLock)
            {
                Console.Out.WriteLine(line);
                Console.Out.Flush();
            }
        }
    }
}
