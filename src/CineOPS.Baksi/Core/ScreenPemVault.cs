using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml;

namespace CineOPS.Baksi.Core
{
    public class ScreenPemVault
    {
        public const string ALL_CINEMAS_ID = "ALL";

        private readonly object _sync = new object();
        private readonly string _vaultFilePath;
        private readonly string _legacyVaultFilePath;
        private readonly JsonSerializerOptions _jsonOpts = new JsonSerializerOptions
        {
            WriteIndented = true,
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            PropertyNameCaseInsensitive = true
        };

        private List<SavedCinemaGroup> _cinemas = new List<SavedCinemaGroup>();
        private string _activeCinemaId = ALL_CINEMAS_ID;
        private List<VaultDeviceConflictItem> _activeImportConflicts;

        private static readonly Regex ScreenFolderNameRx = new Regex(
            @"^(?:Salon|Screen|Saal|Sala|Hall|Aud|Auditorium|Certificates?|Pems?|Certs?)[_\-\s]*0*\d*$|^\d{1,2}$",
            RegexOptions.IgnoreCase);

        private static readonly HashSet<string> GenericSystemFolderNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "Desktop", "Masaüstü", "Downloads", "İndirilenler", "Indirilenler", "Documents", "Belgeler",
            "Tmp", "Temp", "Certificates", "Certs", "PEM", "PEMs", "KDM", "KDMs"
        };

