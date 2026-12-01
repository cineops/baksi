using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using CineOPS.Baksi.Core;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace CineOPS.Baksi
{
    public class MainForm : Form
    {
        public const string APP_VERSION = "1.1.0";
        public const string GITHUB_REPO_URL = "https://github.com/cineops/baksi";
        public const string GITHUB_API_LATEST = "https://api.github.com/repos/cineops/baksi/releases/latest";
        public const string CINEOPS_WEB_URL = "https://www.cineops.com.tr";

        private readonly string[] _initialArgs;
        private readonly WebView2 _webView;
        private readonly SimpleAnalyzer _simpleAnalyzer = new SimpleAnalyzer();
        private readonly JsonSerializerOptions _jsonOpts = new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            PropertyNameCaseInsensitive = true
        };

        private DeepCheckResult _lastDeepResult;
        private CancellationTokenSource _activeWorkCts;
        private string _logoDataUri = "";
        private string _uiLang = "tr";

        [DllImport("user32.dll")]
        private static extern bool ReleaseCapture();

        [DllImport("user32.dll")]
        private static extern IntPtr SendMessage(IntPtr hWnd, int msg, int wParam, int lParam);

        private const int WM_NCLBUTTONDOWN = 0xA1;
        private const int HTCAPTION = 0x02;

        public MainForm(string[] initialArgs)
        {
            _initialArgs = initialArgs;

            Text = "CINEOPS · BAKSI v1 — DCP Analyzer";
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.CenterScreen;
            Size = new Size(1320, 900);
            MinimumSize = new Size(1120, 760);
            BackColor = Color.FromArgb(245, 247, 251);

            string icoPath = Path.Combine(AppContext.BaseDirectory, "Assets", "baksi.ico");
            if (File.Exists(icoPath))
            {
                try { Icon = new Icon(icoPath); } catch { }
            }

            _webView = new WebView2
            {
                Dock = DockStyle.Fill,
                DefaultBackgroundColor = Color.FromArgb(245, 247, 251)
            };
            Controls.Add(_webView);

            Load += MainForm_Load;
        }

        protected override void WndProc(ref Message m)
        {
            const int WM_NCHITTEST = 0x84;
            const int HTLEFT = 10, HTRIGHT = 11, HTTOP = 12, HTTOPLEFT = 13, HTTOPRIGHT = 14, HTBOTTOM = 15, HTBOTTOMLEFT = 16, HTBOTTOMRIGHT = 17;

            if (m.Msg == WM_NCHITTEST && WindowState == FormWindowState.Normal)
            {
                base.WndProc(ref m);
                Point pt = PointToClient(new Point(m.LParam.ToInt32()));
                int grip = 6;
                if (pt.X <= grip && pt.Y <= grip) { m.Result = (IntPtr)HTTOPLEFT; return; }
                if (pt.X >= ClientSize.Width - grip && pt.Y <= grip) { m.Result = (IntPtr)HTTOPRIGHT; return; }
                if (pt.X <= grip && pt.Y >= ClientSize.Height - grip) { m.Result = (IntPtr)HTBOTTOMLEFT; return; }
                if (pt.X >= ClientSize.Width - grip && pt.Y >= ClientSize.Height - grip) { m.Result = (IntPtr)HTBOTTOMRIGHT; return; }
                if (pt.X <= grip) { m.Result = (IntPtr)HTLEFT; return; }
                if (pt.X >= ClientSize.Width - grip) { m.Result = (IntPtr)HTRIGHT; return; }
                if (pt.Y <= grip) { m.Result = (IntPtr)HTTOP; return; }
                if (pt.Y >= ClientSize.Height - grip) { m.Result = (IntPtr)HTBOTTOM; return; }
                return;
            }
            base.WndProc(ref m);
        }

        private async void MainForm_Load(object sender, EventArgs e)
        {
            try
            {
                string svgPath = Path.Combine(AppContext.BaseDirectory, "UI", "cineops-logo.svg");
                if (File.Exists(svgPath))
                {
                    string b64 = Convert.ToBase64String(File.ReadAllBytes(svgPath));
                    _logoDataUri = "data:image/svg+xml;base64," + b64;
                }

                string userDataDir = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "CINEOPS", "BAKSI", "WebView2");
                Directory.CreateDirectory(userDataDir);

                CoreWebView2Environment env = await CoreWebView2Environment.CreateAsync(null, userDataDir);
                await _webView.EnsureCoreWebView2Async(env);

                var settings = _webView.CoreWebView2.Settings;
                settings.AreDefaultContextMenusEnabled = true;
                settings.AreDevToolsEnabled = false;
                settings.IsStatusBarEnabled = false;
                settings.IsZoomControlEnabled = false;

                _webView.CoreWebView2.WebMessageReceived += CoreWebView2_WebMessageReceived;

                string uiDir = Path.Combine(AppContext.BaseDirectory, "UI");
                _webView.CoreWebView2.SetVirtualHostNameToFolderMapping(
                    "baksi.local",
                    uiDir,
                    CoreWebView2HostResourceAccessKind.Allow);

                _webView.CoreWebView2.Navigate("https://baksi.local/index.html");
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    "Microsoft Edge WebView2 runtime error:\n\n" + ex.Message,
                    "CINEOPS · BAKSI v1",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Error);
            }
        }

        private async void CoreWebView2_WebMessageReceived(object sender, CoreWebView2WebMessageReceivedEventArgs e)
        {
            try
            {
                using (JsonDocument doc = JsonDocument.Parse(e.WebMessageAsJson))
                {
                    JsonElement root = doc.RootElement;
                    string action = root.TryGetProperty("action", out JsonElement aEl) ? aEl.GetString() : "";
                    if (root.TryGetProperty("lang", out JsonElement lEl) && lEl.ValueKind == JsonValueKind.String)
                        _uiLang = Loc.Normalize(lEl.GetString());

                    switch (action)
                    {
                        case "ui_ready":
                            if (_initialArgs != null && _initialArgs.Length > 0)
                                PostToUi("simple_result", _simpleAnalyzer.AddPaths(_initialArgs, _uiLang));
                            else
                                PostToUi("simple_result", _simpleAnalyzer.GetCurrent(_uiLang));
                            break;

                        case "set_lang":
                            PostToUi("simple_result", _simpleAnalyzer.GetCurrent(_uiLang));
                            break;

                        case "win_drag":
                            ReleaseCapture();
                            SendMessage(Handle, WM_NCLBUTTONDOWN, HTCAPTION, 0);
                            break;

                        case "win_minimize":
                            WindowState = FormWindowState.Minimized;
                            break;

                        case "win_maximize":
                            WindowState = WindowState == FormWindowState.Maximized
                                ? FormWindowState.Normal
                                : FormWindowState.Maximized;
                            break;

                        case "win_close":
                            CancelActiveWork();
                            Close();
                            break;

                        case "drop_files":
                            if (e.AdditionalObjects != null && e.AdditionalObjects.Count > 0)
                            {
                                var droppedPaths = new List<string>();
                                foreach (object obj in e.AdditionalObjects)
                                {
                                    if (obj is CoreWebView2File wf && !string.IsNullOrWhiteSpace(wf.Path))
                                        droppedPaths.Add(wf.Path);
                                }
                                if (droppedPaths.Count > 0)
                                {
                                    string mode = root.TryGetProperty("mode", out JsonElement mEl) ? mEl.GetString() : "simple";
                                    if (mode == "deep")
                                    {
                                        string first = droppedPaths[0];
                                        string dir = Directory.Exists(first) ? first : Path.GetDirectoryName(first);
                                        if (!string.IsNullOrWhiteSpace(dir))
                                            PostToUi("deep_folder_selected", new { field = "dcp", path = dir });
                                    }
                                    else
                                    {
                                        PostToUi("simple_result", _simpleAnalyzer.AddPaths(droppedPaths, _uiLang));
                                    }
                                }
                            }
                            break;

                        case "simple_pick_files":
                            using (OpenFileDialog dlg = new OpenFileDialog())
                            {
                                dlg.Title = Loc.Pick(_uiLang,
                                    "CPL, KDM veya .PEM Sertifika Dosyalarını Seçin",
                                    "Select CPL, KDM, or .PEM Certificate Files",
                                    "CPL-, KDM- oder .PEM-Zertifikatsdateien auswählen",
                                    "Seleccionar archivos CPL, KDM o certificado .PEM");
                                dlg.Filter = "Cinema Files (*.xml;*.pem;*.cer;*.crt)|*.xml;*.pem;*.cer;*.crt|All Files (*.*)|*.*";
                                dlg.Multiselect = true;
                                if (dlg.ShowDialog(this) == DialogResult.OK)
                                    PostToUi("simple_result", _simpleAnalyzer.AddPaths(dlg.FileNames, _uiLang));
                            }
                            break;

                        case "simple_pick_folder":
                            using (FolderBrowserDialog fd = new FolderBrowserDialog())
                            {
                                fd.Description = Loc.Pick(_uiLang,
                                    "CPL, KDM veya .PEM içeren klasörü seçin",
                                    "Select folder containing CPL, KDM, or .PEM files",
                                    "Ordner mit CPL-, KDM- oder .PEM-Dateien auswählen",
                                    "Seleccionar carpeta con archivos CPL, KDM o .PEM");
                                if (fd.ShowDialog(this) == DialogResult.OK)
                                    PostToUi("simple_result", _simpleAnalyzer.AddPaths(new[] { fd.SelectedPath }, _uiLang));
                            }
                            break;

                        case "simple_add_paths":
                            if (root.TryGetProperty("paths", out JsonElement pArr) && pArr.ValueKind == JsonValueKind.Array)
                            {
                                var list = JsonSerializer.Deserialize<string[]>(pArr.GetRawText(), _jsonOpts);
                                PostToUi("simple_result", _simpleAnalyzer.AddPaths(list, _uiLang));
                            }
                            break;

                        case "simple_remove_file":
                            string remPath = root.TryGetProperty("path", out JsonElement rp) ? rp.GetString() : "";
                            PostToUi("simple_result", _simpleAnalyzer.RemoveFile(remPath, _uiLang));
                            break;

                        case "simple_clear":
                            PostToUi("simple_result", _simpleAnalyzer.Clear(_uiLang));
                            break;

                        case "reset_all":
                            CancelActiveWork();
                            _lastDeepResult = null;
                            PostToUi("simple_result", _simpleAnalyzer.Clear(_uiLang));
                            PostToUi("all_cleared", new
                            {
                                message = Loc.Pick(_uiLang,
                                    "Tüm inceleme ekranları sıfırlandı — yeni analize hazır.",
                                    "All inspection screens cleared — ready for a new check.",
                                    "Alle Prüfansichten zurückgesetzt — bereit für neue Analyse.",
                                    "Todas las pantallas se han limpiado — listo para nuevo análisis.")
                            });
                            break;

                        case "deep_pick_dcp":
                            using (FolderBrowserDialog fd = new FolderBrowserDialog())
                            {
                                fd.Description = Loc.Pick(_uiLang,
                                    "Doğrulanacak Ana DCP Klasörünü Seçin",
                                    "Select Target DCP Folder to Validate",
                                    "Zu prüfenden DCP-Ordner auswählen",
                                    "Seleccionar carpeta DCP a validar");
                                if (fd.ShowDialog(this) == DialogResult.OK)
                                    PostToUi("deep_folder_selected", new { field = "dcp", path = fd.SelectedPath });
                            }
                            break;

                        case "deep_pick_ov":
                            using (FolderBrowserDialog fd = new FolderBrowserDialog())
                            {
                                fd.Description = Loc.Pick(_uiLang,
                                    "VF Paketi İçin Ana OV Klasörünü Seçin (İsteğe Bağlı)",
                                    "Select Base OV Folder for VF Package (Optional)",
                                    "Basis-OV-Ordner für VF-Paket auswählen (Optional)",
                                    "Seleccionar carpeta OV base para paquete VF (Opcional)");
                                if (fd.ShowDialog(this) == DialogResult.OK)
                                    PostToUi("deep_folder_selected", new { field = "ov", path = fd.SelectedPath });
                            }
                            break;

                        case "deep_pick_kdm":
                            using (OpenFileDialog dlg = new OpenFileDialog())
                            {
                                dlg.Title = Loc.Pick(_uiLang,
                                    "Şifreli DCP ile Doğrulanacak KDM (.xml) Dosyasını Seçin",
                                    "Select KDM (.xml) File to Validate Against DCP",
                                    "KDM-Datei (.xml) für DCP-Prüfung auswählen",
                                    "Seleccionar archivo KDM (.xml) para validar con el DCP");
                                dlg.Filter = "KDM XML (*.xml)|*.xml|All Files (*.*)|*.*";
                                if (dlg.ShowDialog(this) == DialogResult.OK)
                                    PostToUi("deep_folder_selected", new { field = "kdm", path = dlg.FileName });
                            }
                            break;

                        case "deep_speed_test":
                            {
                                string dcpPath = root.TryGetProperty("dcpPath", out JsonElement dp) ? dp.GetString() : "";
                                CancelActiveWork();
                                _activeWorkCts = new CancellationTokenSource();
                                CancellationToken ct = _activeWorkCts.Token;
                                SpeedTestResult stRes = await Task.Run(() => SpeedBenchmark.Run(dcpPath, _uiLang, ct), ct);
                                PostToUi("speed_test_result", stRes);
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

                                PostToUi("deep_progress", new
                                {
                                    pct = 1.0,
                                    stage = Loc.Pick(runLang,
                                        "Ayrıntılı DCP doğrulaması başlatılıyor...",
                                        "Starting detailed DCP validation...",
                                        "Detaillierte DCP-Prüfung wird gestartet...",
                                        "Iniciando validación detallada del DCP...")
                                });

                                DeepCheckResult dRes = await Task.Run(() => DeepDcpValidator.Validate(
                                    dcpPath,
                                    ovPath,
                                    kdmPath,
                                    sha1,
                                    runLang,
                                    (pct, stage) => BeginInvoke(new Action(() => PostToUi("deep_progress", new { pct, stage }))),
                                    ct));

                                if (dRes.Ok) _lastDeepResult = dRes;
                                PostToUi("deep_result", dRes);
                            }
                            break;

                        case "deep_cancel":
                            CancelActiveWork();
                            break;

                        case "deep_clear":
                            CancelActiveWork();
                            _lastDeepResult = null;
                            PostToUi("deep_cleared", new { });
                            break;

                        case "report_preview":
                            {
                                ReportOptions rOpts = root.TryGetProperty("options", out JsonElement oEl)
                                    ? JsonSerializer.Deserialize<ReportOptions>(oEl.GetRawText(), _jsonOpts)
                                    : new ReportOptions { Language = _uiLang };
                                string rLang = Loc.Normalize(rOpts.Language);
                                var preview = ReportBuilder.Build(_simpleAnalyzer.GetCurrent(rLang), _lastDeepResult, rOpts, _logoDataUri);
                                PostToUi("report_preview_result", preview);
                            }
                            break;

                        case "report_copy":
                            {
                                ReportOptions rOpts = root.TryGetProperty("options", out JsonElement oEl)
                                    ? JsonSerializer.Deserialize<ReportOptions>(oEl.GetRawText(), _jsonOpts)
                                    : new ReportOptions { Language = _uiLang };
                                string rLang = Loc.Normalize(rOpts.Language);
                                var preview = ReportBuilder.Build(_simpleAnalyzer.GetCurrent(rLang), _lastDeepResult, rOpts, _logoDataUri);
                                Clipboard.SetText(preview.PlainText, TextDataFormat.UnicodeText);
                                PostToUi("toast", new
                                {
                                    message = Loc.Pick(_uiLang,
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
                                await ExportReportAsync(rOpts);
                            }
                            break;

                        case "show_licenses":
                            {
                                string licPath = Path.Combine(AppContext.BaseDirectory, "THIRD-PARTY-NOTICES.md");
                                string txt = File.Exists(licPath)
                                    ? File.ReadAllText(licPath, Encoding.UTF8)
                                    : "MIT License — CINEOPS · BAKSI v" + APP_VERSION;
                                PostToUi("licenses_content", new { text = txt });
                            }
                            break;

                        case "check_updates":
                            {
                                UpdateCheckResponse upd = await CheckGitHubReleaseAsync(_uiLang);
                                PostToUi("update_result", upd);
                            }
                            break;

                        case "open_url":
                            {
                                string url = root.TryGetProperty("url", out JsonElement uEl) ? uEl.GetString() : CINEOPS_WEB_URL;
                                if (!string.IsNullOrWhiteSpace(url) &&
                                    (url.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ||
                                     url.StartsWith("http://", StringComparison.OrdinalIgnoreCase)))
                                {
                                    Process.Start(new ProcessStartInfo { FileName = url, UseShellExecute = true });
                                }
                            }
                            break;
                    }
                }
            }
            catch (Exception ex)
            {
                PostToUi("toast", new { message = ex.Message });
            }
        }

        private async Task ExportReportAsync(ReportOptions opts)
        {
            string rLang = Loc.Normalize(opts.Language);
            var built = ReportBuilder.Build(_simpleAnalyzer.GetCurrent(rLang), _lastDeepResult, opts, _logoDataUri);
            string safeBase = MakeSafeFileName(built.EffectiveTitle);
            bool isPdf = !string.Equals(opts.Format, "TXT", StringComparison.OrdinalIgnoreCase);

            using (SaveFileDialog sfd = new SaveFileDialog())
            {
                sfd.Title = Loc.Pick(_uiLang,
                    "Teknik Doğrulama Raporunu Dışa Aktar",
                    "Export Technical Validation Report",
                    "Technischen Prüfbericht exportieren",
                    "Exportar informe de validación técnica");
                sfd.FileName = safeBase + (isPdf ? ".pdf" : ".txt");
                sfd.Filter = isPdf ? "PDF (*.pdf)|*.pdf" : "TXT (*.txt)|*.txt";

                if (sfd.ShowDialog(this) != DialogResult.OK)
                    return;

                if (!isPdf)
                {
                    await File.WriteAllTextAsync(sfd.FileName, built.PlainText, new UTF8Encoding(false));
                    PostToUi("toast", new
                    {
                        message = Loc.Pick(_uiLang,
                            "TXT raporu kaydedildi: ",
                            "TXT report saved: ",
                            "TXT-Bericht gespeichert: ",
                            "Informe TXT guardado: ") + Path.GetFileName(sfd.FileName),
                        canClear = true
                    });
                    return;
                }

                CoreWebView2PrintSettings ps = _webView.CoreWebView2.Environment.CreatePrintSettings();
                ps.ShouldPrintBackgrounds = true;
                ps.ShouldPrintHeaderAndFooter = false;
                ps.PageWidth = 8.27;
                ps.PageHeight = 11.69;
                ps.MarginTop = 0.35;
                ps.MarginBottom = 0.35;
                ps.MarginLeft = 0.35;
                ps.MarginRight = 0.35;

                bool ok = await _webView.CoreWebView2.PrintToPdfAsync(sfd.FileName, ps);
                PostToUi("toast", new
                {
                    message = ok
                        ? (Loc.Pick(_uiLang,
                            "PDF raporu kaydedildi: ",
                            "PDF report saved: ",
                            "PDF-Bericht gespeichert: ",
                            "Informe PDF guardado: ") + Path.GetFileName(sfd.FileName))
                        : Loc.Pick(_uiLang, "PDF oluşturma hatası.", "Failed to generate PDF.", "Fehler beim PDF-Export.", "Error al generar PDF."),
                    canClear = ok
                });
            }
        }

        private static string MakeSafeFileName(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return "BAKSI_Report";
            StringBuilder sb = new StringBuilder();
            foreach (char ch in name)
            {
                if (Array.IndexOf(Path.GetInvalidFileNameChars(), ch) >= 0) sb.Append('_');
                else sb.Append(ch);
            }
            return sb.ToString().Trim();
        }

        private static async Task<UpdateCheckResponse> CheckGitHubReleaseAsync(string lang)
        {
            try
            {
                using (HttpClient http = new HttpClient { Timeout = TimeSpan.FromSeconds(4) })
                {
                    http.DefaultRequestHeaders.UserAgent.ParseAdd("CINEOPS-BAKSI/" + APP_VERSION);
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

        private void CancelActiveWork()
        {
            try { _activeWorkCts?.Cancel(); } catch { }
        }

        private void PostToUi(string type, object payload)
        {
            if (_webView?.CoreWebView2 == null) return;
            string json = JsonSerializer.Serialize(new { type, payload }, _jsonOpts);
            _webView.CoreWebView2.PostWebMessageAsJson(json);
        }
    }
}
