using System;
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
        public const string APP_VERSION = "1.0.0";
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

        [DllImport("user32.dll")]
        private static extern bool ReleaseCapture();

        [DllImport("user32.dll")]
        private static extern IntPtr SendMessage(IntPtr hWnd, int msg, int wParam, int lParam);

        private const int WM_NCLBUTTONDOWN = 0xA1;
        private const int HTCAPTION = 0x02;

        public MainForm(string[] initialArgs)
        {
            _initialArgs = initialArgs;

            Text = "CINEOPS · BAKSI v1 — DCP Analiz Aracı";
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

        // Native edge resize support for frameless 1320x900 window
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
                settings.AreDefaultContextMenusEnabled = true; // Enables Copy on selected text!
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
                    "Microsoft Edge WebView2 çalışma zamanı başlatılamadı:\n\n" + ex.Message +
                    "\n\nWindows 10/11 üzerinde WebView2 Runtime kurulu olduğundan emin olun.",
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

                    switch (action)
                    {
                        case "ui_ready":
                            if (_initialArgs != null && _initialArgs.Length > 0)
                            {
                                var initRes = _simpleAnalyzer.AddPaths(_initialArgs);
                                PostToUi("simple_result", initRes);
                            }
                            else
                            {
                                PostToUi("simple_result", _simpleAnalyzer.GetCurrent());
                            }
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
                                var droppedPaths = new System.Collections.Generic.List<string>();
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
                                        PostToUi("simple_result", _simpleAnalyzer.AddPaths(droppedPaths));
                                    }
                                }
                            }
                            break;

                        case "simple_pick_files":
                            using (OpenFileDialog dlg = new OpenFileDialog())
                            {
                                dlg.Title = "CPL, KDM veya .PEM Sertifika Dosyalarını Seçin";
                                dlg.Filter = "Sinema Dosyaları (*.xml;*.pem;*.cer;*.crt)|*.xml;*.pem;*.cer;*.crt|Tüm Dosyalar (*.*)|*.*";
                                dlg.Multiselect = true;
                                if (dlg.ShowDialog(this) == DialogResult.OK)
                                {
                                    PostToUi("simple_result", _simpleAnalyzer.AddPaths(dlg.FileNames));
                                }
                            }
                            break;

                        case "simple_pick_folder":
                            using (FolderBrowserDialog fd = new FolderBrowserDialog())
                            {
                                fd.Description = "CPL, KDM veya .PEM içeren klasörü seçin";
                                if (fd.ShowDialog(this) == DialogResult.OK)
                                {
                                    PostToUi("simple_result", _simpleAnalyzer.AddPaths(new[] { fd.SelectedPath }));
                                }
                            }
                            break;

                        case "simple_add_paths":
                            if (root.TryGetProperty("paths", out JsonElement pArr) && pArr.ValueKind == JsonValueKind.Array)
                            {
                                var list = JsonSerializer.Deserialize<string[]>(pArr.GetRawText(), _jsonOpts);
                                PostToUi("simple_result", _simpleAnalyzer.AddPaths(list));
                            }
                            break;

                        case "simple_remove_file":
                            string remPath = root.TryGetProperty("path", out JsonElement rp) ? rp.GetString() : "";
                            PostToUi("simple_result", _simpleAnalyzer.RemoveFile(remPath));
                            break;

                        case "simple_clear":
                            PostToUi("simple_result", _simpleAnalyzer.Clear());
                            break;

                        case "deep_pick_dcp":
                            using (FolderBrowserDialog fd = new FolderBrowserDialog())
                            {
                                fd.Description = "Doğrulanacak Ana DCP Klasörünü Seçin";
                                if (fd.ShowDialog(this) == DialogResult.OK)
                                {
                                    PostToUi("deep_folder_selected", new { field = "dcp", path = fd.SelectedPath });
                                }
                            }
                            break;

                        case "deep_pick_ov":
                            using (FolderBrowserDialog fd = new FolderBrowserDialog())
                            {
                                fd.Description = "VF Paketi İçin Ana OV Klasörünü Seçin (İsteğe Bağlı)";
                                if (fd.ShowDialog(this) == DialogResult.OK)
                                {
                                    PostToUi("deep_folder_selected", new { field = "ov", path = fd.SelectedPath });
                                }
                            }
                            break;

                        case "deep_pick_kdm":
                            using (OpenFileDialog dlg = new OpenFileDialog())
                            {
                                dlg.Title = "Şifreli DCP ile Doğrulanacak KDM (.xml) Dosyasını Seçin";
                                dlg.Filter = "KDM XML Dosyası (*.xml)|*.xml|Tüm Dosyalar (*.*)|*.*";
                                if (dlg.ShowDialog(this) == DialogResult.OK)
                                {
                                    PostToUi("deep_folder_selected", new { field = "kdm", path = dlg.FileName });
                                }
                            }
                            break;

                        case "deep_speed_test":
                            {
                                string dcpPath = root.TryGetProperty("dcpPath", out JsonElement dp) ? dp.GetString() : "";
                                CancelActiveWork();
                                _activeWorkCts = new CancellationTokenSource();
                                CancellationToken ct = _activeWorkCts.Token;
                                PostToUi("speed_test_started", new { dcpPath });
                                SpeedTestResult stRes = await Task.Run(() => SpeedBenchmark.Run(dcpPath, ct), ct);
                                PostToUi("speed_test_result", stRes);
                            }
                            break;

                        case "deep_start":
                            {
                                string dcpPath = root.TryGetProperty("dcpPath", out JsonElement dp) ? dp.GetString() : "";
                                string ovPath = root.TryGetProperty("ovPath", out JsonElement op) ? op.GetString() : "";
                                string kdmPath = root.TryGetProperty("kdmPath", out JsonElement kp) ? kp.GetString() : "";
                                bool sha1 = !root.TryGetProperty("verifySha1", out JsonElement sp) || sp.GetBoolean();

                                CancelActiveWork();
                                _activeWorkCts = new CancellationTokenSource();
                                CancellationToken ct = _activeWorkCts.Token;

                                PostToUi("deep_progress", new { pct = 1.0, stage = "Ayrıntılı DCP doğrulaması başlatılıyor..." });

                                DeepCheckResult dRes = await Task.Run(() => DeepDcpValidator.Validate(
                                    dcpPath,
                                    ovPath,
                                    kdmPath,
                                    sha1,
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
                                    : new ReportOptions();
                                var preview = ReportBuilder.Build(_simpleAnalyzer.GetCurrent(), _lastDeepResult, rOpts, _logoDataUri);
                                PostToUi("report_preview_result", preview);
                            }
                            break;

                        case "report_copy":
                            {
                                ReportOptions rOpts = root.TryGetProperty("options", out JsonElement oEl)
                                    ? JsonSerializer.Deserialize<ReportOptions>(oEl.GetRawText(), _jsonOpts)
                                    : new ReportOptions();
                                var preview = ReportBuilder.Build(_simpleAnalyzer.GetCurrent(), _lastDeepResult, rOpts, _logoDataUri);
                                Clipboard.SetText(preview.PlainText, TextDataFormat.UnicodeText);
                                PostToUi("toast", new { message = "Rapor metin özeti panoya kopyalandı." });
                            }
                            break;

                        case "report_export":
                            {
                                ReportOptions rOpts = root.TryGetProperty("options", out JsonElement oEl)
                                    ? JsonSerializer.Deserialize<ReportOptions>(oEl.GetRawText(), _jsonOpts)
                                    : new ReportOptions();
                                await ExportReportAsync(rOpts);
                            }
                            break;

                        case "show_licenses":
                            {
                                string licPath = Path.Combine(AppContext.BaseDirectory, "THIRD-PARTY-NOTICES.md");
                                string txt = File.Exists(licPath)
                                    ? File.ReadAllText(licPath, Encoding.UTF8)
                                    : "MIT License — CINEOPS · BAKSI v1.0.0";
                                PostToUi("licenses_content", new { text = txt });
                            }
                            break;

                        case "check_updates":
                            {
                                UpdateCheckResponse upd = await CheckGitHubReleaseAsync();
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
                PostToUi("toast", new { message = "İşlem hatası: " + ex.Message });
            }
        }

        private async Task ExportReportAsync(ReportOptions opts)
        {
            var built = ReportBuilder.Build(_simpleAnalyzer.GetCurrent(), _lastDeepResult, opts, _logoDataUri);
            string safeBase = MakeSafeFileName(built.EffectiveTitle);
            bool isPdf = !string.Equals(opts.Format, "TXT", StringComparison.OrdinalIgnoreCase);

            using (SaveFileDialog sfd = new SaveFileDialog())
            {
                sfd.Title = "Teknik Doğrulama Raporunu Dışa Aktar";
                sfd.FileName = safeBase + (isPdf ? ".pdf" : ".txt");
                sfd.Filter = isPdf
                    ? "PDF Raporu (*.pdf)|*.pdf"
                    : "Düz Metin Raporu (*.txt)|*.txt";

                if (sfd.ShowDialog(this) != DialogResult.OK)
                    return;

                if (!isPdf)
                {
                    await File.WriteAllTextAsync(sfd.FileName, built.PlainText, new UTF8Encoding(false));
                    PostToUi("toast", new { message = "TXT raporu kaydedildi: " + Path.GetFileName(sfd.FileName) });
                    return;
                }

                // Print only the A4 report sheet cleanly using WebView2's built-in Chromium PDF engine (@media print)
                CoreWebView2PrintSettings ps = _webView.CoreWebView2.Environment.CreatePrintSettings();
                ps.ShouldPrintBackgrounds = true;
                ps.ShouldPrintHeaderAndFooter = false;
                ps.PageWidth = 8.27;   // A4 width in inches
                ps.PageHeight = 11.69; // A4 height in inches
                ps.MarginTop = 0.35;
                ps.MarginBottom = 0.35;
                ps.MarginLeft = 0.35;
                ps.MarginRight = 0.35;

                bool ok = await _webView.CoreWebView2.PrintToPdfAsync(sfd.FileName, ps);
                PostToUi("toast", new
                {
                    message = ok
                        ? ("PDF raporu kaydedildi: " + Path.GetFileName(sfd.FileName))
                        : "PDF oluşturulurken bir hata meydana geldi."
                });
            }
        }

        private static string MakeSafeFileName(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return "BAKSI_Teknik_Kontrol";
            StringBuilder sb = new StringBuilder();
            foreach (char ch in name)
            {
                if (Array.IndexOf(Path.GetInvalidFileNameChars(), ch) >= 0) sb.Append('_');
                else sb.Append(ch);
            }
            return sb.ToString().Trim();
        }

        // Strict user-initiated-only GitHub Releases check (never runs automatically in background)
        private static async Task<UpdateCheckResponse> CheckGitHubReleaseAsync()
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
                            Message = "En güncel sürümü (v" + APP_VERSION + ") kullanıyorsunuz."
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
                                Message = string.Format("Yeni sürüm mevcut ({0})! İndirme sayfasını açabilirsiniz.", tag)
                            };
                        }

                        return new UpdateCheckResponse
                        {
                            State = "up_to_date",
                            CurrentVersion = "v" + APP_VERSION,
                            LatestVersion = tag,
                            ReleaseUrl = url,
                            Message = "En güncel sürümü (v" + APP_VERSION + ") kullanıyorsunuz."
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
                    Message = "İnternet bağlantısı bulunamadı (Çevrimdışı kabin modu)."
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