        public ScreenPemVault()
        {
            string baseDir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "CINEOPS", "BAKSI");
            Directory.CreateDirectory(baseDir);
            _vaultFilePath = Path.Combine(baseDir, "cinemas_vault.json");
            _legacyVaultFilePath = Path.Combine(baseDir, "screens_vault.json");
            LoadFromDisk();
        }

        private void LoadFromDisk()
        {
            lock (_sync)
            {
                if (File.Exists(_vaultFilePath))
                {
                    try
                    {
                        string raw = File.ReadAllText(_vaultFilePath, Encoding.UTF8);
                        SavedCinemaVaultFile loaded = JsonSerializer.Deserialize<SavedCinemaVaultFile>(raw, _jsonOpts);
                        if (loaded != null && loaded.Cinemas != null)
                        {
                            _cinemas = loaded.Cinemas;
                            foreach (var c in _cinemas)
                            {
                                if (string.IsNullOrWhiteSpace(c.Id)) c.Id = Guid.NewGuid().ToString("N");
                                if (c.Screens == null) c.Screens = new List<SavedScreenPemEntry>();
                                foreach (var s in c.Screens) s.CinemaId = c.Id;
                            }
                            _activeCinemaId = NormalizeActiveCinemaIdLocked(loaded.ActiveCinemaId);
                            return;
                        }
                    }
                    catch
                    {
                    }
                }

                // Seamless migration from v1.2 / v1.3 single-cinema screens_vault.json
                if (File.Exists(_legacyVaultFilePath))
                {
                    try
                    {
                        string rawLegacy = File.ReadAllText(_legacyVaultFilePath, Encoding.UTF8);
                        var legacyEntries = JsonSerializer.Deserialize<List<SavedScreenPemEntry>>(rawLegacy, _jsonOpts);
                        if (legacyEntries != null && legacyEntries.Count > 0)
                        {
                            string cid = Guid.NewGuid().ToString("N");
                            foreach (var s in legacyEntries)
                            {
                                if (string.IsNullOrWhiteSpace(s.Id)) s.Id = Guid.NewGuid().ToString("N");
                                s.CinemaId = cid;
                            }
                            _cinemas = new List<SavedCinemaGroup>
                            {
                                new SavedCinemaGroup
                                {
                                    Id = cid,
                                    CinemaName = "Sinemam",
                                    IsDefaultCinema = true,
                                    UpdatedAtText = DateTime.Now.ToString("dd.MM.yyyy HH:mm", CultureInfo.InvariantCulture),
                                    Screens = legacyEntries
                                }
                            };
                            _activeCinemaId = cid;
                            SaveToDiskLocked();
                            return;
                        }
                    }
                    catch
                    {
                    }
                }

                _cinemas = new List<SavedCinemaGroup>();
                _activeCinemaId = ALL_CINEMAS_ID;
            }
        }

        private string NormalizeActiveCinemaIdLocked(string candidate)
        {
            if (_cinemas.Count == 0) return ALL_CINEMAS_ID;
            if (string.Equals(candidate, ALL_CINEMAS_ID, StringComparison.OrdinalIgnoreCase))
                return _cinemas.Count == 1 ? _cinemas[0].Id : ALL_CINEMAS_ID;
            if (!string.IsNullOrWhiteSpace(candidate) && _cinemas.Any(c => c.Id == candidate))
                return candidate;
            return _cinemas.Count == 1 ? _cinemas[0].Id : ALL_CINEMAS_ID;
        }

        private void SaveToDiskLocked()
        {
            try
            {
                string dir = Path.GetDirectoryName(_vaultFilePath);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                SavedCinemaVaultFile payload = new SavedCinemaVaultFile
                {
                    Schema = "cineops.baksi.chain",
                    SchemaVersion = 2,
                    ActiveCinemaId = _activeCinemaId,
                    ExportedAt = DateTime.Now.ToString("o"),
                    Cinemas = _cinemas
                };
                string tmpPath = _vaultFilePath + ".tmp";
                string json = JsonSerializer.Serialize(payload, _jsonOpts);
                File.WriteAllText(tmpPath, json, new UTF8Encoding(false));
                File.Move(tmpPath, _vaultFilePath, true);
            }
            catch { }
        }

        public static string LocalizeDefaultCinemaName(string lang)
        {
            return Loc.Pick(lang, "Sinemam", "My Cinema", "Mein Kino", "Mi Cine");
        }

        private static string GetCinemaDisplayName(SavedCinemaGroup c, string lang)
        {
            if (c == null) return LocalizeDefaultCinemaName(lang);
            if (c.IsDefaultCinema || string.IsNullOrWhiteSpace(c.CinemaName))
                return LocalizeDefaultCinemaName(lang);
            return c.CinemaName.Trim();
        }

        public string GetActiveCinemaId()
        {
            lock (_sync)
            {
                return NormalizeActiveCinemaIdLocked(_activeCinemaId);
            }
        }

        public ScreenVaultResponse SetActiveCinema(string cinemaId, string lang = "tr")
        {
            lock (_sync)
            {
                if (string.Equals(cinemaId, ALL_CINEMAS_ID, StringComparison.OrdinalIgnoreCase))
                    _activeCinemaId = ALL_CINEMAS_ID;
                else if (!string.IsNullOrWhiteSpace(cinemaId) && _cinemas.Any(c => c.Id == cinemaId))
                    _activeCinemaId = cinemaId;
                else
                    _activeCinemaId = NormalizeActiveCinemaIdLocked(cinemaId);
                SaveToDiskLocked();
            }
            return BuildResponse(lang);
        }

        public ScreenVaultResponse CreateCinema(string cinemaName, string city, string kdmEmail, string lang, out string createdId)
        {
            createdId = "";
            lock (_sync)
            {
                string cleanName = (cinemaName ?? "").Trim();
                if (string.IsNullOrEmpty(cleanName))
                {
                    int nextNum = _cinemas.Count + 1;
                    cleanName = Loc.Pick(lang, "Sinema ", "Cinema ", "Kino ", "Cine ") + nextNum;
                }

                // Ensure unique display name if exact duplicate
                string baseName = cleanName;
                int dup = 2;
                while (_cinemas.Any(c => string.Equals(GetCinemaDisplayName(c, lang), cleanName, StringComparison.OrdinalIgnoreCase)))
                {
                    cleanName = baseName + " (" + dup + ")";
                    dup++;
                }

                var group = new SavedCinemaGroup
                {
                    Id = Guid.NewGuid().ToString("N"),
                    CinemaName = cleanName,
                    IsDefaultCinema = false,
                    City = (city ?? "").Trim(),
                    KdmEmail = (kdmEmail ?? "").Trim(),
                    UpdatedAtText = DateTime.Now.ToString("dd.MM.yyyy HH:mm", CultureInfo.InvariantCulture),
                    Screens = new List<SavedScreenPemEntry>()
                };
                _cinemas.Add(group);
                _activeCinemaId = group.Id;
                createdId = group.Id;
                SaveToDiskLocked();
            }
            return BuildResponse(lang);
        }

        public ScreenVaultResponse UpdateCinemaMeta(string cinemaId, string cinemaName, string city, string kdmEmail, string lang)
        {
            if (string.IsNullOrWhiteSpace(cinemaId)) return BuildResponse(lang);
            lock (_sync)
            {
                var target = _cinemas.FirstOrDefault(c => c.Id == cinemaId);
                if (target != null)
                {
                    if (!string.IsNullOrWhiteSpace(cinemaName))
                    {
                        target.CinemaName = cinemaName.Trim();
                        target.IsDefaultCinema = false;
                    }
                    if (city != null) target.City = city.Trim();
                    if (kdmEmail != null) target.KdmEmail = kdmEmail.Trim();
                    target.UpdatedAtText = DateTime.Now.ToString("dd.MM.yyyy HH:mm", CultureInfo.InvariantCulture);
                    SaveToDiskLocked();
                }
            }
            return BuildResponse(lang);
        }

        public ScreenVaultResponse DeleteCinema(string cinemaId, string lang)
        {
            if (string.IsNullOrWhiteSpace(cinemaId)) return BuildResponse(lang);
            lock (_sync)
            {
                int removed = _cinemas.RemoveAll(c => c.Id == cinemaId);
                if (removed > 0)
                {
                    _activeCinemaId = NormalizeActiveCinemaIdLocked(_activeCinemaId);
                    SaveToDiskLocked();
                }
            }
            return BuildResponse(lang);
        }

        public List<SavedCinemaGroupView> GetCinemaViews(string lang = "tr")
        {
            lock (_sync)
            {
                return _cinemas
                    .Select(c => new SavedCinemaGroupView
                    {
                        Id = c.Id,
                        CinemaName = GetCinemaDisplayName(c, lang),
                        IsDefaultCinema = c.IsDefaultCinema,
                        City = c.City ?? "",
                        KdmEmail = c.KdmEmail ?? "",
                        ContactPerson = c.ContactPerson ?? "",
                        ContactPhone = c.ContactPhone ?? "",
                        SourceTag = c.SourceTag ?? "",
                        UpdatedAtText = c.UpdatedAtText ?? "",
                        ScreenCount = c.Screens != null ? c.Screens.Count : 0
                    })
                    .ToList();
            }
        }

        /// <summary>
        /// Returns all saved screens across all cinemas (or filtered to a specific cinemaId when provided).
        /// </summary>
        public List<SavedScreenPemView> GetViews(string lang = "tr", string filterCinemaId = null)
        {
            List<SavedCinemaGroup> snapshot;
            int totalCinemas;
            lock (_sync)
            {
                totalCinemas = _cinemas.Count;
                snapshot = _cinemas
                    .Select(c => new SavedCinemaGroup
                    {
                        Id = c.Id,
                        CinemaName = c.CinemaName,
                        IsDefaultCinema = c.IsDefaultCinema,
                        City = c.City,
                        KdmEmail = c.KdmEmail,
                        SourceTag = c.SourceTag,
                        UpdatedAtText = c.UpdatedAtText,
                        Screens = c.Screens != null ? c.Screens.ToList() : new List<SavedScreenPemEntry>()
                    })
                    .ToList();
            }

            bool filterSpecific = !string.IsNullOrWhiteSpace(filterCinemaId) &&
                                  !string.Equals(filterCinemaId, ALL_CINEMAS_ID, StringComparison.OrdinalIgnoreCase);

            List<SavedScreenPemView> views = new List<SavedScreenPemView>();
            foreach (var cinema in snapshot)
            {
                if (filterSpecific && cinema.Id != filterCinemaId)
                    continue;

                string cDisplay = GetCinemaDisplayName(cinema, lang);
                bool prefixCinema = totalCinemas > 1 || !cinema.IsDefaultCinema;

                List<SavedScreenPemView> cinemaScreens = new List<SavedScreenPemView>();
                foreach (var entry in cinema.Screens)
                {
                    if (string.IsNullOrWhiteSpace(entry.RawCertBase64)) continue;
                    byte[] bytes;
                    try { bytes = Convert.FromBase64String(entry.RawCertBase64); }
                    catch { continue; }

                    PemAnalysisItem parsed = MediablockParser.TryParseCertificateBytes(bytes, entry.OriginalFileName, null, lang);
                    if (parsed == null) continue;

                    string displayScreenName = LocalizeScreenName(entry.ScreenName, lang);
                    string fullLabel = prefixCinema
                        ? (cDisplay + " · " + displayScreenName)
                        : displayScreenName;

                    cinemaScreens.Add(new SavedScreenPemView
                    {
                        Id = entry.Id,
                        CinemaId = cinema.Id,
                        CinemaName = cDisplay,
                        ScreenName = displayScreenName,
                        FullDisplayName = fullLabel,
                        SortOrder = ParseScreenSortOrder(entry.ScreenName),
                        OriginalFileName = entry.OriginalFileName ?? "",
                        AddedAtText = entry.AddedAtText ?? "",
                        SeatCount = entry.SeatCount ?? "",
                        ScreenFormat = entry.ScreenFormat ?? "",
                        SoundFormat = entry.SoundFormat ?? "",
                        ProjectorSummary = entry.ProjectorSummary ?? "",
                        KdmEmail = cinema.KdmEmail ?? "",
                        SourceTag = cinema.SourceTag ?? "",
                        ChainCount = parsed.ChainCount,
                        NotBeforeText = parsed.NotBeforeText,
                        NotAfterText = parsed.NotAfterText,
                        ExpiryYear = parsed.ExpiryYear,
                        ValidityState = parsed.ValidityState,
                        ValidityBadgeText = parsed.ValidityBadgeText,
                        Mediablock = parsed.Mediablock
                    });
                }

                views.AddRange(cinemaScreens
                    .OrderBy(v => v.SortOrder)
                    .ThenBy(v => v.ScreenName ?? "", StringComparer.OrdinalIgnoreCase));
            }

            return views;
        }

        public ScreenVaultResponse BuildResponse(string lang = "tr", List<VaultDeviceConflictItem> conflicts = null)
        {
            string activeId;
            lock (_sync)
            {
                activeId = _activeCinemaId;
                if (activeId != ALL_CINEMAS_ID && !_cinemas.Any(c => c.Id == activeId))
                    activeId = NormalizeActiveCinemaIdLocked(activeId);
            }

            List<SavedCinemaGroupView> cinemaViews = GetCinemaViews(lang);
            List<SavedScreenPemView> allScreens = GetViews(lang, ALL_CINEMAS_ID);
            List<SavedScreenPemView> visibleScreens = (activeId == ALL_CINEMAS_ID)
                ? allScreens
                : allScreens.Where(s => s.CinemaId == activeId).ToList();

            string summary;
            if (allScreens.Count == 0 && cinemaViews.Count == 0)
            {
                summary = Loc.Pick(lang,
                    "Henüz kayıtlı sinema veya salon (.PEM) sertifikası yok",
                    "No saved cinemas or screen (.PEM) certificates yet",
                    "Noch keine Kinos oder Saal-Zertifikate (.PEM) gespeichert",
                    "Aún no hay cines ni certificados de sala (.PEM) guardados");
            }
            else if (cinemaViews.Count <= 1)
            {
                string cName = cinemaViews.Count == 1 ? cinemaViews[0].CinemaName : LocalizeDefaultCinemaName(lang);
                summary = string.Format(
                    Loc.Pick(lang,
                        "{0} · {1} salon sertifikası kayıtlı · KDM kontrollerinde otomatik eşleştirilir",
                        "{0} · {1} screen certificate(s) saved · Auto-matched during KDM checks",
                        "{0} · {1} Saal-Zertifikat(e) gespeichert · Automatischer KDM-Abgleich aktiv",
                        "{0} · {1} certificado(s) de sala guardados · Coincidencia automática de KDM activa"),
                    cName, allScreens.Count);
            }
            else
            {
                summary = string.Format(
                    Loc.Pick(lang,
                        "{0} sinema · Toplam {1} salon (.PEM) kayıtlı · Zincir KDM eşleştirmesi aktif",
                        "{0} cinemas · {1} total screen (.PEM) certificates · Chain KDM matching active",
                        "{0} Kinos · {1} Saal-Zertifikate (.PEM) gesamt · Kinoketten-KDM-Abgleich aktiv",
                        "{0} cines · {1} certificados de sala (.PEM) en total · Coincidencia KDM de cadena activa"),
                    cinemaViews.Count, allScreens.Count);
            }

            return new ScreenVaultResponse
            {
                ActiveCinemaId = activeId,
                TotalCinemaCount = cinemaViews.Count,
                TotalScreenCount = allScreens.Count,
                Cinemas = cinemaViews,
                Screens = visibleScreens,
                AllScreens = allScreens,
                Conflicts = conflicts ?? new List<VaultDeviceConflictItem>(),
                SummaryText = summary
            };
        }

        public string ExportChainBackupJson(string cinemaIdOrAll = ALL_CINEMAS_ID)
        {
            lock (_sync)
            {
                bool onlyOne = !string.IsNullOrWhiteSpace(cinemaIdOrAll) &&
                               !string.Equals(cinemaIdOrAll, ALL_CINEMAS_ID, StringComparison.OrdinalIgnoreCase);
                List<SavedCinemaGroup> exportList = onlyOne
                    ? _cinemas.Where(c => c.Id == cinemaIdOrAll).ToList()
                    : _cinemas.ToList();

                SavedCinemaVaultFile payload = new SavedCinemaVaultFile
                {
                    Schema = "cineops.baksi.chain",
                    SchemaVersion = 2,
                    ActiveCinemaId = onlyOne && exportList.Count == 1 ? exportList[0].Id : ALL_CINEMAS_ID,
                    ExportedAt = DateTime.Now.ToString("o"),
                    Cinemas = exportList
                };
                return JsonSerializer.Serialize(payload, _jsonOpts);
            }
        }

        // Overload preserving backward compatibility
        public ScreenVaultResponse ImportPaths(IEnumerable<string> rawPaths, string lang, out int addedCount, out int updatedCount)
        {
            int importedCinemas;
            return ImportPaths(rawPaths, null, lang, out addedCount, out updatedCount, out importedCinemas);
        }

        public ScreenVaultResponse ImportPaths(
            IEnumerable<string> rawPaths,
            string explicitTargetCinemaId,
            string lang,
            out int addedCount,
            out int updatedCount,
            out int importedCinemaCount)
        {
            addedCount = 0;
            updatedCount = 0;
            importedCinemaCount = 0;
            if (rawPaths == null) return BuildResponse(lang);

            List<VaultDeviceConflictItem> collectedConflicts = new List<VaultDeviceConflictItem>();
            lock (_sync)
            {
                _activeImportConflicts = collectedConflicts;
                try
                {
                    List<string> regularCertInputs = new List<string>();
                    string suggestedCinemaNameForRegular = null;
                    string lastTouchedCinemaId = null;
                    int touchedStructuredCinemas = 0;

                    foreach (string rawPath in rawPaths)
                    {
                        if (string.IsNullOrWhiteSpace(rawPath)) continue;

                        if (File.Exists(rawPath))
                        {
                            string full = Path.GetFullPath(rawPath);
                            string ext = Path.GetExtension(full).ToLowerInvariant();
                            if (ext == ".json")
                            {
                                string cid;
                                int cImp;
                                if (TryImportChainJsonFileLocked(full, lang, ref addedCount, ref updatedCount, out cImp, out cid))
                                {
                                    importedCinemaCount += cImp;
                                    touchedStructuredCinemas += Math.Max(1, cImp);
                                    if (!string.IsNullOrEmpty(cid)) lastTouchedCinemaId = cid;
                                }
                            }
                            else if (ext == ".zip")
                            {
                                string cid;
                                bool isNewCin;
                                if (TryImportMerkutOrChainZipLocked(full, lang, ref addedCount, ref updatedCount, out isNewCin, out cid))
                                {
                                    if (isNewCin) importedCinemaCount++;
                                    touchedStructuredCinemas++;
                                    if (!string.IsNullOrEmpty(cid)) lastTouchedCinemaId = cid;
                                }
                                else
                                {
                                    regularCertInputs.Add(full);
                                }
                            }
                            else if (MediablockParser.IsCertFileExtension(ext))
                            {
                                regularCertInputs.Add(full);
                            }
                        }
                        else if (Directory.Exists(rawPath))
                        {
                            string fullDir = Path.GetFullPath(rawPath);
                            HandleDirectoryImportLocked(
                                fullDir,
                                explicitTargetCinemaId,
                                lang,
                                regularCertInputs,
                                ref suggestedCinemaNameForRegular,
                                ref addedCount,
                                ref updatedCount,
                                ref importedCinemaCount,
                                ref touchedStructuredCinemas,
                                ref lastTouchedCinemaId);
                        }
                    }

                    if (regularCertInputs.Count > 0)
                    {
                        SavedCinemaGroup targetCinema = ResolveOrCreateTargetCinemaLocked(
                            explicitTargetCinemaId,
                            suggestedCinemaNameForRegular,
                            lang,
                            out bool createdNew);
                        if (createdNew && !targetCinema.IsDefaultCinema)
                            importedCinemaCount++;

                        ImportRawCertInputsIntoCinemaLocked(targetCinema, regularCertInputs, lang, ref addedCount, ref updatedCount);
                        lastTouchedCinemaId = targetCinema.Id;
                    }

                    if (touchedStructuredCinemas > 1)
                    {
                        _activeCinemaId = ALL_CINEMAS_ID;
                    }
                    else if (!string.IsNullOrEmpty(lastTouchedCinemaId) && _cinemas.Any(c => c.Id == lastTouchedCinemaId))
                    {
                        _activeCinemaId = lastTouchedCinemaId;
                    }

                    if (addedCount > 0 || updatedCount > 0 || importedCinemaCount > 0 || collectedConflicts.Count > 0)
                        SaveToDiskLocked();
                }
                finally
                {
                    _activeImportConflicts = null;
                }
            }

            return BuildResponse(lang, collectedConflicts);
        }

        private void HandleDirectoryImportLocked(
            string fullDir,
            string explicitTargetCinemaId,
            string lang,
            List<string> regularCertInputs,
            ref string suggestedCinemaNameForRegular,
            ref int addedCount,
            ref int updatedCount,
            ref int importedCinemaCount,
            ref int touchedStructuredCinemas,
            ref string lastTouchedCinemaId)
        {
            try
            {
                // 1) Check for any chain .json or MERKUT .zip archives directly inside this directory (or 1 level down)
                List<string> topAndChildFiles = new List<string>();
                topAndChildFiles.AddRange(Directory.GetFiles(fullDir, "*.*", SearchOption.TopDirectoryOnly));
                string[] subDirs = Directory.GetDirectories(fullDir);
                foreach (string sd in subDirs)
                {
                    try { topAndChildFiles.AddRange(Directory.GetFiles(sd, "*.zip", SearchOption.TopDirectoryOnly)); } catch { }
                    try { topAndChildFiles.AddRange(Directory.GetFiles(sd, "*.json", SearchOption.TopDirectoryOnly)); } catch { }
                }

                HashSet<string> handledFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (string f in topAndChildFiles)
                {
                    string ext = Path.GetExtension(f).ToLowerInvariant();
                    if (ext == ".json")
                    {
                        string cid;
                        int cImp;
                        if (TryImportChainJsonFileLocked(f, lang, ref addedCount, ref updatedCount, out cImp, out cid))
                        {
                            handledFiles.Add(f);
                            importedCinemaCount += cImp;
                            touchedStructuredCinemas += Math.Max(1, cImp);
                            if (!string.IsNullOrEmpty(cid)) lastTouchedCinemaId = cid;
                        }
                    }
                    else if (ext == ".zip")
                    {
                        string cid;
                        bool isNewCin;
                        if (TryImportMerkutOrChainZipLocked(f, lang, ref addedCount, ref updatedCount, out isNewCin, out cid))
                        {
                            handledFiles.Add(f);
                            if (isNewCin) importedCinemaCount++;
                            touchedStructuredCinemas++;
                            if (!string.IsNullOrEmpty(cid)) lastTouchedCinemaId = cid;
                        }
                    }
                }

                // 2) Check if this folder is a Cinema Chain parent folder containing multiple cinema subfolders
                //    e.g. Sinemalar/Aksin Erasta/*.pem, Sinemalar/Aksin MarkAntalya/*.pem
                List<string> cinemaSubFolders = new List<string>();
                foreach (string sd in subDirs)
                {
                    string sdName = Path.GetFileName(sd.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
                    if (string.IsNullOrWhiteSpace(sdName) || sdName.StartsWith(".") || ScreenFolderNameRx.IsMatch(sdName))
                        continue;

                    bool hasAnyUnhandledCert = Directory.GetFiles(sd, "*.*", SearchOption.AllDirectories)
                        .Any(cf => !handledFiles.Contains(cf) &&
                                   (MediablockParser.IsCertFileExtension(Path.GetExtension(cf)) ||
                                    string.Equals(Path.GetExtension(cf), ".zip", StringComparison.OrdinalIgnoreCase)));
                    if (hasAnyUnhandledCert)
                        cinemaSubFolders.Add(sd);
                }

                bool hasLooseRootCerts = Directory.GetFiles(fullDir, "*.*", SearchOption.TopDirectoryOnly)
                    .Any(cf => !handledFiles.Contains(cf) &&
                               (MediablockParser.IsCertFileExtension(Path.GetExtension(cf)) ||
                                string.Equals(Path.GetExtension(cf), ".zip", StringComparison.OrdinalIgnoreCase)));

                if (cinemaSubFolders.Count >= 2 && !hasLooseRootCerts)
                {
                    foreach (string cFolder in cinemaSubFolders.OrderBy(x => x, StringComparer.OrdinalIgnoreCase))
                    {
                        string cName = CleanFolderToCinemaName(Path.GetFileName(cFolder));
                        SavedCinemaGroup group = FindOrCreateNamedCinemaLocked(cName, "", "", "", "", "", out bool isNew);
                        if (isNew) importedCinemaCount++;
                        int beforeAdd = addedCount, beforeUpd = updatedCount;
                        List<string> filesInSub = Directory.GetFiles(cFolder, "*.*", SearchOption.AllDirectories)
                            .Where(cf => !handledFiles.Contains(cf))
                            .ToList();
                        ImportRawCertInputsIntoCinemaLocked(group, filesInSub, lang, ref addedCount, ref updatedCount);
                        if (addedCount > beforeAdd || updatedCount > beforeUpd)
                        {
                            touchedStructuredCinemas++;
                            lastTouchedCinemaId = group.Id;
                        }
                    }
                    return;
                }

                // 3) Single cinema directory: collect remaining cert/zip files
                List<string> remaining = Directory.GetFiles(fullDir, "*.*", SearchOption.AllDirectories)
                    .Where(cf => !handledFiles.Contains(cf) &&
                                 (MediablockParser.IsCertFileExtension(Path.GetExtension(cf)) ||
                                  string.Equals(Path.GetExtension(cf), ".zip", StringComparison.OrdinalIgnoreCase)))
                    .ToList();

                if (remaining.Count > 0)
                {
                    string dirBase = Path.GetFileName(fullDir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
                    if (!string.IsNullOrWhiteSpace(dirBase) &&
                        !GenericSystemFolderNames.Contains(dirBase) &&
                        !ScreenFolderNameRx.IsMatch(dirBase))
                    {
                        suggestedCinemaNameForRegular = CleanFolderToCinemaName(dirBase);
                    }
                    regularCertInputs.AddRange(remaining);
                }
            }
            catch { }
        }

        private SavedCinemaGroup ResolveOrCreateTargetCinemaLocked(
            string explicitTargetCinemaId,
            string suggestedCinemaName,
            string lang,
            out bool createdNew)
        {
            createdNew = false;

            if (!string.IsNullOrWhiteSpace(explicitTargetCinemaId) &&
                !string.Equals(explicitTargetCinemaId, ALL_CINEMAS_ID, StringComparison.OrdinalIgnoreCase))
            {
                var found = _cinemas.FirstOrDefault(c => c.Id == explicitTargetCinemaId);
                if (found != null)
                {
                    if (found.IsDefaultCinema && found.Screens.Count == 0 && !string.IsNullOrWhiteSpace(suggestedCinemaName))
                    {
                        found.CinemaName = suggestedCinemaName.Trim();
                        found.IsDefaultCinema = false;
                    }
                    return found;
                }
            }

            if (!string.IsNullOrWhiteSpace(_activeCinemaId) &&
                !string.Equals(_activeCinemaId, ALL_CINEMAS_ID, StringComparison.OrdinalIgnoreCase))
            {
                var active = _cinemas.FirstOrDefault(c => c.Id == _activeCinemaId);
                if (active != null)
                {
                    if (active.IsDefaultCinema && active.Screens.Count == 0 && !string.IsNullOrWhiteSpace(suggestedCinemaName))
                    {
                        active.CinemaName = suggestedCinemaName.Trim();
                        active.IsDefaultCinema = false;
                    }
                    return active;
                }
            }

            if (!string.IsNullOrWhiteSpace(suggestedCinemaName))
            {
                return FindOrCreateNamedCinemaLocked(suggestedCinemaName, "", "", "", "", "", out createdNew);
            }

            if (_cinemas.Count == 1)
                return _cinemas[0];

            var def = new SavedCinemaGroup
            {
                Id = Guid.NewGuid().ToString("N"),
                CinemaName = LocalizeDefaultCinemaName(lang),
                IsDefaultCinema = _cinemas.Count == 0,
                UpdatedAtText = DateTime.Now.ToString("dd.MM.yyyy HH:mm", CultureInfo.InvariantCulture),
                Screens = new List<SavedScreenPemEntry>()
            };
            _cinemas.Add(def);
            createdNew = true;
            return def;
        }

        private SavedCinemaGroup FindOrCreateNamedCinemaLocked(
            string cinemaName,
            string city,
            string kdmEmail,
            string contactPerson,
            string contactPhone,
            string sourceTag,
            out bool createdNew)
        {
            createdNew = false;
            string clean = (cinemaName ?? "").Trim();
            if (string.IsNullOrEmpty(clean)) clean = "Sinema " + (_cinemas.Count + 1);

            var existing = _cinemas.FirstOrDefault(c =>
                !c.IsDefaultCinema &&
                string.Equals((c.CinemaName ?? "").Trim(), clean, StringComparison.OrdinalIgnoreCase));

            // Upgrade an empty default placeholder cinema instead of leaving a dead "Sinemam (0)" tab
            if (existing == null && _cinemas.Count == 1 && _cinemas[0].IsDefaultCinema && _cinemas[0].Screens.Count == 0)
            {
                existing = _cinemas[0];
                existing.CinemaName = clean;
                existing.IsDefaultCinema = false;
                createdNew = true;
            }

            if (existing != null)
            {
                if (!string.IsNullOrWhiteSpace(city)) existing.City = city.Trim();
                if (!string.IsNullOrWhiteSpace(kdmEmail)) existing.KdmEmail = kdmEmail.Trim();
                if (!string.IsNullOrWhiteSpace(contactPerson)) existing.ContactPerson = contactPerson.Trim();
                if (!string.IsNullOrWhiteSpace(contactPhone)) existing.ContactPhone = contactPhone.Trim();
                if (!string.IsNullOrWhiteSpace(sourceTag)) existing.SourceTag = sourceTag.Trim();
                existing.UpdatedAtText = DateTime.Now.ToString("dd.MM.yyyy HH:mm", CultureInfo.InvariantCulture);
                return existing;
            }

            var created = new SavedCinemaGroup
            {
                Id = Guid.NewGuid().ToString("N"),
                CinemaName = clean,
                IsDefaultCinema = false,
                City = (city ?? "").Trim(),
                KdmEmail = (kdmEmail ?? "").Trim(),
                ContactPerson = (contactPerson ?? "").Trim(),
                ContactPhone = (contactPhone ?? "").Trim(),
                SourceTag = (sourceTag ?? "").Trim(),
                UpdatedAtText = DateTime.Now.ToString("dd.MM.yyyy HH:mm", CultureInfo.InvariantCulture),
                Screens = new List<SavedScreenPemEntry>()
            };
            _cinemas.Add(created);
            createdNew = true;
            return created;
        }

        private void ImportRawCertInputsIntoCinemaLocked(
            SavedCinemaGroup targetCinema,
            IEnumerable<string> certInputs,
            string lang,
            ref int addedCount,
            ref int updatedCount)
        {
            List<MediablockParser.ExtractedCertCandidate> bestCandidates = MediablockParser.CollectBestCertificates(certInputs, lang);
            if (bestCandidates.Count == 0) return;

            string nowText = DateTime.Now.ToString("dd.MM.yyyy HH:mm", CultureInfo.InvariantCulture);
            foreach (var cand in bestCandidates.OrderBy(c => c.FileName, StringComparer.OrdinalIgnoreCase))
            {
                UpsertScreenInCinemaLocked(
                    targetCinema,
                    cand.FileName,
                    cand.RawBytes,
                    cand.Parsed.Mediablock,
                    null,
                    cand.NamingHint,
                    null,
                    null,
                    null,
                    null,
                    null,
                    nowText,
                    lang,
                    ref addedCount,
                    ref updatedCount);
            }
            targetCinema.UpdatedAtText = nowText;
        }

        private bool FindDeviceAcrossAllCinemasLocked(
            MediablockInfo targetMb,
            string lang,
            out SavedCinemaGroup foundCinema,
            out SavedScreenPemEntry foundScreen,
            out MediablockInfo foundMb)
        {
            foundCinema = null;
            foundScreen = null;
            foundMb = null;
            if (targetMb == null) return false;

            foreach (var c in _cinemas)
            {
                if (c.Screens == null) continue;
                foreach (var s in c.Screens)
                {
                    if (string.IsNullOrWhiteSpace(s.RawCertBase64)) continue;
                    try
                    {
                        byte[] eb = Convert.FromBase64String(s.RawCertBase64);
                        var ep = MediablockParser.TryParseCertificateBytes(eb, s.OriginalFileName, null, lang);
                        if (ep != null && MediablockParser.IsSameDevice(ep.Mediablock, targetMb))
                        {
                            foundCinema = c;
                            foundScreen = s;
                            foundMb = ep.Mediablock;
                            return true;
                        }
                    }
                    catch { }
                }
            }
            return false;
        }

        private static string CleanSerialDisplayOnly(string rawSerial)
        {
            string s = Regex.Replace(rawSerial ?? "-", @"\s*\((?:H\d+\s*\/\s*)?Hex:\s*[0-9A-Fa-f]+\)", "", RegexOptions.IgnoreCase).Trim();
            return string.IsNullOrEmpty(s) ? "-" : s;
        }

        private void UpsertScreenInCinemaLocked(
            SavedCinemaGroup cinema,
            string fileName,
            byte[] rawCertBytes,
            MediablockInfo parsedMb,
            string explicitScreenName,
            string namingHint,
            string seatCount,
            string screenFormat,
            string soundFormat,
            string projectorSummary,
            string projectorSerial,
            string nowText,
            string lang,
            ref int addedCount,
            ref int updatedCount)
        {
            if (cinema == null || rawCertBytes == null || rawCertBytes.Length == 0 || parsedMb == null)
                return;

            // Cross-cinema duplicate guard: if this MediaBlock is already registered in ANOTHER cinema, pause and prompt operator to move/transfer it!
            if (_activeImportConflicts != null &&
                FindDeviceAcrossAllCinemasLocked(parsedMb, lang, out SavedCinemaGroup exCin, out SavedScreenPemEntry exScr, out _) &&
                exCin != null && exScr != null && exCin.Id != cinema.Id)
            {
                string hintedScreenLabel = explicitScreenName;
                if (string.IsNullOrWhiteSpace(hintedScreenLabel) && !string.IsNullOrWhiteSpace(namingHint))
                {
                    Match mHint = Regex.Match(
                        namingHint,
                        @"(?:^|[_\-\s])(?:Salon|Screen|Saal|Sala|Hall|Aud|Auditorium)[_\-\s]*0*(\d{1,2})(?:$|[_\-\s\.])",
                        RegexOptions.IgnoreCase);
                    if (mHint.Success)
                        hintedScreenLabel = Loc.Pick(lang, "Salon ", "Screen ", "Saal ", "Sala ") + int.Parse(mHint.Groups[1].Value, CultureInfo.InvariantCulture);
                }

                SavedScreenPemEntry occupiedTarget = null;
                MediablockInfo occupiedMb = null;
                if (!string.IsNullOrWhiteSpace(hintedScreenLabel))
                {
                    string normHint = LocalizeScreenName(hintedScreenLabel.Trim(), "tr");
                    occupiedTarget = cinema.Screens.FirstOrDefault(e =>
                        string.Equals(LocalizeScreenName(e.ScreenName, "tr"), normHint, StringComparison.OrdinalIgnoreCase));
                    if (occupiedTarget != null && !string.IsNullOrWhiteSpace(occupiedTarget.RawCertBase64))
                    {
                        try
                        {
                            var occParsed = MediablockParser.TryParseCertificateBytes(
                                Convert.FromBase64String(occupiedTarget.RawCertBase64), occupiedTarget.OriginalFileName, null, lang);
                            occupiedMb = occParsed != null ? occParsed.Mediablock : null;
                        }
                        catch { }
                    }
                }

                string suggestedNew = !string.IsNullOrWhiteSpace(hintedScreenLabel) && occupiedTarget == null
                    ? LocalizeScreenName(hintedScreenLabel, lang)
                    : GuessOrAssignScreenName(namingHint, cinema.Screens.Select(e => e.ScreenName), lang);

                _activeImportConflicts.Add(new VaultDeviceConflictItem
                {
                    ConflictId = Guid.NewGuid().ToString("N"),
                    ExistingCinemaId = exCin.Id,
                    ExistingCinemaName = GetCinemaDisplayName(exCin, lang),
                    ExistingScreenId = exScr.Id,
                    ExistingScreenName = LocalizeScreenName(exScr.ScreenName, lang),
                    TargetCinemaId = cinema.Id,
                    TargetCinemaName = GetCinemaDisplayName(cinema, lang),
                    TargetScreenId = occupiedTarget != null ? occupiedTarget.Id : "",
                    TargetScreenName = occupiedTarget != null ? LocalizeScreenName(occupiedTarget.ScreenName, lang) : "",
                    TargetExistingSerial = occupiedMb != null ? CleanSerialDisplayOnly(occupiedMb.SerialDisplay) : "",
                    TargetExistingBrandModel = occupiedMb != null ? CombineVendorModel(occupiedMb.Manufacturer, occupiedMb.ModelLabel) : "",
                    SuggestedNewScreenName = suggestedNew,
                    IncomingFileName = fileName ?? "Certificate.pem",
                    IncomingRawCertBase64 = Convert.ToBase64String(rawCertBytes),
                    IncomingMediablock = parsedMb
                });
                return;
            }

            SavedScreenPemEntry match = null;
            foreach (var entry in cinema.Screens)
            {
                if (string.IsNullOrWhiteSpace(entry.RawCertBase64)) continue;
                try
                {
                    byte[] eb = Convert.FromBase64String(entry.RawCertBase64);
                    var ep = MediablockParser.TryParseCertificateBytes(eb, entry.OriginalFileName, null, lang);
                    if (ep != null && MediablockParser.IsSameDevice(ep.Mediablock, parsedMb))
                    {
                        match = entry;
                        break;
                    }
                }
                catch { }
            }

            // If MERKUT gave an explicit auditorium name (e.g. Salon 3) whose MediaBlock hardware was swapped, match by explicit screen name
            if (match == null && !string.IsNullOrWhiteSpace(explicitScreenName))
            {
                string normExp = LocalizeScreenName(explicitScreenName.Trim(), "tr");
                match = cinema.Screens.FirstOrDefault(e =>
                    string.Equals(LocalizeScreenName(e.ScreenName, "tr"), normExp, StringComparison.OrdinalIgnoreCase));
            }

            if (match != null)
            {
                match.CinemaId = cinema.Id;
                match.OriginalFileName = fileName ?? match.OriginalFileName;
                match.RawCertBase64 = Convert.ToBase64String(rawCertBytes);
                match.AddedAtText = nowText;
                if (!string.IsNullOrWhiteSpace(explicitScreenName)) match.ScreenName = explicitScreenName.Trim();
                if (!string.IsNullOrWhiteSpace(seatCount)) match.SeatCount = seatCount.Trim();
                if (!string.IsNullOrWhiteSpace(screenFormat)) match.ScreenFormat = screenFormat.Trim();
                if (!string.IsNullOrWhiteSpace(soundFormat)) match.SoundFormat = soundFormat.Trim();
                if (!string.IsNullOrWhiteSpace(projectorSummary)) match.ProjectorSummary = projectorSummary.Trim();
                if (!string.IsNullOrWhiteSpace(projectorSerial)) match.ProjectorSerial = projectorSerial.Trim();
                updatedCount++;
            }
            else
            {
                string assignedName = !string.IsNullOrWhiteSpace(explicitScreenName)
                    ? explicitScreenName.Trim()
                    : GuessOrAssignScreenName(namingHint, cinema.Screens.Select(e => e.ScreenName), lang);

                cinema.Screens.Add(new SavedScreenPemEntry
                {
                    Id = Guid.NewGuid().ToString("N"),
                    CinemaId = cinema.Id,
                    ScreenName = assignedName,
                    OriginalFileName = fileName ?? "Certificate.pem",
                    RawCertBase64 = Convert.ToBase64String(rawCertBytes),
                    AddedAtText = nowText,
                    SeatCount = (seatCount ?? "").Trim(),
                    ScreenFormat = (screenFormat ?? "").Trim(),
                    SoundFormat = (soundFormat ?? "").Trim(),
                    ProjectorSummary = (projectorSummary ?? "").Trim(),
                    ProjectorSerial = (projectorSerial ?? "").Trim()
                });
                addedCount++;
            }
        }

        private bool TryImportChainJsonFileLocked(
            string jsonPath,
            string lang,
            ref int addedCount,
            ref int updatedCount,
            out int importedCinemas,
            out string lastCinemaId)
        {
            importedCinemas = 0;
            lastCinemaId = null;
            try
            {
                FileInfo fi = new FileInfo(jsonPath);
                if (fi.Length <= 0 || fi.Length > 40 * 1024 * 1024) return false;
                string raw = File.ReadAllText(jsonPath, Encoding.UTF8);
                return TryImportChainJsonContentLocked(raw, Path.GetFileNameWithoutExtension(jsonPath), lang, ref addedCount, ref updatedCount, out importedCinemas, out lastCinemaId);
            }
            catch
            {
                return false;
            }
        }

        private bool TryImportChainJsonContentLocked(
            string rawJson,
            string fallbackName,
            string lang,
            ref int addedCount,
            ref int updatedCount,
            out int importedCinemas,
            out string lastCinemaId)
        {
            importedCinemas = 0;
            lastCinemaId = null;
            if (string.IsNullOrWhiteSpace(rawJson)) return false;

            List<VaultDeviceConflictItem> savedConflictsSink = _activeImportConflicts;
            _activeImportConflicts = null;
            try
            {
                SavedCinemaVaultFile chainFile = JsonSerializer.Deserialize<SavedCinemaVaultFile>(rawJson, _jsonOpts);
                if (chainFile == null || chainFile.Cinemas == null || chainFile.Cinemas.Count == 0)
                    return false;

                string nowText = DateTime.Now.ToString("dd.MM.yyyy HH:mm", CultureInfo.InvariantCulture);
                foreach (var srcCin in chainFile.Cinemas)
                {
                    if (srcCin == null) continue;
                    string cName = !string.IsNullOrWhiteSpace(srcCin.CinemaName) ? srcCin.CinemaName.Trim() : fallbackName;
                    SavedCinemaGroup dstCin = FindOrCreateNamedCinemaLocked(
                        cName,
                        srcCin.City,
                        srcCin.KdmEmail,
                        srcCin.ContactPerson,
                        srcCin.ContactPhone,
                        srcCin.SourceTag,
                        out bool isNew);
                    if (isNew) importedCinemas++;
                    lastCinemaId = dstCin.Id;

                    if (srcCin.Screens != null)
                    {
                        foreach (var s in srcCin.Screens)
                        {
                            if (s == null || string.IsNullOrWhiteSpace(s.RawCertBase64)) continue;
                            byte[] certBytes;
                            try { certBytes = Convert.FromBase64String(s.RawCertBase64); }
                            catch { continue; }
                            var parsed = MediablockParser.TryParseCertificateBytes(certBytes, s.OriginalFileName, null, lang);
                            if (parsed == null) continue;

                            UpsertScreenInCinemaLocked(
                                dstCin,
                                s.OriginalFileName,
                                certBytes,
                                parsed.Mediablock,
                                s.ScreenName,
                                s.ScreenName,
                                s.SeatCount,
                                s.ScreenFormat,
                                s.SoundFormat,
                                s.ProjectorSummary,
                                s.ProjectorSerial,
                                nowText,
                                lang,
                                ref addedCount,
                                ref updatedCount);
                        }
                    }
                }
                return importedCinemas > 0 || addedCount > 0 || updatedCount > 0;
            }
            catch
            {
                return false;
            }
            finally
            {
                _activeImportConflicts = savedConflictsSink;
            }
        }

        private bool TryImportMerkutOrChainZipLocked(
            string zipPath,
            string lang,
            ref int addedCount,
            ref int updatedCount,
            out bool createdNewCinema,
            out string importedCinemaId)
        {
            createdNewCinema = false;
            importedCinemaId = null;

            try
            {
                using (FileStream fs = new FileStream(zipPath, FileMode.Open, FileAccess.Read, FileShare.Read))
                using (ZipArchive zip = new ZipArchive(fs, ZipArchiveMode.Read))
                {
                    // 1) Check for cineops_cinema.json (MERKUT Ecosystem Manifest v1)
                    ZipArchiveEntry manifestEntry = zip.Entries.FirstOrDefault(e =>
                        string.Equals(e.Name, "cineops_cinema.json", StringComparison.OrdinalIgnoreCase) &&
                        !e.FullName.Contains("__MACOSX"));

                    if (manifestEntry != null && manifestEntry.Length > 0 && manifestEntry.Length <= 10 * 1024 * 1024)
                    {
                        string manifestJson = ReadZipEntryUtf8(manifestEntry);
                        if (ImportMerkutManifestFromZipLocked(zip, zipPath, manifestJson, lang, ref addedCount, ref updatedCount, out createdNewCinema, out importedCinemaId))
                            return true;
                    }

                    // 2) Check for portable BAKSI chain backup JSON inside zip
                    ZipArchiveEntry chainEntry = zip.Entries.FirstOrDefault(e =>
                        (string.Equals(e.Name, "cinemas_vault.json", StringComparison.OrdinalIgnoreCase) ||
                         e.Name.EndsWith(".cineops.json", StringComparison.OrdinalIgnoreCase)) &&
                        !e.FullName.Contains("__MACOSX"));

                    if (chainEntry != null && chainEntry.Length > 0 && chainEntry.Length <= 40 * 1024 * 1024)
                    {
                        int cImp;
                        if (TryImportChainJsonContentLocked(ReadZipEntryUtf8(chainEntry), CleanZipToCinemaName(zipPath), lang, ref addedCount, ref updatedCount, out cImp, out importedCinemaId))
                        {
                            createdNewCinema = cImp > 0;
                            return true;
                        }
                    }

                    // 3) Backwards compatibility for legacy MERKUT v1.0.0 Readiness .ZIP (inventory.xml + certificates/*.pem)
                    ZipArchiveEntry invEntry = zip.Entries.FirstOrDefault(e =>
                        string.Equals(e.Name, "inventory.xml", StringComparison.OrdinalIgnoreCase) &&
                        !e.FullName.Contains("__MACOSX"));

                    if (invEntry != null && invEntry.Length > 0 && invEntry.Length <= 10 * 1024 * 1024)
                    {
                        string invXml = ReadZipEntryUtf8(invEntry);
                        if (!string.IsNullOrWhiteSpace(invXml) && invXml.IndexOf("<cinema_inventory", StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            if (ImportLegacyMerkutInventoryZipLocked(zip, zipPath, invXml, lang, ref addedCount, ref updatedCount, out createdNewCinema, out importedCinemaId))
                                return true;
                        }
                    }
                }
            }
            catch
            {
            }

            return false;
        }

        private bool ImportMerkutManifestFromZipLocked(
            ZipArchive zip,
            string zipPath,
            string manifestJson,
            string lang,
            ref int addedCount,
            ref int updatedCount,
            out bool createdNewCinema,
            out string importedCinemaId)
        {
            createdNewCinema = false;
            importedCinemaId = null;
            if (string.IsNullOrWhiteSpace(manifestJson)) return false;

            using (JsonDocument doc = JsonDocument.Parse(manifestJson))
            {
                JsonElement root = doc.RootElement;
                string schema = root.TryGetProperty("schema", out JsonElement scEl) ? (scEl.GetString() ?? "") : "";
                if (!schema.StartsWith("cineops.cinema", StringComparison.OrdinalIgnoreCase) && !root.TryGetProperty("screens", out _))
                    return false;

                string cName = "", city = "", kdmEmail = "", contactPerson = "", contactPhone = "";
                if (root.TryGetProperty("cinema", out JsonElement cinEl) && cinEl.ValueKind == JsonValueKind.Object)
                {
                    cName = GetJsonStr(cinEl, "name");
                    city = GetJsonStr(cinEl, "city");
                    kdmEmail = GetJsonStr(cinEl, "kdmEmail");
                    contactPerson = GetJsonStr(cinEl, "contactPerson");
                    contactPhone = GetJsonStr(cinEl, "contactPhone");
                }
                if (string.IsNullOrWhiteSpace(cName))
                    cName = CleanZipToCinemaName(zipPath);

                Dictionary<string, ZipArchiveEntry> entryLookup = new Dictionary<string, ZipArchiveEntry>(StringComparer.OrdinalIgnoreCase);
                foreach (var e in zip.Entries)
                {
                    if (string.IsNullOrEmpty(e.Name) || e.FullName.Contains("__MACOSX")) continue;
                    string normFull = e.FullName.Replace('\\', '/').TrimStart('/');
                    entryLookup[normFull] = e;
                    if (!entryLookup.ContainsKey(e.Name))
                        entryLookup[e.Name] = e;
                }

                SavedCinemaGroup cinema = FindOrCreateNamedCinemaLocked(
                    cName, city, kdmEmail, contactPerson, contactPhone, "MERKUT", out createdNewCinema);
                importedCinemaId = cinema.Id;

                string nowText = DateTime.Now.ToString("dd.MM.yyyy HH:mm", CultureInfo.InvariantCulture);
                HashSet<string> consumedEntryPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

                if (root.TryGetProperty("screens", out JsonElement screensEl) && screensEl.ValueKind == JsonValueKind.Array)
                {
                    foreach (JsonElement sEl in screensEl.EnumerateArray())
                    {
                        string scrName = GetJsonStr(sEl, "screenName");
                        string seatCount = GetJsonStr(sEl, "seatCount");
                        string fmt = GetJsonStr(sEl, "format");
                        string snd = GetJsonStr(sEl, "sound");
                        string pemRel = GetJsonStr(sEl, "pemEntryPath").Replace('\\', '/').TrimStart('/');

                        string prjSummary = "", prjSerial = "";
                        if (sEl.TryGetProperty("projector", out JsonElement prjEl) && prjEl.ValueKind == JsonValueKind.Object)
                        {
                            string pMake = GetJsonStr(prjEl, "manufacturer");
                            string pMod = GetJsonStr(prjEl, "model");
                            prjSerial = GetJsonStr(prjEl, "serial");
                            prjSummary = CombineVendorModel(pMake, pMod);
                        }

                        if (!string.IsNullOrEmpty(pemRel) && entryLookup.TryGetValue(pemRel, out ZipArchiveEntry pemEntry))
                        {
                            consumedEntryPaths.Add(pemEntry.FullName);
                            byte[] certBytes = ReadZipEntryBytes(pemEntry);
                            var parsed = MediablockParser.TryParseCertificateBytes(certBytes, pemEntry.Name, null, lang);
                            if (parsed != null)
                            {
                                UpsertScreenInCinemaLocked(
                                    cinema,
                                    pemEntry.Name,
                                    certBytes,
                                    parsed.Mediablock,
                                    scrName,
                                    scrName + " " + pemEntry.Name,
                                    seatCount,
                                    fmt,
                                    snd,
                                    prjSummary,
                                    prjSerial,
                                    nowText,
                                    lang,
                                    ref addedCount,
                                    ref updatedCount);
                            }
                        }
                    }
                }

                // Also import any additional certificate entries inside the MERKUT zip not listed in screens[]
                foreach (var entry in zip.Entries)
                {
                    if (string.IsNullOrEmpty(entry.Name) || entry.FullName.Contains("__MACOSX") || entry.Name.StartsWith("._"))
                        continue;
                    if (consumedEntryPaths.Contains(entry.FullName))
                        continue;
                    if (!MediablockParser.IsCertFileExtension(Path.GetExtension(entry.Name)))
                        continue;

                    byte[] certBytes = ReadZipEntryBytes(entry);
                    var parsed = MediablockParser.TryParseCertificateBytes(certBytes, entry.Name, null, lang);
                    if (parsed != null)
                    {
                        UpsertScreenInCinemaLocked(
                            cinema,
                            entry.Name,
                            certBytes,
                            parsed.Mediablock,
                            null,
                            Path.GetFileNameWithoutExtension(entry.Name),
                            null,
                            null,
                            null,
                            null,
                            null,
                            nowText,
                            lang,
                            ref addedCount,
                            ref updatedCount);
                    }
                }

                cinema.UpdatedAtText = nowText;
                return true;
            }
        }

        private bool ImportLegacyMerkutInventoryZipLocked(
            ZipArchive zip,
            string zipPath,
            string invXml,
            string lang,
            ref int addedCount,
            ref int updatedCount,
            out bool createdNewCinema,
            out string importedCinemaId)
        {
            createdNewCinema = false;
            importedCinemaId = null;

            XmlDocument xdoc = new XmlDocument { XmlResolver = null };
            XmlReaderSettings xrs = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null };
            using (StringReader sr = new StringReader(invXml))
            using (XmlReader xr = XmlReader.Create(sr, xrs))
            {
                xdoc.Load(xr);
            }

            XmlElement root = xdoc.DocumentElement;
            if (root == null || root.LocalName != "cinema_inventory")
                return false;

            string cName = (root.GetAttribute("cinema_name") ?? "").Trim();
            string kdmEmail = (root.GetAttribute("kdm_email") ?? "").Trim();
            if (string.IsNullOrEmpty(cName))
                cName = CleanZipToCinemaName(zipPath);

            Dictionary<string, string> pemFileToAud = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            Dictionary<string, string> audToProjector = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            Dictionary<string, string> audToProjectorSn = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            foreach (XmlNode node in root.GetElementsByTagName("device"))
            {
                XmlElement dEl = node as XmlElement;
                if (dEl == null) continue;
                string aud = (dEl.GetAttribute("auditorium") ?? "").Trim();
                string cls = GetXmlChildText(dEl, "classification");
                string vendor = GetXmlChildText(dEl, "vendor");
                string prod = GetXmlChildText(dEl, "productName");
                string sn = GetXmlChildText(dEl, "serialNumber");
                string pemFile = GetXmlChildText(dEl, "pemFile");

                if (!string.IsNullOrEmpty(pemFile) && !string.IsNullOrEmpty(aud))
                    pemFileToAud[pemFile] = aud;

                if (!string.IsNullOrEmpty(aud) && cls.IndexOf("projector", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    audToProjector[aud] = CombineVendorModel(vendor, prod);
                    audToProjectorSn[aud] = sn;
                }
            }

            List<ZipArchiveEntry> certEntries = zip.Entries
                .Where(e => !string.IsNullOrEmpty(e.Name) &&
                            !e.FullName.Contains("__MACOSX") &&
                            !e.Name.StartsWith("._") &&
                            MediablockParser.IsCertFileExtension(Path.GetExtension(e.Name)))
                .ToList();

            if (certEntries.Count == 0 && string.IsNullOrWhiteSpace(root.GetAttribute("cinema_name")))
                return false;

            SavedCinemaGroup cinema = FindOrCreateNamedCinemaLocked(cName, "", kdmEmail, "", "", "MERKUT", out createdNewCinema);
            importedCinemaId = cinema.Id;
            string nowText = DateTime.Now.ToString("dd.MM.yyyy HH:mm", CultureInfo.InvariantCulture);

            foreach (var entry in certEntries)
            {
                byte[] certBytes = ReadZipEntryBytes(entry);
                var parsed = MediablockParser.TryParseCertificateBytes(certBytes, entry.Name, null, lang);
                if (parsed == null) continue;

                string audName;
                if (!pemFileToAud.TryGetValue(entry.Name, out audName))
                {
                    Match mFn = Regex.Match(entry.Name, @"^(Salon|Screen|Saal|Sala)\s*0*(\d{1,2})(?:[_\-\.\s]|$)", RegexOptions.IgnoreCase);
                    if (mFn.Success)
                        audName = Loc.Pick(lang, "Salon ", "Screen ", "Saal ", "Sala ") + int.Parse(mFn.Groups[2].Value, CultureInfo.InvariantCulture);
                }

                string prjSum = "", prjSn = "";
                if (!string.IsNullOrEmpty(audName))
                {
                    audToProjector.TryGetValue(audName, out prjSum);
                    audToProjectorSn.TryGetValue(audName, out prjSn);
                }

                UpsertScreenInCinemaLocked(
                    cinema,
                    entry.Name,
                    certBytes,
                    parsed.Mediablock,
                    audName,
                    entry.Name,
                    null,
                    null,
                    null,
                    prjSum,
                    prjSn,
                    nowText,
                    lang,
                    ref addedCount,
                    ref updatedCount);
            }

            cinema.UpdatedAtText = nowText;
            return true;
        }

        private static string GetJsonStr(JsonElement obj, string prop)
        {
            if (obj.ValueKind == JsonValueKind.Object && obj.TryGetProperty(prop, out JsonElement el) && el.ValueKind == JsonValueKind.String)
                return (el.GetString() ?? "").Trim();
            return "";
        }

        private static string GetXmlChildText(XmlElement parent, string tag)
        {
            foreach (XmlNode n in parent.ChildNodes)
            {
                if (n.LocalName == tag) return (n.InnerText ?? "").Trim();
            }
            return "";
        }

        private static string CombineVendorModel(string vendor, string model)
        {
            string v = (vendor ?? "").Trim();
            string m = (model ?? "").Trim();
            if (string.IsNullOrEmpty(v)) return m;
            if (string.IsNullOrEmpty(m) || string.Equals(v, m, StringComparison.OrdinalIgnoreCase)) return v;
            if (m.StartsWith(v + " ", StringComparison.OrdinalIgnoreCase)) return m;
            return v + " " + m;
        }

        private static byte[] ReadZipEntryBytes(ZipArchiveEntry entry)
        {
            using (Stream es = entry.Open())
            using (MemoryStream ms = new MemoryStream())
            {
                es.CopyTo(ms);
                return ms.ToArray();
            }
        }

        private static string ReadZipEntryUtf8(ZipArchiveEntry entry)
        {
            return Encoding.UTF8.GetString(ReadZipEntryBytes(entry));
        }

        private static string CleanZipToCinemaName(string zipPath)
        {
            string raw = Path.GetFileNameWithoutExtension(zipPath ?? "") ?? "";
            raw = Regex.Replace(raw, @"^(?:CineOPS[_\-\s]*)?(?:MERKUT|GOREGEN|BAKSI)[_\-\s]*", "", RegexOptions.IgnoreCase);
            raw = Regex.Replace(raw, @"[_\-\s]*(?:Readiness|Inventory|Dijital_Sinema_Bilgi_Formu|Bilgi_Formu|Paketi|Package)[_\-\s]*", " ", RegexOptions.IgnoreCase);
            raw = Regex.Replace(raw, @"[_\-\s]*20\d{2}[-_]?\d{2}[-_]?\d{2}(?:[-_]\d{4,6})?$", "", RegexOptions.IgnoreCase);
            return CleanFolderToCinemaName(raw);
        }

        private static string CleanFolderToCinemaName(string raw)
        {
            string s = (raw ?? "").Replace('_', ' ').Trim();
            s = Regex.Replace(s, @"\s{2,}", " ");
            return string.IsNullOrWhiteSpace(s) ? "Sinema" : s;
        }

        public ScreenVaultResponse ReplaceScreenPem(string id, string newFilePath, string lang, out bool replaced)
        {
            bool hasConflict;
            return ReplaceScreenPem(id, newFilePath, lang, out replaced, out hasConflict);
        }

        public ScreenVaultResponse ReplaceScreenPem(string id, string newFilePath, string lang, out bool replaced, out bool hasConflict)
        {
            replaced = false;
            hasConflict = false;
            if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(newFilePath) || !File.Exists(newFilePath))
                return BuildResponse(lang);

            List<MediablockParser.ExtractedCertCandidate> best = MediablockParser.CollectBestCertificates(new[] { newFilePath }, lang);
            MediablockParser.ExtractedCertCandidate winner = best.OrderByDescending(c => c.Score).FirstOrDefault();
            if (winner == null) return BuildResponse(lang);

            List<VaultDeviceConflictItem> conflicts = new List<VaultDeviceConflictItem>();
            lock (_sync)
            {
                SavedCinemaGroup targetCin = null;
                SavedScreenPemEntry targetScr = null;
                foreach (var c in _cinemas)
                {
                    var hit = c.Screens.FirstOrDefault(e => e.Id == id);
                    if (hit != null) { targetCin = c; targetScr = hit; break; }
                }

                if (targetCin != null && targetScr != null)
                {
                    // Check if the incoming .PEM belongs to a MediaBlock already registered in another cinema or another screen!
                    if (FindDeviceAcrossAllCinemasLocked(winner.Parsed.Mediablock, lang, out SavedCinemaGroup exCin, out SavedScreenPemEntry exScr, out _) &&
                        exCin != null && exScr != null && exScr.Id != targetScr.Id)
                    {
                        MediablockInfo currentOccupiedMb = null;
                        if (!string.IsNullOrWhiteSpace(targetScr.RawCertBase64))
                        {
                            try
                            {
                                var curParsed = MediablockParser.TryParseCertificateBytes(
                                    Convert.FromBase64String(targetScr.RawCertBase64), targetScr.OriginalFileName, null, lang);
                                currentOccupiedMb = curParsed != null ? curParsed.Mediablock : null;
                            }
                            catch { }
                        }

                        conflicts.Add(new VaultDeviceConflictItem
                        {
                            ConflictId = Guid.NewGuid().ToString("N"),
                            ExistingCinemaId = exCin.Id,
                            ExistingCinemaName = GetCinemaDisplayName(exCin, lang),
                            ExistingScreenId = exScr.Id,
                            ExistingScreenName = LocalizeScreenName(exScr.ScreenName, lang),
                            TargetCinemaId = targetCin.Id,
                            TargetCinemaName = GetCinemaDisplayName(targetCin, lang),
                            TargetScreenId = targetScr.Id,
                            TargetScreenName = LocalizeScreenName(targetScr.ScreenName, lang),
                            TargetExistingSerial = currentOccupiedMb != null ? CleanSerialDisplayOnly(currentOccupiedMb.SerialDisplay) : "",
                            TargetExistingBrandModel = currentOccupiedMb != null ? CombineVendorModel(currentOccupiedMb.Manufacturer, currentOccupiedMb.ModelLabel) : "",
                            SuggestedNewScreenName = LocalizeScreenName(targetScr.ScreenName, lang),
                            IncomingFileName = winner.FileName,
                            IncomingRawCertBase64 = Convert.ToBase64String(winner.RawBytes),
                            IncomingMediablock = winner.Parsed.Mediablock
                        });
                        hasConflict = true;
                    }
                    else
                    {
                        targetScr.OriginalFileName = winner.FileName;
                        targetScr.RawCertBase64 = Convert.ToBase64String(winner.RawBytes);
                        targetScr.AddedAtText = DateTime.Now.ToString("dd.MM.yyyy HH:mm", CultureInfo.InvariantCulture);
                        targetCin.UpdatedAtText = targetScr.AddedAtText;
                        SaveToDiskLocked();
                        replaced = true;
                    }
                }
            }

            return BuildResponse(lang, conflicts);
        }

        public ScreenVaultResponse MoveOrTransferDevice(
            string sourceScreenId,
            string targetCinemaId,
            string targetScreenId,
            string newScreenName,
            string optionalNewCertBase64,
            string optionalNewFileName,
            string lang,
            out bool moved,
            out string toastMessage)
        {
            moved = false;
            toastMessage = "";
            if (string.IsNullOrWhiteSpace(sourceScreenId) || string.IsNullOrWhiteSpace(targetCinemaId))
                return BuildResponse(lang);

            lock (_sync)
            {
                SavedCinemaGroup srcCin = null;
                SavedScreenPemEntry srcScr = null;
                foreach (var c in _cinemas)
                {
                    var hit = c.Screens.FirstOrDefault(e => e.Id == sourceScreenId);
                    if (hit != null) { srcCin = c; srcScr = hit; break; }
                }

                SavedCinemaGroup dstCin = _cinemas.FirstOrDefault(c => c.Id == targetCinemaId);
                if (srcCin == null || srcScr == null || dstCin == null)
                    return BuildResponse(lang);

                string effBase64 = !string.IsNullOrWhiteSpace(optionalNewCertBase64) ? optionalNewCertBase64 : srcScr.RawCertBase64;
                string effFileName = !string.IsNullOrWhiteSpace(optionalNewFileName) ? optionalNewFileName : srcScr.OriginalFileName;
                if (string.IsNullOrWhiteSpace(effBase64))
                    return BuildResponse(lang);

                string movedSerial = "-";
                try
                {
                    var movedParsed = MediablockParser.TryParseCertificateBytes(Convert.FromBase64String(effBase64), effFileName, null, lang);
                    if (movedParsed != null && movedParsed.Mediablock != null)
                        movedSerial = CleanSerialDisplayOnly(movedParsed.Mediablock.SerialDisplay);
                }
                catch { }

                string srcLabel = GetCinemaDisplayName(srcCin, lang) + " · " + LocalizeScreenName(srcScr.ScreenName, lang);
                string dstCinName = GetCinemaDisplayName(dstCin, lang);
                string nowText = DateTime.Now.ToString("dd.MM.yyyy HH:mm", CultureInfo.InvariantCulture);

                SavedScreenPemEntry occupiedTarget = null;
                if (!string.IsNullOrWhiteSpace(targetScreenId) &&
                    !string.Equals(targetScreenId, "NEW", StringComparison.OrdinalIgnoreCase) &&
                    targetScreenId != srcScr.Id)
                {
                    occupiedTarget = dstCin.Screens.FirstOrDefault(e => e.Id == targetScreenId);
                }

                if (occupiedTarget != null)
                {
                    string overwrittenSerial = "-";
                    if (!string.IsNullOrWhiteSpace(occupiedTarget.RawCertBase64))
                    {
                        try
                        {
                            var occParsed = MediablockParser.TryParseCertificateBytes(
                                Convert.FromBase64String(occupiedTarget.RawCertBase64), occupiedTarget.OriginalFileName, null, lang);
                            if (occParsed != null && occParsed.Mediablock != null)
                                overwrittenSerial = CleanSerialDisplayOnly(occParsed.Mediablock.SerialDisplay);
                        }
                        catch { }
                    }

                    // 1) Delete old screen record from source cinema
                    srcCin.Screens.RemoveAll(e => e.Id == srcScr.Id);
                    srcCin.UpdatedAtText = nowText;

                    // 2) Overwrite target screen's MediaBlock certificate while keeping auditorium room attributes
                    occupiedTarget.RawCertBase64 = effBase64;
                    occupiedTarget.OriginalFileName = effFileName;
                    occupiedTarget.AddedAtText = nowText;
                    dstCin.UpdatedAtText = nowText;

                    string dstLabel = dstCinName + " · " + LocalizeScreenName(occupiedTarget.ScreenName, lang);
                    toastMessage = string.Format(
                        Loc.Pick(lang,
                            "✓ Cihaz ({0}) {1} konumundan {2} konumuna taşındı ({3} üzerine yazıldı).",
                            "✓ Device ({0}) moved from {1} to {2} (replaced {3}).",
                            "✓ Gerät ({0}) von {1} nach {2} verschoben ({3} ersetzt).",
                            "✓ Dispositivo ({0}) movido de {1} a {2} (reemplazó {3})."),
                        movedSerial, srcLabel, dstLabel, overwrittenSerial);
                    moved = true;
                }
                else
                {
                    // 1) Delete old screen record from source cinema
                    srcCin.Screens.RemoveAll(e => e.Id == srcScr.Id);
                    srcCin.UpdatedAtText = nowText;

                    // 2) Insert as new screen in target cinema
                    string assignedName = !string.IsNullOrWhiteSpace(newScreenName)
                        ? newScreenName.Trim()
                        : GuessOrAssignScreenName("", dstCin.Screens.Select(e => e.ScreenName), lang);

                    dstCin.Screens.Add(new SavedScreenPemEntry
                    {
                        Id = Guid.NewGuid().ToString("N"),
                        CinemaId = dstCin.Id,
                        ScreenName = assignedName,
                        OriginalFileName = effFileName,
                        RawCertBase64 = effBase64,
                        AddedAtText = nowText
                    });
                    dstCin.UpdatedAtText = nowText;

                    string dstLabel = dstCinName + " · " + LocalizeScreenName(assignedName, lang);
                    toastMessage = string.Format(
                        Loc.Pick(lang,
                            "✓ Cihaz ({0}) {1} konumundan {2} konumuna taşındı.",
                            "✓ Device ({0}) moved from {1} to {2}.",
                            "✓ Gerät ({0}) von {1} nach {2} verschoben.",
                            "✓ Dispositivo ({0}) movido de {1} a {2}."),
                        movedSerial, srcLabel, dstLabel);
                    moved = true;
                }

                if (moved)
                {
                    if (_activeCinemaId != ALL_CINEMAS_ID)
                        _activeCinemaId = dstCin.Id;
                    SaveToDiskLocked();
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
                foreach (var c in _cinemas)
                {
                    SavedScreenPemEntry target = c.Screens.FirstOrDefault(e => e.Id == id);
                    if (target != null)
                    {
                        target.ScreenName = newScreenName.Trim();
                        SaveToDiskLocked();
                        break;
                    }
                }
            }

            return BuildResponse(lang);
        }

        public ScreenVaultResponse RemoveScreen(string id, string lang)
        {
            if (string.IsNullOrWhiteSpace(id)) return BuildResponse(lang);

            lock (_sync)
            {
                bool changed = false;
                foreach (var c in _cinemas)
                {
                    if (c.Screens.RemoveAll(e => e.Id == id) > 0)
                        changed = true;
                }
                if (changed) SaveToDiskLocked();
            }

            return BuildResponse(lang);
        }

        public ScreenVaultResponse ClearAll(string lang)
        {
            lock (_sync)
            {
                _cinemas.Clear();
                _activeCinemaId = ALL_CINEMAS_ID;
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
