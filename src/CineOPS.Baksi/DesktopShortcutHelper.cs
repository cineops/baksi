using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;
using System.Windows.Forms;
using CineOPS.Baksi.Core;

namespace CineOPS.Baksi
{
    public static class DesktopShortcutHelper
    {
        private const string SHORTCUT_NAME = "CineOPS BAKSI.lnk";
        private const int APPMODEL_ERROR_NO_PACKAGE = 15700;
        private const int ERROR_INSUFFICIENT_BUFFER = 122;

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        private static extern int GetCurrentPackageFamilyName(
            ref uint packageFamilyNameLength,
            StringBuilder packageFamilyName);

        [DllImport("shell32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        private static extern int SHParseDisplayName(
            string pszName,
            IntPtr pbc,
            out IntPtr ppidl,
            uint sfgaoIn,
            out uint psfgaoOut);

        [DllImport("shell32.dll", ExactSpelling = true)]
        private static extern void SHChangeNotify(
            int wEventId,
            uint uFlags,
            IntPtr dwItem1,
            IntPtr dwItem2);

        [DllImport("shell32.dll", EntryPoint = "SHChangeNotify", CharSet = CharSet.Unicode, ExactSpelling = true)]
        private static extern void SHChangeNotifyPath(
            int wEventId,
            uint uFlags,
            [MarshalAs(UnmanagedType.LPWStr)] string dwItem1,
            IntPtr dwItem2);

        public static void NotifyShellExeIconRefresh()
        {
            try
            {
                string exePath = Environment.ProcessPath;
                if (!string.IsNullOrWhiteSpace(exePath))
                {
                    // SHCNE_UPDATEITEM (0x00002000), SHCNF_PATHW | SHCNF_FLUSHNOWAIT (0x3005)
                    SHChangeNotifyPath(0x00002000, 0x3005, exePath, IntPtr.Zero);
                }
                string lnkPath = GetShortcutPath();
                if (!string.IsNullOrWhiteSpace(lnkPath) && File.Exists(lnkPath))
                {
                    SHChangeNotifyPath(0x00002000, 0x3005, lnkPath, IntPtr.Zero);
                }
                // SHCNE_ASSOCCHANGED (0x08000000), SHCNF_IDLIST (0x0000)
                SHChangeNotify(0x08000000, 0x0000, IntPtr.Zero, IntPtr.Zero);
            }
            catch { }
        }

        [ComImport]
        [Guid("00021401-0000-0000-C000-000000000046")]
        private class ShellLinkCoClass
        {
        }

        [ComImport]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        [Guid("000214F9-0000-0000-C000-000000000046")]
        private interface IShellLinkW
        {
            void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszFile, int cch, IntPtr pfd, uint fFlags);
            void GetIDList(out IntPtr ppidl);
            void SetIDList(IntPtr pidl);
            void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszName, int cch);
            void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string pszName);
            void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszDir, int cch);
            void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string pszDir);
            void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszArgs, int cch);
            void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string pszArgs);
            void GetHotkey(out short pwHotkey);
            void SetHotkey(short wHotkey);
            void GetShowCmd(out int piShowCmd);
            void SetShowCmd(int iShowCmd);
            void GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszIconPath, int cch, out int piIcon);
            void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string pszIconPath, int iIcon);
            void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string pszPathRel, uint dwReserved);
            void Resolve(IntPtr hwnd, uint fFlags);
            void SetPath([MarshalAs(UnmanagedType.LPWStr)] string pszFile);
        }

        public static string GetShortcutPath()
        {
            string desktopDir = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
            if (string.IsNullOrWhiteSpace(desktopDir))
                return "";
            return Path.Combine(desktopDir, SHORTCUT_NAME);
        }

        public static bool ShortcutExists()
        {
            string p = GetShortcutPath();
            return !string.IsNullOrEmpty(p) && File.Exists(p);
        }

        public static bool TryCreateOnDesktop(string lang, out string message)
        {
            lang = Loc.Normalize(lang);
            try
            {
                string lnkPath = GetShortcutPath();
                if (string.IsNullOrWhiteSpace(lnkPath))
                {
                    message = Loc.Pick(lang,
                        "Masaüstü klasörü bulunamadı.",
                        "Desktop folder could not be resolved.",
                        "Desktop-Ordner konnte nicht ermittelt werden.",
                        "No se pudo localizar la carpeta del Escritorio.");
                    return false;
                }

                bool existedBefore = File.Exists(lnkPath);
                string desc = Loc.Pick(lang,
                    "CineOPS BAKSI — Dijital Sinema DCP, CPL, KDM ve PEM Analiz Aracı",
                    "CineOPS BAKSI — Digital Cinema DCP, CPL, KDM & PEM Analyzer",
                    "CineOPS BAKSI — Digitales Kino DCP-, CPL-, KDM- & PEM-Analysewerkzeug",
                    "CineOPS BAKSI — Analizador DCP, CPL, KDM y PEM de Cine Digital");

                IShellLinkW link = (IShellLinkW)new ShellLinkCoClass();
                try
                {
                    string pfn = TryGetCurrentMsixPackageFamilyName();
                    if (!string.IsNullOrEmpty(pfn))
                    {
                        // Microsoft Store / MSIX packaged installation:
                        // Link via shell:AppsFolder\<PackageFamilyName>!BAKSI PIDL so the shortcut
                        // displays the native Store icon and survives all future Store version updates.
                        string aumidTarget = @"shell:AppsFolder\" + pfn + "!BAKSI";
                        IntPtr pidl = IntPtr.Zero;
                        uint attrs;
                        int hr = SHParseDisplayName(aumidTarget, IntPtr.Zero, out pidl, 0, out attrs);
                        if (hr == 0 && pidl != IntPtr.Zero)
                        {
                            try
                            {
                                link.SetIDList(pidl);
                                link.SetDescription(desc);
                            }
                            finally
                            {
                                Marshal.FreeCoTaskMem(pidl);
                            }
                        }
                        else
                        {
                            string explorerExe = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
                            link.SetPath(explorerExe);
                            link.SetArguments(aumidTarget);
                            link.SetDescription(desc);
                        }
                    }
                    else
                    {
                        // Portable or classic unpacked .exe installation
                        string exePath = Environment.ProcessPath;
                        if (string.IsNullOrWhiteSpace(exePath))
                            exePath = Application.ExecutablePath;

                        link.SetPath(exePath);
                        link.SetWorkingDirectory(Path.GetDirectoryName(exePath) ?? "");
                        link.SetIconLocation(exePath, 0);
                        link.SetDescription(desc);
                    }

                    ((IPersistFile)link).Save(lnkPath, true);
                }
                finally
                {
                    if (Marshal.IsComObject(link))
                        Marshal.ReleaseComObject(link);
                }

                try
                {
                    // SHCNE_ASSOCCHANGED (0x08000000), SHCNF_IDLIST (0x0000)
                    SHChangeNotify(0x08000000, 0x0000, IntPtr.Zero, IntPtr.Zero);
                }
                catch { }

                message = existedBefore
                    ? Loc.Pick(lang,
                        "✓ Masaüstü kısayolu güncellendi (CineOPS BAKSI).",
                        "✓ Desktop shortcut updated (CineOPS BAKSI).",
                        "✓ Desktop-Verknüpfung aktualisiert (CineOPS BAKSI).",
                        "✓ Acceso directo en el escritorio actualizado (CineOPS BAKSI).")
                    : Loc.Pick(lang,
                        "✓ Masaüstüne 'CineOPS BAKSI' kısayolu oluşturuldu.",
                        "✓ 'CineOPS BAKSI' shortcut created on Desktop.",
                        "✓ Verknüpfung 'CineOPS BAKSI' auf dem Desktop erstellt.",
                        "✓ Acceso directo 'CineOPS BAKSI' creado en el Escritorio.");
                return true;
            }
            catch (Exception ex)
            {
                message = Loc.Pick(lang,
                    "Masaüstü kısayolu oluşturulamadı: ",
                    "Could not create desktop shortcut: ",
                    "Desktop-Verknüpfung konnte nicht erstellt werden: ",
                    "No se pudo crear el acceso directo: ") + ex.Message;
                return false;
            }
        }

        private static string TryGetCurrentMsixPackageFamilyName()
        {
            try
            {
                uint len = 128;
                StringBuilder sb = new StringBuilder((int)len);
                int rc = GetCurrentPackageFamilyName(ref len, sb);
                if (rc == APPMODEL_ERROR_NO_PACKAGE)
                    return null;
                if (rc == ERROR_INSUFFICIENT_BUFFER && len > 0)
                {
                    sb = new StringBuilder((int)len);
                    rc = GetCurrentPackageFamilyName(ref len, sb);
                }
                return (rc == 0 && sb.Length > 0) ? sb.ToString() : null;
            }
            catch
            {
                return null;
            }
        }
    }
}
