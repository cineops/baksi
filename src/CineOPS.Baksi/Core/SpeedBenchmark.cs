using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;

namespace CineOPS.Baksi.Core
{
    public static class SpeedBenchmark
    {
        public static SpeedTestResult Run(string dcpFolder, string lang, CancellationToken ct, params string[] extraFolders)
        {
            List<string> validDirs = new List<string>();
            HashSet<string> seenDirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            Action<string> tryAddDir = (string raw) =>
            {
                if (string.IsNullOrWhiteSpace(raw) || !Directory.Exists(raw)) return;
                string norm = Path.GetFullPath(raw).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                if (seenDirs.Add(norm)) validDirs.Add(norm);
            };

            tryAddDir(dcpFolder);
            if (extraFolders != null)
            {
                foreach (string ef in extraFolders) tryAddDir(ef);
            }

            if (validDirs.Count == 0)
            {
                return new SpeedTestResult
                {
                    Ok = false,
                    Error = Loc.Pick(lang,
                        "Lütfen önce geçerli bir DCP klasörü seçin.",
                        "Please select a valid DCP folder first.",
                        "Bitte wählen Sie zuerst einen gültigen DCP-Ordner aus.",
                        "Seleccione primero una carpeta DCP válida.")
                };
            }

            try
            {
                IEnumerable<string> fileQuery = Enumerable.Empty<string>();
                foreach (string vd in validDirs)
                {
                    fileQuery = fileQuery.Concat(Directory.GetFiles(vd, "*.*", SearchOption.AllDirectories));
                }

                FileInfo[] allFiles = fileQuery
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .Select(p => new FileInfo(p))
                    .Where(f => f.Length > 0)
                    .OrderByDescending(f => f.Length)
                    .ToArray();

                if (allFiles.Length == 0)
                {
                    return new SpeedTestResult
                    {
                        Ok = false,
                        Error = Loc.Pick(lang,
                            "Seçilen klasörde okunabilir DCP dosyası bulunamadı.",
                            "No readable DCP files found in the selected folder.",
                            "Keine lesbaren DCP-Dateien im ausgewählten Ordner gefunden.",
                            "No se encontraron archivos DCP legibles en la carpeta seleccionada.")
                    };
                }

                long totalPkgBytes = allFiles.Sum(f => f.Length);
                FileInfo sampleTarget = allFiles[0];

                const long maxSampleBytes = 256L * 1024L * 1024L;
                long toRead = Math.Min(maxSampleBytes, sampleTarget.Length);

                byte[] buffer = new byte[1024 * 1024];
                long readSoFar = 0;

                Stopwatch sw = Stopwatch.StartNew();
                using (SHA1 sha1 = SHA1.Create())
                using (FileStream fs = new FileStream(
                    sampleTarget.FullName,
                    FileMode.Open,
                    FileAccess.Read,
                    FileShare.ReadWrite,
                    buffer.Length,
                    FileOptions.SequentialScan))
                {
                    while (readSoFar < toRead)
                    {
                        ct.ThrowIfCancellationRequested();
                        int want = (int)Math.Min(buffer.Length, toRead - readSoFar);
                        int n = fs.Read(buffer, 0, want);
                        if (n <= 0) break;
                        sha1.TransformBlock(buffer, 0, n, null, 0);
                        readSoFar += n;
                    }
                    sha1.TransformFinalBlock(Array.Empty<byte>(), 0, 0);
                }
                sw.Stop();

                double elapsedSec = Math.Max(0.005, sw.Elapsed.TotalSeconds);
                double mbRead = readSoFar / (1024.0 * 1024.0);
                double mbps = Math.Max(0.5, mbRead / elapsedSec);

                double totalMb = totalPkgBytes / (1024.0 * 1024.0);
                double estSec = Math.Max(2.0, (totalMb / mbps) * 1.04 + 2.0);

                string connHint;
                bool slow = false;
                if (mbps < 45.0)
                {
                    slow = true;
                    connHint = Loc.Pick(lang,
                        "⚠ USB 2.0 / Yavaş ağ hızı algılandı! Mavi USB 3.0 portunu kontrol edin.",
                        "⚠ USB 2.0 / Slow link detected! Check for a blue USB 3.0 port.",
                        "⚠ USB 2.0 / Langsame Verbindung erkannt! Blauen USB-3.0-Port prüfen.",
                        "⚠ ¡Velocidad USB 2.0 / red lenta detectada! Verifique el puerto USB 3.0 azul.");
                }
                else if (mbps < 115.0)
                {
                    connHint = Loc.Pick(lang,
                        "Gigabit Ağ (NAS) / Standart Harici Disk hızı",
                        "Gigabit LAN (NAS) / Standard External HDD speed",
                        "Gigabit-LAN (NAS) / Standard-Festplattengeschwindigkeit",
                        "Velocidad LAN Gigabit (NAS) / Disco externo estándar");
                }
                else if (mbps < 320.0)
                {
                    connHint = Loc.Pick(lang,
                        "USB 3.0 Harici Disk / CRU hızı",
                        "USB 3.0 External Drive / CRU speed",
                        "USB 3.0 Externe Festplatte / CRU-Geschwindigkeit",
                        "Velocidad USB 3.0 / Unidad CRU");
                }
                else
                {
                    connHint = Loc.Pick(lang,
                        "Yüksek Hızlı SSD / NVMe bağlantısı",
                        "High-Speed SSD / NVMe storage",
                        "Hochgeschwindigkeits-SSD / NVMe-Speicher",
                        "Almacenamiento SSD / NVMe de alta velocidad");
                }

                string dispFolder = string.Join(" + ", validDirs.Select(d => Path.GetFileName(d)));

                return new SpeedTestResult
                {
                    Ok = true,
                    FolderName = dispFolder,
                    SampleFileName = sampleTarget.Name,
                    TotalPackageBytes = totalPkgBytes,
                    TotalPackageHuman = MediablockParser.FormatBytes(totalPkgBytes),
                    FileCount = allFiles.Length,
                    SampledBytes = readSoFar,
                    ReadSpeedMBps = Math.Round(mbps, 0),
                    ConnectionHint = connHint,
                    IsSlowBottleneck = slow,
                    EstimatedFullSeconds = Math.Round(estSec, 1),
                    EstimatedFullText = FormatDurationShort(estSec, lang),
                    EstimatedRangeText = FormatDurationRange(estSec, lang),
                    FastModeRangeText = Loc.Pick(lang,
                        "Ortalama  2 – 5 saniye",
                        "Average  2 – 5 seconds",
                        "Durchschnittlich  2 – 5 Sekunden",
                        "Promedio  2 – 5 segundos")
                };
            }
            catch (OperationCanceledException)
            {
                return new SpeedTestResult
                {
                    Ok = false,
                    Error = Loc.Pick(lang, "Hız testi iptal edildi.", "Speed test cancelled.", "Geschwindigkeitstest abgebrochen.", "Prueba de velocidad cancelada.")
                };
            }
            catch (Exception ex)
            {
                return new SpeedTestResult { Ok = false, Error = ex.Message };
            }
        }

