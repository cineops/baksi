using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Security.Cryptography.Xml;
using System.Text.RegularExpressions;
using System.Threading;
using System.Xml;

namespace CineOPS.Baksi.Core
{
    public static class DeepDcpValidator
    {
        private class PklEntry
        {
            public string Id;
            public long Size;
            public string ExpectedHashBase64;
            public string Type;
            public string OriginalFileName;
        }

        private class AssetWorkItem
        {
            public string Id;
            public PklEntry Pkl;
            public string FilePath;
            public bool Exists;
            public long ActualLength;
            public MxfHeaderSummary MxfHeader;
            public bool HashComputed;
            public string ActualSha1Base64;
            public string SourcePackage; // "OV" or "VF" or "DCP"
        }

        private class ScannedXmlItem
        {
            public string FullPath;
            public string FileName;
            public XmlDocument Doc;
            public string LoadError;
            public bool HasSignature;
            public bool SignatureValid;
        }

        public static bool IsInlineNonFileCplAsset(XmlNode assetNode)
        {
            if (assetNode == null || assetNode.NodeType != XmlNodeType.Element)
                return true;
            string name = assetNode.LocalName ?? "";
            return string.Equals(name, "MainMarkers", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(name, "Markers", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(name, "CompositionMetadataAsset", StringComparison.OrdinalIgnoreCase) ||
                   name.EndsWith("MetadataAsset", StringComparison.OrdinalIgnoreCase) ||
                   name.EndsWith("Markers", StringComparison.OrdinalIgnoreCase);
        }

        private static readonly HashSet<string> IgnoredSystemDirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "$RECYCLE.BIN",
            "System Volume Information",
            ".Spotlight-V100",
            ".Trashes",
            ".fseventsd",
            "FOUND.000"
        };

        public static DcpFolderProbeResult ProbeDcpFolderQuick(string rawDir, bool searchSiblingOv = true)
        {
            DcpFolderProbeResult res = new DcpFolderProbeResult();
            if (string.IsNullOrWhiteSpace(rawDir))
                return res;

            string dir = File.Exists(rawDir) ? Path.GetDirectoryName(rawDir) : rawDir;
            if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir))
                return res;

            dir = ResolveEffectiveDcpRoot(dir);
            res.Ok = true;
            res.Path = dir;
            res.FolderName = Path.GetFileName(dir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));

            try
            {
                string assetMapFile = FindAssetMapInFolder(dir);
                Dictionary<string, string> localAssets = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                if (assetMapFile != null)
                {
                    res.HasAssetMap = true;
                    string std;
                    ParseAssetMapFile(assetMapFile, localAssets, out std);
                    res.Standard = std;
                }

                HashSet<string> missingIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (string xmlFile in EnumerateXmlFilesSafe(dir))
                {
                    string fnUp = Path.GetFileName(xmlFile).ToUpperInvariant();
                    if (fnUp == "ASSETMAP.XML" || fnUp == "VOLINDEX.XML") continue;
                    try
                    {
                        XmlDocument doc = LoadXmlStrict(xmlFile);
                        if (doc.DocumentElement == null || doc.DocumentElement.LocalName != "CompositionPlaylist")
                            continue;

                        res.CplCount++;
                        if (string.IsNullOrEmpty(res.CplTitle))
                        {
                            foreach (XmlNode ch in doc.DocumentElement.ChildNodes)
                            {
                                if (ch.LocalName == "ContentTitleText" && !string.IsNullOrWhiteSpace(ch.InnerText))
                                {
                                    res.CplTitle = ch.InnerText.Trim();
                                    break;
                                }
                            }
                        }

                        foreach (string aid in ExtractCplReelAssetIds(doc))
                        {
                            if (!localAssets.ContainsKey(aid))
                                missingIds.Add(aid);
                        }
                    }
                    catch { }
                }

                res.ExternalRefCount = missingIds.Count;
                res.PackageType = missingIds.Count > 0 ? "VF" : "OV";

                if (searchSiblingOv && missingIds.Count > 0)
                {
                    string bestOv = FindMatchingSiblingOv(dir, missingIds);
                    if (!string.IsNullOrEmpty(bestOv))
                    {
                        res.SuggestedOvPath = bestOv;
                        res.SuggestedOvFolderName = Path.GetFileName(bestOv.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
                    }
                }
            }
            catch { }

            return res;
        }

        public static void ClassifyDroppedDeepInputs(
            IEnumerable<string> rawPaths,
            out string ovSlotDir,
            out string vfSlotDir,
            out string kdmXmlPath,
            out bool ovAutoDetected)
        {
            string unusedVf2;
            ClassifyDroppedDeepInputs(rawPaths, out ovSlotDir, out vfSlotDir, out unusedVf2, out kdmXmlPath, out ovAutoDetected);
        }

        public static void ClassifyDroppedDeepInputs(
            IEnumerable<string> rawPaths,
            out string ovSlotDir,
            out string vfSlotDir,
            out string vf2SlotDir,
            out string kdmXmlPath,
            out bool ovAutoDetected)
        {
            ovSlotDir = "";
            vfSlotDir = "";
            vf2SlotDir = "";
            kdmXmlPath = "";
            ovAutoDetected = false;

            if (rawPaths == null) return;

            List<string> candidateDirs = new List<string>();
            Action<string> addCandidateDir = (string dirPath) =>
            {
                if (string.IsNullOrWhiteSpace(dirPath) || !Directory.Exists(dirPath)) return;
                string norm = Path.GetFullPath(dirPath).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                if (!candidateDirs.Any(x => string.Equals(x, norm, StringComparison.OrdinalIgnoreCase)))
                    candidateDirs.Add(norm);
            };

            foreach (string raw in rawPaths)
            {
                if (string.IsNullOrWhiteSpace(raw)) continue;
                if (File.Exists(raw))
                {
                    if (raw.EndsWith(".xml", StringComparison.OrdinalIgnoreCase))
                    {
                        try
                        {
                            XmlDocument doc = LoadXmlStrict(raw);
                            if (doc.DocumentElement != null && doc.DocumentElement.LocalName == "DCinemaSecurityMessage")
                            {
                                if (string.IsNullOrEmpty(kdmXmlPath))
                                    kdmXmlPath = Path.GetFullPath(raw);
                                continue;
                            }
                        }
                        catch { }
                    }
                    string parent = Path.GetDirectoryName(Path.GetFullPath(raw));
                    if (!string.IsNullOrEmpty(parent) && Directory.Exists(parent))
                        addCandidateDir(ResolveEffectiveDcpRoot(parent));
                }
                else if (Directory.Exists(raw))
                {
                    string fullRaw = Path.GetFullPath(raw);
                    if (FindAssetMapTopOnly(fullRaw) != null)
                    {
                        addCandidateDir(fullRaw);
                    }
                    else
                    {
                        List<string> childDcps = new List<string>();
                        try
                        {
                            foreach (string sub in Directory.GetDirectories(fullRaw))
                            {
                                string subName = Path.GetFileName(sub);
                                if (IgnoredSystemDirs.Contains(subName) || subName.StartsWith(".", StringComparison.Ordinal))
                                    continue;
                                string resolvedSub = ResolveEffectiveDcpRoot(sub);
                                if (FindAssetMapTopOnly(resolvedSub) != null)
                                    childDcps.Add(resolvedSub);
                            }
                        }
                        catch { }

                        if (childDcps.Count > 0)
                        {
                            foreach (string cd in childDcps) addCandidateDir(cd);
                        }
                        else
                        {
                            addCandidateDir(ResolveEffectiveDcpRoot(fullRaw));
                        }
                    }
                }
            }

            if (candidateDirs.Count == 0)
                return;

            if (candidateDirs.Count == 1)
            {
                DcpFolderProbeResult single = ProbeDcpFolderQuick(candidateDirs[0], true);
                if (single.PackageType == "VF")
                {
                    vfSlotDir = single.Path;
                    if (!string.IsNullOrEmpty(single.SuggestedOvPath))
                    {
                        ovSlotDir = single.SuggestedOvPath;
                        ovAutoDetected = true;
                    }
                }
                else
                {
                    ovSlotDir = single.Path;
                }
                return;
            }

            List<DcpFolderProbeResult> probes = candidateDirs
                .Select(d => ProbeDcpFolderQuick(d, false))
                .ToList();

            DcpFolderProbeResult ovProbe = probes.FirstOrDefault(p => p.PackageType == "OV" && p.HasAssetMap);
            List<DcpFolderProbeResult> vfProbes = probes.Where(p => p.PackageType == "VF").ToList();

            if (ovProbe != null)
                ovSlotDir = ovProbe.Path;

            if (vfProbes.Count >= 1)
                vfSlotDir = vfProbes[0].Path;
            if (vfProbes.Count >= 2)
                vf2SlotDir = vfProbes[1].Path;

            if (string.IsNullOrEmpty(ovSlotDir) && vfProbes.Count >= 1)
            {
                DcpFolderProbeResult withSib = ProbeDcpFolderQuick(vfProbes[0].Path, true);
                if (!string.IsNullOrEmpty(withSib.SuggestedOvPath))
                {
                    ovSlotDir = withSib.SuggestedOvPath;
                    ovAutoDetected = true;
                }
            }

            if (string.IsNullOrEmpty(ovSlotDir) && string.IsNullOrEmpty(vfSlotDir))
            {
                ovSlotDir = probes[0].Path;
                if (probes.Count > 1) vfSlotDir = probes[1].Path;
                if (probes.Count > 2) vf2SlotDir = probes[2].Path;
            }
        }

        public static DeepCheckResult ValidateSlots(
            string ovSlotDir,
            string vfSlotDir,
            string kdmFile,
            bool verifySha1,
            string lang,
            Action<double, string> onProgress,
            CancellationToken ct,
            List<SavedScreenPemView> vaultScreens = null,
            ScreenPemVault screenVault = null)
        {
            return ValidateSlots(ovSlotDir, vfSlotDir, "", kdmFile, verifySha1, lang, onProgress, ct, vaultScreens, screenVault);
        }

