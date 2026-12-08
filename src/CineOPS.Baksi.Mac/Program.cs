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
        public const string APP_VERSION = "1.2.0";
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
                                    else if (mode == "deep")
                                    {
                                        string first = paths[0];
                                        string dir = Directory.Exists(first) ? first : Path.GetDirectoryName(first);
                                        if (!string.IsNullOrWhiteSpace(dir))
                                            PostToHost("deep_folder_selected", new { field = "dcp", path = dir });
                                    }
                                    else
                                    {
                                        PostToHost("simple_result", _simpleAnalyzer.AddPaths(paths, _uiLang));
                                    }
                                }
                            }
                            break;

                        case "simple_add_paths":
                            {
                                string[] paths = ReadPathsArray(root);
                                if (paths.Length > 0)
                                    PostToHost("simple_result", _simpleAnalyzer.AddPaths(paths, _uiLang));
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
                                if (paths.Length > 0)
                                    ImportIntoVaultAndNotify(paths);
                            }
                            break;

                        case "vault_save_loaded_pem":
                            {
                                string pemPath = root.TryGetProperty("path", out JsonElement pp) ? pp.GetString() : "";
                                if (!string.IsNullOrWhiteSpace(pemPath))
                                    ImportIntoVaultAndNotify(new[] { pemPath });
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
                                    bool replaced;
                                    var vRes = _screenVault.ReplaceScreenPem(vid, filePath, _uiLang, out replaced);
                                    PostToHost("vault_result", vRes);
                                    PostToHost("simple_result", _simpleAnalyzer.GetCurrent(_uiLang));
                                    PostToHost("toast", new
                                    {
                                        message = replaced
                                            ? Loc.Pick(_uiLang, "Salon sertifikası güncellendi.", "Screen certificate updated.", "Saal-Zertifikat aktualisiert.", "Certificado de sala actualizado.")
                                            : Loc.Pick(_uiLang, "Geçerli bir X.509 .PEM sertifikası okunamadı.", "Could not parse a valid X.509 .PEM certificate.", "Kein gültiges X.509-.PEM-Zertifikat erkannt.", "No se pudo leer un certificado X.509 .PEM válido.")
                                    });
                                }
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
                                string dcpPath = root.TryGetProperty("dcpPath", out JsonElement dp) ? dp.GetString() : "";
                                CancelActiveWork();
                                _activeWorkCts = new CancellationTokenSource();
                                CancellationToken ct = _activeWorkCts.Token;
                                SpeedTestResult stRes = await Task.Run(() => SpeedBenchmark.Run(dcpPath, _uiLang, ct), ct);
                                PostToHost("speed_test_result", stRes);
                            }
                            break;

                        case "deep_start":
                            {
                                string dcpPath = root.TryGetProperty("dcpPath", out JsonElement dp) ? dp.GetString() : "";
                                string ovPath = root.TryGetProperty("ovPath", out JsonElement op) ? op.GetString() : "";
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

                                var vaultSnapshot = _screenVault.GetViews(runLang);
                                DeepCheckResult dRes = await Task.Run(() => DeepDcpValidator.Validate(
                                    dcpPath,
                                    ovPath,
                                    kdmPath,
                                    sha1,
                                    runLang,
                                    (pct, stage) => PostToHost("deep_progress", new { pct, stage }),
                                    ct,
                                    vaultSnapshot));

                                if (dRes.Ok) _lastDeepResult = dRes;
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
                                var preview = ReportBuilder.Build(_simpleAnalyzer.GetCurrent(rLang), _lastDeepResult, rOpts, _logoDataUri);
                                PostToHost("report_preview_result", preview);
                            }
                            break;

                        case "report_copy":
                            {
                                ReportOptions rOpts = root.TryGetProperty("options", out JsonElement oEl)
                                    ? JsonSerializer.Deserialize<ReportOptions>(oEl.GetRawText(), _jsonOpts)
                                    : new ReportOptions { Language = _uiLang };
                                string rLang = Loc.Normalize(rOpts.Language);
                                var preview = ReportBuilder.Build(_simpleAnalyzer.GetCurrent(rLang), _lastDeepResult, rOpts, _logoDataUri);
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
                                var built = ReportBuilder.Build(_simpleAnalyzer.GetCurrent(rLang), _lastDeepResult, rOpts, _logoDataUri);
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

        private static void ImportIntoVaultAndNotify(IEnumerable<string> paths)
        {
            int added, updated;
            var vRes = _screenVault.ImportPaths(paths, _uiLang, out added, out updated);
            PostToHost("vault_result", vRes);
            PostToHost("simple_result", _simpleAnalyzer.GetCurrent(_uiLang));

            string msg = (added == 0 && updated == 0)
                ? Loc.Pick(_uiLang,
                    "Geçerli bir X.509 .PEM / .CER / .CRT sertifikası bulunamadı.",
                    "No valid X.509 .PEM / .CER / .CRT certificate found.",
                    "Kein gültiges X.509-.PEM-/.CER-/.CRT-Zertifikat gefunden.",
                    "No se encontró ningún certificado X.509 .PEM / .CER / .CRT válido.")
                : string.Format(
                    Loc.Pick(_uiLang,
                        "✓ Salonlarım güncellendi ({0} yeni eklendi, {1} güncellendi).",
                        "✓ My Screens updated ({0} added, {1} updated).",
                        "✓ Meine Säle aktualisiert ({0} neu, {1} aktualisiert).",
                        "✓ Mis Salas actualizadas ({0} nuevas, {1} actualizadas)."),
                    added, updated);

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
