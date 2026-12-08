using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace CineOPS.Baksi.Core
{
    public class ScreenPemVault
    {
        private readonly object _sync = new object();
        private readonly string _vaultFilePath;
        private readonly JsonSerializerOptions _jsonOpts = new JsonSerializerOptions
        {
            WriteIndented = true,
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            PropertyNameCaseInsensitive = true
        };

        private List<SavedScreenPemEntry> _entries = new List<SavedScreenPemEntry>();

        public ScreenPemVault()
        {
            string baseDir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "CINEOPS", "BAKSI");
            Directory.CreateDirectory(baseDir);
            _vaultFilePath = Path.Combine(baseDir, "screens_vault.json");
            LoadFromDisk();
        }

        private void LoadFromDisk()
        {
            lock (_sync)
            {
                if (!File.Exists(_vaultFilePath))
                {
                    _entries = new List<SavedScreenPemEntry>();
                    return;
                }
                try
                {
                    string raw = File.ReadAllText(_vaultFilePath, Encoding.UTF8);
                    var loaded = JsonSerializer.Deserialize<List<SavedScreenPemEntry>>(raw, _jsonOpts);
                    _entries = loaded ?? new List<SavedScreenPemEntry>();
                }
                catch
                {
                    _entries = new List<SavedScreenPemEntry>();
                }
            }
        }

        private void SaveToDiskLocked()
        {
            try
            {
                string dir = Path.GetDirectoryName(_vaultFilePath);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                string tmpPath = _vaultFilePath + ".tmp";
                string json = JsonSerializer.Serialize(_entries, _jsonOpts);
                File.WriteAllText(tmpPath, json, new UTF8Encoding(false));
                File.Move(tmpPath, _vaultFilePath, true);
            }
            catch { }
        }

        public List<SavedScreenPemView> GetViews(string lang = "tr")
        {
            List<SavedScreenPemEntry> snapshot;
            lock (_sync)
            {
                snapshot = _entries.ToList();
            }

            List<SavedScreenPemView> views = new List<SavedScreenPemView>();
            foreach (var entry in snapshot)
            {
                if (string.IsNullOrWhiteSpace(entry.RawCertBase64)) continue;
                byte[] bytes;
                try { bytes = Convert.FromBase64String(entry.RawCertBase64); }
                catch { continue; }

                PemAnalysisItem parsed = MediablockParser.TryParseCertificateBytes(bytes, entry.OriginalFileName, null, lang);
                if (parsed == null) continue;

                string displayScreenName = LocalizeScreenName(entry.ScreenName, lang);
                views.Add(new SavedScreenPemView
                {
                    Id = entry.Id,
                    ScreenName = displayScreenName,
                    SortOrder = ParseScreenSortOrder(entry.ScreenName),
                    OriginalFileName = entry.OriginalFileName,
                    AddedAtText = entry.AddedAtText,
                    ChainCount = parsed.ChainCount,
                    NotBeforeText = parsed.NotBeforeText,
                    NotAfterText = parsed.NotAfterText,
                    ExpiryYear = parsed.ExpiryYear,
                    ValidityState = parsed.ValidityState,
                    ValidityBadgeText = parsed.ValidityBadgeText,
                    Mediablock = parsed.Mediablock
                });
            }

            return views
                .OrderBy(v => v.SortOrder)
                .ThenBy(v => v.ScreenName ?? "", StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        public ScreenVaultResponse BuildResponse(string lang = "tr")
        {
            List<SavedScreenPemView> views = GetViews(lang);
            string summary = views.Count == 0
                ? Loc.Pick(lang,
                    "Henüz kayıtlı salon (.PEM) sertifikası yok",
                    "No saved screen (.PEM) certificates yet",
                    "Noch keine Saal-Zertifikate (.PEM) gespeichert",
                    "Aún no hay certificados de sala (.PEM) guardados")
                : string.Format(
                    Loc.Pick(lang,
                        "{0} salon sertifikası kayıtlı · KDM kontrollerinde otomatik eşleştirilir",
                        "{0} screen certificate(s) saved · Auto-matched during KDM checks",
                        "{0} Saal-Zertifikat(e) gespeichert · Automatischer KDM-Abgleich aktiv",
                        "{0} certificado(s) de sala guardados · Coincidencia automática de KDM activa"),
                    views.Count);

            return new ScreenVaultResponse
            {
                Screens = views,
                SummaryText = summary
            };
        }

        public ScreenVaultResponse ImportPaths(IEnumerable<string> rawPaths, string lang, out int addedCount, out int updatedCount)
        {
            addedCount = 0;
            updatedCount = 0;
            if (rawPaths == null) return BuildResponse(lang);

            List<MediablockParser.ExtractedCertCandidate> bestCandidates = MediablockParser.CollectBestCertificates(rawPaths, lang);
            if (bestCandidates.Count == 0) return BuildResponse(lang);

            lock (_sync)
            {
                List<SavedScreenPemView> currentViews = GetViews(lang);

                foreach (var cand in bestCandidates.OrderBy(c => c.FileName, StringComparer.OrdinalIgnoreCase))
                {
                    SavedScreenPemView existing = FindMatchingScreen(cand.Parsed.Mediablock, currentViews);
                    string nowText = DateTime.Now.ToString("dd.MM.yyyy HH:mm", CultureInfo.InvariantCulture);

                    if (existing != null)
                    {
                        SavedScreenPemEntry target = _entries.FirstOrDefault(e => e.Id == existing.Id);
                        if (target != null)
                        {
                            target.OriginalFileName = cand.FileName;
                            target.RawCertBase64 = Convert.ToBase64String(cand.RawBytes);
                            target.AddedAtText = nowText;
                            updatedCount++;
                        }
                    }
                    else
                    {
                        string guessedName = GuessOrAssignScreenName(cand.NamingHint, _entries.Select(e => e.ScreenName), lang);
                        SavedScreenPemEntry newEntry = new SavedScreenPemEntry
                        {
                            Id = Guid.NewGuid().ToString("N"),
                            ScreenName = guessedName,
                            OriginalFileName = cand.FileName,
                            RawCertBase64 = Convert.ToBase64String(cand.RawBytes),
                            AddedAtText = nowText
                        };
                        _entries.Add(newEntry);
                        currentViews.Add(new SavedScreenPemView
                        {
                            Id = newEntry.Id,
                            ScreenName = guessedName,
                            SortOrder = ParseScreenSortOrder(guessedName),
                            OriginalFileName = cand.FileName,
                            Mediablock = cand.Parsed.Mediablock
                        });
                        addedCount++;
                    }
                }

                if (addedCount > 0 || updatedCount > 0)
                    SaveToDiskLocked();
            }

            return BuildResponse(lang);
        }

        public ScreenVaultResponse ReplaceScreenPem(string id, string newFilePath, string lang, out bool replaced)
        {
            replaced = false;
            if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(newFilePath) || !File.Exists(newFilePath))
                return BuildResponse(lang);

            List<MediablockParser.ExtractedCertCandidate> best = MediablockParser.CollectBestCertificates(new[] { newFilePath }, lang);
            MediablockParser.ExtractedCertCandidate winner = best.OrderByDescending(c => c.Score).FirstOrDefault();
            if (winner == null) return BuildResponse(lang);

            lock (_sync)
            {
                SavedScreenPemEntry target = _entries.FirstOrDefault(e => e.Id == id);
                if (target != null)
                {
                    target.OriginalFileName = winner.FileName;
                    target.RawCertBase64 = Convert.ToBase64String(winner.RawBytes);
                    target.AddedAtText = DateTime.Now.ToString("dd.MM.yyyy HH:mm", CultureInfo.InvariantCulture);
                    SaveToDiskLocked();
                    replaced = true;
                }
            }

            return BuildResponse(lang);
        }

        public ScreenVaultResponse RenameScreen(string id, string newScreenName, string lang)
        {
            if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(newScreenName))
                return BuildResponse(lang);

            lock (_sync)
            {
                SavedScreenPemEntry target = _entries.FirstOrDefault(e => e.Id == id);
                if (target != null)
                {
                    target.ScreenName = newScreenName.Trim();
                    SaveToDiskLocked();
                }
            }

            return BuildResponse(lang);
        }

        public ScreenVaultResponse RemoveScreen(string id, string lang)
        {
            if (string.IsNullOrWhiteSpace(id)) return BuildResponse(lang);

            lock (_sync)
            {
                int removed = _entries.RemoveAll(e => e.Id == id);
                if (removed > 0) SaveToDiskLocked();
            }

            return BuildResponse(lang);
        }

        public ScreenVaultResponse ClearAll(string lang)
        {
            lock (_sync)
            {
                _entries.Clear();
                SaveToDiskLocked();
            }

            return BuildResponse(lang);
        }

        public static SavedScreenPemView FindMatchingScreen(MediablockInfo targetMb, IEnumerable<SavedScreenPemView> screens)
        {
            if (targetMb == null || screens == null) return null;
            List<SavedScreenPemView> list = screens as List<SavedScreenPemView> ?? screens.ToList();
            if (list.Count == 0) return null;

            string dnq = targetMb.DeviceDnQualifier;
            if (!string.IsNullOrWhiteSpace(dnq) && dnq != "-")
            {
                SavedScreenPemView byDnq = list.FirstOrDefault(s =>
                    s.Mediablock != null &&
                    !string.IsNullOrWhiteSpace(s.Mediablock.DeviceDnQualifier) &&
                    s.Mediablock.DeviceDnQualifier != "-" &&
                    string.Equals(s.Mediablock.DeviceDnQualifier, dnq, StringComparison.Ordinal));
                if (byDnq != null) return byDnq;
            }

            string pureSn = MediablockParser.NormalizePureSerial(targetMb.SerialDisplay);
            if (!string.IsNullOrEmpty(pureSn) && pureSn.Length >= 3)
            {
                SavedScreenPemView bySn = list.FirstOrDefault(s =>
                    s.Mediablock != null &&
                    MediablockParser.NormalizePureSerial(s.Mediablock.SerialDisplay) == pureSn);
                if (bySn != null) return bySn;
            }

            return null;
        }

        public static string LocalizeScreenName(string rawName, string lang)
        {
            if (string.IsNullOrWhiteSpace(rawName)) return rawName ?? "";
            Match m = Regex.Match(
                rawName.Trim(),
                @"^(?:Salon|Screen|Saal|Sala|Hall|Auditorium)\s*0*(\d{1,3})$",
                RegexOptions.IgnoreCase);
            if (m.Success)
            {
                int num;
                if (int.TryParse(m.Groups[1].Value, out num) && num >= 1)
                {
                    string word = Loc.Pick(lang, "Salon", "Screen", "Saal", "Sala");
                    return word + " " + num;
                }
            }
            return rawName;
        }

        private static string GuessOrAssignScreenName(string namingHint, IEnumerable<string> existingNames, string lang)
        {
            string word = Loc.Pick(lang, "Salon", "Screen", "Saal", "Sala");
            List<string> rawExisting = (existingNames ?? Enumerable.Empty<string>())
                .Where(s => !string.IsNullOrWhiteSpace(s))
                .ToList();
            HashSet<string> existingSet = new HashSet<string>(
                rawExisting.Select(s => LocalizeScreenName(s, lang)),
                StringComparer.OrdinalIgnoreCase);

            HashSet<int> usedNums = new HashSet<int>();
            foreach (string ex in rawExisting)
            {
                Match mDef = Regex.Match(ex.Trim(), @"^(?:Salon|Screen|Saal|Sala|Hall|Auditorium)\s*0*(\d{1,3})$", RegexOptions.IgnoreCase);
                int ord;
                if (mDef.Success && int.TryParse(mDef.Groups[1].Value, out ord) && ord >= 1 && ord < 900)
                    usedNums.Add(ord);
                else
                {
                    ord = ParseScreenSortOrder(ex);
                    if (ord >= 1 && ord < 900) usedNums.Add(ord);
                }
            }

            Match mExplicit = Regex.Match(
                namingHint ?? "",
                @"(?:^|[_\-\s])(?:Salon|Screen|Saal|Sala|Hall|Aud|Auditorium)[_\-\s]*0*(\d{1,2})(?:$|[_\-\s\.])",
                RegexOptions.IgnoreCase);

            if (mExplicit.Success)
            {
                int n;
                if (int.TryParse(mExplicit.Groups[1].Value, out n) && n >= 1 && n <= 99)
                {
                    string candidate = word + " " + n;
                    if (!usedNums.Contains(n) && !existingSet.Contains(candidate))
                        return candidate;
                }
            }

            for (int i = 1; i <= 99; i++)
            {
                string cand = word + " " + i;
                if (!usedNums.Contains(i) && !existingSet.Contains(cand))
                    return cand;
            }

            return word + " " + (existingSet.Count + 1);
        }

        public static int ParseScreenSortOrder(string screenName)
        {
            if (string.IsNullOrWhiteSpace(screenName)) return 999;
            Match m = Regex.Match(screenName, @"(\d{1,3})");
            int n;
            if (m.Success && int.TryParse(m.Groups[1].Value, out n))
                return n;
            return 999;
        }
    }
}