        private static string FormatDurationShort(double sec, string lang)
        {
            if (sec < 60)
            {
                int s = Math.Max(2, (int)Math.Round(sec));
                return string.Format(Loc.Pick(lang, "~ {0} saniye", "~ {0} sec", "~ {0} Sek.", "~ {0} seg"), s);
            }
            TimeSpan ts = TimeSpan.FromSeconds(sec);
            if (ts.TotalHours >= 1.0)
            {
                return string.Format(
                    Loc.Pick(lang, "~ {0} sa {1} dk", "~ {0}h {1}m", "~ {0} Std. {1} Min.", "~ {0} h {1} min"),
                    (int)ts.TotalHours, ts.Minutes);
            }
            return string.Format(
                Loc.Pick(lang, "~ {0} dk {1:D2} sn", "~ {0}m {1:D2}s", "~ {0} Min. {1:D2} Sek.", "~ {0} min {1:D2} s"),
                ts.Minutes, ts.Seconds);
        }

        private static string FormatDurationRange(double sec, string lang)
        {
            if (sec < 60)
            {
                int lo = Math.Max(2, (int)Math.Floor(sec * 0.85));
                int hi = Math.Max(lo + 2, (int)Math.Ceiling(sec * 1.15));
                return string.Format(
                    Loc.Pick(lang, "Ortalama  {0} – {1} saniye", "Average  {0} – {1} sec", "Ø  {0} – {1} Sekunden", "Promedio  {0} – {1} seg"),
                    lo, hi);
            }
            int minLo = Math.Max(1, (int)Math.Floor((sec * 0.92) / 60.0));
            int minHi = Math.Max(minLo + 1, (int)Math.Ceiling((sec * 1.12) / 60.0));
            return string.Format(
                Loc.Pick(lang, "Ortalama  {0} – {1} dakika", "Average  {0} – {1} min", "Ø  {0} – {1} Minuten", "Promedio  {0} – {1} min"),
                minLo, minHi);
        }
    }
}
