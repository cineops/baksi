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
        public const string APP_VERSION = "1.4.0";
        public const string GITHUB_REPO_URL = "https://github.com/cineops/baksi";
        public const string GITHUB_API_LATEST = "https://api.github.com/repos/cineops/baksi/releases/latest";
        public const string CINEOPS_WEB_URL = "https://www.cineops.com.tr";

        private readonly string[] _initialArgs;
        private readonly WebView2 _webView;
        private readonly ScreenPemVault _screenVault = new ScreenPemVault();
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

        [DllImport("user32.dll")]
        private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint dwFlags);

        [DllImport("user32.dll", CharSet = CharSet.Auto)]
        private static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFO lpmi);

        private const int WM_NCLBUTTONDOWN = 0xA1;
        private const int HTCAPTION = 0x02;
        private const int WM_GETMINMAXINFO = 0x0024;
        private const uint MONITOR_DEFAULTTONEAREST = 0x00000002;

        [StructLayout(LayoutKind.Sequential)]
        private struct POINT
        {
            public int X;
            public int Y;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct MINMAXINFO
        {
            public POINT ptReserved;
            public POINT ptMaxSize;
            public POINT ptMaxPosition;
            public POINT ptMinTrackSize;
            public POINT ptMaxTrackSize;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct RECT
        {
            public int Left;
            public int Top;
            public int Right;
            public int Bottom;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
        private struct MONITORINFO
        {
            public int cbSize;
            public RECT rcMonitor;
            public RECT rcWork;
            public uint dwFlags;
        }

        public MainForm(string[] initialArgs)
        {
            _initialArgs = initialArgs;
            _simpleAnalyzer.SetVault(_screenVault);

            Text = "CINEOPS · BAKSI v" + APP_VERSION + " — DCP Analyzer";
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            Size = new Size(1320, 860);
            MinimumSize = new Size(1024, 640);
            BackColor = Color.FromArgb(245, 247, 251);
            FitWindowToWorkingArea(centerWindow: true);

            bool iconLoaded = false;
            try
            {
                using (Stream s = typeof(MainForm).Assembly.GetManifestResourceStream("Baksi.Assets.baksi.ico"))
                {
                    if (s != null) { Icon = new Icon(s); iconLoaded = true; }
                }
            }
            catch { }
            if (!iconLoaded)
            {
                try
                {
                    string exePath = Environment.ProcessPath;
                    if (!string.IsNullOrWhiteSpace(exePath) && File.Exists(exePath))
                        Icon = Icon.ExtractAssociatedIcon(exePath);
                }
                catch { }
            }
            Task.Run(() => DesktopShortcutHelper.NotifyShellExeIconRefresh());

            _webView = new WebView2
            {
                Dock = DockStyle.Fill,
                DefaultBackgroundColor = Color.FromArgb(245, 247, 251)
            };
            Controls.Add(_webView);

            Load += MainForm_Load;
            Shown += (s, ev) =>
            {
                FitWindowToWorkingArea(centerWindow: true);
                UpdateAdaptiveWebViewZoom();
            };
            Resize += (s, ev) => UpdateAdaptiveWebViewZoom();
            DpiChanged += (s, ev) =>
            {
                FitWindowToWorkingArea(centerWindow: false);
                UpdateAdaptiveWebViewZoom();
            };
        }

        private void FitWindowToWorkingArea(bool centerWindow)
        {
            try
            {
                Screen scr = IsHandleCreated ? Screen.FromHandle(Handle) : Screen.PrimaryScreen;
                if (scr == null) return;
                Rectangle wa = scr.WorkingArea;
                if (wa.Width <= 0 || wa.Height <= 0) return;

                int margin = wa.Height <= 900 ? 12 : 24;
                int maxW = Math.Max(800, wa.Width - margin);
                int maxH = Math.Max(560, wa.Height - margin);

                if (MinimumSize.Width > maxW || MinimumSize.Height > maxH)
                {
                    MinimumSize = new Size(Math.Min(MinimumSize.Width, maxW), Math.Min(MinimumSize.Height, maxH));
                }

                if (WindowState == FormWindowState.Normal)
                {
                    int targetW = Math.Min(Width, maxW);
                    int targetH = Math.Min(Height, maxH);
                    int targetX = centerWindow
                        ? wa.Left + Math.Max(0, (wa.Width - targetW) / 2)
                        : Math.Max(wa.Left, Math.Min(Left, wa.Right - targetW));
                    int targetY = centerWindow
                        ? wa.Top + Math.Max(0, (wa.Height - targetH) / 2)
                        : Math.Max(wa.Top, Math.Min(Top, wa.Bottom - targetH));

                    Bounds = new Rectangle(targetX, targetY, targetW, targetH);
                }
            }
            catch { }
        }

        private void UpdateAdaptiveWebViewZoom()
        {
            try
            {
                if (_webView == null || _webView.CoreWebView2 == null || WindowState == FormWindowState.Minimized)
                    return;
                double dpiScale = DeviceDpi > 0 ? (DeviceDpi / 96.0) : 1.0;
                double cssHeight = ClientSize.Height / dpiScale;
                double desiredZoom = cssHeight < 680 ? 0.88 : (cssHeight < 755 ? 0.94 : 1.0);
                if (Math.Abs(_webView.ZoomFactor - desiredZoom) > 0.01)
                    _webView.ZoomFactor = desiredZoom;
            }
            catch { }
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WM_GETMINMAXINFO)
            {
                IntPtr monitor = MonitorFromWindow(Handle, MONITOR_DEFAULTTONEAREST);
                if (monitor != IntPtr.Zero)
                {
                    MONITORINFO mi = new MONITORINFO { cbSize = Marshal.SizeOf(typeof(MONITORINFO)) };
                    if (GetMonitorInfo(monitor, ref mi))
                    {
                        MINMAXINFO mmi = Marshal.PtrToStructure<MINMAXINFO>(m.LParam);
                        mmi.ptMaxPosition.X = Math.Abs(mi.rcWork.Left - mi.rcMonitor.Left);
                        mmi.ptMaxPosition.Y = Math.Abs(mi.rcWork.Top - mi.rcMonitor.Top);
                        mmi.ptMaxSize.X = Math.Abs(mi.rcWork.Right - mi.rcWork.Left);
                        mmi.ptMaxSize.Y = Math.Abs(mi.rcWork.Bottom - mi.rcWork.Top);
                        mmi.ptMinTrackSize.X = MinimumSize.Width;
                        mmi.ptMinTrackSize.Y = MinimumSize.Height;
                        Marshal.StructureToPtr(mmi, m.LParam, true);
                        m.Result = IntPtr.Zero;
                        return;
                    }
                }
            }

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
            FitWindowToWorkingArea(centerWindow: true);
            try
            {
                string uiDir = EnsureUiDirectory();
                string svgPath = Path.Combine(uiDir, "cineops-logo.svg");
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

                // Keep standard Cut/Copy/Paste/SelectAll on text while stripping browser Reload/ViewSource/SaveAs items
                _webView.CoreWebView2.ContextMenuRequested += (s, ce) =>
                {
                    var items = ce.MenuItems;
                    for (int i = items.Count - 1; i >= 0; i--)
                    {
                        string nm = (items[i].Name ?? "").ToLowerInvariant();
                        bool allowEdit = nm == "cut" || nm == "copy" || nm == "paste" || nm == "pasteandmatchstyle" || nm == "selectall";
                        if (!allowEdit) items.RemoveAt(i);
                    }
                    if (items.Count == 0) ce.Handled = true;
                };

                _webView.CoreWebView2.WebMessageReceived += CoreWebView2_WebMessageReceived;

                _webView.CoreWebView2.SetVirtualHostNameToFolderMapping(
                    "baksi.local",
                    uiDir,
                    CoreWebView2HostResourceAccessKind.Allow);

                _webView.CoreWebView2.Navigate("https://baksi.local/index.html");
                UpdateAdaptiveWebViewZoom();
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    "Microsoft Edge WebView2 runtime error:\n\n" + ex.Message,
                    "CINEOPS · BAKSI v" + APP_VERSION,
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Error);
            }
        }

        private static string EnsureUiDirectory()
        {
            string localUi = Path.Combine(AppContext.BaseDirectory, "UI");
            if (File.Exists(Path.Combine(localUi, "index.html")))
                return localUi;

            string extractedUi = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "CINEOPS", "BAKSI", "UI_" + APP_VERSION);
            Directory.CreateDirectory(extractedUi);

            string[] uiFiles = new[]
            {
                "index.html",
                "styles.css",
                "i18n.js",
                "app.js",
                "cineops-logo.svg",
                "cineops-app-icon-256.svg",
                "baksi-icon-256.png",
                "favicon.ico"
            };

            var asm = typeof(MainForm).Assembly;
            foreach (string file in uiFiles)
            {
                string resName = "Baksi.UI." + file;
                string outPath = Path.Combine(extractedUi, file);
                using (Stream s = asm.GetManifestResourceStream(resName))
                {
                    if (s != null)
                    {
                        using (FileStream fs = new FileStream(outPath, FileMode.Create, FileAccess.Write))
                            s.CopyTo(fs);
                    }
                }
            }
            return extractedUi;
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
                            PostToUi("app_init", new
                            {
                                appVersion = "v" + APP_VERSION,
                                hasDesktopShortcut = DesktopShortcutHelper.ShortcutExists()
                            });
                            PostToUi("vault_result", _screenVault.BuildResponse(_uiLang));
                            if (_initialArgs != null && _initialArgs.Length > 0)
                                PostToUi("simple_result", _simpleAnalyzer.AddPaths(_initialArgs, _uiLang));
                            else
                                PostToUi("simple_result", _simpleAnalyzer.GetCurrent(_uiLang));
                            break;

                        case "create_desktop_shortcut":
                            {
                                string scMsg;
                                bool scOk = DesktopShortcutHelper.TryCreateOnDesktop(_uiLang, out scMsg);
                                PostToUi("shortcut_result", new { ok = scOk, exists = DesktopShortcutHelper.ShortcutExists(), message = scMsg });
                                PostToUi("toast", new { message = scMsg });
                            }
                            break;

                        case "set_lang":
                            PostToUi("vault_result", _screenVault.BuildResponse(_uiLang));
                            PostToUi("simple_result", _simpleAnalyzer.GetCurrent(_uiLang));
                            if (_lastDeepResult != null && _lastDeepResult.Ok)
                            {
                                _lastDeepResult = _lastDeepResult.ForLanguage(_uiLang);
                                PostToUi("deep_localized", _lastDeepResult);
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
                                var droppedPaths = new List<string>();
                                foreach (object obj in e.AdditionalObjects)
                                {
                                    if (obj is CoreWebView2File wf && !string.IsNullOrWhiteSpace(wf.Path))
                                        droppedPaths.Add(wf.Path);
                                }
                                if (droppedPaths.Count > 0)
                                {
                                    string mode = root.TryGetProperty("mode", out JsonElement mEl) ? mEl.GetString() : "simple";
                                    if (mode == "vault")
                                    {
                                        string targetCid = root.TryGetProperty("cinemaId", out JsonElement vcEl) ? vcEl.GetString() : null;
                                        ImportIntoVaultAndNotify(droppedPaths, targetCid);
                                    }
                                    else if (mode == "deep_vf" || mode == "deep_vf2")
                                    {
                                        string first = droppedPaths[0];
                                        string dir = Directory.Exists(first) ? first : Path.GetDirectoryName(first);
                                        if (!string.IsNullOrWhiteSpace(dir))
                                        {
                                            var vfProbe = DeepDcpValidator.ProbeDcpFolderQuick(dir, true);
                                            PostToUi("deep_slot_selected", new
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
                                        DeepDcpValidator.ClassifyDroppedDeepInputs(droppedPaths, out ovSlot, out vfSlot, out vf2Slot, out kdmXml, out autoOv);
                                        PostToUi("deep_slots_dropped", new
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
                                        PostToUi("simple_result", _simpleAnalyzer.AddPaths(droppedPaths, _uiLang));
                                    }
                                }
                            }
                            break;

                        case "simple_pick_files":
                            using (OpenFileDialog dlg = new OpenFileDialog())
                            {
                                dlg.Title = Loc.Pick(_uiLang,
                                    "CPL, KDM, .PEM veya .ZIP Sertifika Dosyalarını Seçin",
                                    "Select CPL, KDM, .PEM, or .ZIP Certificate Files",
                                    "CPL-, KDM-, .PEM- oder .ZIP-Zertifikatsdateien auswählen",
                                    "Seleccionar archivos CPL, KDM, .PEM o .ZIP");
                                dlg.Filter = "Cinema Files & ZIP (*.xml;*.pem;*.cer;*.crt;*.zip)|*.xml;*.pem;*.cer;*.crt;*.zip|All Files (*.*)|*.*";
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

                        case "simple_pick_ov":
                            using (FolderBrowserDialog fd = new FolderBrowserDialog())
                            {
                                fd.Description = Loc.Pick(_uiLang,
                                    "Basit İnceleme İçin Ana OV (Original Version) DCP Klasörünü Seçin",
                                    "Select Base OV (Original Version) DCP Folder for Quick Check",
                                    "Basis-OV-Ordner (Original Version) für Schnellprüfung auswählen",
                                    "Seleccionar carpeta DCP OV base (Original Version) para Inspección rápida");
                                if (fd.ShowDialog(this) == DialogResult.OK)
                                    PostToUi("simple_result", _simpleAnalyzer.AddPaths(new[] { fd.SelectedPath }, _uiLang, true));
                            }
                            break;

                        case "simple_pick_vf":
                            using (FolderBrowserDialog fd = new FolderBrowserDialog())
                            {
                                fd.Description = Loc.Pick(_uiLang,
                                    "Basit İnceleme İçin VF (Altyazı / Dublaj / Ek Paket) DCP Klasörünü Seçin",
                                    "Select VF (Subtitle / Dubbing / Supplemental) DCP Folder for Quick Check",
                                    "VF-Ordner (Untertitel / Synchronfassung) für Schnellprüfung auswählen",
                                    "Seleccionar carpeta DCP VF (Subtítulos / Doblaje) para Inspección rápida");
                                if (fd.ShowDialog(this) == DialogResult.OK)
                                    PostToUi("simple_result", _simpleAnalyzer.AddPaths(new[] { fd.SelectedPath }, _uiLang, true));
                            }
                            break;

                        case "simple_add_paths":
                            if (root.TryGetProperty("paths", out JsonElement pArr) && pArr.ValueKind == JsonValueKind.Array)
                            {
                                bool forceDcp = root.TryGetProperty("forceDcp", out JsonElement fdEl) && fdEl.ValueKind == JsonValueKind.True;
                                var list = JsonSerializer.Deserialize<string[]>(pArr.GetRawText(), _jsonOpts);
                                PostToUi("simple_result", _simpleAnalyzer.AddPaths(list, _uiLang, forceDcp));
                            }
                            break;

                        case "simple_remove_file":
                            string remPath = root.TryGetProperty("path", out JsonElement rp) ? rp.GetString() : "";
                            PostToUi("simple_result", _simpleAnalyzer.RemoveFile(remPath, _uiLang));
                            break;

                        case "simple_clear":
                            PostToUi("simple_result", _simpleAnalyzer.Clear(_uiLang));
                            break;

                        case "vault_pick_files":
                            {
                                string targetCid = root.TryGetProperty("cinemaId", out JsonElement vcEl) ? vcEl.GetString() : null;
                                using (OpenFileDialog dlg = new OpenFileDialog())
                                {
                                    dlg.Title = Loc.Pick(_uiLang,
                                        "Salonlarım İçin .PEM / .CER / .CRT, MERKÜT .ZIP veya Zincir Yedeği Seçin",
                                        "Select .PEM / .CER / .CRT, MERKÜT .ZIP, or Chain Backup Files",
                                        ".PEM / .CER / .CRT, MERKÜT-.ZIP oder Kinoketten-Backup auswählen",
                                        "Seleccionar .PEM / .CER / .CRT, paquete MERKÜT .ZIP o respaldo de cadena");
                                    dlg.Filter = "DCI Certificates, MERKÜT ZIP & Chain (*.pem;*.cer;*.crt;*.zip;*.json)|*.pem;*.cer;*.crt;*.zip;*.json|All Files (*.*)|*.*";
                                    dlg.Multiselect = true;
                                    if (dlg.ShowDialog(this) == DialogResult.OK)
                                        ImportIntoVaultAndNotify(dlg.FileNames, targetCid);
                                }
                            }
                            break;

                        case "vault_pick_merkut":
                            using (OpenFileDialog dlg = new OpenFileDialog())
                            {
                                dlg.Title = Loc.Pick(_uiLang,
                                    "MERKÜT Sinema Bilgi Paketi (.ZIP) veya Zincir Yedeği (.json) Seçin",
                                    "Select MERKÜT Cinema Package (.ZIP) or Chain Backup (.json)",
                                    "MERKÜT-Kinopaket (.ZIP) oder Kinoketten-Backup (.json) auswählen",
                                    "Seleccionar paquete de cine MERKÜT (.ZIP) o respaldo de cadena (.json)");
                                dlg.Filter = "MERKÜT Cinema Package & Chain Backup (*.zip;*.json)|*.zip;*.json|All Files (*.*)|*.*";
                                dlg.Multiselect = true;
                                if (dlg.ShowDialog(this) == DialogResult.OK)
                                    ImportIntoVaultAndNotify(dlg.FileNames, null);
                            }
                            break;

                        case "vault_pick_folder":
                            {
                                string targetCid = root.TryGetProperty("cinemaId", out JsonElement vcEl) ? vcEl.GetString() : null;
                                using (FolderBrowserDialog fd = new FolderBrowserDialog())
                                {
                                    fd.Description = Loc.Pick(_uiLang,
                                        "Sinema / Salon .PEM Sertifikalarını İçeren Klasörü Seçin (Alt klasörler otomatik sinema olarak tanınır)",
                                        "Select Folder Containing Cinema / Screen .PEM Certificates (Subfolders auto-detected as cinemas)",
                                        "Ordner mit Kino-/Saal-.PEM-Zertifikaten auswählen (Unterordner werden als Kinos erkannt)",
                                        "Seleccionar carpeta con certificados .PEM (las subcarpetas se detectan como cines)");
                                    if (fd.ShowDialog(this) == DialogResult.OK)
                                        ImportIntoVaultAndNotify(new[] { fd.SelectedPath }, targetCid);
                                }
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
                                PostToUi("vault_result", _screenVault.SetActiveCinema(cid, _uiLang));
                                PostToUi("simple_result", _simpleAnalyzer.GetCurrent(_uiLang));
                            }
                            break;

                        case "vault_create_cinema":
                            {
                                string cName = root.TryGetProperty("cinemaName", out JsonElement cnEl) ? cnEl.GetString() : "";
                                string city = root.TryGetProperty("city", out JsonElement ctEl) ? ctEl.GetString() : "";
                                string mail = root.TryGetProperty("kdmEmail", out JsonElement kmEl) ? kmEl.GetString() : "";
                                string createdId;
                                var vRes = _screenVault.CreateCinema(cName, city, mail, _uiLang, out createdId);
                                PostToUi("vault_result", vRes);
                                PostToUi("simple_result", _simpleAnalyzer.GetCurrent(_uiLang));
                                PostToUi("toast", new
                                {
                                    message = Loc.Pick(_uiLang,
                                        "✓ Yeni sinema grubu oluşturuldu — şimdi .PEM veya .ZIP sertifikalarını ekleyebilirsiniz.",
                                        "✓ New cinema created — you can now add its .PEM or .ZIP certificates.",
                                        "✓ Neues Kino erstellt — Sie können nun .PEM- oder .ZIP-Zertifikate hinzufügen.",
                                        "✓ Nuevo cine creado — ahora puede añadir sus certificados .PEM o .ZIP.")
                                });
                            }
                            break;

                        case "vault_update_cinema":
                            {
                                string cid = root.TryGetProperty("cinemaId", out JsonElement cidEl) ? cidEl.GetString() : "";
                                string cName = root.TryGetProperty("cinemaName", out JsonElement cnEl) ? cnEl.GetString() : null;
                                string city = root.TryGetProperty("city", out JsonElement ctEl) ? ctEl.GetString() : null;
                                string mail = root.TryGetProperty("kdmEmail", out JsonElement kmEl) ? kmEl.GetString() : null;
                                PostToUi("vault_result", _screenVault.UpdateCinemaMeta(cid, cName, city, mail, _uiLang));
                                PostToUi("simple_result", _simpleAnalyzer.GetCurrent(_uiLang));
                            }
                            break;

                        case "vault_delete_cinema":
                            {
                                string cid = root.TryGetProperty("cinemaId", out JsonElement cidEl) ? cidEl.GetString() : "";
                                PostToUi("vault_result", _screenVault.DeleteCinema(cid, _uiLang));
                                PostToUi("simple_result", _simpleAnalyzer.GetCurrent(_uiLang));
                                PostToUi("toast", new
                                {
                                    message = Loc.Pick(_uiLang,
                                        "Sinema grubu ve altındaki salon sertifikaları kaldırıldı.",
                                        "Cinema group and its screen certificates removed.",
                                        "Kino und zugehörige Saal-Zertifikate entfernt.",
                                        "Cine y sus certificados de sala eliminados.")
                                });
                            }
                            break;

                        case "vault_export_chain":
                            {
                                string cid = root.TryGetProperty("cinemaId", out JsonElement cidEl) ? cidEl.GetString() : ScreenPemVault.ALL_CINEMAS_ID;
                                using (SaveFileDialog sfd = new SaveFileDialog())
                                {
                                    sfd.Title = Loc.Pick(_uiLang,
                                        "Sinema Zinciri (.PEM Kasası) Yedeğini Dışa Aktar",
                                        "Export Cinema Chain (.PEM Vault) Backup",
                                        "Kinoketten-Backup (.PEM-Tresor) exportieren",
                                        "Exportar respaldo de cadena de cines (.PEM)");
                                    sfd.Filter = "CineOPS Cinema Chain (*.cineops.json)|*.cineops.json|JSON (*.json)|*.json";
                                    sfd.FileName = string.Format("CineOPS_Sinemalarim_{0:yyyy-MM-dd}.cineops.json", DateTime.Now);
                                    if (sfd.ShowDialog(this) == DialogResult.OK)
                                    {
                                        string jsonOut = _screenVault.ExportChainBackupJson(cid);
                                        File.WriteAllText(sfd.FileName, jsonOut, new UTF8Encoding(false));
                                        PostToUi("toast", new
                                        {
                                            message = Loc.Pick(_uiLang,
                                                "✓ Sinema zinciri yedeği kaydedildi: ",
                                                "✓ Cinema chain backup saved: ",
                                                "✓ Kinoketten-Backup gespeichert: ",
                                                "✓ Respaldo de cines guardado: ") + Path.GetFileName(sfd.FileName)
                                        });
                                    }
                                }
                            }
                            break;

                        case "vault_rename":
                            {
                                string vid = root.TryGetProperty("id", out JsonElement idEl) ? idEl.GetString() : "";
                                string sName = root.TryGetProperty("screenName", out JsonElement snEl) ? snEl.GetString() : "";
                                PostToUi("vault_result", _screenVault.RenameScreen(vid, sName, _uiLang));
                                PostToUi("simple_result", _simpleAnalyzer.GetCurrent(_uiLang));
                            }
                            break;

                        case "vault_replace_pem":
                            {
                                string vid = root.TryGetProperty("id", out JsonElement idEl) ? idEl.GetString() : "";
                                using (OpenFileDialog dlg = new OpenFileDialog())
                                {
                                    dlg.Title = Loc.Pick(_uiLang,
                                        "Bu Salon İçin Yeni .PEM veya .ZIP Sertifika Paketini Seçin",
                                        "Select Replacement .PEM or .ZIP Certificate Archive for This Screen",
                                        "Neues .PEM-Zertifikat oder .ZIP-Paket für diesen Saal auswählen",
                                        "Seleccionar nuevo certificado .PEM o paquete .ZIP para esta sala");
                                    dlg.Filter = "DCI Certificates & ZIP (*.pem;*.cer;*.crt;*.zip)|*.pem;*.cer;*.crt;*.zip|All Files (*.*)|*.*";
                                    if (dlg.ShowDialog(this) == DialogResult.OK)
                                    {
                                        bool replaced, hasConflict;
                                        var vRes = _screenVault.ReplaceScreenPem(vid, dlg.FileName, _uiLang, out replaced, out hasConflict);
                                        PostToUi("vault_result", vRes);
                                        PostToUi("simple_result", _simpleAnalyzer.GetCurrent(_uiLang));
                                        if (!hasConflict)
                                        {
                                            PostToUi("toast", new
                                            {
                                                message = replaced
                                                    ? Loc.Pick(_uiLang, "Salon sertifikası güncellendi.", "Screen certificate updated.", "Saal-Zertifikat aktualisiert.", "Certificado de sala actualizado.")
                                                    : Loc.Pick(_uiLang, "Geçerli bir X.509 .PEM sertifikası okunamadı.", "Could not parse a valid X.509 .PEM certificate.", "Kein gültiges X.509-.PEM-Zertifikat erkannt.", "No se pudo leer un certificado X.509 .PEM válido.")
                                            });
                                        }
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

                                // Support creating a brand-new cinema inline during device move if targetCinemaId == "__NEW__"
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
                                PostToUi("vault_result", vRes);
                                PostToUi("simple_result", _simpleAnalyzer.GetCurrent(_uiLang));
                                if (!string.IsNullOrEmpty(moveMsg))
                                    PostToUi("toast", new { message = moveMsg });
                            }
                            break;

                        case "vault_remove":
                            {
                                string vid = root.TryGetProperty("id", out JsonElement idEl) ? idEl.GetString() : "";
                                PostToUi("vault_result", _screenVault.RemoveScreen(vid, _uiLang));
                                PostToUi("simple_result", _simpleAnalyzer.GetCurrent(_uiLang));
                            }
                            break;

                        case "vault_clear_all":
                            PostToUi("vault_result", _screenVault.ClearAll(_uiLang));
                            PostToUi("simple_result", _simpleAnalyzer.GetCurrent(_uiLang));
                            PostToUi("toast", new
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
                                    string plainText = txtCopy.Replace("\r\n", "\n").Replace("\r", "\n").Replace("\n", Environment.NewLine);
                                    DataObject dataObj = new DataObject();
                                    dataObj.SetData(DataFormats.UnicodeText, true, plainText);
                                    dataObj.SetData(DataFormats.Text, true, plainText);
                                    Clipboard.SetDataObject(dataObj, true);
                                    PostToUi("toast", new
                                    {
                                        message = Loc.Pick(_uiLang,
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

                        case "deep_pick_ov_slot":
                            using (FolderBrowserDialog fd = new FolderBrowserDialog())
                            {
                                fd.Description = Loc.Pick(_uiLang,
                                    "Ana OV (Original Version) DCP Klasörünü Seçin",
                                    "Select Base OV (Original Version) DCP Folder",
                                    "Basis-OV-DCP-Ordner (Original Version) auswählen",
                                    "Seleccionar carpeta DCP OV base (Original Version)");
                                if (fd.ShowDialog(this) == DialogResult.OK)
                                {
                                    var pProbe = DeepDcpValidator.ProbeDcpFolderQuick(fd.SelectedPath, true);
                                    PostToUi("deep_slot_selected", new
                                    {
                                        slot = "ov",
                                        path = pProbe.Ok ? pProbe.Path : fd.SelectedPath,
                                        probe = pProbe,
                                        suggestedOvPath = pProbe.SuggestedOvPath ?? ""
                                    });
                                }
                            }
                            break;

                        case "deep_pick_vf_slot":
                        case "deep_pick_vf2_slot":
                            using (FolderBrowserDialog fd = new FolderBrowserDialog())
                            {
                                bool isSecondVf = action == "deep_pick_vf2_slot";
                                fd.Description = isSecondVf
                                    ? Loc.Pick(_uiLang,
                                        "2. VF (İkinci Ek Versiyon — Altyazı / Dublaj) DCP Klasörünü Seçin",
                                        "Select 2nd VF (Second Supplemental — Subtitle / Dubbing) DCP Folder",
                                        "2. VF-DCP-Ordner (Zweite Zusatzfassung) auswählen",
                                        "Seleccionar 2.ª carpeta DCP VF (Subtítulos / Doblaje)")
                                    : Loc.Pick(_uiLang,
                                        "1. VF (Altyazı / Dublaj / Ek Versiyon) DCP Klasörünü Seçin",
                                        "Select 1st VF (Subtitle / Dubbing / Supplemental) DCP Folder",
                                        "1. VF-DCP-Ordner (Untertitel / Synchronfassung) auswählen",
                                        "Seleccionar 1.ª carpeta DCP VF (Subtítulos / Doblaje)");
                                if (fd.ShowDialog(this) == DialogResult.OK)
                                {
                                    var vfProbe = DeepDcpValidator.ProbeDcpFolderQuick(fd.SelectedPath, true);
                                    PostToUi("deep_slot_selected", new
                                    {
                                        slot = isSecondVf ? "vf2" : "vf",
                                        path = vfProbe.Ok ? vfProbe.Path : fd.SelectedPath,
                                        probe = vfProbe,
                                        suggestedOvPath = vfProbe.SuggestedOvPath ?? ""
                                    });
                                }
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
                                    PostToUi("deep_slot_selected", new { slot = "kdm", path = dlg.FileName });
                            }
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
                                PostToUi("speed_test_result", stRes);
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

                                PostToUi("deep_progress", new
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
                                    (pct, stage) => BeginInvoke(new Action(() => PostToUi("deep_progress", new { pct, stage }))),
                                    ct,
                                    vaultSnapshot,
                                    _screenVault));

                                if (dRes.Ok)
                                {
                                    dRes = dRes.ForLanguage(_uiLang);
                                    _lastDeepResult = dRes;
                                }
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
                                var deepForPreview = _lastDeepResult != null ? _lastDeepResult.ForLanguage(rLang) : null;
                                var preview = ReportBuilder.Build(_simpleAnalyzer.GetCurrent(rLang), deepForPreview, rOpts, _logoDataUri);
                                PostToUi("report_preview_result", preview);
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
                                string txt = null;
                                if (File.Exists(licPath))
                                {
                                    txt = File.ReadAllText(licPath, Encoding.UTF8);
                                }
                                else
                                {
                                    try
                                    {
                                        using (Stream s = typeof(MainForm).Assembly.GetManifestResourceStream("Baksi.THIRD-PARTY-NOTICES.md"))
                                        {
                                            if (s != null)
                                            {
                                                using (StreamReader sr = new StreamReader(s, Encoding.UTF8))
                                                    txt = sr.ReadToEnd();
                                            }
                                        }
                                    }
                                    catch { }
                                }
                                if (string.IsNullOrWhiteSpace(txt))
                                    txt = "MIT License — CINEOPS · BAKSI v" + APP_VERSION;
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
            var deepForExport = _lastDeepResult != null ? _lastDeepResult.ForLanguage(rLang) : null;
            var built = ReportBuilder.Build(_simpleAnalyzer.GetCurrent(rLang), deepForExport, opts, _logoDataUri);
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

        private void ImportIntoVaultAndNotify(IEnumerable<string> paths, string targetCinemaId = null)
        {
            int added, updated, importedCinemas;
            var vRes = _screenVault.ImportPaths(paths, targetCinemaId, _uiLang, out added, out updated, out importedCinemas);
            PostToUi("vault_result", vRes);
            PostToUi("simple_result", _simpleAnalyzer.GetCurrent(_uiLang));

            string msg;
            int conflictCnt = vRes.Conflicts != null ? vRes.Conflicts.Count : 0;
            if (added == 0 && updated == 0 && importedCinemas == 0)
            {
                if (conflictCnt > 0)
                    return; // Conflict confirmation modal opens automatically on the frontend!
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
            PostToUi("toast", new { message = msg });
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