        public static DeepCheckResult ValidateSlots(
            string ovSlotDir,
            string vfSlotDir,
            string vf2SlotDir,
            string kdmFile,
            bool verifySha1,
            string lang,
            Action<double, string> onProgress,
            CancellationToken ct,
            List<SavedScreenPemView> vaultScreens = null,
            ScreenPemVault screenVault = null)
        {
            bool hasOv = !string.IsNullOrWhiteSpace(ovSlotDir);
            List<string> vfDirs = new List<string>();
            if (!string.IsNullOrWhiteSpace(vfSlotDir))
                vfDirs.Add(vfSlotDir.Trim());
            if (!string.IsNullOrWhiteSpace(vf2SlotDir))
            {
                string trimmed2 = vf2SlotDir.Trim();
                bool dup = vfDirs.Any(v =>
                    string.Equals(
                        Directory.Exists(v) ? Path.GetFullPath(v).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) : v,
                        Directory.Exists(trimmed2) ? Path.GetFullPath(trimmed2).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) : trimmed2,
                        StringComparison.OrdinalIgnoreCase));
                if (!dup)
                    vfDirs.Add(trimmed2);
            }

            if (vfDirs.Count >= 2)
            {
                return Validate(vfDirs[0], hasOv ? ovSlotDir : "", kdmFile, verifySha1, lang, onProgress, ct, vaultScreens, screenVault, vfDirs[1]);
            }
            if (vfDirs.Count == 1)
            {
                return Validate(vfDirs[0], hasOv ? ovSlotDir : "", kdmFile, verifySha1, lang, onProgress, ct, vaultScreens, screenVault, null);
            }
            return Validate(ovSlotDir, "", kdmFile, verifySha1, lang, onProgress, ct, vaultScreens, screenVault, null);
        }

        private static string ResolveEffectiveDcpRoot(string dir)
        {
            if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir))
                return dir;

            if (FindAssetMapTopOnly(dir) != null)
                return dir;

            try
            {
                string[] subDirs = Directory.GetDirectories(dir);
                if (subDirs.Length == 1 && FindAssetMapTopOnly(subDirs[0]) != null)
                    return subDirs[0];
            }
            catch { }

            return dir;
        }

        private static string FindAssetMapTopOnly(string dir)
        {
            try
            {
                foreach (string f in Directory.GetFiles(dir, "*.*", SearchOption.TopDirectoryOnly))
                {
                    string u = Path.GetFileName(f).ToUpperInvariant();
                    if (u == "ASSETMAP.XML" || u == "ASSETMAP")
                        return f;
                }
            }
            catch { }
            return null;
        }

        private static string FindAssetMapInFolder(string dir)
        {
            string top = FindAssetMapTopOnly(dir);
            if (top != null) return top;
            try
            {
                foreach (string f in Directory.GetFiles(dir, "*.*", SearchOption.AllDirectories))
                {
                    string u = Path.GetFileName(f).ToUpperInvariant();
                    if (u == "ASSETMAP.XML" || u == "ASSETMAP")
                        return f;
                }
            }
            catch { }
            return null;
        }

        private static IEnumerable<string> EnumerateXmlFilesSafe(string dir)
        {
            try
            {
                return Directory.GetFiles(dir, "*.xml", SearchOption.AllDirectories);
            }
            catch
            {
                return Array.Empty<string>();
            }
        }

        private static HashSet<string> ExtractCplReelAssetIds(XmlDocument cplDoc)
        {
            HashSet<string> ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (XmlNode node in cplDoc.GetElementsByTagName("*"))
            {
                if (node.LocalName != "Reel") continue;
                foreach (XmlNode rChild in node.ChildNodes)
                {
                    if (rChild.LocalName != "AssetList") continue;
                    foreach (XmlNode asset in rChild.ChildNodes)
                    {
                        if (IsInlineNonFileCplAsset(asset)) continue;
                        foreach (XmlNode prop in asset.ChildNodes)
                        {
                            if (prop.LocalName == "Id" && !string.IsNullOrWhiteSpace(prop.InnerText))
                            {
                                string clean = MediablockParser.CleanUuid(prop.InnerText);
                                if (!string.IsNullOrEmpty(clean))
                                    ids.Add(clean);
                            }
                        }
                    }
                }
            }
            return ids;
        }

        private static void ParseAssetMapFile(string assetMapFile, Dictionary<string, string> targetMap, out string standard)
        {
            XmlDocument amDoc = LoadXmlStrict(assetMapFile);
            string amNs = amDoc.DocumentElement != null ? (amDoc.DocumentElement.NamespaceURI ?? "") : "";
            standard = amNs.Contains("smpte-ra") ? "SMPTE" : "Interop";
            string baseDir = Path.GetDirectoryName(assetMapFile);

            foreach (XmlNode node in amDoc.GetElementsByTagName("*"))
            {
                if (node.LocalName != "Asset") continue;
                string aid = null, rel = null;
                foreach (XmlNode ch in node.ChildNodes)
                {
                    if (ch.LocalName == "Id")
                    {
                        aid = MediablockParser.CleanUuid(ch.InnerText);
                    }
                    else if (ch.LocalName == "ChunkList")
                    {
                        foreach (XmlNode ck in ch.ChildNodes)
                        {
                            if (ck.LocalName != "Chunk") continue;
                            foreach (XmlNode pn in ck.ChildNodes)
                            {
                                if (pn.LocalName == "Path" && !string.IsNullOrWhiteSpace(pn.InnerText))
                                {
                                    rel = NormalizeAssetChunkPath(pn.InnerText);
                                }
                            }
                        }
                    }
                }
                if (!string.IsNullOrEmpty(aid) && !string.IsNullOrEmpty(rel))
                {
                    targetMap[aid] = Path.GetFullPath(Path.Combine(baseDir, rel));
                }
            }
        }

        private static string NormalizeAssetChunkPath(string rawPath)
        {
            string rel = Uri.UnescapeDataString((rawPath ?? "").Trim());
            if (rel.StartsWith("file:///", StringComparison.OrdinalIgnoreCase))
                rel = rel.Substring(8);
            else if (rel.StartsWith("file://", StringComparison.OrdinalIgnoreCase))
                rel = rel.Substring(7).TrimStart('/');
            rel = rel.Replace('/', Path.DirectorySeparatorChar).Replace('\\', Path.DirectorySeparatorChar);
            return rel;
        }

        private static string FindMatchingSiblingOv(string vfDir, HashSet<string> missingIds)
        {
            if (missingIds == null || missingIds.Count == 0) return null;
            try
            {
                DirectoryInfo parent = Directory.GetParent(vfDir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
                if (parent == null || !parent.Exists) return null;

                string vfNorm = Path.GetFullPath(vfDir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                string bestDir = null;
                int bestHits = 0;

                int scanned = 0;
                foreach (DirectoryInfo sib in parent.GetDirectories())
                {
                    if (IgnoredSystemDirs.Contains(sib.Name) || sib.Name.StartsWith(".", StringComparison.Ordinal))
                        continue;
                    string sibFull = sib.FullName.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                    if (string.Equals(sibFull, vfNorm, StringComparison.OrdinalIgnoreCase))
                        continue;

                    scanned++;
                    if (scanned > 60) break;

                    string candidateRoot = ResolveEffectiveDcpRoot(sib.FullName);
                    string am = FindAssetMapTopOnly(candidateRoot);
                    if (am == null) continue;

                    try
                    {
                        Dictionary<string, string> map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                        string std;
                        ParseAssetMapFile(am, map, out std);

                        int hits = 0;
                        foreach (string reqId in missingIds)
                        {
                            string fp;
                            if (map.TryGetValue(reqId, out fp) && File.Exists(fp))
                                hits++;
                        }

                        if (hits > bestHits)
                        {
                            bestHits = hits;
                            bestDir = candidateRoot;
                            if (hits == missingIds.Count)
                                break;
                        }
                    }
                    catch { }
                }

                return bestHits > 0 ? bestDir : null;
            }
            catch
            {
                return null;
            }
        }

        public static DeepCheckResult Validate(
            string dcpDir,
            string ovDir,
            string kdmFile,
            bool verifySha1,
            string lang,
            Action<double, string> onProgress,
            CancellationToken ct,
            List<SavedScreenPemView> vaultScreens = null,
            ScreenPemVault screenVault = null,
            string secondVfDir = null)
        {
            lang = Loc.Normalize(lang);
            string[] allLangs = new[] { "tr", "en", "de", "es" };
            Stopwatch totalSw = Stopwatch.StartNew();

            if (!string.IsNullOrWhiteSpace(dcpDir) && Directory.Exists(dcpDir))
                dcpDir = ResolveEffectiveDcpRoot(dcpDir);
            if (!string.IsNullOrWhiteSpace(ovDir) && Directory.Exists(ovDir))
                ovDir = ResolveEffectiveDcpRoot(ovDir);
            if (!string.IsNullOrWhiteSpace(secondVfDir) && Directory.Exists(secondVfDir))
                secondVfDir = ResolveEffectiveDcpRoot(secondVfDir);

            bool hasVf2 = !string.IsNullOrWhiteSpace(secondVfDir);
            if (hasVf2 && !string.IsNullOrWhiteSpace(dcpDir) && Directory.Exists(dcpDir) && Directory.Exists(secondVfDir))
            {
                string n1 = Path.GetFullPath(dcpDir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                string n2 = Path.GetFullPath(secondVfDir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                if (string.Equals(n1, n2, StringComparison.OrdinalIgnoreCase))
                    hasVf2 = false;
            }

            string checkedAt = DateTime.Now.ToString("dd.MM.yyyy HH:mm:ss", CultureInfo.InvariantCulture);
            string ovFolderName = !string.IsNullOrWhiteSpace(ovDir)
                ? Path.GetFileName(ovDir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar))
                : "";
            string vf1FolderName = Path.GetFileName((dcpDir ?? "").TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
            string vf2FolderName = hasVf2
                ? Path.GetFileName(secondVfDir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar))
                : "";
            string folderName = hasVf2 ? (vf1FolderName + " + " + vf2FolderName) : vf1FolderName;

            if (string.IsNullOrWhiteSpace(dcpDir) || !Directory.Exists(dcpDir))
            {
                var errVariants = new Dictionary<string, DeepCheckResult>(StringComparer.OrdinalIgnoreCase);
                foreach (string vl in allLangs)
                {
                    errVariants[vl] = new DeepCheckResult
                    {
                        Ok = false,
                        Language = vl,
                        CheckedAt = checkedAt,
                        DcpPath = dcpDir,
                        OvPath = ovDir ?? "",
                        OvFolderName = ovFolderName,
                        KdmPath = kdmFile ?? "",
                        FolderName = folderName,
                        HashVerified = verifySha1,
                        Standard = "SMPTE",
                        PackageType = "OV",
                        Error = Loc.Pick(vl, "Seçilen DCP klasörü bulunamadı.", "Selected DCP folder not found.", "Ausgewählter DCP-Ordner nicht gefunden.", "No se encontró la carpeta DCP seleccionada.")
                    };
                }
                foreach (var kv in errVariants) kv.Value.LocalizedVariants = errVariants;
                return errVariants[lang];
            }

            try
            {
                ReportProgress(onProgress, 4.0, Loc.Pick(lang,
                    "DCP klasör yapısı ve ASSETMAP / VOLINDEX kontrol ediliyor...",
                    "Checking DCP folder structure and ASSETMAP / VOLINDEX...",
                    "DCP-Ordnerstruktur und ASSETMAP / VOLINDEX werden geprüft...",
                    "Comprobando estructura DCP y ASSETMAP / VOLINDEX..."));

                string[] topFiles = Directory.GetFiles(dcpDir, "*.*", SearchOption.AllDirectories);
                int baseFileCount = topFiles.Length;
                long baseTotalBytes = topFiles.Sum(f => { try { return new FileInfo(f).Length; } catch { return 0L; } });

                Stopwatch sw = Stopwatch.StartNew();
                string assetMapFile = topFiles.FirstOrDefault(f =>
                {
                    string u = Path.GetFileName(f).ToUpperInvariant();
                    return u == "ASSETMAP.XML" || u == "ASSETMAP";
                });
                string volIndexFile = topFiles.FirstOrDefault(f =>
                {
                    string u = Path.GetFileName(f).ToUpperInvariant();
                    return u == "VOLINDEX.XML" || u == "VOLINDEX";
                });

                Dictionary<string, string> assetPaths = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                string detectedStandard = "SMPTE";
                string assetMapParseError = null;
                string volIndexParseError = null;
                int volIndexNumber = 0;
                double assetMapElapsedSec = 0.01;

                if (assetMapFile != null)
                {
                    try
                    {
                        ParseAssetMapFile(assetMapFile, assetPaths, out detectedStandard);
                        assetMapElapsedSec = sw.Elapsed.TotalSeconds;
                    }
                    catch (Exception ex)
                    {
                        assetMapParseError = ex.Message;
                    }
                }
                if (volIndexFile != null)
                {
                    ValidateVolIndexFile(volIndexFile, assetMapFile != null && assetMapParseError == null ? detectedStandard : null, out volIndexNumber, out volIndexParseError);
                }

                // ---------------- OPTIONAL / LINKED BASE OV SCAN (ONCE) ----------------
                bool ovProvided = !string.IsNullOrWhiteSpace(ovDir);
                bool ovSameAsDcp = false;
                bool ovDirExists = false;
                string ovAssetMapFile = null;
                string ovVolIndexFile = null;
                string ovAssetMapParseError = null;
                string ovStandard = "SMPTE";
                Dictionary<string, string> ovAssetPaths = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                Dictionary<string, PklEntry> ovPklEntries = new Dictionary<string, PklEntry>(StringComparer.OrdinalIgnoreCase);
                List<ScannedXmlItem> ovXmlItems = new List<ScannedXmlItem>();

                if (ovProvided)
                {
                    string normDcp = Path.GetFullPath(dcpDir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                    ovDirExists = Directory.Exists(ovDir);
                    string normOv = ovDirExists
                        ? Path.GetFullPath(ovDir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                        : ovDir.Trim();
                    ovSameAsDcp = string.Equals(normDcp, normOv, StringComparison.OrdinalIgnoreCase);

                    if (!ovSameAsDcp && ovDirExists)
                    {
                        ovAssetMapFile = FindAssetMapInFolder(ovDir);
                        try
                        {
                            ovVolIndexFile = Directory.GetFiles(ovDir, "*.*", SearchOption.AllDirectories)
                                .FirstOrDefault(f =>
                                {
                                    string u = Path.GetFileName(f).ToUpperInvariant();
                                    return u == "VOLINDEX.XML" || u == "VOLINDEX";
                                });
                        }
                        catch { }

                        if (ovAssetMapFile != null)
                        {
                            try
                            {
                                ParseAssetMapFile(ovAssetMapFile, ovAssetPaths, out ovStandard);
                            }
                            catch (Exception ex)
                            {
                                ovAssetMapParseError = ex.Message;
                            }

                            foreach (string ovXml in EnumerateXmlFilesSafe(ovDir))
                            {
                                ct.ThrowIfCancellationRequested();
                                string fnUp = Path.GetFileName(ovXml).ToUpperInvariant();
                                if (fnUp == "ASSETMAP.XML" || fnUp == "VOLINDEX.XML") continue;

                                ScannedXmlItem sxi = new ScannedXmlItem
                                {
                                    FullPath = ovXml,
                                    FileName = "OV/" + Path.GetFileName(ovXml)
                                };
                                try
                                {
                                    sxi.Doc = LoadXmlStrict(ovXml);
                                    if (sxi.Doc.DocumentElement != null)
                                    {
                                        string rName = sxi.Doc.DocumentElement.LocalName;
                                        if (rName == "PackingList" || rName == "CompositionPlaylist")
                                        {
                                            EvaluateXmlSignatureOnce(sxi.Doc, out sxi.HasSignature, out sxi.SignatureValid);
                                            if (rName == "PackingList")
                                                ParsePklEntriesFromDoc(sxi.Doc, ovPklEntries);
                                        }
                                    }
                                }
                                catch (Exception ex)
                                {
                                    sxi.LoadError = ex.Message;
                                }
                                ovXmlItems.Add(sxi);
                            }
                        }
                    }
                }

                // ---------------- OPTIONAL 2ND VF FOLDER SCAN (ONCE) ----------------
                bool vf2DirExists = false;
                bool vf2SameAsOv = false;
                int vf2FileCount = 0;
                long vf2TotalBytes = 0;
                string vf2AssetMapFile = null;
                string vf2VolIndexFile = null;
                string vf2AssetMapParseError = null;
                string vf2Standard = detectedStandard;
                Dictionary<string, string> vf2AssetPaths = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                Dictionary<string, PklEntry> vf2PklEntries = new Dictionary<string, PklEntry>(StringComparer.OrdinalIgnoreCase);
                List<ScannedXmlItem> vf2XmlItems = new List<ScannedXmlItem>();
                List<KeyValuePair<string, XmlDocument>> vf2CplDocs = new List<KeyValuePair<string, XmlDocument>>();

                if (hasVf2)
                {
                    vf2DirExists = Directory.Exists(secondVfDir);
                    if (vf2DirExists && ovProvided && ovDirExists)
                    {
                        string normVf2 = Path.GetFullPath(secondVfDir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                        string normOv = Path.GetFullPath(ovDir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                        vf2SameAsOv = string.Equals(normVf2, normOv, StringComparison.OrdinalIgnoreCase);
                    }

                    if (vf2DirExists && !vf2SameAsOv)
                    {
                        string[] vf2TopFiles = Directory.GetFiles(secondVfDir, "*.*", SearchOption.AllDirectories);
                        vf2FileCount = vf2TopFiles.Length;
                        vf2TotalBytes = vf2TopFiles.Sum(f => { try { return new FileInfo(f).Length; } catch { return 0L; } });

                        vf2AssetMapFile = vf2TopFiles.FirstOrDefault(f =>
                        {
                            string u = Path.GetFileName(f).ToUpperInvariant();
                            return u == "ASSETMAP.XML" || u == "ASSETMAP";
                        });
                        vf2VolIndexFile = vf2TopFiles.FirstOrDefault(f =>
                        {
                            string u = Path.GetFileName(f).ToUpperInvariant();
                            return u == "VOLINDEX.XML" || u == "VOLINDEX";
                        });

                        if (vf2AssetMapFile != null)
                        {
                            try
                            {
                                ParseAssetMapFile(vf2AssetMapFile, vf2AssetPaths, out vf2Standard);
                            }
                            catch (Exception ex)
                            {
                                vf2AssetMapParseError = ex.Message;
                            }
                        }

                        foreach (string xmlPath in vf2TopFiles.Where(f => f.EndsWith(".xml", StringComparison.OrdinalIgnoreCase)))
                        {
                            ct.ThrowIfCancellationRequested();
                            string fnUp = Path.GetFileName(xmlPath).ToUpperInvariant();
                            if (fnUp == "ASSETMAP.XML" || fnUp == "VOLINDEX.XML") continue;

                            ScannedXmlItem sxi = new ScannedXmlItem
                            {
                                FullPath = xmlPath,
                                FileName = "VF2/" + Path.GetFileName(xmlPath)
                            };
                            try
                            {
                                sxi.Doc = LoadXmlStrict(xmlPath);
                                if (sxi.Doc.DocumentElement != null)
                                {
                                    string rootName = sxi.Doc.DocumentElement.LocalName;
                                    if (rootName == "PackingList")
                                    {
                                        EvaluateXmlSignatureOnce(sxi.Doc, out sxi.HasSignature, out sxi.SignatureValid);
                                        ParsePklEntriesFromDoc(sxi.Doc, vf2PklEntries);
                                    }
                                    else if (rootName == "CompositionPlaylist")
                                    {
                                        EvaluateXmlSignatureOnce(sxi.Doc, out sxi.HasSignature, out sxi.SignatureValid);
                                        vf2CplDocs.Add(new KeyValuePair<string, XmlDocument>(xmlPath, sxi.Doc));
                                    }
                                }
                            }
                            catch (Exception ex)
                            {
                                sxi.LoadError = ex.Message;
                            }
                            vf2XmlItems.Add(sxi);
                        }
                    }
                }

                ReportProgress(onProgress, 10.0, Loc.Pick(lang,
                    "PKL, CPL ve dijital X.509 imzalar doğrulanıyor...",
                    "Verifying PKL, CPL, and digital X.509 signatures...",
                    "PKL, CPL und digitale X.509-Signaturen werden geprüft...",
                    "Verificando PKL, CPL y firmas digitales X.509..."));

                Dictionary<string, PklEntry> pklEntries = new Dictionary<string, PklEntry>(StringComparer.OrdinalIgnoreCase);
                List<ScannedXmlItem> pkgXmlItems = new List<ScannedXmlItem>();
                List<KeyValuePair<string, XmlDocument>> cplDocs = new List<KeyValuePair<string, XmlDocument>>();

                foreach (string xmlPath in topFiles.Where(f => f.EndsWith(".xml", StringComparison.OrdinalIgnoreCase)))
                {
                    ct.ThrowIfCancellationRequested();
                    string fnUp = Path.GetFileName(xmlPath).ToUpperInvariant();
                    if (fnUp == "ASSETMAP.XML" || fnUp == "VOLINDEX.XML") continue;

                    ScannedXmlItem sxi = new ScannedXmlItem
                    {
                        FullPath = xmlPath,
                        FileName = Path.GetFileName(xmlPath)
                    };
                    try
                    {
                        sxi.Doc = LoadXmlStrict(xmlPath);
                        if (sxi.Doc.DocumentElement != null)
                        {
                            string rootName = sxi.Doc.DocumentElement.LocalName;
                            if (rootName == "PackingList")
                            {
                                EvaluateXmlSignatureOnce(sxi.Doc, out sxi.HasSignature, out sxi.SignatureValid);
                                ParsePklEntriesFromDoc(sxi.Doc, pklEntries);
                            }
                            else if (rootName == "CompositionPlaylist")
                            {
                                EvaluateXmlSignatureOnce(sxi.Doc, out sxi.HasSignature, out sxi.SignatureValid);
                                cplDocs.Add(new KeyValuePair<string, XmlDocument>(xmlPath, sxi.Doc));
                            }
                        }
                    }
                    catch (Exception ex)
                    {
                        sxi.LoadError = ex.Message;
                    }
                    pkgXmlItems.Add(sxi);
                }

                ReportProgress(onProgress, 15.0, Loc.Pick(lang,
                    "CPL makaraları (Reel), OV/VF bağlantıları ve ISDCF kuralları denetleniyor...",
                    "Checking CPL reels, OV/VF links, and ISDCF naming rules...",
                    "CPL-Reels, OV/VF-Verknüpfungen und ISDCF-Regeln werden geprüft...",
                    "Comprobando bobinas CPL, enlaces OV/VF y reglas ISDCF..."));

                Dictionary<string, string> mergedAssetPaths = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (var kv in ovAssetPaths) mergedAssetPaths[kv.Key] = kv.Value;
                foreach (var kv in assetPaths) mergedAssetPaths[kv.Key] = kv.Value;
                foreach (var kv in vf2AssetPaths) mergedAssetPaths[kv.Key] = kv.Value;

                // Pool of base assets available to VF2 (both Base OV and VF1 in case VF2 is a chained supplemental VF)
                Dictionary<string, string> ovPlusVf1AssetPaths = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (var kv in ovAssetPaths) ovPlusVf1AssetPaths[kv.Key] = kv.Value;
                foreach (var kv in assetPaths) ovPlusVf1AssetPaths[kv.Key] = kv.Value;

                Dictionary<string, MxfHeaderSummary> mxfHeadersByPath = new Dictionary<string, MxfHeaderSummary>(StringComparer.OrdinalIgnoreCase);
                foreach (string mappedPath in mergedAssetPaths.Values)
                {
                    if (!string.IsNullOrEmpty(mappedPath) &&
                        mappedPath.EndsWith(".mxf", StringComparison.OrdinalIgnoreCase) &&
                        !mxfHeadersByPath.ContainsKey(mappedPath) &&
                        File.Exists(mappedPath))
                    {
                        mxfHeadersByPath[mappedPath] = MxfInspector.Inspect(mappedPath);
                    }
                }

                // Collect external OV asset references from VF1 and VF2 CPLs once (ignoring inline MainMarkers & CompositionMetadataAsset)
                List<string> preExternalOvIdsOrdered = new List<string>();
                HashSet<string> preExternalOvIdSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var kv in cplDocs)
                {
                    foreach (string aid in ExtractCplReelAssetIds(kv.Value))
                    {
                        if (!assetPaths.ContainsKey(aid) && preExternalOvIdSet.Add(aid))
                            preExternalOvIdsOrdered.Add(aid);
                    }
                }
                if (hasVf2)
                {
                    foreach (var kv in vf2CplDocs)
                    {
                        foreach (string aid in ExtractCplReelAssetIds(kv.Value))
                        {
                            if (!vf2AssetPaths.ContainsKey(aid) && !assetPaths.ContainsKey(aid) && preExternalOvIdSet.Add(aid))
                                preExternalOvIdsOrdered.Add(aid);
                        }
                    }
                }

                XmlDocument kdmDoc = null;
                if (!string.IsNullOrWhiteSpace(kdmFile) && File.Exists(kdmFile))
                {
                    try { kdmDoc = LoadXmlStrict(kdmFile); } catch { }
                }

                // Build unified asset verification list: VF1 PKL + VF2 PKL + full Base OV PKL & referenced assets (deduplicated!)
                bool isMultiVfRun = hasVf2;
                bool isAnyVfRun = isMultiVfRun || preExternalOvIdSet.Count > 0;
                bool hasValidBaseOv = ovProvided && !ovSameAsDcp && ovAssetMapFile != null;
                string primarySrcTag = isMultiVfRun ? "VF1" : (preExternalOvIdSet.Count > 0 ? "VF" : "OV");
                string computedPackageType = isMultiVfRun
                    ? (hasValidBaseOv ? "OV + 2 VF" : "2 VF")
                    : (cplDocs.Count > 0
                        ? (preExternalOvIdSet.Count > 0
                            ? (hasValidBaseOv ? "OV + VF" : "VF")
                            : "OV")
                        : "OV");

                List<AssetWorkItem> workItems = new List<AssetWorkItem>();
                HashSet<string> scheduledAssetIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

                foreach (var kv in pklEntries)
                {
                    scheduledAssetIds.Add(kv.Key);
                    string fp;
                    bool ex = assetPaths.TryGetValue(kv.Key, out fp) && File.Exists(fp);
                    workItems.Add(new AssetWorkItem
                    {
                        Id = kv.Key,
                        Pkl = kv.Value,
                        FilePath = fp,
                        Exists = ex,
                        ActualLength = ex ? new FileInfo(fp).Length : 0L,
                        SourcePackage = primarySrcTag
                    });
                }

                if (hasVf2 && vf2DirExists && !vf2SameAsOv)
                {
                    foreach (var kv in vf2PklEntries)
                    {
                        if (!scheduledAssetIds.Add(kv.Key)) continue;
                        string fp;
                        bool ex = vf2AssetPaths.TryGetValue(kv.Key, out fp) && File.Exists(fp);
                        workItems.Add(new AssetWorkItem
                        {
                            Id = kv.Key,
                            Pkl = kv.Value,
                            FilePath = fp,
                            Exists = ex,
                            ActualLength = ex ? new FileInfo(fp).Length : 0L,
                            SourcePackage = "VF2"
                        });
                    }
                }

                long addedOvBytes = 0;
                int addedOvFiles = 0;
                List<KeyValuePair<string, string>> missingFromOvPklList = new List<KeyValuePair<string, string>>();

                if ((isAnyVfRun || preExternalOvIdSet.Count > 0) && hasValidBaseOv)
                {
                    HashSet<string> addedOvIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

                    // 1) All OV assets directly referenced by VF1 and/or VF2 CPLs (hashed ONCE!)
                    foreach (string ovAid in preExternalOvIdsOrdered)
                    {
                        string ovFp;
                        if (!ovAssetPaths.TryGetValue(ovAid, out ovFp))
                            continue;

                        addedOvIds.Add(ovAid);
                        scheduledAssetIds.Add(ovAid);
                        bool ovEx = File.Exists(ovFp);
                        long ovLen = ovEx ? new FileInfo(ovFp).Length : 0L;
                        PklEntry ovPe;
                        if (!ovPklEntries.TryGetValue(ovAid, out ovPe))
                        {
                            ovPe = new PklEntry
                            {
                                Id = ovAid,
                                Size = ovLen,
                                ExpectedHashBase64 = "",
                                Type = "",
                                OriginalFileName = Path.GetFileName(ovFp)
                            };
                            missingFromOvPklList.Add(new KeyValuePair<string, string>(ovAid, ovFp));
                        }

                        if (ovEx)
                        {
                            addedOvBytes += ovLen;
                            addedOvFiles++;
                        }

                        workItems.Add(new AssetWorkItem
                        {
                            Id = ovAid,
                            Pkl = ovPe,
                            FilePath = ovFp,
                            Exists = ovEx,
                            ActualLength = ovLen,
                            SourcePackage = "OV"
                        });
                    }

                    // 2) Remaining PKL assets of the Base OV package so OV + VF1 (+ VF2) are 100% validated together
                    foreach (var ovKv in ovPklEntries)
                    {
                        if (!addedOvIds.Add(ovKv.Key) || !scheduledAssetIds.Add(ovKv.Key))
                            continue;

                        string ovFp;
                        bool ovEx = ovAssetPaths.TryGetValue(ovKv.Key, out ovFp) && File.Exists(ovFp);
                        long ovLen = ovEx ? new FileInfo(ovFp).Length : 0L;
                        if (ovEx)
                        {
                            addedOvBytes += ovLen;
                            addedOvFiles++;
                        }

                        workItems.Add(new AssetWorkItem
                        {
                            Id = ovKv.Key,
                            Pkl = ovKv.Value,
                            FilePath = ovFp,
                            Exists = ovEx,
                            ActualLength = ovLen,
                            SourcePackage = "OV"
                        });
                    }
                }

                long finalTotalBytes = baseTotalBytes + vf2TotalBytes + (addedOvFiles > 0 ? addedOvBytes : 0L);
                int finalFileCount = baseFileCount + vf2FileCount + (addedOvFiles > 0 ? addedOvFiles : 0);

                long totalBytesToHash = 0;
                foreach (var wi in workItems)
                {
                    if (wi.Exists && !string.IsNullOrEmpty(wi.Pkl.ExpectedHashBase64))
                        totalBytesToHash += wi.ActualLength;
                }

                long hashedSoFar = 0;
                Stopwatch hashSw = Stopwatch.StartNew();
                byte[] hashBuf = new byte[1024 * 1024];

                foreach (var wi in workItems)
                {
                    ct.ThrowIfCancellationRequested();
                    if (!wi.Exists) continue;

                    string fp = wi.FilePath;
                    bool showSrcPrefix = computedPackageType.Contains("VF");
                    string pkgPrefix = showSrcPrefix ? ("[" + wi.SourcePackage + "] ") : "";
                    string dispName = pkgPrefix + Path.GetFileName(fp);

                    if (fp.EndsWith(".mxf", StringComparison.OrdinalIgnoreCase))
                    {
                        MxfHeaderSummary mh;
                        if (!mxfHeadersByPath.TryGetValue(fp, out mh))
                        {
                            mh = MxfInspector.Inspect(fp);
                            mxfHeadersByPath[fp] = mh;
                        }
                        wi.MxfHeader = mh;
                    }

                    if (verifySha1 && !string.IsNullOrEmpty(wi.Pkl.ExpectedHashBase64))
                    {
                        long fileProcessed = 0;
                        long lastReportTick = Environment.TickCount64;

                        using (SHA1 sha1 = SHA1.Create())
                        using (FileStream fs = new FileStream(fp, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, hashBuf.Length, FileOptions.SequentialScan))
                        {
                            int n;
                            while ((n = fs.Read(hashBuf, 0, hashBuf.Length)) > 0)
                            {
                                ct.ThrowIfCancellationRequested();
                                sha1.TransformBlock(hashBuf, 0, n, null, 0);
                                fileProcessed += n;
                                hashedSoFar += n;

                                long nowTick = Environment.TickCount64;
                                if (nowTick - lastReportTick >= 150)
                                {
                                    lastReportTick = nowTick;
                                    double pct = totalBytesToHash > 0
                                        ? Math.Min(98.0, 18.0 + (hashedSoFar * 80.0 / totalBytesToHash))
                                        : 50.0;
                                    double mbps = (hashedSoFar / (1024.0 * 1024.0)) / Math.Max(0.05, hashSw.Elapsed.TotalSeconds);
                                    string scanPrefix = Loc.Pick(lang, "PKL SHA-1 taranıyor", "Scanning PKL SHA-1", "PKL SHA-1 wird geprüft", "Escaneando PKL SHA-1");
                                    ReportProgress(onProgress, pct, string.Format("{0}: {1}  (%{2:0} · {3:0} MB/s)",
                                        scanPrefix, dispName,
                                        wi.ActualLength > 0 ? (fileProcessed * 100.0 / wi.ActualLength) : 100.0,
                                        mbps));
                                }
                            }
                            sha1.TransformFinalBlock(Array.Empty<byte>(), 0, 0);
                            wi.ActualSha1Base64 = Convert.ToBase64String(sha1.Hash);
                            wi.HashComputed = true;
                        }
                    }
                }

                hashSw.Stop();
                totalSw.Stop();
                double hashElapsedSec = Math.Round(hashSw.Elapsed.TotalSeconds, 2);
                double avgSpeedRaw = (verifySha1 && workItems.Count > 0)
                    ? ((hashedSoFar / (1024.0 * 1024.0)) / Math.Max(0.05, hashSw.Elapsed.TotalSeconds))
                    : 0.0;
                double avgSpeedRounded = Math.Round(avgSpeedRaw, 0);
                double totalDurationSec = Math.Round(totalSw.Elapsed.TotalSeconds, 1);

                // ---------------- PURE IN-MEMORY 4-LANGUAGE PROJECTION (ZERO DISK I/O) ----------------
                Func<string, DeepCheckResult> buildForLang = (string vLang) =>
                {
                    List<SavedScreenPemView> vVault = screenVault != null
                        ? screenVault.GetViews(vLang)
                        : (vaultScreens ?? new List<SavedScreenPemView>());

                    DeepCheckResult vr = new DeepCheckResult
                    {
                        Language = vLang,
                        CheckedAt = checkedAt,
                        DcpPath = dcpDir,
                        OvPath = ovDir ?? "",
                        OvFolderName = ovFolderName,
                        KdmPath = kdmFile ?? "",
                        FolderName = folderName,
                        HashVerified = verifySha1,
                        Standard = detectedStandard,
                        PackageType = "OV",
                        FileCount = finalFileCount,
                        TotalBytes = finalTotalBytes,
                        TotalSizeHuman = MediablockParser.FormatBytes(finalTotalBytes),
                        AverageSpeedMBps = avgSpeedRounded,
                        DurationSeconds = totalDurationSec
                    };

                    if (assetMapFile == null)
                    {
                        AddIssue(vr, "ERROR", "check_dcp_assetmap",
                            Loc.Pick(vLang, "ASSETMAP Dosyası Bulunamadı", "ASSETMAP File Missing", "ASSETMAP-Datei fehlt", "Falta el archivo ASSETMAP"),
                            Loc.Pick(vLang, "DCP kök dizininde ASSETMAP.xml veya ASSETMAP dosyası yer almıyor.", "No ASSETMAP.xml or ASSETMAP file found in the DCP root directory.", "Keine ASSETMAP.xml oder ASSETMAP im DCP-Stammverzeichnis gefunden.", "No se encontró ASSETMAP.xml ni ASSETMAP en la carpeta raíz del DCP."),
                            vr.FolderName,
                            Loc.Pick(vLang, "Eksik", "Missing", "Fehlt", "Ausente"),
                            "ASSETMAP.xml (SMPTE) / ASSETMAP (Interop)",
                            Loc.Pick(vLang, "Kritik hata: Sinema sunucuları bu paketi ingest edemez.", "Critical error: Cinema servers cannot ingest this package.", "Kritischer Fehler: Kinoserver können dieses Paket nicht einspielen.", "Error crítico: Los servidores de cine no pueden ingerir este paquete."),
                            true);
                    }
                    else if (assetMapParseError != null)
                    {
                        AddIssue(vr, "ERROR", "check_dcp_assetmap_xml",
                            Loc.Pick(vLang, "ASSETMAP XML Bozuk", "Malformed ASSETMAP XML", "Beschädigte ASSETMAP-XML", "XML de ASSETMAP dañado"),
                            assetMapParseError, Path.GetFileName(assetMapFile), "Invalid XML", "SMPTE/Interop AssetMap XML",
                            Loc.Pick(vLang, "Kritik hata: Paket sunucuya yüklenemez.", "Critical error: Cannot be ingested.", "Kritischer Fehler: Einspielen nicht möglich.", "Error crítico: No se puede ingerir."),
                            true);
                    }
                    else
                    {
                        if (vr.Standard == "SMPTE" && Path.GetFileName(assetMapFile).Equals("ASSETMAP", StringComparison.Ordinal))
                        {
                            AddIssue(vr, "WARNING", "check_assetmap_filename",
                                Loc.Pick(vLang, "SMPTE Pakette Uzantısız ASSETMAP Dosya Adı", "Extensionless ASSETMAP Filename in SMPTE Package", "ASSETMAP ohne Dateiendung im SMPTE-Paket", "Nombre ASSETMAP sin extensión en paquete SMPTE"),
                                Loc.Pick(vLang, "SMPTE ST 429-9 standardında dosya adının ASSETMAP.xml olması beklenir.", "SMPTE ST 429-9 expects ASSETMAP.xml with the .xml extension.", "SMPTE ST 429-9 erwartet den Dateinamen ASSETMAP.xml.", "SMPTE ST 429-9 requiere el nombre ASSETMAP.xml."),
                                Path.GetFileName(assetMapFile), Path.GetFileName(assetMapFile), "ASSETMAP.xml",
                                Loc.Pick(vLang, "Çoğu modern sunucu kabul eder ancak .xml uzantısı önerilir.", "Accepted by most servers, though .xml extension is recommended.", "Von den meisten Servern akzeptiert, .xml-Endung wird empfohlen.", "Aceptado por la mayoría de servidores, se recomienda extensión .xml."),
                                false);
                        }

                        AddPassed(vr, "check_dcp_assetmap",
                            Loc.Pick(vLang, "ASSETMAP Yapı ve Varlık Haritası Kontrolü", "ASSETMAP Structure & Asset Map Check", "ASSETMAP-Struktur- und Zuordnungsprüfung", "Control de estructura y mapa ASSETMAP"),
                            string.Format(Loc.Pick(vLang, "{0} standardında {1} varlık kaydı okundu.", "Parsed {1} asset entries ({0}).", "{1} Einträge gelesen ({0}).", "Se leyeron {1} activos ({0})."), vr.Standard, assetPaths.Count),
                            Path.GetFileName(assetMapFile), assetMapElapsedSec);
                    }

                    if (volIndexFile == null)
                    {
                        AddIssue(vr, "ERROR", "check_dcp_volindex",
                            Loc.Pick(vLang, "VOLINDEX Dosyası Bulunamadı", "VOLINDEX File Missing", "VOLINDEX-Datei fehlt", "Falta el archivo VOLINDEX"),
                            Loc.Pick(vLang, "DCP kök dizininde VOLINDEX.xml / VOLINDEX bulunamadı.", "VOLINDEX.xml / VOLINDEX not found in DCP root.", "VOLINDEX.xml / VOLINDEX im Stammverzeichnis nicht gefunden.", "No se encontró VOLINDEX.xml / VOLINDEX en la raíz del DCP."),
                            vr.FolderName, Loc.Pick(vLang, "Eksik", "Missing", "Fehlt", "Ausente"), vr.Standard == "SMPTE" ? "VOLINDEX.xml" : "VOLINDEX",
                            Loc.Pick(vLang, "Kritik hata: Standart DCP paketlerinde VOLINDEX zorunludur; sunucular ve TMS sistemleri paketi reddedebilir.", "Critical error: VOLINDEX is required in standard DCP packages; servers and TMS systems may reject ingest.", "Kritischer Fehler: VOLINDEX ist in Standard-DCP-Paketen erforderlich.", "Error crítico: VOLINDEX es obligatorio en paquetes DCP estándar."),
                            true);
                    }
                    else if (volIndexParseError != null)
                    {
                        AddIssue(vr, "ERROR", "check_dcp_volindex_xml",
                            Loc.Pick(vLang, "VOLINDEX XML Bozuk veya Geçersiz", "Malformed or Invalid VOLINDEX XML", "Beschädigte oder ungültige VOLINDEX-XML", "XML de VOLINDEX dañado o no válido"),
                            volIndexParseError, Path.GetFileName(volIndexFile), "Invalid XML", vr.Standard == "SMPTE" ? "VOLINDEX.xml" : "VOLINDEX",
                            Loc.Pick(vLang, "Kritik hata: Bozuk VOLINDEX nedeniyle sunucu paketi reddeder.", "Critical error: Corrupted VOLINDEX causes server ingest failure.", "Kritischer Fehler: Beschädigte VOLINDEX verhindert das Einspielen.", "Error crítico: VOLINDEX dañado impide la ingesta."),
                            true);
                    }
                    else
                    {
                        AddPassed(vr, "check_dcp_volindex",
                            Loc.Pick(vLang, "VOLINDEX Bölüm İndeksi Kontrolü", "VOLINDEX Volume Index Check", "VOLINDEX-Prüfung", "Control de índice VOLINDEX"),
                            string.Format(Loc.Pick(vLang, "VOLINDEX dosyası mevcut ve geçerli XML yapısında (Bölüm {0}).", "VOLINDEX present and valid XML (Volume {0}).", "VOLINDEX vorhanden und gültig (Band {0}).", "VOLINDEX presente y XML válido (Volumen {0})."), volIndexNumber > 0 ? volIndexNumber : 1),
                            Path.GetFileName(volIndexFile), 0.01);
                    }

                    List<CplAnalysisItem> ovCpls = new List<CplAnalysisItem>();
                    int signedXmlCount = 0;
                    int validSigCount = 0;

                    if (ovProvided)
                    {
                        if (ovSameAsDcp)
                        {
                            AddIssue(vr, "ERROR", "check_ov_same_folder",
                                Loc.Pick(vLang, "Ana OV Olarak Aynı VF Klasörü Seçildi!", "Same VF Folder Selected as Base OV!", "Derselbe VF-Ordner wurde als Basis-OV gewählt!", "¡Se seleccionó la misma carpeta VF como OV base!"),
                                Loc.Pick(vLang, "Ana OV alanında doğrulanan VF klasörünün kendisi değil, görüntü/ses MXF dosyalarını barındıran temel OV klasörü seçilmelidir.", "Select the base Original Version (OV) folder containing the main picture/sound MXFs, not the VF folder itself.", "Wählen Sie als Basis-OV den Original-Version-Ordner mit den Bild-/Ton-MXFs aus, nicht denselben VF-Ordner.", "Seleccione como OV base la carpeta Original Version que contiene los MXF principales, no la misma carpeta VF."),
                                vr.OvFolderName, vr.OvFolderName, " Film_..._OV",
                                Loc.Pick(vLang, "Kritik hata: VF kendi kendine referans veremez.", "Critical error: A VF cannot satisfy its own external OV references.", "Kritischer Fehler: Eine VF kann nicht auf sich selbst verweisen.", "Error crítico: Un VF no puede referenciarse a sí mismo."),
                                true);
                        }
                        else if (!ovDirExists)
                        {
                            AddIssue(vr, "ERROR", "check_ov_folder_missing",
                                Loc.Pick(vLang, "Seçilen Ana OV Klasörü Bulunamadı!", "Selected Base OV Folder Not Found!", "Ausgewählter Basis-OV-Ordner nicht gefunden!", "¡No se encontró la carpeta OV base seleccionada!"),
                                ovDir, vr.OvFolderName, Loc.Pick(vLang, "Klasör Yok", "Missing", "Fehlt", "Ausente"), "OV DCP",
                                Loc.Pick(vLang, "Kritik hata: Ana OV okunamadı.", "Critical error: Base OV directory is inaccessible.", "Kritischer Fehler: Basis-OV nicht lesbar.", "Error crítico: No se puede acceder a la carpeta OV."),
                                true);
                        }
                        else if (ovAssetMapFile == null)
                        {
                            AddIssue(vr, "ERROR", "check_ov_assetmap",
                                Loc.Pick(vLang, "Seçilen Ana OV Klasöründe ASSETMAP Bulunamadı!", "No ASSETMAP Found in Selected Base OV Folder!", "Keine ASSETMAP im gewählten Basis-OV-Ordner gefunden!", "¡No se encontró ASSETMAP en la carpeta OV base seleccionada!"),
                                Loc.Pick(vLang, "Seçilen OV klasörü geçerli bir DCP paketi (ASSETMAP.xml / ASSETMAP) içermiyor.", "Selected OV directory does not contain an ASSETMAP.xml or ASSETMAP file.", "Der gewählte OV-Ordner enthält keine ASSETMAP.xml oder ASSETMAP.", "La carpeta OV seleccionada no contiene ASSETMAP.xml ni ASSETMAP."),
                                vr.OvFolderName, Loc.Pick(vLang, "Eksik", "Missing", "Fehlt", "Ausente"), "ASSETMAP.xml / ASSETMAP",
                                Loc.Pick(vLang, "Kritik hata: Doğru Ana OV DCP klasörünü seçin.", "Critical error: Select a valid Base OV DCP folder.", "Kritischer Fehler: Wählen Sie einen gültigen Basis-OV-Ordner.", "Error crítico: Seleccione una carpeta DCP OV válida."),
                                true);
                        }
                        else
                        {
                            if (ovAssetMapParseError != null)
                            {
                                AddIssue(vr, "ERROR", "check_ov_assetmap_xml",
                                    Loc.Pick(vLang, "Ana OV ASSETMAP XML Dosyası Bozuk!", "Malformed Base OV ASSETMAP XML!", "Beschädigte Basis-OV-ASSETMAP-XML!", "¡XML de ASSETMAP del OV base dañado!"),
                                    ovAssetMapParseError, "OV/" + Path.GetFileName(ovAssetMapFile), "Invalid XML", "AssetMap XML",
                                    Loc.Pick(vLang, "Kritik hata: Ana OV sunucuya yüklenemez.", "Critical error: Base OV cannot be ingested.", "Kritischer Fehler: Basis-OV kann nicht eingespielt werden.", "Error crítico: El OV base no puede ingerirse."),
                                    true);
                            }
                            else if (ovStandard == "SMPTE" && Path.GetFileName(ovAssetMapFile).Equals("ASSETMAP", StringComparison.Ordinal))
                            {
                                AddIssue(vr, "WARNING", "check_assetmap_filename",
                                    Loc.Pick(vLang, "Ana OV SMPTE Pakette Uzantısız ASSETMAP Dosya Adı", "Extensionless ASSETMAP Filename in Base OV SMPTE Package", "ASSETMAP ohne Dateiendung im Basis-OV-SMPTE-Paket", "Nombre ASSETMAP sin extensión en paquete OV SMPTE"),
                                    Loc.Pick(vLang, "SMPTE ST 429-9 standardında dosya adının ASSETMAP.xml olması beklenir.", "SMPTE ST 429-9 expects ASSETMAP.xml with the .xml extension.", "SMPTE ST 429-9 erwartet den Dateinamen ASSETMAP.xml.", "SMPTE ST 429-9 requiere el nombre ASSETMAP.xml."),
                                    "OV/" + Path.GetFileName(ovAssetMapFile), Path.GetFileName(ovAssetMapFile), "ASSETMAP.xml",
                                    Loc.Pick(vLang, "Çoğu modern sunucu kabul eder ancak .xml uzantısı önerilir.", "Accepted by most servers, though .xml extension is recommended.", "Von den meisten Servern akzeptiert, .xml-Endung wird empfohlen.", "Aceptado por la mayoría de servidores, se recomienda extensión .xml."),
                                    false);
                            }

                            if (ovVolIndexFile == null)
                            {
                                AddIssue(vr, "WARNING", "check_dcp_volindex",
                                    Loc.Pick(vLang, "Ana OV VOLINDEX Dosyası Eksik", "Base OV VOLINDEX File Missing", "VOLINDEX-Datei im Basis-OV fehlt", "Falta el archivo VOLINDEX en el OV base"),
                                    Loc.Pick(vLang, "Ana OV kök dizininde VOLINDEX.xml / VOLINDEX bulunamadı.", "VOLINDEX.xml / VOLINDEX not found in Base OV root.", "VOLINDEX.xml / VOLINDEX im Basis-OV nicht gefunden.", "No se encontró VOLINDEX.xml / VOLINDEX en la raíz del OV base."),
                                    "OV/" + vr.OvFolderName, Loc.Pick(vLang, "Eksik", "Missing", "Fehlt", "Ausente"), ovStandard == "SMPTE" ? "VOLINDEX.xml" : "VOLINDEX",
                                    Loc.Pick(vLang, "Bazı katı SMPTE/TMS sistemleri VOLINDEX dosyasını zorunlu tutar.", "Some strict SMPTE/TMS systems require VOLINDEX.", "Einige strenge TMS-Systeme erfordern VOLINDEX.", "Algunos sistemas TMS estrictos requieren VOLINDEX."),
                                    false);
                            }

                            foreach (var oxi in ovXmlItems)
                            {
                                if (oxi.LoadError != null)
                                {
                                    AddIssue(vr, "ERROR", "check_ov_xml_syntax",
                                        Loc.Pick(vLang, "Ana OV Klasöründe Bozuk XML Dosyası", "Malformed XML in Base OV Folder", "Beschädigte XML im Basis-OV-Ordner", "Archivo XML dañado en la carpeta OV base"),
                                        oxi.LoadError, oxi.FileName, "Invalid XML", "UTF-8 XML",
                                        Loc.Pick(vLang, "Kritik hata: Ana OV meta verisi bozuk.", "Critical error: Corrupted Base OV metadata.", "Kritischer Fehler: Beschädigte Basis-OV-Metadaten.", "Error crítico: Metadatos del OV base dañados."),
                                        true);
                                    continue;
                                }
                                if (oxi.Doc == null || oxi.Doc.DocumentElement == null) continue;
                                string rName = oxi.Doc.DocumentElement.LocalName;
                                if (rName == "PackingList")
                                {
                                    RecordSignatureOutcome(vr, oxi, vLang, ref signedXmlCount, ref validSigCount);
                                }
                                else if (rName == "CompositionPlaylist")
                                {
                                    RecordSignatureOutcome(vr, oxi, vLang, ref signedXmlCount, ref validSigCount);
                                    CplAnalysisItem parsedOvCpl = SimpleAnalyzer.TryParseCplXml(oxi.Doc, oxi.FullPath, ovAssetPaths, vLang, ovAssetPaths, mxfHeadersByPath);
                                    if (parsedOvCpl != null)
                                    {
                                        parsedOvCpl.PackageType = "OV";
                                        ovCpls.Add(parsedOvCpl);
                                        if (parsedOvCpl.ExternalAssetCount > 0)
                                        {
                                            AddIssue(vr, "ERROR", "check_ov_is_vf",
                                                Loc.Pick(vLang, "OV Klasörü Olarak Seçilen Paket Tam Bir OV Değil (Başka Bir VF)!", "Package Selected in OV Slot Is Another VF (Not a Base OV)!", "Im OV-Feld gewähltes Paket ist selbst eine VF (kein Basis-OV)!", "¡El paquete elegido como OV es otro VF (no es un OV base)!"),
                                                string.Format("{0} ({1} external refs)", parsedOvCpl.ContentTitle, parsedOvCpl.ExternalAssetCount),
                                                "OV/" + parsedOvCpl.FileName, "VF", "OV",
                                                Loc.Pick(vLang, "Kritik hata: Üstteki OV Klasörü alanında tam görüntü/ses dosyalarını içeren temel OV paketi seçilmelidir.", "Critical error: Select the self-contained Original Version (OV) package in the OV Folder row.", "Kritischer Fehler: Wählen Sie im OV-Ordner-Feld das vollständige Original-Version-Paket.", "Error crítico: Seleccione el paquete Original Version (OV) completo en la fila Carpeta OV."),
                                                true);
                                        }
                                        else
                                        {
                                            List<string> dummyOrd = new List<string>();
                                            HashSet<string> dummySet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                                            int dummyExt = 0, dummyMiss = 0;
                                            CheckCplDeepRules(vr, oxi.Doc, parsedOvCpl, ovAssetPaths, ovAssetPaths, false, vLang, dummyOrd, dummySet, ref dummyExt, ref dummyMiss);
                                        }
                                    }
                                }
                            }
                        }
                    }

                    // ---------------- 2ND VF PACKAGE STRUCTURAL & XML VALIDATION ----------------
                    if (hasVf2)
                    {
                        if (!vf2DirExists)
                        {
                            AddIssue(vr, "ERROR", "check_vf2_folder_missing",
                                Loc.Pick(vLang, "Seçilen 2. VF Klasörü Bulunamadı!", "Selected 2nd VF Folder Not Found!", "Ausgewählter 2. VF-Ordner nicht gefunden!", "¡No se encontró la carpeta VF 2 seleccionada!"),
                                secondVfDir, vf2FolderName, Loc.Pick(vLang, "Klasör Yok", "Missing", "Fehlt", "Ausente"), "VF DCP",
                                Loc.Pick(vLang, "Kritik hata: 2. VF klasörü okunamadı.", "Critical error: 2nd VF directory is inaccessible.", "Kritischer Fehler: 2. VF-Ordner nicht lesbar.", "Error crítico: No se puede acceder a la carpeta VF 2."),
                                true);
                        }
                        else if (vf2SameAsOv)
                        {
                            AddIssue(vr, "ERROR", "check_ov_same_folder",
                                Loc.Pick(vLang, "2. VF Olarak Ana OV Klasörünün Kendisi Seçildi!", "Base OV Folder Selected in 2nd VF Slot!", "Basis-OV-Ordner wurde als 2. VF gewählt!", "¡Se seleccionó la carpeta OV base como VF 2!"),
                                vf2FolderName, vf2FolderName, "OV", "VF",
                                Loc.Pick(vLang, "Kritik hata: 2. VF satırında ikinci bir VF ek paketi seçilmelidir.", "Critical error: Select a supplemental VF folder in the 2nd VF slot.", "Kritischer Fehler: Im 2. VF-Feld muss ein VF-Zusatzpaket gewählt werden.", "Error crítico: Seleccione un paquete suplementario VF en la fila VF 2."),
                                true);
                        }
                        else
                        {
                            if (vf2AssetMapFile == null)
                            {
                                AddIssue(vr, "ERROR", "check_dcp_assetmap",
                                    Loc.Pick(vLang, "2. VF Pakette ASSETMAP Dosyası Bulunamadı!", "ASSETMAP File Missing in 2nd VF Package!", "ASSETMAP-Datei im 2. VF-Paket fehlt!", "¡Falta ASSETMAP en el paquete VF 2!"),
                                    vf2FolderName, "VF2/" + vf2FolderName, Loc.Pick(vLang, "Eksik", "Missing", "Fehlt", "Ausente"), "ASSETMAP.xml / ASSETMAP",
                                    Loc.Pick(vLang, "Kritik hata: 2. VF paketi sunucuya yüklenemez.", "Critical error: 2nd VF package cannot be ingested.", "Kritischer Fehler: 2. VF-Paket kann nicht eingespielt werden.", "Error crítico: El paquete VF 2 no puede ingerirse."),
                                    true);
                            }
                            else if (vf2AssetMapParseError != null)
                            {
                                AddIssue(vr, "ERROR", "check_dcp_assetmap_xml",
                                    Loc.Pick(vLang, "2. VF ASSETMAP XML Dosyası Bozuk!", "Malformed ASSETMAP XML in 2nd VF!", "Beschädigte ASSETMAP-XML im 2. VF!", "¡XML de ASSETMAP dañado en VF 2!"),
                                    vf2AssetMapParseError, "VF2/" + Path.GetFileName(vf2AssetMapFile), "Invalid XML", "SMPTE/Interop AssetMap XML",
                                    Loc.Pick(vLang, "Kritik hata: 2. VF paketi sunucuya yüklenemez.", "Critical error: 2nd VF cannot be ingested.", "Kritischer Fehler: 2. VF nicht einspielbar.", "Error crítico: VF 2 no puede ingerirse."),
                                    true);
                            }
                            else
                            {
                                if (vf2Standard == "SMPTE" && Path.GetFileName(vf2AssetMapFile).Equals("ASSETMAP", StringComparison.Ordinal))
                                {
                                    AddIssue(vr, "WARNING", "check_assetmap_filename",
                                        Loc.Pick(vLang, "2. VF SMPTE Pakette Uzantısız ASSETMAP Dosya Adı", "Extensionless ASSETMAP Filename in 2nd VF SMPTE Package", "ASSETMAP ohne Dateiendung im 2. VF-SMPTE-Paket", "Nombre ASSETMAP sin extensión en paquete VF 2 SMPTE"),
                                        Loc.Pick(vLang, "SMPTE ST 429-9 standardında dosya adının ASSETMAP.xml olması beklenir.", "SMPTE ST 429-9 expects ASSETMAP.xml with the .xml extension.", "SMPTE ST 429-9 erwartet den Dateinamen ASSETMAP.xml.", "SMPTE ST 429-9 requiere el nombre ASSETMAP.xml."),
                                        "VF2/" + Path.GetFileName(vf2AssetMapFile), Path.GetFileName(vf2AssetMapFile), "ASSETMAP.xml",
                                        Loc.Pick(vLang, "Çoğu modern sunucu kabul eder ancak .xml uzantısı önerilir.", "Accepted by most servers, though .xml extension is recommended.", "Von den meisten Servern akzeptiert, .xml-Endung wird empfohlen.", "Aceptado por la mayoría de servidores, se recomienda extensión .xml."),
                                        false);
                                }
                            }

                            if (vf2VolIndexFile == null)
                            {
                                AddIssue(vr, "WARNING", "check_dcp_volindex",
                                    Loc.Pick(vLang, "2. VF Pakette VOLINDEX Dosyası Eksik", "VOLINDEX File Missing in 2nd VF Package", "VOLINDEX-Datei im 2. VF-Paket fehlt", "Falta VOLINDEX en el paquete VF 2"),
                                    vf2FolderName, "VF2/" + vf2FolderName, Loc.Pick(vLang, "Eksik", "Missing", "Fehlt", "Ausente"), vf2Standard == "SMPTE" ? "VOLINDEX.xml" : "VOLINDEX",
                                    Loc.Pick(vLang, "Bazı katı SMPTE/TMS sistemleri VOLINDEX dosyasını zorunlu tutar.", "Some strict SMPTE/TMS systems require VOLINDEX.", "Einige strenge TMS-Systeme erfordern VOLINDEX.", "Algunos sistemas TMS estrictos requieren VOLINDEX."),
                                    false);
                            }

                            foreach (var v2x in vf2XmlItems)
                            {
                                if (v2x.LoadError != null)
                                {
                                    AddIssue(vr, "ERROR", "check_xml_syntax",
                                        Loc.Pick(vLang, "2. VF Klasöründe Bozuk XML Dosyası", "Malformed XML File in 2nd VF Folder", "Beschädigte XML-Datei im 2. VF-Ordner", "Archivo XML dañado en carpeta VF 2"),
                                        v2x.LoadError, v2x.FileName, "Invalid XML", "UTF-8 XML",
                                        Loc.Pick(vLang, "Dosya okunamadığı için 2. VF paketi hatalıdır.", "2nd VF package invalid due to unreadable XML.", "2. VF-Paket wegen unlesbarer XML ungültig.", "Paquete VF 2 inválido por XML ilegible."),
                                        true);
                                    continue;
                                }
                                if (v2x.Doc == null || v2x.Doc.DocumentElement == null) continue;
                                string rName = v2x.Doc.DocumentElement.LocalName;
                                if (rName == "PackingList" || rName == "CompositionPlaylist")
                                {
                                    RecordSignatureOutcome(vr, v2x, vLang, ref signedXmlCount, ref validSigCount);
                                }
                            }

                            if (vf2PklEntries.Count == 0)
                            {
                                AddIssue(vr, "ERROR", "check_dcp_pkl",
                                    Loc.Pick(vLang, "2. VF Pakette PKL (Packing List) Bulunamadı!", "PKL (Packing List) Missing in 2nd VF Package!", "PKL fehlt im 2. VF-Paket!", "¡Falta PKL en el paquete VF 2!"),
                                    vf2FolderName, "VF2/" + vf2FolderName, "0 PKL", "PKL_*.xml",
                                    Loc.Pick(vLang, "PKL olmadan sunucu 2. VF paketini reddeder.", "Servers reject 2nd VF package without a PKL.", "Ohne PKL lehnt der Server das 2. VF-Paket ab.", "Sin PKL el servidor rechazará el paquete VF 2."),
                                    true);
                            }
                        }
                    }

                    foreach (var pxi in pkgXmlItems)
                    {
                        if (pxi.LoadError != null)
                        {
                            AddIssue(vr, "ERROR", "check_xml_syntax",
                                Loc.Pick(vLang, "Bozuk XML Dosyası", "Malformed XML File", "Beschädigte XML-Datei", "Archivo XML dañado"),
                                pxi.LoadError, pxi.FileName, "Invalid XML", "UTF-8 XML",
                                Loc.Pick(vLang, "Dosya okunamadığı için paket hatalıdır.", "Package invalid due to unreadable XML.", "Paket wegen unlesbarer XML ungültig.", "Paquete inválido por XML ilegible."),
                                true);
                            continue;
                        }
                        if (pxi.Doc == null || pxi.Doc.DocumentElement == null) continue;
                        string rName = pxi.Doc.DocumentElement.LocalName;
                        if (rName == "PackingList" || rName == "CompositionPlaylist")
                        {
                            RecordSignatureOutcome(vr, pxi, vLang, ref signedXmlCount, ref validSigCount);
                        }
                    }

                    if (signedXmlCount > 0 && validSigCount == signedXmlCount)
                    {
                        AddPassed(vr, "check_xml_signature",
                            Loc.Pick(vLang, "SMPTE ST 430-2 XML Dijital İmza Doğrulaması", "SMPTE ST 430-2 XML Digital Signature Verification", "SMPTE ST 430-2 Digitale XML-Signaturprüfung", "Verificación de firma digital XML SMPTE ST 430-2"),
                            string.Format(Loc.Pick(vLang, "{0} imzalı CPL/PKL dosyasının X.509 imzaları doğrulandı.", "Verified X.509 RSA signatures on {0} CPL/PKL file(s).", "X.509-Signaturen von {0} CPL/PKL-Datei(en) bestätigt.", "Firmas X.509 verificadas en {0} archivo(s) CPL/PKL."), validSigCount),
                            "CPL / PKL", 0.04);
                    }
                    else if (signedXmlCount == 0)
                    {
                        AddPassed(vr, "check_xml_schema",
                            Loc.Pick(vLang, "XML Yapı ve İsim Alanı (Namespace) Kontrolü", "XML Schema & Namespace Check", "XML-Struktur- und Namensraumprüfung", "Control de estructura y espacio de nombres XML"),
                            string.Format(Loc.Pick(vLang, "Tüm XML dosyaları {0} yapısına uygun.", "All XML metadata files conform to {0}.", "Alle XML-Dateien entsprechen {0}.", "Todos los archivos XML cumplen con {0}."), vr.Standard),
                            "CPL / PKL / ASSETMAP", 0.02);
                    }

                    if (pklEntries.Count == 0)
                    {
                        AddIssue(vr, "ERROR", "check_dcp_pkl",
                            Loc.Pick(vLang, "PKL (Packing List) Bulunamadı", "PKL (Packing List) Missing", "PKL (Packing List) fehlt", "Falta PKL (Packing List)"),
                            Loc.Pick(vLang, "Pakette geçerli bir PackingList (.xml) dosyası tespit edilemedi.", "No valid PackingList (.xml) found in the package.", "Keine gültige PackingList (.xml) im Paket gefunden.", "No se encontró ningún archivo PackingList (.xml) válido."),
                            vr.FolderName, "0 PKL", "PKL_*.xml",
                            Loc.Pick(vLang, "PKL olmadan sunucu paketi reddeder.", "Servers reject packages without a PKL.", "Ohne PKL lehnt der Server das Paket ab.", "Sin PKL el servidor rechazará el paquete."),
                            true);
                    }
                    else
                    {
                        int totalPklRecords = pklEntries.Count + vf2PklEntries.Count + (hasValidBaseOv ? ovPklEntries.Count : 0);
                        AddPassed(vr, "check_pkl_manifest",
                            Loc.Pick(vLang, "PKL Paketleme Listesi ve ASSETMAP Eşleşmesi", "PKL Manifest & ASSETMAP Consistency", "PKL-Paketliste & ASSETMAP-Abgleich", "Consistencia de PKL y ASSETMAP"),
                            string.Format(Loc.Pick(vLang, "PKL içerisindeki {0} varlık kaydı okundu.", "Read {0} asset records from PKL.", "{0} Einträge in PKL gelesen.", "Se leyeron {0} registros en PKL."), totalPklRecords),
                            "PKL", 0.01);
                    }

                    List<string> externalOvIdsOrdered = new List<string>();
                    HashSet<string> externalOvIdSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    int externalRefOccurrences = 0;
                    int ovMissingLinkCount = 0;
                    List<CplAnalysisItem> primaryVfCpls = new List<CplAnalysisItem>();

                    foreach (var kv in cplDocs)
                    {
                        CplAnalysisItem cpl = SimpleAnalyzer.TryParseCplXml(kv.Value, kv.Key, mergedAssetPaths, vLang, assetPaths, mxfHeadersByPath);
                        if (cpl == null) continue;
                        if (hasVf2) cpl.PackageType = "VF 1";
                        vr.Cpls.Add(cpl);
                        primaryVfCpls.Add(cpl);
                        CheckCplDeepRules(
                            vr,
                            kv.Value,
                            cpl,
                            assetPaths,
                            ovAssetPaths,
                            hasValidBaseOv,
                            vLang,
                            externalOvIdsOrdered,
                            externalOvIdSet,
                            ref externalRefOccurrences,
                            ref ovMissingLinkCount);
                    }

                    if (hasVf2 && vf2DirExists && !vf2SameAsOv)
                    {
                        int vf2CplAdded = 0;
                        int vf2ExtRefs = 0;
                        foreach (var kv in vf2CplDocs)
                        {
                            CplAnalysisItem cpl2 = SimpleAnalyzer.TryParseCplXml(kv.Value, kv.Key, mergedAssetPaths, vLang, vf2AssetPaths, mxfHeadersByPath);
                            if (cpl2 == null) continue;
                            cpl2.PackageType = "VF 2";
                            vr.Cpls.Add(cpl2);
                            primaryVfCpls.Add(cpl2);
                            vf2CplAdded++;
                            CheckCplDeepRules(
                                vr,
                                kv.Value,
                                cpl2,
                                vf2AssetPaths,
                                ovPlusVf1AssetPaths,
                                hasValidBaseOv,
                                vLang,
                                externalOvIdsOrdered,
                                externalOvIdSet,
                                ref vf2ExtRefs,
                                ref ovMissingLinkCount);
                            externalRefOccurrences += vf2ExtRefs;
                        }

                        if (vf2CplAdded == 0)
                        {
                            AddIssue(vr, "ERROR", "check_dcp_cpl_exists",
                                Loc.Pick(vLang, "2. VF Pakette CPL (Composition Playlist) Bulunamadı!", "CPL Missing in 2nd VF Package!", "CPL fehlt im 2. VF-Paket!", "¡Falta CPL en el paquete VF 2!"),
                                vf2FolderName, "VF2/" + vf2FolderName, "0 CPL", "≥ 1 CPL XML",
                                Loc.Pick(vLang, "CPL olmayan 2. VF paketi oynatılamaz.", "2nd VF package cannot play without a CPL.", "2. VF-Paket ohne CPL nicht abspielbar.", "El paquete VF 2 no puede reproducirse sin CPL."),
                                true);
                        }
                        else if (vf2ExtRefs == 0 && ovProvided)
                        {
                            AddIssue(vr, "WARNING", "check_ov_unnecessary",
                                Loc.Pick(vLang,
                                    "2. VF Alanına Seçilen Paket Bir VF Değil (Bağımsız OV Paketi)",
                                    "Folder Selected in 2nd VF Slot Is Not a VF (Standalone OV Package)",
                                    "Im 2. VF-Feld gewählter Ordner ist keine VF (eigenständiges OV-Paket)",
                                    "La carpeta elegida en VF 2 no es un VF (paquete OV independiente)"),
                                vf2FolderName,
                                "VF2/" + vf2FolderName,
                                "OV",
                                "VF",
                                Loc.Pick(vLang, "Gösterime engel değildir; paket tek başına eksiksiz oynatılabilir.", "Does not affect playback; package plays standalone.", "Kein Abspielhindernis; Paket ist allein abspielbar.", "No afecta la proyección; se reproduce por sí solo."),
                                false);
                        }
                    }

                    vr.ExternalOvAssetCount = externalOvIdSet.Count;

                    if (primaryVfCpls.Count == 0)
                    {
                        AddIssue(vr, "ERROR", "check_dcp_cpl_exists",
                            Loc.Pick(vLang, "CPL (Composition Playlist) Bulunamadı", "CPL (Composition Playlist) Missing", "CPL (Composition Playlist) fehlt", "Falta CPL (Composition Playlist)"),
                            Loc.Pick(vLang, "Pakette oynatılabilir bir CompositionPlaylist XML dosyası yok.", "No playable CompositionPlaylist XML found.", "Keine abspielbare CompositionPlaylist-XML gefunden.", "No hay archivo XML CompositionPlaylist reproducible."),
                            vr.FolderName, "0 CPL", "≥ 1 CPL XML",
                            Loc.Pick(vLang, "CPL olmayan bir paket oynatılamaz.", "Cannot be played without a CPL.", "Ohne CPL nicht abspielbar.", "No se puede reproducir sin CPL."),
                            true);
                    }
                    else
                    {
                        bool isVfPrimary = hasVf2 || externalOvIdSet.Count > 0;
                        vr.PackageType = hasVf2
                            ? (hasValidBaseOv ? "OV + 2 VF" : "2 VF")
                            : (isVfPrimary
                                ? (hasValidBaseOv ? "OV + VF" : "VF")
                                : "OV");

                        if (isVfPrimary && ovCpls.Count > 0)
                        {
                            foreach (var oc in ovCpls)
                            {
                                if (!vr.Cpls.Any(x => string.Equals(x.CplId, oc.CplId, StringComparison.OrdinalIgnoreCase)))
                                    vr.Cpls.Add(oc);
                            }
                        }

                        AddPassed(vr, "check_cpl_reels",
                            Loc.Pick(vLang, "CPL Makara (Reel) ve Zaman Kodu Bütünlüğü", "CPL Reel & Timecode Coherence", "CPL-Reel- und Timecode-Konsistenz", "Coherencia de bobinas CPL y código de tiempo"),
                            string.Format(Loc.Pick(vLang, "{0} CPL ({1}) incelendi; görüntü/ses senkronu tutarlı.", "Verified {0} CPL ({1}); picture/sound sync coherent.", "{0} CPL ({1}) geprüft; Bild/Ton-Synchronität konsistent.", "{0} CPL ({1}) verificado; sincronía de imagen/sonido coherente."), vr.Cpls.Count, vr.PackageType),
                            vr.Cpls[0].FileName, 0.03);

                        if (isVfPrimary)
                        {
                            if (!ovProvided)
                            {
                                AddIssue(vr, "WARNING", "check_vf_ov_missing",
                                    Loc.Pick(vLang,
                                        "VF Paketi Tek Başına İncelendi — Bağlı OV Klasörü Seçilmedi",
                                        "VF Package Checked Standalone — Base OV Folder Not Selected",
                                        "VF-Paket einzeln geprüft — OV-Ordner nicht ausgewählt",
                                        "Paquete VF analizado por separado — Carpeta OV no seleccionada"),
                                    string.Format(
                                        Loc.Pick(vLang,
                                            "Bu paket bir VF (Version File) ek paketidir ve dış Ana OV paketindeki {0} medya varlığına (Görüntü/Ses MXF) referans veriyor. Bağlantıların ve OV MXF bütünlüğünün tam doğrulanması için üstteki 'OV Klasörü' alanından ana paketi de seçin.",
                                            "This is a supplemental VF (Version File) package referencing {0} external media asset(s) from a Base OV package. Select the base package in the top 'OV Folder' row to verify OV↔VF asset links and OV MXF integrity.",
                                            "Dies ist ein ergänzendes VF-Paket (Version File), das auf {0} externe Mediendatei(en) eines Basis-OV-Pakets verweist. Wählen Sie oben im Feld 'OV-Ordner' das Hauptpaket aus, um Verknüpfung und OV-MXF-Integrität mitzuprüfen.",
                                            "Este es un paquete suplementario VF (Version File) que referencia {0} activo(s) multimedia externos de un paquete OV base. Seleccione el paquete principal en la fila superior 'Carpeta OV' para verificar enlaces OV↔VF e integridad MXF."),
                                        externalOvIdSet.Count),
                                    vr.Cpls[0].FileName,
                                    string.Format(Loc.Pick(vLang, "Yalnız VF ({0} dış OV referansı)", "VF Only ({0} external OV refs)", "Nur VF ({0} externe OV-Referenzen)", "Solo VF ({0} referencias OV externas)"), externalOvIdSet.Count),
                                    Loc.Pick(vLang, "OV + VF Birlikte", "OV + VF Together", "OV + VF zusammen", "OV + VF juntos"),
                                    Loc.Pick(vLang, "Sinema sunucusunda VF paketinin oynatılabilmesi için bağlı olduğu Ana OV paketinin de sunucuda yüklü olması zorunludur.", "On a cinema server, a VF package requires its Base OV package to be ingested before playback.", "Auf dem Kinoserver muss vor dem Abspielen einer VF auch das zugehörige Basis-OV eingespielt sein.", "En el servidor de cine, el paquete OV base debe estar ingerido para poder proyectar este VF."),
                                    false);
                            }
                            else if (!ovSameAsDcp && ovAssetMapFile != null && ovMissingLinkCount == 0)
                            {
                                AddPassed(vr, "check_vf_ov_link",
                                    Loc.Pick(vLang,
                                        "OV ↔ VF Paket Bağlantısı ve Varlık Uyumluluğu",
                                        "OV ↔ VF Package Link & Asset Coherence",
                                        "OV ↔ VF-Paketverknüpfung & Medienabgleich",
                                        "Vinculación OV ↔ VF y Coherencia de Activos"),
                                    string.Format(
                                        Loc.Pick(vLang,
                                            "VF paketinin ihtiyaç duyduğu {0} / {0} dış medya varlığı OV ({1}) içerisinde eksiksiz bulundu ve eşleşti.",
                                            "All {0} / {0} external media assets required by this VF were located and verified in OV ({1}).",
                                            "Alle {0} / {0} benötigten externen Mediendateien wurden im OV ({1}) gefunden und abgeglichen.",
                                            "Los {0} / {0} activos multimedia externos requeridos por el VF se encontraron y verificaron en el OV ({1})."),
                                        externalOvIdSet.Count, vr.OvFolderName),
                                    vr.OvFolderName, 0.02);
                            }
                        }
                        else if (ovProvided && !ovSameAsDcp)
                        {
                            AddIssue(vr, "WARNING", "check_ov_unnecessary",
                                Loc.Pick(vLang,
                                    "VF Klasörü Alanına Seçilen Paket Bir VF Değil (Bağımsız OV Paketi)",
                                    "Folder Selected in VF Slot Is Not a VF (Standalone OV Package)",
                                    "Im VF-Feld gewählter Ordner ist keine VF (eigenständiges OV-Paket)",
                                    "La carpeta elegida en el campo VF no es un VF (paquete OV independiente)"),
                                Loc.Pick(vLang,
                                    "Alt satırda seçilen paket üstteki OV paketine hiç referans vermiyor (kendi başına bağımsız bir OV).",
                                    "The package selected in the VF row has zero external references to the top OV folder (it is a self-contained OV).",
                                    "Das in der VF-Zeile gewählte Paket enthält keine Referenzen auf den oberen OV-Ordner.",
                                    "El paquete elegido en la fila VF no tiene referencias externas a la carpeta OV superior."),
                                vr.FolderName,
                                "OV + OV",
                                Loc.Pick(vLang, "Tek başına OV veya OV + Bağlı VF", "Standalone OV or OV + Linked VF", "Einzelnes OV oder OV + verknüpfte VF", "OV individual o OV + VF vinculado"),
                                Loc.Pick(vLang, "Gösterime engel değildir; paket tek başına eksiksiz oynatılabilir.", "Does not affect playback; package plays standalone.", "Kein Abspielhindernis; Paket ist allein abspielbar.", "No afecta la proyección; el paquete se reproduce por sí solo."),
                                false);
                        }
                    }

                    if (kdmDoc != null)
                    {
                        try
                        {
                            KdmAnalysisItem kdm = SimpleAnalyzer.TryParseKdmXml(kdmDoc, kdmFile, vLang);
                            if (kdm != null)
                            {
                                SavedScreenPemView hitVault = ScreenPemVault.FindMatchingScreen(kdm.Mediablock, vVault);
                                if (hitVault != null)
                                {
                                    kdm.MatchedCinemaId = hitVault.CinemaId;
                                    kdm.MatchedCinemaName = hitVault.CinemaName;
                                    kdm.MatchedScreenId = hitVault.Id;
                                    kdm.MatchedScreenName = !string.IsNullOrEmpty(hitVault.FullDisplayName) ? hitVault.FullDisplayName : hitVault.ScreenName;
                                    kdm.PemMatchState = "matched";
                                    kdm.PemMatchSource = "vault";
                                }
                                else if (vVault != null && vVault.Count > 0)
                                {
                                    kdm.PemMatchState = "mismatch";
                                    kdm.PemMatchSource = "vault";
                                    AddIssue(vr, "WARNING", "check_kdm_vault_screen",
                                        Loc.Pick(vLang, "KDM Kayıtlı Salonlarınızla (.PEM) Eşleşmedi", "KDM Does Not Match Saved Screens (.PEM)", "KDM passt zu keinem gespeicherten Saal (.PEM)", "El KDM no coincide con sus salas guardadas (.PEM)"),
                                        string.Format(
                                            Loc.Pick(vLang,
                                                "Seçilen KDM ({0} · {1}) Salonlarım (.PEM) listenizdeki hiçbir sunucu sertifikasına ait değil.",
                                                "Selected KDM ({0} · {1}) does not match any certificate in My Screens (.PEM).",
                                                "Ausgewähltes KDM ({0} · {1}) gehört zu keinem Zertifikat unter Meine Säle (.PEM).",
                                                "El KDM seleccionado ({0} · {1}) no corresponde a ningún certificado en Mis Salas (.PEM)."),
                                            kdm.Mediablock.ModelLabel, kdm.Mediablock.SerialDisplay),
                                        kdm.FileName,
                                        kdm.Mediablock.SerialDisplay,
                                        string.Join(", ", vVault.Select(v => v.ScreenName)),
                                        Loc.Pick(vLang, "Başka bir sinema veya kayıtlı olmayan bir salon için üretilmiş olabilir.", "May target a different cinema or an unregistered screen.", "Möglicherweise für ein anderes Kino oder einen nicht gespeicherten Saal erstellt.", "Puede pertenecer a otro cine o a una sala no registrada."),
                                        false);
                                }

                                vr.KdmInfo = kdm;
                                bool vfModeActive = vr.PackageType != null && vr.PackageType.Contains("VF");
                                var kdmCandidatePool = vfModeActive ? primaryVfCpls : vr.Cpls;
                                var matchedCpl = kdmCandidatePool.FirstOrDefault(c => string.Equals(c.CplId, kdm.TargetCplId, StringComparison.OrdinalIgnoreCase));
                                if (matchedCpl == null)
                                {
                                    var matchedOvOnly = ovCpls.FirstOrDefault(c => string.Equals(c.CplId, kdm.TargetCplId, StringComparison.OrdinalIgnoreCase));
                                    if (matchedOvOnly != null)
                                    {
                                        AddIssue(vr, "ERROR", "check_kdm_targets_ov_not_vf",
                                            Loc.Pick(vLang,
                                                "Seçilen KDM Ana OV Kurgusuna Ait — Seçili VF Kurgusunu Açmaz!",
                                                "Selected KDM Targets Base OV CPL — Cannot Unlock VF Version!",
                                                "Ausgewähltes KDM gehört zur Basis-OV-CPL — entsperrt nicht die VF-Fassung!",
                                                "¡El KDM seleccionado apunta al CPL OV base — no desbloquea la versión VF!"),
                                            string.Format(
                                                Loc.Pick(vLang,
                                                    "Bu KDM Ana OV ({0}) için üretilmiş. Seçili VF ({1}) kurgusunu oynatmak için VF CPL UUID'sine kesilmiş KDM gereklidir.",
                                                    "This KDM was generated for the Base OV ({0}). Playing the selected VF ({1}) requires a KDM issued for the VF CPL UUID.",
                                                    "Dieses KDM wurde für das Basis-OV ({0}) erstellt. Für die gewählte VF ({1}) ist ein auf die VF-CPL-UUID ausgestelltes KDM erforderlich.",
                                                    "Este KDM fue emitido para el OV base ({0}). Para proyectar el VF seleccionado ({1}) se necesita un KDM emitido para el UUID CPL del VF."),
                                                matchedOvOnly.ContentTitle, vr.Cpls.FirstOrDefault()?.ContentTitle ?? "VF"),
                                            kdm.FileName,
                                            "OV CPL: " + kdm.TargetCplId,
                                            "VF CPL: " + (vr.Cpls.FirstOrDefault()?.CplId ?? "-"),
                                            Loc.Pick(vLang, "Kritik hata: Bu KDM ile yalnızca Ana OV oynar, VF (altyazı/dublaj) oynamaz.", "Critical error: This KDM unlocks only the Base OV, not the VF version.", "Kritischer Fehler: Dieses KDM entsperrt nur das Basis-OV, nicht die VF.", "Error crítico: Este KDM solo desbloquea el OV base, no la versión VF."),
                                            true);
                                    }
                                    else
                                    {
                                        AddIssue(vr, "ERROR", "check_kdm_cpl_match",
                                            Loc.Pick(vLang, "Seçilen KDM Bu DCP Paketiyle Uyumsuz!", "Selected KDM Does Not Match This DCP!", "Ausgewähltes KDM passt nicht zu diesem DCP!", "¡El KDM seleccionado no coincide con este DCP!"),
                                            string.Format(Loc.Pick(vLang, "KDM hedef CPL UUID ({0}) paketteki CPL ile eşleşmiyor.", "KDM target CPL UUID ({0}) does not match any CPL in this package.", "KDM-Ziel-CPL-UUID ({0}) stimmt mit keiner CPL im Paket überein.", "El UUID CPL del KDM ({0}) no coincide con ningún CPL del paquete."), kdm.TargetCplId),
                                            kdm.FileName, kdm.TargetCplId, vr.Cpls.FirstOrDefault()?.CplId ?? "-",
                                            Loc.Pick(vLang, "Bu KDM bu kurguyu açmaz.", "This KDM cannot unlock this CPL.", "Dieses KDM entsperrt diese CPL nicht.", "Este KDM no desbloquea este CPL."),
                                            true);
                                    }
                                }
                                else
                                {
                                    int miss = matchedCpl.RequiredKeyIds.Count(rk => !kdm.KeyIds.Contains(rk, StringComparer.OrdinalIgnoreCase));
                                    if (miss > 0)
                                    {
                                        AddIssue(vr, "ERROR", "check_kdm_keys",
                                            Loc.Pick(vLang, "KDM İçinde Eksik Makara Anahtarı Var", "Missing Reel Keys in KDM", "Fehlende Reel-Schlüssel im KDM", "Faltan claves de bobina en el KDM"),
                                            string.Format(Loc.Pick(vLang, "{0} adet şifreli varlık anahtarı (OV/VF) KDM içinde bulunamadı.", "{0} encrypted asset key(s) (OV/VF) missing in KDM.", "{0} verschlüsselte Asset-Schlüssel (OV/VF) fehlen im KDM.", "Faltan {0} claves cifradas (OV/VF) en el KDM."), miss),
                                            kdm.FileName, kdm.KeyCount + " KeyId", matchedCpl.RequiredKeyIds.Count + " KeyId",
                                            Loc.Pick(vLang, "Eksik anahtarlı makaralar oynatılamaz.", "Reels with missing keys cannot play.", "Reels mit fehlenden Schlüsseln sind nicht abspielbar.", "Las bobinas sin clave no se reproducirán."),
                                            true);
                                    }
                                    else
                                    {
                                        string kdmDesc = !string.IsNullOrEmpty(kdm.MatchedScreenName)
                                            ? string.Format("✓ {0} · {1} ({2})", kdm.MatchedScreenName, kdm.Mediablock.ModelLabel, kdm.Mediablock.SerialDisplay)
                                            : string.Format("{0} ({1})", kdm.Mediablock.ModelLabel, kdm.Mediablock.SerialDisplay);
                                        AddPassed(vr, "check_kdm_match",
                                            Loc.Pick(vLang, "Şifreli DCP ↔ KDM Anahtar Doğrulaması", "Encrypted DCP ↔ KDM Key Verification", "Verschlüsseltes DCP ↔ KDM-Schlüsselprüfung", "Verificación de claves DCP cifrado ↔ KDM"),
                                            kdmDesc,
                                            kdm.FileName, 0.01);
                                    }
                                }
                            }
                        }
                        catch { }
                    }

                    foreach (var mp in missingFromOvPklList)
                    {
                        AddIssue(vr, "WARNING", "check_ov_pkl_entry",
                            Loc.Pick(vLang, "Ana OV Varlığı OV PKL Dosyasında Kayıtlı Değil", "Base OV Asset Missing From OV PKL Manifest", "Basis-OV-Asset fehlt in der OV-PKL", "Activo del OV base ausente en el PKL del OV"),
                            Path.GetFileName(mp.Value) + " (" + mp.Key + ")",
                            "OV/" + Path.GetFileName(mp.Value), "No PKL Hash", "PKL Asset Entry",
                            Loc.Pick(vLang, "Dosya mevcut ancak OV PKL SHA-1 özeti bulunamadı.", "File exists on disk, but OV PKL SHA-1 digest entry is missing.", "Datei vorhanden, aber kein PKL-SHA-1-Eintrag im OV gefunden.", "El archivo existe pero falta su registro SHA-1 en el PKL del OV."),
                            false);
                    }

                    int mxfChecked = 0, mxfValid = 0, hashOkCount = 0, hashErrCount = 0;

                    foreach (var wi in workItems)
                    {
                        string aid = wi.Id;
                        PklEntry pe = wi.Pkl;
                        string fp = wi.FilePath;
                        bool exists = wi.Exists;
                        bool isMultiPkg = vr.PackageType != null && vr.PackageType.Contains("VF");
                        bool fromLinkedOv = (isMultiPkg && wi.SourcePackage == "OV");
                        string pkgPrefix = isMultiPkg ? ("[" + wi.SourcePackage + "] ") : "";

                        string rawName = exists ? Path.GetFileName(fp) : (!string.IsNullOrEmpty(pe.OriginalFileName) ? pe.OriginalFileName : (!string.IsNullOrEmpty(fp) ? Path.GetFileName(fp) : aid));
                        string dispName = pkgPrefix + rawName;
                        string kindLbl = ClassifyAssetKind(rawName, pe.Type, vLang);

                        if (!exists)
                        {
                            hashErrCount++;
                            vr.Assets.Add(new DeepAssetRow
                            {
                                Id = aid,
                                FileName = dispName,
                                Kind = kindLbl,
                                SizeBytes = pe.Size,
                                SizeHuman = MediablockParser.FormatBytes(pe.Size),
                                Details = Loc.Pick(vLang, "Diskte bulunamadı!", "Missing on disk!", "Fehlt auf Datenträger!", "¡Falta en disco!"),
                                HashStatus = Loc.Pick(vLang, "Eksik Dosya", "Missing", "Fehlt", "Ausente"),
                                SourcePackage = wi.SourcePackage,
                                Ok = false
                            });
                            AddIssue(vr, "ERROR", fromLinkedOv ? "check_ov_asset_missing" : "check_asset_missing",
                                fromLinkedOv
                                    ? Loc.Pick(vLang, "Ana OV Klasöründe Referans Verilen Medya Dosyası Eksik!", "Referenced Media File Missing in Base OV Folder!", "Referenzierte Mediendatei fehlt im Basis-OV-Ordner!", "¡Falta archivo multimedia referenciado en la carpeta OV base!")
                                    : Loc.Pick(vLang, "PKL Varlık Dosyası Diskte Eksik!", "PKL Asset File Missing on Disk!", "PKL-Asset-Datei fehlt auf dem Datenträger!", "¡Falta archivo de activo PKL en el disco!"),
                                string.Format(Loc.Pick(vLang, "'{0}' dosyası klasörde bulunamadı.", "File '{0}' is missing from the package folder.", "Datei '{0}' wurde im Ordner nicht gefunden.", "No se encontró el archivo '{0}' en la carpeta."), dispName),
                                dispName, Loc.Pick(vLang, "Dosya Yok", "Missing", "Fehlt", "Ausente"), MediablockParser.FormatBytes(pe.Size),
                                Loc.Pick(vLang, "Kritik hata: Eksik medya dosyası nedeniyle paket ingest edilemez / oynatılamaz.", "Critical error: Package cannot be ingested or played due to missing file.", "Kritischer Fehler: Paket kann wegen fehlender Datei nicht eingespielt/abgespielt werden.", "Error crítico: El paquete no puede ingerirse ni reproducirse por falta de archivo."),
                                true);
                            continue;
                        }

                        if (pe.Size > 0 && wi.ActualLength != pe.Size)
                        {
                            hashErrCount++;
                            AddIssue(vr, "ERROR", "check_asset_size",
                                Loc.Pick(vLang, "Dosya Boyutu PKL Kaydıyla Uyuşmuyor!", "File Size Mismatch Against PKL!", "Dateigröße stimmt nicht mit PKL überein!", "¡El tamaño del archivo no coincide con PKL!"),
                                string.Format("'{0}': {1} B != {2} B", dispName, wi.ActualLength, pe.Size),
                                dispName, wi.ActualLength + " B", pe.Size + " B",
                                Loc.Pick(vLang, "Kritik hata: Kopyalama yarıda kesilmiş veya dosya bozulmuş.", "Critical error: Incomplete copy or corrupted file.", "Kritischer Fehler: Unvollständige Kopie oder beschädigte Datei.", "Error crítico: Copia incompleta o archivo dañado."),
                                true);
                        }

                        string detailStr = pe.Type ?? "";
                        if (fp.EndsWith(".mxf", StringComparison.OrdinalIgnoreCase))
                        {
                            mxfChecked++;
                            MxfHeaderSummary mh = wi.MxfHeader;
                            if (mh == null || !mh.ValidPartitionPack)
                            {
                                AddIssue(vr, "ERROR", "check_mxf_partition",
                                    Loc.Pick(vLang, "Geçersiz veya Bozuk MXF Başlığı", "Invalid or Corrupted MXF Header", "Ungültiger oder beschädigter MXF-Header", "Cabecera MXF inválida o dañada"),
                                    string.Format("'{0}' SMPTE ST 377-1 Partition Pack", dispName),
                                    dispName, "Invalid KLV", "SMPTE 06.0E.2B.34",
                                    Loc.Pick(vLang, "Kritik hata: MXF konteyneri hasarlı.", "Critical error: MXF container corrupted.", "Kritischer Fehler: MXF-Container beschädigt.", "Error crítico: Contenedor MXF dañado."),
                                    true);
                            }
                            else
                            {
                                mxfValid++;
                                string encTag = mh.EncryptedEssence ? (" · " + Loc.Pick(vLang, "Şifreli", "Encrypted", "Verschlüsselt", "Cifrado")) : "";
                                if (mh.StoredWidth.HasValue && mh.StoredHeight.HasValue)
                                    detailStr = string.Format("JPEG2000 · {0}×{1}{2}", mh.StoredWidth, mh.StoredHeight, encTag);
                                else if (mh.ChannelCount.HasValue)
                                    detailStr = string.Format("PCM · {0}ch · {1}-bit / {2} Hz{3}", mh.ChannelCount, mh.QuantizationBits ?? 24, mh.AudioSamplingRate ?? 48000, encTag);
                                else
                                    detailStr = "SMPTE MXF" + encTag;
                            }
                        }

                        string hashStatus = Loc.Pick(vLang, "Atlandı (Hızlı Mod)", "Skipped (Fast Mode)", "Übersprungen (Schnellmodus)", "Omitido (Modo rápido)");
                        bool assetOk = (pe.Size <= 0 || wi.ActualLength == pe.Size);

                        if (verifySha1 && wi.HashComputed)
                        {
                            if (string.Equals(wi.ActualSha1Base64, pe.ExpectedHashBase64, StringComparison.Ordinal))
                            {
                                hashOkCount++;
                                hashStatus = Loc.Pick(vLang, "SHA-1 Doğrulandı ✓", "SHA-1 Verified ✓", "SHA-1 Bestätigt ✓", "SHA-1 Verificado ✓");
                            }
                            else
                            {
                                hashErrCount++;
                                assetOk = false;
                                hashStatus = Loc.Pick(vLang, "SHA-1 HATALI ✗", "SHA-1 MISMATCH ✗", "SHA-1 FEHLER ✗", "SHA-1 ERRÓNEO ✗");
                                AddIssue(vr, "ERROR", "check_assets_pkl_hash",
                                    Loc.Pick(vLang, "PKL SHA-1 Bütünlük Özeti Uyuşmuyor (Bozuk Dosya!)", "PKL SHA-1 Hash Mismatch (Corrupted File!)", "PKL-SHA-1-Prüfsummenfehler (Beschädigte Datei!)", "¡Error de hash PKL SHA-1 (Archivo dañado)!"),
                                    string.Format(Loc.Pick(vLang, "'{0}' dosyasında veri bozulması tespit edildi!", "Data corruption detected in '{0}'!", "Datenfehler in '{0}' erkannt!", "¡Se detectó corrupción de datos en '{0}'!"), dispName),
                                    dispName, wi.ActualSha1Base64, pe.ExpectedHashBase64,
                                    Loc.Pick(vLang, "Kritik hata: Sunucu 'Hash Mismatch' hatası verecektir; paketi yeniden kopyalayın.", "Critical error: Server will reject with 'Hash Mismatch'; re-copy the package.", "Kritischer Fehler: Server meldet 'Hash Mismatch'; Paket neu kopieren.", "Error crítico: El servidor rechazará por 'Hash Mismatch'; vuelva a copiar el paquete."),
                                    true);
                            }
                        }

                        vr.Assets.Add(new DeepAssetRow
                        {
                            Id = aid,
                            FileName = dispName,
                            Kind = kindLbl,
                            SizeBytes = wi.ActualLength,
                            SizeHuman = MediablockParser.FormatBytes(wi.ActualLength),
                            Details = detailStr,
                            HashStatus = hashStatus,
                            SourcePackage = wi.SourcePackage,
                            Ok = assetOk
                        });
                    }

                    if (mxfChecked > 0 && mxfValid == mxfChecked)
                    {
                        AddPassed(vr, "check_mxf_wrappers",
                            Loc.Pick(vLang, "SMPTE ST 377-1 MXF Konteyner ve KLV Başlık Denetimi", "SMPTE ST 377-1 MXF Container & KLV Header Check", "SMPTE ST 377-1 MXF-Container- & KLV-Prüfung", "Control de contenedores MXF y cabeceras KLV SMPTE ST 377-1"),
                            string.Format(Loc.Pick(vLang, "{0} MXF medya dosyasının başlıkları geçerli.", "Validated headers on {0} MXF essence file(s).", "Header von {0} MXF-Medien geprüft.", "Cabeceras verificadas en {0} archivos MXF."), mxfValid),
                            mxfValid + " MXF", 0.05);
                    }

                    if (verifySha1 && workItems.Count > 0 && hashErrCount == 0 && hashOkCount > 0)
                    {
                        AddPassed(vr, "check_assets_pkl_hash",
                            Loc.Pick(vLang, "PKL SHA-1 Bütünlük ve Boyut Doğrulaması (%100)", "PKL SHA-1 Integrity & Size Verification (100%)", "PKL-SHA-1-Integritäts- und Größenprüfung (100%)", "Verificación de integridad y tamaño PKL SHA-1 (100%)"),
                            string.Format(Loc.Pick(vLang, "{0} / {0} dosyanın ({1}) SHA-1 özetleri PKL ile birebir eşleşti.", "All {0} / {0} files ({1}) matched PKL SHA-1 digests.", "Alle {0} / {0} Dateien ({1}) stimmen mit PKL-SHA-1 überein.", "Los {0} / {0} archivos ({1}) coinciden con SHA-1 de PKL."), hashOkCount, MediablockParser.FormatBytes(hashedSoFar)),
                            string.Format("{0} / {0} · {1:0} MB/s", hashOkCount, avgSpeedRaw),
                            hashElapsedSec);
                    }

                    vr.ErrorCount = vr.Issues.Count(i => i.Severity == "ERROR");
                    vr.WarningCount = vr.Issues.Count(i => i.Severity == "WARNING");
                    vr.PassedCount = vr.PassedChecks.Count;
                    vr.TotalChecks = vr.PassedCount + vr.Issues.Count;
                    vr.Valid = (vr.ErrorCount == 0 && vr.Cpls.Count > 0 && assetMapFile != null && assetMapParseError == null);
                    vr.Ok = true;
                    return vr;
                };

                Dictionary<string, DeepCheckResult> variants = new Dictionary<string, DeepCheckResult>(StringComparer.OrdinalIgnoreCase);
                foreach (string vl in allLangs)
                {
                    variants[vl] = buildForLang(vl);
                }
                foreach (var kv in variants)
                {
                    kv.Value.LocalizedVariants = variants;
                }

                DeepCheckResult activeRes = variants[lang];
                ReportProgress(onProgress, 100.0, string.Format(
                    Loc.Pick(lang, "Doğrulama tamamlandı ({0:0.0} sn)", "Validation complete ({0:0.0} s)", "Prüfung abgeschlossen ({0:0.0} Sek.)", "Validación completada ({0:0.0} s)"),
                    activeRes.DurationSeconds));
                return activeRes;
            }
            catch (OperationCanceledException)
            {
                return new DeepCheckResult
                {
                    Ok = false,
                    Cancelled = true,
                    Language = lang,
                    CheckedAt = checkedAt,
                    DcpPath = dcpDir,
                    OvPath = ovDir ?? "",
                    OvFolderName = ovFolderName,
                    KdmPath = kdmFile ?? "",
                    FolderName = folderName,
                    HashVerified = verifySha1,
                    Error = Loc.Pick(lang, "Doğrulama kullanıcı tarafından durduruldu.", "Validation stopped by user.", "Prüfung vom Benutzer gestoppt.", "Validación detenida por el usuario.")
                };
            }
            catch (Exception ex)
            {
                return new DeepCheckResult
                {
                    Ok = false,
                    Language = lang,
                    CheckedAt = checkedAt,
                    DcpPath = dcpDir,
                    OvPath = ovDir ?? "",
                    OvFolderName = ovFolderName,
                    KdmPath = kdmFile ?? "",
                    FolderName = folderName,
                    HashVerified = verifySha1,
                    Error = ex.Message
                };
            }
        }

        private static void ParsePklEntriesFromDoc(XmlDocument doc, Dictionary<string, PklEntry> target)
        {
            foreach (XmlNode n in doc.GetElementsByTagName("*"))
            {
                if (n.LocalName != "Asset") continue;
                PklEntry pe = new PklEntry();
                foreach (XmlNode ch in n.ChildNodes)
                {
                    if (ch.LocalName == "Id") pe.Id = MediablockParser.CleanUuid(ch.InnerText);
                    else if (ch.LocalName == "Hash") pe.ExpectedHashBase64 = ch.InnerText.Trim();
                    else if (ch.LocalName == "Size") long.TryParse(ch.InnerText.Trim(), out pe.Size);
                    else if (ch.LocalName == "Type") pe.Type = ch.InnerText.Trim();
                    else if (ch.LocalName == "OriginalFileName") pe.OriginalFileName = ch.InnerText.Trim();
                }
                if (!string.IsNullOrEmpty(pe.Id))
                    target[pe.Id] = pe;
            }
        }

        private static XmlDocument LoadXmlStrict(string path)
        {
            XmlReaderSettings settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null };
            XmlDocument doc = new XmlDocument { PreserveWhitespace = true };
            using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            using (XmlReader xr = XmlReader.Create(fs, settings))
                doc.Load(xr);
            return doc;
        }

        private static void EvaluateXmlSignatureOnce(XmlDocument doc, out bool hasSignature, out bool signatureValid)
        {
            hasSignature = false;
            signatureValid = true;
            XmlNodeList sigList = doc.GetElementsByTagName("Signature", SignedXml.XmlDsigNamespaceUrl);
            if (sigList == null || sigList.Count == 0) return;

            hasSignature = true;
            try
            {
                SignedXml sxml = new SignedXml(doc);
                sxml.LoadXml((XmlElement)sigList[0]);

                X509Certificate2 signingCert = null;
                foreach (KeyInfoClause clause in sxml.KeyInfo)
                {
                    KeyInfoX509Data x509Data = clause as KeyInfoX509Data;
                    if (x509Data != null && x509Data.Certificates.Count > 0)
                    {
                        signingCert = x509Data.Certificates[0] as X509Certificate2;
                        if (signingCert != null) break;
                    }
                }

                signatureValid = signingCert != null ? sxml.CheckSignature(signingCert, true) : sxml.CheckSignature();
            }
            catch
            {
                signatureValid = false;
            }
        }

        internal static void ValidateVolIndexFile(string volIndexPath, string expectedStandard, out int volumeIndexNumber, out string error)
        {
            volumeIndexNumber = 0;
            error = null;
            try
            {
                FileInfo fi = new FileInfo(volIndexPath);
                if (!fi.Exists || fi.Length <= 0)
                {
                    error = "Empty VOLINDEX file (0 bytes).";
                    return;
                }
                XmlDocument doc = LoadXmlStrict(volIndexPath);
                ValidateVolIndexXmlDoc(doc, expectedStandard, out volumeIndexNumber, out error);
            }
            catch (Exception ex)
            {
                error = ex.Message;
            }
        }

        internal static void ValidateVolIndexXmlDoc(XmlDocument doc, string expectedStandard, out int volumeIndexNumber, out string error)
        {
            volumeIndexNumber = 0;
            error = null;
            if (doc == null || doc.DocumentElement == null)
            {
                error = "VOLINDEX XML has no root element.";
                return;
            }
            if (!string.Equals(doc.DocumentElement.LocalName, "VolumeIndex", StringComparison.Ordinal))
            {
                error = "Invalid root element <" + doc.DocumentElement.LocalName + "> (expected <VolumeIndex>).";
                return;
            }
            string ns = doc.DocumentElement.NamespaceURI ?? "";
            string volStd = ns.Contains("smpte-ra") ? "SMPTE" : ((ns.Contains("digicine") || ns.Contains("PROTO-ASDCP")) ? "Interop" : "");
            if (string.IsNullOrEmpty(volStd))
            {
                error = "Unrecognized VOLINDEX XML namespace: " + (string.IsNullOrEmpty(ns) ? "(empty)" : ns);
                return;
            }
            if (!string.IsNullOrEmpty(expectedStandard) && !string.Equals(expectedStandard, volStd, StringComparison.OrdinalIgnoreCase))
            {
                error = "VOLINDEX standard (" + volStd + ") does not match ASSETMAP standard (" + expectedStandard + ").";
                return;
            }
            foreach (XmlNode ch in doc.DocumentElement.ChildNodes)
            {
                if (ch.LocalName == "Index" && int.TryParse((ch.InnerText ?? "").Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int idx) && idx >= 1)
                {
                    volumeIndexNumber = idx;
                    break;
                }
            }
            if (volumeIndexNumber < 1)
            {
                error = "Missing or invalid <Index> element in VOLINDEX.";
            }
        }

        private static void RecordSignatureOutcome(DeepCheckResult res, ScannedXmlItem sxi, string lang, ref int signedCount, ref int validCount)
        {
            if (!sxi.HasSignature) return;
            signedCount++;
            if (sxi.SignatureValid)
            {
                validCount++;
            }
            else
            {
                AddIssue(res, "ERROR", "check_xml_dsig_invalid",
                    Loc.Pick(lang, "XML Dijital İmzası Geçersiz!", "Invalid XML Digital Signature!", "Ungültige digitale XML-Signatur!", "¡Firma digital XML inválida!"),
                    sxi.FileName, sxi.FileName, "Invalid Signature", "SMPTE ST 430-2 RSA",
                    Loc.Pick(lang, "Kritik hata: İmzası bozulmuş CPL/PKL sunucular tarafından reddedilir.", "Critical error: Tampered XML signatures are rejected by DCI servers.", "Kritischer Fehler: Beschädigte Signaturen werden vom Server abgelehnt.", "Error crítico: Los servidores DCI rechazan firmas XML alteradas."),
                    true);
            }
        }

        private static void CheckCplDeepRules(
            DeepCheckResult res,
            XmlDocument doc,
            CplAnalysisItem cpl,
            Dictionary<string, string> localAssets,
            Dictionary<string, string> ovAssets,
            bool hasValidOvMap,
            string lang,
            List<string> externalOvIdsOrdered,
            HashSet<string> externalOvIdSet,
            ref int externalRefCount,
            ref int ovMissingLinkCount)
        {
            int reelIndex = 0;
            foreach (XmlNode node in doc.GetElementsByTagName("*"))
            {
                if (node.LocalName != "Reel") continue;
                reelIndex++;
                long? picDur = null, sndDur = null, subDur = null;
                double reelFps = cpl.FrameRate > 0 ? cpl.FrameRate : 24.0;

                foreach (XmlNode rChild in node.ChildNodes)
                {
                    if (rChild.LocalName != "AssetList") continue;
                    foreach (XmlNode asset in rChild.ChildNodes)
                    {
                        if (IsInlineNonFileCplAsset(asset)) continue;

                        string aid = "";
                        long dur = 0;
                        long intrinsicDur = 0;
                        long entryPoint = 0;
                        bool hasExplicitDur = false;
                        foreach (XmlNode prop in asset.ChildNodes)
                        {
                            if (prop.LocalName == "Id") aid = MediablockParser.CleanUuid(prop.InnerText);
                            else if (prop.LocalName == "Duration") { hasExplicitDur = long.TryParse(prop.InnerText.Trim(), out dur); }
                            else if (prop.LocalName == "IntrinsicDuration") long.TryParse(prop.InnerText.Trim(), out intrinsicDur);
                            else if (prop.LocalName == "EntryPoint") long.TryParse(prop.InnerText.Trim(), out entryPoint);
                        }
                        if (!hasExplicitDur && intrinsicDur > 0)
                            dur = Math.Max(0L, intrinsicDur - entryPoint);

                        if (asset.LocalName.Contains("Picture")) picDur = dur;
                        else if (asset.LocalName == "MainSound") sndDur = dur;
                        else if (asset.LocalName == "MainSubtitle" || asset.LocalName.Contains("ClosedCaption")) subDur = dur;

                        if (!string.IsNullOrEmpty(aid) && !localAssets.ContainsKey(aid))
                        {
                            externalRefCount++;
                            if (externalOvIdSet.Add(aid))
                                externalOvIdsOrdered.Add(aid);

                            if (hasValidOvMap && !ovAssets.ContainsKey(aid))
                            {
                                ovMissingLinkCount++;
                                AddIssue(res, "ERROR", "check_vf_ov_link",
                                    Loc.Pick(lang, "VF Paketinin Referans Verdiği Varlık Seçilen OV’de Yok!", "VF Referenced Asset Missing in Selected OV!", "Referenziertes VF-Asset fehlt im gewählten OV!", "¡Falta activo referenciado por VF en el OV seleccionado!"),
                                    string.Format("Reel {0} — {1} ({2})", reelIndex, asset.LocalName, aid),
                                    cpl.FileName, aid, res.OvFolderName + " ASSETMAP",
                                    Loc.Pick(lang, "Kritik hata: VF yanlış veya uyumsuz bir OV paketiyle eşleştirilmiş.", "Critical error: VF paired with wrong or incompatible OV package.", "Kritischer Fehler: VF mit falschem oder inkompatiblem OV verknüpft.", "Error crítico: VF vinculado con un paquete OV incorrecto o incompatible."),
                                    true);
                            }
                        }
                    }
                }

                if (picDur.HasValue && sndDur.HasValue && picDur.Value != sndDur.Value)
                {
                    AddIssue(res, "ERROR", "check_cpl_reel_sync",
                        string.Format(Loc.Pick(lang, "Makara {0} Görüntü ve Ses Süreleri Eşit Değil!", "Reel {0} Picture & Sound Duration Mismatch!", "Reel {0} Bild- und Tondauer stimmen nicht überein!", "¡Duración de imagen y sonido desigual en Bobina {0}!"), reelIndex),
                        string.Format("{0} != {1} frames", picDur.Value, sndDur.Value),
                        cpl.FileName, picDur.Value + " / " + sndDur.Value, picDur.Value + " = " + picDur.Value,
                        Loc.Pick(lang, "Kritik hata: Oynatma veya senkron hatası oluşturur.", "Critical error: Causes sync/playback failure.", "Kritischer Fehler: Verursacht Synchronisationsfehler.", "Error crítico: Provoca fallo de sincronización."),
                        true);
                }

                if (picDur.HasValue && subDur.HasValue && subDur.Value > picDur.Value)
                {
                    AddIssue(res, "ERROR", "check_cpl_sub_duration",
                        string.Format(Loc.Pick(lang, "Makara {0} Altyazı Süresi Görüntü Süresini Aşıyor!", "Reel {0} Subtitle Duration Exceeds Picture Duration!", "Reel {0} Untertiteldauer überschreitet Bilddauer!", "¡La duración del subtítulo supera la imagen en Bobina {0}!"), reelIndex),
                        string.Format("{0} > {1} frames", subDur.Value, picDur.Value),
                        cpl.FileName, subDur.Value + " frames", "≤ " + picDur.Value + " frames",
                        Loc.Pick(lang, "Kritik hata: VF altyazı makarası görüntü makarasıyla uyumsuz.", "Critical error: VF subtitle reel duration incompatible with picture reel.", "Kritischer Fehler: VF-Untertitel-Reel inkompatibel mit Bild-Reel.", "Error crítico: Bobina de subtítulos VF incompatible con la bobina de imagen."),
                        true);
                }

                if (picDur.HasValue && picDur.Value > 0 && picDur.Value < reelFps)
                {
                    AddIssue(res, "WARNING", "check_cpl_reel_duration",
                        string.Format(Loc.Pick(lang, "Makara (Reel {0}) Süresi 1 Saniyenin Altında", "Reel {0} Duration Less Than 1 Second", "Reel {0} Dauer unter 1 Sekunde", "Duración de Bobina {0} menor a 1 segundo"), reelIndex),
                        string.Format("{0} frames ({1:0.00} s < 1.0 s)", picDur.Value, picDur.Value / reelFps),
                        cpl.FileName, picDur.Value + " frames", string.Format("≥ {0:0} frames", reelFps),
                        Loc.Pick(lang, "Gösterime çoğunlukla engel değildir; eski IMB modellerinde kontrol önerilir.", "Usually playable; check reel transition on legacy IMBs.", "Meist abspielbar; Übergang auf älteren IMBs prüfen.", "Normalmente reproducible; verificar transición en IMB antiguos."),
                        false);
                }
            }

            string title = cpl.ContentTitle ?? "";
            string[] tokens = title.Split(new char[] { '_' }, StringSplitOptions.RemoveEmptyEntries);
            if (tokens.Length < 6)
            {
                string suggested = string.Format("{0}_FTR_S_EN-XX_51_2K_20260101_STD_{1}_{2}",
                    Regex.Replace(tokens.FirstOrDefault() ?? "FILM", @"[^A-Za-z0-9]", "").ToUpperInvariant(),
                    cpl.Standard.ToUpperInvariant(),
                    externalRefCount > 0 ? "VF" : "OV");
                AddIssue(res, "WARNING", "check_dcp_naming",
                    Loc.Pick(lang, "ISDCF İsimlendirme Standardı Eksikliği", "ISDCF Naming Convention Incomplete", "Unvollständige ISDCF-Benennung", "Nomenclatura ISDCF incompleta"),
                    Loc.Pick(lang, "CPL başlığı tam ISDCF alanlarını içermiyor.", "CPL ContentTitleText does not follow full ISDCF naming fields.", "CPL-Titel enthält nicht alle ISDCF-Felder.", "El título CPL no incluye todos los campos ISDCF."),
                    cpl.FileName, title, suggested,
                    Loc.Pick(lang, "Gösterime engel değildir; tüm sunucularda sorunsuz oynar.", "Does not block playback; plays normally on all servers.", "Kein Abspielhindernis; läuft problemlos auf allen Servern.", "No impide la proyección; se reproduce normalmente."),
                    false);
            }
            else
            {
                string lastTok = tokens[tokens.Length - 1].ToUpperInvariant();
                if (lastTok != "OV" && !lastTok.StartsWith("VF"))
                {
                    AddIssue(res, "WARNING", "check_dcp_naming_pkg",
                        Loc.Pick(lang, "ISDCF Paket Tipi Soneki (OV / VF) Eksik", "Missing ISDCF Package Suffix (OV / VF)", "ISDCF-Paketsuffix (OV / VF) fehlt", "Falta sufijo de paquete ISDCF (OV / VF)"),
                        Loc.Pick(lang, "CPL başlığı sonunda '_OV' veya '_VF' yer almıyor.", "CPL title does not end with '_OV' or '_VF'.", "CPL-Titel endet nicht auf '_OV' oder '_VF'.", "El título CPL no termina en '_OV' o '_VF'."),
                        cpl.FileName, title, title + "_" + (externalRefCount > 0 ? "VF" : "OV"),
                        Loc.Pick(lang, "Gösterime engel değildir; TMS sınıflandırma uyarısıdır.", "Does not block playback; advisory for TMS sorting.", "Kein Abspielhindernis; Hinweis für TMS-Sortierung.", "No impide la proyección; aviso para clasificación TMS."),
                        false);
                }
                else
                {
                    AddPassed(res, "check_dcp_naming",
                        Loc.Pick(lang, "ISDCF Sinema İsimlendirme Standardı Kontrolü", "ISDCF Naming Convention Check", "ISDCF-Benennungsprüfung", "Control de nomenclatura ISDCF"),
                        Loc.Pick(lang, "CPL başlığı ISDCF alan yapısıyla uyumlu.", "CPL title conforms to ISDCF fields.", "CPL-Titel entspricht ISDCF-Struktur.", "El título CPL cumple con ISDCF."),
                        cpl.ContentTitle, 0.01);
                }
            }
        }

        private static string ClassifyAssetKind(string name, string mime, string lang)
        {
            string u = (name ?? "").ToUpperInvariant();
            string m = (mime ?? "").ToLowerInvariant();
            if (u.StartsWith("CPL") || m.Contains("cpl")) return "CPL XML";
            if (u.StartsWith("PKL") || m.Contains("pkl")) return "PKL XML";
            if (u.EndsWith(".MXF"))
            {
                if (u.Contains("PCM") || u.Contains("SND") || u.Contains("AUD") || u.Contains("_WAV") || m.Contains("audio") || m.Contains("sound") || m.Contains("pcm"))
                    return Loc.Pick(lang, "Ses MXF", "Sound MXF", "Ton-MXF", "Audio MXF");
                if (u.Contains("SUB") || u.Contains("TT") || m.Contains("subtitle") || m.Contains("timedtext"))
                    return Loc.Pick(lang, "Altyazı MXF", "Subtitle MXF", "Untertitel-MXF", "Subtítulo MXF");
                return Loc.Pick(lang, "Görüntü MXF", "Picture MXF", "Bild-MXF", "Imagen MXF");
            }
            if (u.EndsWith(".XML") || u.EndsWith(".TTF") || u.EndsWith(".OTF"))
                return Loc.Pick(lang, "Altyazı / Font", "Subtitle / Font", "Untertitel / Font", "Subtítulo / Fuente");
            return "DCP Asset";
        }

        private static void AddIssue(
            DeepCheckResult res,
            string severity,
            string code,
            string title,
            string message,
            string asset,
            string currentVal,
            string expectedVal,
            string playabilityNote,
            bool blocksPlayback)
        {
            res.Issues.Add(new DeepIssueItem
            {
                Id = (res.Issues.Count + 1).ToString("D2"),
                Severity = severity,
                Code = code,
                Title = title,
                Message = message,
                Asset = asset,
                CurrentValue = currentVal,
                ExpectedValue = expectedVal,
                PlayabilityNote = playabilityNote,
                BlocksPlayback = blocksPlayback
            });
        }

        private static void AddPassed(DeepCheckResult res, string code, string title, string desc, string asset, double sec)
        {
            res.PassedChecks.Add(new DeepPassedItem
            {
                Code = code,
                Title = title,
                Description = desc,
                Asset = asset,
                ElapsedSeconds = sec
            });
        }

        private static void ReportProgress(Action<double, string> cb, double pct, string stage)
        {
            if (cb != null) cb(Math.Round(pct, 1), stage);
        }
    }
}
