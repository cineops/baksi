using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;

namespace CineOPS.Baksi.Core
{
    public static class SpeedBenchmark
    {
        public static SpeedTestResult Run(string dcpFolder, CancellationToken ct)
        {
            if (string.IsNullOrWhiteSpace(dcpFolder) || !Directory.Exists(dcpFolder))
            {
                return new SpeedTestResult
                {
                    Ok = false,
                    Error = "Lütfen önce geçerli bir DCP klasörü seçin."
                };
            }

            try
            {
                FileInfo[] allFiles = Directory.GetFiles(dcpFolder, "*.*", SearchOption.AllDirectories)
                    .Select(p => new FileInfo(p))
                    .Where(f => f.Length > 0)
                    .OrderByDescending(f => f.Length)
                    .ToArray();

                if (allFiles.Length == 0)
                {
                    return new SpeedTestResult
                    {
                        Ok = false,
                        Error = "Seçilen klasörde okunabilir DCP dosyası bulunamadı."
                    };
                }

                long totalPkgBytes = allFiles.Sum(f => f.Length);
                FileInfo sampleTarget = allFiles[0];

                const long maxSampleBytes = 256L * 1024L * 1024L; // 256 MB gerçek sıralı okuma + SHA-1
                long toRead = Math.Min(maxSampleBytes, sampleTarget.Length);

                byte[] buffer = new byte[1024 * 1024]; // 1 MB blok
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
                double mbps = mbRead / elapsedSec;
                if (mbps < 0.5) mbps = 0.5;

                double totalMb = totalPkgBytes / (1024.0 * 1024.0);
                double estSec = Math.Max(2.0, (totalMb / mbps) * 1.04 + 2.0);

                string connHint;
                bool slow = false;
                if (mbps < 45.0)
                {
                    slow = true;
                    connHint = "⚠ USB 2.0 / Yavaş ağ hızı algılandı! Mavi USB 3.0 portunu kontrol edin.";
                }
                else if (mbps < 115.0)
                {
                    connHint = "Gigabit Ağ (NAS) / Standart Harici Disk hızı";
                }
                else if (mbps < 320.0)
                {
                    connHint = "USB 3.0 Harici Disk / CRU hızı";
                }
                else
                {
                    connHint = "Yüksek Hızlı SSD / NVMe bağlantısı";
                }

                return new SpeedTestResult
                {
                    Ok = true,
                    FolderName = Path.GetFileName(dcpFolder.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)),
                    SampleFileName = sampleTarget.Name,
                    TotalPackageBytes = totalPkgBytes,
                    TotalPackageHuman = MediablockParser.FormatBytes(totalPkgBytes),
                    FileCount = allFiles.Length,
                    SampledBytes = readSoFar,
                    ReadSpeedMBps = Math.Round(mbps, 0),
                    ConnectionHint = connHint,
                    IsSlowBottleneck = slow,
                    EstimatedFullSeconds = Math.Round(estSec, 1),
                    EstimatedFullText = FormatDurationShort(estSec),
                    EstimatedRangeText = FormatDurationRange(estSec),
                    FastModeRangeText = "Ortalama  2 – 5 saniye"
                };
            }
            catch (OperationCanceledException)
            {
                return new SpeedTestResult { Ok = false, Error = "Hız testi iptal edildi." };
            }
            catch (Exception ex)
            {
                return new SpeedTestResult { Ok = false, Error = "Hız testi hatası: " + ex.Message };
            }
        }

        private static string FormatDurationShort(double sec)
        {
            if (sec < 60)
                return string.Format("~ {0} saniye", Math.Max(2, (int)Math.Round(sec)));
            TimeSpan ts = TimeSpan.FromSeconds(sec);
            if (ts.TotalHours >= 1.0)
                return string.Format("~ {0} sa {1} dk", (int)ts.TotalHours, ts.Minutes);
            return string.Format("~ {0} dk {1:D2} sn", ts.Minutes, ts.Seconds);
        }

        private static string FormatDurationRange(double sec)
        {
            if (sec < 60)
            {
                int lo = Math.Max(2, (int)Math.Floor(sec * 0.85));
                int hi = Math.Max(lo + 2, (int)Math.Ceiling(sec * 1.15));
                return string.Format("Ortalama  {0} – {1} saniye", lo, hi);
            }
            int minLo = Math.Max(1, (int)Math.Floor((sec * 0.92) / 60.0));
            int minHi = Math.Max(minLo + 1, (int)Math.Ceiling((sec * 1.12) / 60.0));
            return string.Format("Ortalama  {0} – {1} dakika", minLo, minHi);
        }
    }
}
