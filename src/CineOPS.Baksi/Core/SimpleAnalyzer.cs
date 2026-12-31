using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography.X509Certificates;
using System.Security.Cryptography.Xml;
using System.Text.RegularExpressions;
using System.Xml;

namespace CineOPS.Baksi.Core
{
    public class SimpleAnalyzer
    {
        private class ZipPackageRef
        {
            public string PackageId;
            public string ZipPath;
            public string InnerPrefix;
            public string DisplayName;
        }

        private class VirtualPkgEntry
        {
            public string RelativePath;
            public string FileName;
            public string DiskPath;
            public long SizeBytes;
            public Func<byte[]> ReadBytes;
        }

        private class QuickAmAssetInfo
        {
            public string Id;
            public bool FlaggedPackingList;
            public List<KeyValuePair<string, long>> Chunks = new List<KeyValuePair<string, long>>();
        }

        private class QuickPklAssetInfo
        {
            public string Id;
            public long Size;
            public string HashBase64;
            public string OriginalFileName;
            public string SourcePklFile;
        }

        private static readonly HashSet<string> IgnoredScanDirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "$RECYCLE.BIN",
            "System Volume Information",
            ".Spotlight-V100",
            ".Trashes",
            ".fseventsd",
            "FOUND.000",
            "__MACOSX"
        };

        private readonly List<string> _loadedPaths = new List<string>();
        private readonly List<string> _loadedPackageDirs = new List<string>();
        private readonly List<ZipPackageRef> _loadedZipPackages = new List<ZipPackageRef>();
        private ScreenPemVault _vault;

        public void SetVault(ScreenPemVault vault)
        {
            _vault = vault;
        }

        public SimpleAnalysisResponse AddPaths(IEnumerable<string> rawPaths, string lang = "tr", bool forceDcpPackageMode = false)
        {
            if (rawPaths != null)
            {
                List<string> certInputs = new List<string>();
                foreach (string p in rawPaths)
                {
                    if (string.IsNullOrWhiteSpace(p)) continue;
                    if (File.Exists(p))
                    {
                        string full = Path.GetFullPath(p);
                        string ext = Path.GetExtension(full).ToLowerInvariant();
                        string fnUp = Path.GetFileName(full).ToUpperInvariant();

                        if (ext == ".zip")
                        {
                            if (!TryInspectDcpZipArchive(full, certInputs))
                            {
                                ExtractXmlFromZipToTemp(full);
                                certInputs.Add(full);
                            }
                        }
                        else if (MediablockParser.IsCertFileExtension(ext))
                        {
                            certInputs.Add(full);
                        }
                        else if (fnUp == "ASSETMAP" || fnUp == "ASSETMAP.XML" || fnUp == "VOLINDEX" || fnUp == "VOLINDEX.XML" || ext == ".mxf")
                        {
                            string parentDir = Path.GetDirectoryName(full);
                            if (!string.IsNullOrEmpty(parentDir) && Directory.Exists(parentDir) && !IsGenericUserFolder(parentDir))
                                AddUniquePackageDir(parentDir);
                            else
                                AddUniqueFile(full);
                        }
                        else if (ext == ".xml")
                        {
                            string rootTag = PeekXmlRootLocalName(full);
                            string parentDir = Path.GetDirectoryName(full);
                            if (rootTag == "DCinemaSecurityMessage")
                            {
                                AddUniqueFile(full);
                            }
                            else if (rootTag == "PackingList" || rootTag == "AssetMap" || rootTag == "VolumeIndex" || fnUp.StartsWith("PKL", StringComparison.Ordinal))
                            {
                                if (!string.IsNullOrEmpty(parentDir) && Directory.Exists(parentDir) && !IsGenericUserFolder(parentDir))
                                    AddUniquePackageDir(parentDir);
                                else
                                    AddUniqueFile(full);
                            }
                            else if (rootTag == "CompositionPlaylist" || fnUp.StartsWith("CPL", StringComparison.Ordinal))
                            {
                                if (!string.IsNullOrEmpty(parentDir) && Directory.Exists(parentDir) &&
                                    !IsGenericUserFolder(parentDir) && DirectoryHasSiblingDcpCompanion(parentDir, full))
                                {
                                    AddUniquePackageDir(parentDir);
                                }
                                else
                                {
                                    AddUniqueFile(full);
                                }
                            }
                            else
                            {
                                AddUniqueFile(full);
                            }
                        }
                        else
                        {
                            AddUniqueFile(full);
                        }
                    }
                    else if (Directory.Exists(p))
                    {
                        IngestDirectoryInput(Path.GetFullPath(p), certInputs, forceDcpPackageMode);
                    }
                }

                if (certInputs.Count > 0)
                {
                    List<MediablockParser.ExtractedCertCandidate> bestCerts = MediablockParser.CollectBestCertificates(certInputs, lang);
                    foreach (var cand in bestCerts)
                    {
                        if (!string.IsNullOrEmpty(cand.SourceDiskPath) && File.Exists(cand.SourceDiskPath))
                        {
                            AddUniqueFile(cand.SourceDiskPath);
                        }
                        else if (cand.RawBytes != null && cand.RawBytes.Length > 0)
                        {
                            string cached = WriteTempExtractedBytes(cand.FileName, cand.RawBytes);
                            if (!string.IsNullOrEmpty(cached))
                                AddUniqueFile(cached);
                        }
                    }
                }
            }
            return BuildResponse(lang);
        }

        private void IngestDirectoryInput(string rawDir, List<string> certInputs, bool forceDcp)
        {
            string normDir = NormalizeDirPath(UnwrapSingleDcpChildFolder(rawDir));
            int kdmOrZipOrCertAdded = 0;

            // Collect any KDMs, certificates, or ZIPs inside this directory tree
            try
            {
                foreach (string f in Directory.GetFiles(normDir, "*.*", SearchOption.AllDirectories))
                {
                    string ext = Path.GetExtension(f).ToLowerInvariant();
                    if (ext == ".zip")
                    {
                        if (!TryInspectDcpZipArchive(f, certInputs))
                        {
                            ExtractXmlFromZipToTemp(f);
                            certInputs.Add(f);
                        }
                        kdmOrZipOrCertAdded++;
                    }
                    else if (MediablockParser.IsCertFileExtension(ext))
                    {
                        certInputs.Add(f);
                        kdmOrZipOrCertAdded++;
                    }
                    else if (ext == ".xml" && string.Equals(PeekXmlRootLocalName(f), "DCinemaSecurityMessage", StringComparison.Ordinal))
                    {
                        AddUniqueFile(Path.GetFullPath(f));
                        kdmOrZipOrCertAdded++;
                    }
                }
            }
            catch { }

            if (DirectoryHasDcpIndicators(normDir, SearchOption.TopDirectoryOnly))
            {
                AddUniquePackageDir(normDir);
                return;
            }

            List<string> childDcps = FindChildDcpDirectories(normDir, 2);
            if (childDcps.Count > 0)
            {
                foreach (string cd in childDcps)
                    AddUniquePackageDir(cd);
                return;
            }

            if (forceDcp || kdmOrZipOrCertAdded == 0)
            {
                AddUniquePackageDir(normDir);
            }
        }

        private static string NormalizeDirPath(string dir)
        {
            if (string.IsNullOrWhiteSpace(dir)) return "";
            string full = Path.GetFullPath(dir);
            string root = Path.GetPathRoot(full);
            if (!string.IsNullOrEmpty(root) && string.Equals(full, root, StringComparison.OrdinalIgnoreCase))
                return full;
            return full.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        }

        private static string UnwrapSingleDcpChildFolder(string dir)
        {
            if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir)) return dir;
            if (DirectoryHasDcpIndicators(dir, SearchOption.TopDirectoryOnly)) return dir;
            try
            {
                string[] topFiles = Directory.GetFiles(dir, "*.*", SearchOption.TopDirectoryOnly);
                if (topFiles.Length == 0)
                {
                    string[] subDirs = Directory.GetDirectories(dir)
                        .Where(d =>
                        {
                            string nm = Path.GetFileName(d);
                            return !IgnoredScanDirs.Contains(nm) && !nm.StartsWith(".", StringComparison.Ordinal);
                        })
                        .ToArray();
                    if (subDirs.Length == 1 && DirectoryHasDcpIndicators(subDirs[0], SearchOption.TopDirectoryOnly))
                        return subDirs[0];
                }
            }
            catch { }
            return dir;
        }

        private static List<string> FindChildDcpDirectories(string rootDir, int maxDepth)
        {
            List<string> hits = new List<string>();
            if (maxDepth <= 0 || string.IsNullOrWhiteSpace(rootDir) || !Directory.Exists(rootDir))
                return hits;
            try
            {
                foreach (string sub in Directory.GetDirectories(rootDir))
                {
                    string nm = Path.GetFileName(sub);
                    if (IgnoredScanDirs.Contains(nm) || nm.StartsWith(".", StringComparison.Ordinal))
                        continue;
                    string unwrapped = NormalizeDirPath(UnwrapSingleDcpChildFolder(sub));
                    if (DirectoryHasDcpIndicators(unwrapped, SearchOption.TopDirectoryOnly))
                    {
                        if (!hits.Any(x => string.Equals(x, unwrapped, StringComparison.OrdinalIgnoreCase)))
                            hits.Add(unwrapped);
                    }
                    else if (maxDepth > 1)
                    {
                        foreach (string deepHit in FindChildDcpDirectories(sub, maxDepth - 1))
                        {
                            if (!hits.Any(x => string.Equals(x, deepHit, StringComparison.OrdinalIgnoreCase)))
                                hits.Add(deepHit);
                        }
                    }
                }
            }
            catch { }
            return hits;
        }

        private static bool DirectoryHasDcpIndicators(string dir, SearchOption opt)
        {
            if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir)) return false;
            try
            {
                foreach (string f in Directory.GetFiles(dir, "*.*", opt))
                {
                    string fnUp = Path.GetFileName(f).ToUpperInvariant();
                    string ext = Path.GetExtension(f).ToLowerInvariant();
                    if (fnUp == "ASSETMAP" || fnUp == "ASSETMAP.XML" || fnUp == "VOLINDEX" || fnUp == "VOLINDEX.XML")
                        return true;
                    if (ext == ".mxf")
                        return true;
                    if (fnUp.StartsWith("PKL", StringComparison.Ordinal) || fnUp.StartsWith("CPL", StringComparison.Ordinal))
                    {
                        if (ext == ".xml" || string.IsNullOrEmpty(ext))
                            return true;
                    }
                    if (ext == ".xml")
                    {
                        string rootTag = PeekXmlRootLocalName(f);
                        if (rootTag == "CompositionPlaylist" || rootTag == "PackingList" || rootTag == "AssetMap" || rootTag == "VolumeIndex")
                            return true;
                    }
                }
            }
            catch { }
            return false;
        }

        private static bool DirectoryHasSiblingDcpCompanion(string dir, string selectedFile)
        {
            try
            {
                foreach (string f in Directory.GetFiles(dir, "*.*", SearchOption.TopDirectoryOnly))
                {
                    if (string.Equals(f, selectedFile, StringComparison.OrdinalIgnoreCase)) continue;
                    string fnUp = Path.GetFileName(f).ToUpperInvariant();
                    string ext = Path.GetExtension(f).ToLowerInvariant();
                    if (fnUp == "ASSETMAP" || fnUp == "ASSETMAP.XML" || fnUp == "VOLINDEX" || fnUp == "VOLINDEX.XML" || ext == ".mxf")
                        return true;
                    if (ext == ".xml")
                    {
                        string rt = PeekXmlRootLocalName(f);
                        if (rt == "PackingList" || rt == "AssetMap" || rt == "VolumeIndex")
                            return true;
                    }
                }
            }
            catch { }
            return false;
        }

        private static bool IsGenericUserFolder(string dir)
        {
            if (string.IsNullOrWhiteSpace(dir)) return true;
            string full = NormalizeDirPath(dir);
            string zipTemp = NormalizeDirPath(GetZipTempDir());
            if (full.StartsWith(zipTemp, StringComparison.OrdinalIgnoreCase))
                return true;

            string[] specialPaths = new[]
            {
                Environment.GetFolderPath(Environment.SpecialFolder.Desktop),
                Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
                Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) ?? "", "Downloads"),
                Path.GetTempPath()
            };
            foreach (string sp in specialPaths)
            {
                if (!string.IsNullOrWhiteSpace(sp) && string.Equals(full, NormalizeDirPath(sp), StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }

        private void AddUniquePackageDir(string rawDir)
        {
            string norm = NormalizeDirPath(rawDir);
            if (string.IsNullOrEmpty(norm)) return;
            if (!_loadedPackageDirs.Any(x => string.Equals(x, norm, StringComparison.OrdinalIgnoreCase)))
                _loadedPackageDirs.Add(norm);

            // Remove any non-KDM/non-PEM individual files inside this DCP folder so CPLs are never double-counted
            string prefix = norm + Path.DirectorySeparatorChar;
            string altPrefix = norm + Path.AltDirectorySeparatorChar;
            _loadedPaths.RemoveAll(p =>
            {
                if (!p.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) &&
                    !p.StartsWith(altPrefix, StringComparison.OrdinalIgnoreCase))
                    return false;
                string ext = Path.GetExtension(p).ToLowerInvariant();
                if (MediablockParser.IsCertFileExtension(ext)) return false;
                if (ext == ".xml" && string.Equals(PeekXmlRootLocalName(p), "DCinemaSecurityMessage", StringComparison.Ordinal))
                    return false;
                return true;
            });
        }

        private bool IsInsideLoadedPackageDir(string filePath)
        {
            if (string.IsNullOrWhiteSpace(filePath) || _loadedPackageDirs.Count == 0) return false;
            string full = Path.GetFullPath(filePath);
            foreach (string pkgDir in _loadedPackageDirs)
            {
                if (full.StartsWith(pkgDir + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) ||
                    full.StartsWith(pkgDir + Path.AltDirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }

        private bool TryInspectDcpZipArchive(string zipPath, List<string> certInputs)
        {
            try
            {
                string fullZip = Path.GetFullPath(zipPath);
                HashSet<string> dcpPrefixes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                bool anyDcpIndicator = false;

                using (FileStream fs = new FileStream(fullZip, FileMode.Open, FileAccess.Read, FileShare.Read))
                using (ZipArchive archive = new ZipArchive(fs, ZipArchiveMode.Read))
                {
                    foreach (ZipArchiveEntry entry in archive.Entries)
                    {
                        if (string.IsNullOrEmpty(entry.Name)) continue;
                        string normFull = entry.FullName.Replace('\\', '/').TrimStart('/');
                        if (normFull.Contains("__MACOSX/") || entry.Name.StartsWith("._", StringComparison.Ordinal))
                            continue;

                        string nameUp = entry.Name.ToUpperInvariant();
                        string ext = Path.GetExtension(entry.Name).ToLowerInvariant();
                        int slash = normFull.LastIndexOf('/');
                        string prefix = slash >= 0 ? normFull.Substring(0, slash + 1) : "";

                        if (nameUp == "ASSETMAP" || nameUp == "ASSETMAP.XML" ||
                            nameUp == "VOLINDEX" || nameUp == "VOLINDEX.XML" ||
                            ext == ".mxf")
                        {
                            anyDcpIndicator = true;
                            dcpPrefixes.Add(prefix);
                        }
                        else if (ext == ".xml" && entry.Length > 0 && entry.Length <= 15 * 1024 * 1024)
                        {
                            byte[] xmlBytes;
                            using (Stream es = entry.Open())
                            using (MemoryStream ms = new MemoryStream())
                            {
                                es.CopyTo(ms);
                                xmlBytes = ms.ToArray();
                            }
                            string rt = PeekXmlBytesRootLocalName(xmlBytes);
                            if (rt == "PackingList" || rt == "AssetMap" || rt == "VolumeIndex")
                            {
                                anyDcpIndicator = true;
                                dcpPrefixes.Add(prefix);
                            }
                            else if (rt == "DCinemaSecurityMessage")
                            {
                                string outKdm = WriteTempExtractedBytes(entry.Name, xmlBytes);
                                if (!string.IsNullOrEmpty(outKdm))
                                    AddUniqueFile(outKdm);
                            }
                        }
                        else if (MediablockParser.IsCertFileExtension(ext) && certInputs != null && !certInputs.Contains(fullZip))
                        {
                            certInputs.Add(fullZip);
                        }
                    }
                }

                if (!anyDcpIndicator)
                    return false;

                // Keep only top-most distinct DCP root prefixes inside the ZIP (so child asset subfolders don't split a single DCP)
                List<string> orderedPrefixes = dcpPrefixes.OrderBy(x => x.Length).ToList();
                List<string> effectivePrefixes = new List<string>();
                foreach (string cand in orderedPrefixes)
                {
                    if (!effectivePrefixes.Any(parent => cand.StartsWith(parent, StringComparison.OrdinalIgnoreCase) && cand.Length > parent.Length))
                        effectivePrefixes.Add(cand);
                }
                if (effectivePrefixes.Count == 0) effectivePrefixes.Add("");

                foreach (string pref in effectivePrefixes)
                {
                    string pkgId = string.IsNullOrEmpty(pref) ? ("zip://" + fullZip) : ("zip://" + fullZip + "#" + pref.TrimEnd('/'));
                    string folderLabel = string.IsNullOrEmpty(pref)
                        ? Path.GetFileName(fullZip)
                        : (Path.GetFileName(fullZip) + " / " + pref.TrimEnd('/'));
                    if (!_loadedZipPackages.Any(z => string.Equals(z.PackageId, pkgId, StringComparison.OrdinalIgnoreCase)))
                    {
                        _loadedZipPackages.Add(new ZipPackageRef
                        {
                            PackageId = pkgId,
                            ZipPath = fullZip,
                            InnerPrefix = pref,
                            DisplayName = folderLabel
                        });
                    }
                }
                return true;
            }
            catch
            {
                return false;
            }
        }

        private static string GetZipTempDir()
        {
            string dir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "CINEOPS", "BAKSI", "ZipTemp");
            Directory.CreateDirectory(dir);
            return dir;
        }

        private static string WriteTempExtractedBytes(string entryName, byte[] bytes)
        {
            try
            {
                string safeName = Path.GetFileName(string.IsNullOrWhiteSpace(entryName) ? "Certificate.pem" : entryName);
                string subDir = Path.Combine(GetZipTempDir(), Guid.NewGuid().ToString("N").Substring(0, 8));
                Directory.CreateDirectory(subDir);
                string outPath = Path.Combine(subDir, safeName);
                File.WriteAllBytes(outPath, bytes);
                return outPath;
            }
            catch
            {
                return null;
            }
        }

        private void ExtractXmlFromZipToTemp(string zipPath)
        {
            try
            {
                using (FileStream fs = new FileStream(zipPath, FileMode.Open, FileAccess.Read, FileShare.Read))
                using (ZipArchive archive = new ZipArchive(fs, ZipArchiveMode.Read))
                {
                    foreach (ZipArchiveEntry entry in archive.Entries)
                    {
                        if (string.IsNullOrEmpty(entry.Name)) continue;
                        if (entry.FullName.Contains("__MACOSX") || entry.Name.StartsWith("._")) continue;
                        string ext = Path.GetExtension(entry.Name).ToLowerInvariant();
                        string nameUp = entry.Name.ToUpperInvariant();
                        if (ext == ".xml" && !nameUp.StartsWith("PKL") && !nameUp.StartsWith("ASSETMAP") && !nameUp.StartsWith("VOLINDEX") &&
                            entry.Length > 0 && entry.Length <= 15 * 1024 * 1024)
                        {
                            using (Stream es = entry.Open())
                            using (MemoryStream ms = new MemoryStream())
                            {
                                es.CopyTo(ms);
                                byte[] xmlBytes = ms.ToArray();
                                if (IsCplOrKdmXmlBytes(xmlBytes))
                                {
                                    string outPath = WriteTempExtractedBytes(entry.Name, xmlBytes);
                                    if (!string.IsNullOrEmpty(outPath))
                                        AddUniqueFile(outPath);
                                }
                            }
                        }
                    }
                }
            }
            catch { }
        }

        public SimpleAnalysisResponse RemoveFile(string filePath, string lang = "tr")
        {
            if (!string.IsNullOrEmpty(filePath))
            {
                _loadedPaths.RemoveAll(p => string.Equals(p, filePath, StringComparison.OrdinalIgnoreCase));
                _loadedZipPackages.RemoveAll(z =>
                    string.Equals(z.PackageId, filePath, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(z.ZipPath, filePath, StringComparison.OrdinalIgnoreCase));

                string norm = "";
                try
                {
                    if (!filePath.StartsWith("zip://", StringComparison.OrdinalIgnoreCase))
                        norm = NormalizeDirPath(filePath);
                }
                catch { }

                if (!string.IsNullOrEmpty(norm))
                {
                    _loadedPackageDirs.RemoveAll(d => string.Equals(d, norm, StringComparison.OrdinalIgnoreCase));
                    _loadedPaths.RemoveAll(p =>
                        p.StartsWith(norm + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) ||
                        p.StartsWith(norm + Path.AltDirectorySeparatorChar, StringComparison.OrdinalIgnoreCase));
                }
            }
            return BuildResponse(lang);
        }

        public SimpleAnalysisResponse Clear(string lang = "tr")
        {
            _loadedPaths.Clear();
            _loadedPackageDirs.Clear();
            _loadedZipPackages.Clear();
            try
            {
                string tempDir = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "CINEOPS", "BAKSI", "ZipTemp");
                if (Directory.Exists(tempDir))
                    Directory.Delete(tempDir, true);
            }
            catch { }
            return BuildResponse(lang);
        }

        public SimpleAnalysisResponse GetCurrent(string lang = "tr")
        {
            return BuildResponse(lang);
        }

        private static string PeekXmlRootLocalName(string filePath)
        {
            try
            {
                FileInfo fi = new FileInfo(filePath);
                if (!fi.Exists || fi.Length <= 0 || fi.Length > 25 * 1024 * 1024) return "";
                XmlReaderSettings s = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null };
                using (FileStream fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                using (XmlReader xr = XmlReader.Create(fs, s))
                {
                    while (xr.Read())
                    {
                        if (xr.NodeType == XmlNodeType.Element)
                            return xr.LocalName ?? "";
                    }
                }
            }
            catch { }
            return "";
        }

        private static string PeekXmlBytesRootLocalName(byte[] xmlBytes)
        {
            try
            {
                if (xmlBytes == null || xmlBytes.Length == 0) return "";
                XmlReaderSettings s = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null };
                using (MemoryStream ms = new MemoryStream(xmlBytes))
                using (XmlReader xr = XmlReader.Create(ms, s))
                {
                    while (xr.Read())
                    {
                        if (xr.NodeType == XmlNodeType.Element)
                            return xr.LocalName ?? "";
                    }
                }
            }
            catch { }
            return "";
        }

        private static bool IsCplOrKdmXmlFile(string filePath)
        {
            string rt = PeekXmlRootLocalName(filePath);
            return rt == "CompositionPlaylist" || rt == "DCinemaSecurityMessage";
        }

        private static bool IsCplOrKdmXmlBytes(byte[] xmlBytes)
        {
            string rt = PeekXmlBytesRootLocalName(xmlBytes);
            return rt == "CompositionPlaylist" || rt == "DCinemaSecurityMessage";
        }

        private void AddUniqueFile(string fullPath)
        {
            if (IsInsideLoadedPackageDir(fullPath))
            {
                string ext = Path.GetExtension(fullPath).ToLowerInvariant();
                bool isKdmOrCert = MediablockParser.IsCertFileExtension(ext) ||
                    (ext == ".xml" && string.Equals(PeekXmlRootLocalName(fullPath), "DCinemaSecurityMessage", StringComparison.Ordinal));
                if (!isKdmOrCert) return;
            }
            if (!_loadedPaths.Any(x => string.Equals(x, fullPath, StringComparison.OrdinalIgnoreCase)))
                _loadedPaths.Add(fullPath);
        }

        public static CplAnalysisItem TryParseCplXml(
            XmlDocument doc,
            string filepath,
            Dictionary<string, string> optionalAssetMap = null,
            string lang = "tr",
            Dictionary<string, string> localPackageAssetMap = null,
            Dictionary<string, MxfHeaderSummary> preloadedMxfHeaders = null)
        {
            XmlElement root = doc.DocumentElement;
            if (root == null || root.LocalName != "CompositionPlaylist")
                return null;

            string ns = root.NamespaceURI ?? "";
            string standard = (ns.Contains("digicine") || ns.Contains("PROTO-ASDCP")) ? "Interop" : "SMPTE";

            string cplId = "", title = "", kind = "", metaSoundCfg = "";
            bool signed = false;

            foreach (XmlNode child in root.ChildNodes)
            {
                if (child.LocalName == "Id" && string.IsNullOrEmpty(cplId)) cplId = MediablockParser.CleanUuid(child.InnerText);
                else if (child.LocalName == "ContentTitleText") title = child.InnerText.Trim();
                else if (child.LocalName == "ContentKind") kind = child.InnerText.Trim();
                else if (child.LocalName == "Signature") signed = true;
            }

            Dictionary<string, string> ownMap = localPackageAssetMap ?? ScanAdjacentAssetMap(Path.GetDirectoryName(filepath));
            Dictionary<string, string> assetMap = optionalAssetMap ?? ownMap;

            int reelCount = 0;
            long totalFrames = 0;
            double fps = 24.0;
            bool is3D = false;
            HashSet<string> reqKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            List<string> picAssets = new List<string>();
            List<string> sndAssets = new List<string>();
            List<string> subAssets = new List<string>();
            List<string> auxAssets = new List<string>();
            List<string> sarValues = new List<string>();
            int? metaStoredW = null, metaStoredH = null;

            foreach (XmlNode node in doc.GetElementsByTagName("*"))
            {
                if (node.LocalName == "MainSoundConfiguration" && !string.IsNullOrWhiteSpace(node.InnerText))
                {
                    metaSoundCfg = node.InnerText.Trim();
                }
                else if (node.LocalName == "MainPictureStoredArea" && !metaStoredW.HasValue)
                {
                    int pw = 0, ph = 0;
                    foreach (XmlNode areaChild in node.ChildNodes)
                    {
                        if (areaChild.LocalName == "Width") int.TryParse(areaChild.InnerText.Trim(), out pw);
                        else if (areaChild.LocalName == "Height") int.TryParse(areaChild.InnerText.Trim(), out ph);
                    }
                    if (pw > 0 && ph > 0)
                    {
                        metaStoredW = pw;
                        metaStoredH = ph;
                    }
                }
                else if (node.LocalName == "Reel")
                {
                    reelCount++;
                    foreach (XmlNode rChild in node.ChildNodes)
                    {
                        if (rChild.LocalName != "AssetList") continue;
                        foreach (XmlNode asset in rChild.ChildNodes)
                        {
                            string aid = "", sar = null;
                            long dur = 0, intrinsicDur = 0, entryPoint = 0;
                            bool hasExplicitDur = false;
                            foreach (XmlNode prop in asset.ChildNodes)
                            {
                                if (prop.LocalName == "Id" && !string.IsNullOrWhiteSpace(prop.InnerText))
                                    aid = MediablockParser.CleanUuid(prop.InnerText);
                                else if (prop.LocalName == "KeyId" && !string.IsNullOrWhiteSpace(prop.InnerText))
                                    reqKeys.Add(MediablockParser.CleanUuid(prop.InnerText));
                                else if (prop.LocalName == "Duration")
                                    hasExplicitDur = long.TryParse(prop.InnerText.Trim(), out dur);
                                else if (prop.LocalName == "IntrinsicDuration")
                                    long.TryParse(prop.InnerText.Trim(), out intrinsicDur);
                                else if (prop.LocalName == "EntryPoint")
                                    long.TryParse(prop.InnerText.Trim(), out entryPoint);
                                else if (prop.LocalName == "ScreenAspectRatio" && !string.IsNullOrWhiteSpace(prop.InnerText))
                                    sar = prop.InnerText.Trim();
                                else if (prop.LocalName == "EditRate" && asset.LocalName.Contains("Picture"))
                                {
                                    string[] parts = prop.InnerText.Trim().Split(new char[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
                                    double nVal, dVal;
                                    if (parts.Length == 2 &&
                                        double.TryParse(parts[0], NumberStyles.Any, CultureInfo.InvariantCulture, out nVal) &&
                                        double.TryParse(parts[1], NumberStyles.Any, CultureInfo.InvariantCulture, out dVal) && dVal != 0)
                                    {
                                        fps = nVal / dVal;
                                    }
                                }
                            }

                            if (!hasExplicitDur && intrinsicDur > 0)
                                dur = Math.Max(0L, intrinsicDur - entryPoint);

                            string atag = asset.LocalName;
                            if (atag == "MainPicture" || atag == "MainStereoscopicPicture")
                            {
                                if (atag == "MainStereoscopicPicture") is3D = true;
                                picAssets.Add(aid);
                                totalFrames += dur;
                                if (sar != null && !sarValues.Contains(sar)) sarValues.Add(sar);
                            }
                            else if (atag == "MainSound") sndAssets.Add(aid);
                            else if (atag == "MainSubtitle" || atag.Contains("ClosedCaption") || atag.Contains("ClosedSubtitle")) subAssets.Add(aid);
                            else if (atag == "AuxData" || atag == "DolbyAtmos") auxAssets.Add(aid);
                        }
                    }
                }
            }

            int? actualW = null, actualH = null, actualCh = null;
            foreach (string uid in picAssets)
            {
                string fp;
                if (assetMap != null && assetMap.TryGetValue(uid, out fp))
                {
                    MxfHeaderSummary mh = null;
                    if (preloadedMxfHeaders == null || !preloadedMxfHeaders.TryGetValue(fp, out mh))
                    {
                        if (File.Exists(fp)) mh = MxfInspector.Inspect(fp);
                    }
                    if (mh != null && mh.StoredWidth.HasValue && mh.StoredHeight.HasValue)
                    {
                        actualW = mh.StoredWidth;
                        actualH = mh.StoredHeight;
                        break;
                    }
                }
            }
            if (!actualW.HasValue && metaStoredW.HasValue && metaStoredH.HasValue)
            {
                actualW = metaStoredW;
                actualH = metaStoredH;
            }
            foreach (string uid in sndAssets)
            {
                string fp;
                if (assetMap != null && assetMap.TryGetValue(uid, out fp))
                {
                    MxfHeaderSummary mh = null;
                    if (preloadedMxfHeaders == null || !preloadedMxfHeaders.TryGetValue(fp, out mh))
                    {
                        if (File.Exists(fp)) mh = MxfInspector.Inspect(fp);
                    }
                    if (mh != null && mh.ChannelCount.HasValue)
                    {
                        actualCh = mh.ChannelCount;
                        break;
                    }
                }
            }

            string resText, aspectText;
            BuildPictureDisplay(title, sarValues.FirstOrDefault(), actualW, actualH, is3D, out resText, out aspectText);
            string soundText = BuildSoundDisplay(title, sndAssets.Count, metaSoundCfg, actualCh, auxAssets.Count > 0, lang);

            double totalSec = fps > 0 ? (totalFrames / fps) : 0.0;
            TimeSpan ts = TimeSpan.FromSeconds(Math.Round(totalSec));
            string durStr = string.Format("{0:D2}:{1:D2}:{2:D2}", (int)ts.TotalHours, ts.Minutes, ts.Seconds);

            string fpsUnit = Loc.Pick(lang, "kare/sn", "fps", "BpS", "fps");
            string effTitle = string.IsNullOrWhiteSpace(title) ? Path.GetFileNameWithoutExtension(filepath) : title;

            HashSet<string> allReferencedIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string id in picAssets.Concat(sndAssets).Concat(subAssets).Concat(auxAssets))
            {
                if (!string.IsNullOrEmpty(id))
                    allReferencedIds.Add(id);
            }

            List<string> ownPkgIds = (ownMap != null && ownMap.Count > 0) ? ownMap.Keys.ToList() : new List<string>();
            List<string> extReelIds = new List<string>();
            int externalAssetCount = 0;
            string pkgType = "OV";
            if (ownMap != null && ownMap.Count > 0)
            {
                extReelIds = allReferencedIds.Where(id => !ownMap.ContainsKey(id)).ToList();
                externalAssetCount = extReelIds.Count;
                pkgType = externalAssetCount > 0 ? "VF" : "OV";
            }
            else if (System.Text.RegularExpressions.Regex.IsMatch(effTitle, @"(?:^|[_\-\s])VF\d*$", System.Text.RegularExpressions.RegexOptions.IgnoreCase) ||
                     System.Text.RegularExpressions.Regex.IsMatch(Path.GetFileNameWithoutExtension(filepath) ?? "", @"(?:^|[_\-\s])VF\d*$", System.Text.RegularExpressions.RegexOptions.IgnoreCase))
            {
                pkgType = "VF";
            }

            return new CplAnalysisItem
            {
                FilePath = filepath,
                FileName = Path.GetFileName(filepath),
                CplId = cplId,
                ContentTitle = effTitle,
                ContentKind = string.IsNullOrWhiteSpace(kind) ? "feature" : kind,
                Standard = standard,
                PackageType = pkgType,
                ExternalAssetCount = externalAssetCount,
                Encrypted = reqKeys.Count > 0,
                Signed = signed,
                FrameRate = fps,
                FrameRateText = string.Format(CultureInfo.InvariantCulture, "{0:0.##} {1}", fps, fpsUnit),
                ResolutionText = resText,
                AspectText = aspectText,
                SoundText = soundText,
                SubtitleText = subAssets.Count > 0
                    ? string.Format(Loc.Pick(lang, "Altyazı Var ({0} Reel)", "Subtitles ({0} Reels)", "Untertitel ({0} Reels)", "Subtítulos ({0} Reels)"), subAssets.Count)
                    : Loc.Pick(lang, "Altyazı Yok", "No Subtitles", "Keine Untertitel", "Sin subtítulos"),
                DurationText = durStr,
                ReelCount = reelCount,
                TotalFrames = totalFrames,
                RequiredKeyIds = reqKeys.ToList(),
                AllReelAssetIds = allReferencedIds.ToList(),
                OwnPackageAssetIds = ownPkgIds,
                ExternalReelAssetIds = extReelIds
            };
        }

        private static void BuildPictureDisplay(string title, string sarRaw, int? w, int? h, bool is3D, out string resText, out string aspectText)
        {
            string titleUp = (title ?? "").ToUpperInvariant();
            string scaleGuess = titleUp.Contains("_4K") ? "4K" : "2K";

            if (w.HasValue && h.HasValue && h.Value > 0)
            {
                string scale = w.Value >= 3000 ? "4K" : "2K";
                double r = (double)w.Value / h.Value;
                string cname = (r >= 1.82 && r <= 1.88) ? "Flat" : ((r >= 2.34 && r <= 2.42) ? "Scope" : "Full");
                resText = string.Format("{0} {1} ({2}×{3}){4}", scale, cname, w.Value, h.Value, is3D ? " 3D" : "");
                aspectText = cname;
                return;
            }

            if (!string.IsNullOrWhiteSpace(sarRaw))
            {
                string[] parts = sarRaw.Trim().Split(new char[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
                double a, b, ratio = 0;
                if (parts.Length == 2 &&
                    double.TryParse(parts[0], NumberStyles.Any, CultureInfo.InvariantCulture, out a) &&
                    double.TryParse(parts[1], NumberStyles.Any, CultureInfo.InvariantCulture, out b) && b != 0)
                {
                    ratio = a / b;
                    if (a >= 1000 && b >= 500)
                    {
                        string sc = a >= 3000 ? "4K" : "2K";
                        string cn = (ratio >= 1.82 && ratio <= 1.88) ? "Flat" : ((ratio >= 2.34 && ratio <= 2.42) ? "Scope" : "Full");
                        resText = string.Format("{0} {1} ({2}×{3}){4}", sc, cn, (int)a, (int)b, is3D ? " 3D" : "");
                        aspectText = cn;
                        return;
                    }
                }
                else if (parts.Length == 1)
                {
                    double.TryParse(parts[0].Replace(',', '.'), NumberStyles.Any, CultureInfo.InvariantCulture, out ratio);
                }

                if (ratio > 0)
                {
                    string cn = (ratio >= 1.82 && ratio <= 1.88) ? "Flat (1.85)" : ((ratio >= 2.34 && ratio <= 2.42) ? "Scope (2.39)" : string.Format(CultureInfo.InvariantCulture, "{0:0.00}:1", ratio));
                    resText = string.Format("{0} {1}{2}", scaleGuess, cn, is3D ? " 3D" : "");
                    aspectText = cn;
                    return;
                }
            }

            resText = scaleGuess + (is3D ? " 3D" : "");
            aspectText = "-";
        }

        private static string BuildSoundDisplay(string title, int sndReelCount, string metaCfg, int? actualCh, bool hasAtmos, string lang)
        {
            if (sndReelCount == 0) return Loc.Pick(lang, "Ses Yok (MOS/VF)", "No Audio (MOS/VF)", "Kein Ton (MOS/VF)", "Sin audio (MOS/VF)");
            string titleUp = (title ?? "").ToUpperInvariant();
            string label = "";

            if (!string.IsNullOrWhiteSpace(metaCfg))
            {
                if (metaCfg.StartsWith("51") || metaCfg.StartsWith("5.1")) label = "5.1";
                else if (metaCfg.StartsWith("71") || metaCfg.StartsWith("7.1")) label = "7.1";
                else label = metaCfg.Split('/')[0];
            }
            else if (actualCh.HasValue)
            {
                if (actualCh.Value == 6) label = "5.1";
                else if (actualCh.Value == 8) label = titleUp.Contains("_51") ? "5.1 + HI/VI" : "7.1";
                else if (actualCh.Value == 2) label = "2.0";
                else if (actualCh.Value == 16) label = titleUp.Contains("_71") ? "7.1 (16ch)" : "5.1 (16ch)";
                else label = actualCh.Value + "ch";
            }
            else
            {
                if (titleUp.Contains("_71")) label = "7.1";
                else if (titleUp.Contains("_51")) label = "5.1";
                else if (titleUp.Contains("_20")) label = "2.0";
                else label = "PCM";
            }

            if (hasAtmos) label += " + Atmos";
            return label;
        }

        public static KdmAnalysisItem TryParseKdmXml(XmlDocument doc, string filepath, string lang = "tr")
        {
            XmlElement root = doc.DocumentElement;
            if (root == null || root.LocalName != "DCinemaSecurityMessage")
                return null;

            string ns = root.NamespaceURI ?? "";
            string standard = ns.Contains("smpte-ra.org") ? "SMPTE" : "Interop";

            string annotation = "", cplId = "", contentTitle = "", notValidBefore = "", notValidAfter = "";
            string subjectName = "", issuerName = "";
            bool signed = false;
            HashSet<string> keyIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            Dictionary<string, int> keyTypes = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

            foreach (XmlNode child in root.ChildNodes)
                if (child.LocalName == "Signature") signed = true;

            foreach (XmlNode node in doc.GetElementsByTagName("*"))
            {
                string ln = node.LocalName;
                if (ln == "AnnotationText" && string.IsNullOrEmpty(annotation) && !string.IsNullOrWhiteSpace(node.InnerText))
                    annotation = node.InnerText.Trim();
                else if (ln == "CompositionPlaylistId")
                    cplId = MediablockParser.CleanUuid(node.InnerText);
                else if (ln == "ContentTitleText")
                    contentTitle = node.InnerText.Trim();
                else if (ln == "ContentKeysNotValidBefore")
                    notValidBefore = node.InnerText.Trim();
                else if (ln == "ContentKeysNotValidAfter")
                    notValidAfter = node.InnerText.Trim();
                else if (ln == "Recipient")
                {
                    foreach (XmlNode sub in node.ChildNodes)
                    {
                        if (sub.LocalName == "X509SubjectName")
                            subjectName = sub.InnerText.Trim();
                        else if (sub.LocalName == "X509IssuerSerial")
                        {
                            foreach (XmlNode isub in sub.ChildNodes)
                                if (isub.LocalName == "X509IssuerName")
                                    issuerName = isub.InnerText.Trim();
                        }
                    }
                }
                else if (ln == "TypedKeyId")
                {
                    string kt = "KEY", kid = "";
                    foreach (XmlNode sub in node.ChildNodes)
                    {
                        if (sub.LocalName == "KeyType" && !string.IsNullOrWhiteSpace(sub.InnerText)) kt = sub.InnerText.Trim();
                        else if (sub.LocalName == "KeyId" && !string.IsNullOrWhiteSpace(sub.InnerText)) kid = MediablockParser.CleanUuid(sub.InnerText);
                    }
                    if (!string.IsNullOrEmpty(kid))
                    {
                        keyIds.Add(kid);
                        int prev;
                        keyTypes.TryGetValue(kt, out prev);
                        keyTypes[kt] = prev + 1;
                    }
                }
            }

            if (keyIds.Count == 0)
            {
                foreach (XmlNode node in doc.GetElementsByTagName("*"))
                    if (node.LocalName == "KeyId" && !string.IsNullOrWhiteSpace(node.InnerText))
                        keyIds.Add(MediablockParser.CleanUuid(node.InnerText));
            }

            MediablockInfo mb = MediablockParser.ParseRecipient(subjectName, issuerName);
            if (mb.Manufacturer == "Bilinmiyor")
                mb.Manufacturer = Loc.Pick(lang, "Bilinmiyor", "Unknown", "Unbekannt", "Desconocido");

            DateTimeOffset dtoStart, dtoEnd;
            bool hasStart = DateTimeOffset.TryParse(notValidBefore, CultureInfo.InvariantCulture, DateTimeStyles.None, out dtoStart);
            bool hasEnd = DateTimeOffset.TryParse(notValidAfter, CultureInfo.InvariantCulture, DateTimeStyles.None, out dtoEnd);

            string startLocal = hasStart ? dtoStart.ToLocalTime().ToString("dd.MM.yyyy HH:mm", CultureInfo.InvariantCulture) : notValidBefore;
            string endLocal = hasEnd ? dtoEnd.ToLocalTime().ToString("dd.MM.yyyy HH:mm", CultureInfo.InvariantCulture) : notValidAfter;

            string valState = "unknown";
            string valBadge = Loc.Pick(lang, "Tarih Okunamadı", "Date Unknown", "Datum unbekannt", "Fecha desconocida");
            DateTimeOffset now = DateTimeOffset.Now;
            if (hasStart && hasEnd)
            {
                if (now < dtoStart)
                {
                    valState = "future";
                    TimeSpan w = dtoStart - now;
                    valBadge = string.Format(
                        Loc.Pick(lang, "Henüz Başlamadı ({0}g {1}s)", "Starts in {0}d {1}h", "Beginnt in {0}T {1}Std.", "Inicia en {0}d {1}h"),
                        (int)w.TotalDays, w.Hours);
                }
                else if (now > dtoEnd)
                {
                    valState = "expired";
                    valBadge = Loc.Pick(lang, "Süresi Dolmuş", "Expired", "Abgelaufen", "Caducado");
                }
                else
                {
                    valState = "active";
                    valBadge = Loc.Pick(lang, "Geçerli · Aktif Pencerede", "Valid · Active Window", "Gültig · Aktives Fenster", "Válido · Ventana activa");
                }
            }

            return new KdmAnalysisItem
            {
                FilePath = filepath,
                FileName = Path.GetFileName(filepath),
                Standard = standard,
                TargetCplId = cplId,
                ContentTitle = !string.IsNullOrEmpty(contentTitle) ? contentTitle : annotation,
                StartLocalText = startLocal,
                EndLocalText = endLocal,
                WindowCompactText = string.Format("{0}  →  {1}", startLocal, endLocal),
                ValidityState = valState,
                ValidityBadgeText = valBadge,
                Signed = signed,
                KeyCount = keyIds.Count,
                KeySummary = string.Join(", ", keyTypes.Select(kv => kv.Key + ":" + kv.Value)),
                Mediablock = mb,
                KeyIds = keyIds.ToList()
            };
        }

        private static Dictionary<string, string> ScanAdjacentAssetMap(string dir)
        {
            Dictionary<string, string> map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return map;
            try
            {
                foreach (string f in Directory.GetFiles(dir))
                {
                    string u = Path.GetFileName(f).ToUpperInvariant();
                    if (u != "ASSETMAP" && u != "ASSETMAP.XML") continue;
                    XmlDocument doc = new XmlDocument();
                    doc.Load(f);
                    if (doc.DocumentElement == null || doc.DocumentElement.LocalName != "AssetMap") continue;
                    foreach (XmlNode node in doc.GetElementsByTagName("*"))
                    {
                        if (node.LocalName != "Asset") continue;
                        string aid = null, rel = null;
                        foreach (XmlNode ch in node.ChildNodes)
                        {
                            if (ch.LocalName == "Id") aid = MediablockParser.CleanUuid(ch.InnerText);
                            else if (ch.LocalName == "ChunkList")
                            {
                                foreach (XmlNode ck in ch.ChildNodes)
                                    if (ck.LocalName == "Chunk")
                                        foreach (XmlNode pn in ck.ChildNodes)
                                            if (pn.LocalName == "Path" && !string.IsNullOrWhiteSpace(pn.InnerText))
                                            {
                                                rel = Uri.UnescapeDataString(pn.InnerText.Trim());
                                                if (rel.StartsWith("file://", StringComparison.OrdinalIgnoreCase))
                                                    rel = rel.Substring(7).TrimStart('/');
                                            }
                            }
                        }
                        if (!string.IsNullOrEmpty(aid) && !string.IsNullOrEmpty(rel))
                            map[aid] = Path.GetFullPath(Path.Combine(dir, rel));
                    }
                }
            }
            catch { }
            return map;
        }

        private static XmlDocument LoadXmlBytesStrict(byte[] xmlBytes)
        {
            XmlReaderSettings settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null };
            XmlDocument doc = new XmlDocument { PreserveWhitespace = true };
            using (MemoryStream ms = new MemoryStream(xmlBytes))
            using (XmlReader xr = XmlReader.Create(ms, settings))
                doc.Load(xr);
            return doc;
        }

        private static bool IsValidUuidString(string cleanUuid)
        {
            return !string.IsNullOrWhiteSpace(cleanUuid) &&
                   Regex.IsMatch(cleanUuid.Trim(), @"^[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}$");
        }

        private static bool IsValidShaDigestBase64(string rawHash)
        {
            if (string.IsNullOrWhiteSpace(rawHash)) return false;
            try
            {
                byte[] decoded = Convert.FromBase64String(rawHash.Trim());
                return decoded.Length == 20 || decoded.Length == 32;
            }
            catch
            {
                return false;
            }
        }

        private static void CheckXmlDigitalSignature(XmlDocument doc, out bool hasSignature, out bool signatureValid)
        {
            hasSignature = false;
            signatureValid = true;
            if (doc == null) return;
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

        private static string NormalizeRelVirtualPath(string rawPath)
        {
            string rel = Uri.UnescapeDataString((rawPath ?? "").Trim());
            if (rel.StartsWith("file:///", StringComparison.OrdinalIgnoreCase))
                rel = rel.Substring(8);
            else if (rel.StartsWith("file://", StringComparison.OrdinalIgnoreCase))
                rel = rel.Substring(7).TrimStart('/');
            rel = rel.Replace('\\', '/').TrimStart('/');
            while (rel.StartsWith("./", StringComparison.Ordinal))
                rel = rel.Substring(2);
            return rel;
        }

        private static List<VirtualPkgEntry> CollectDiskPackageEntries(string pkgDir, out long totalDirBytes)
        {
            totalDirBytes = 0;
            List<VirtualPkgEntry> entries = new List<VirtualPkgEntry>();
            if (string.IsNullOrWhiteSpace(pkgDir) || !Directory.Exists(pkgDir))
                return entries;

            string normRoot = NormalizeDirPath(pkgDir);
            string rootPrefix = normRoot + Path.DirectorySeparatorChar;
            try
            {
                foreach (string f in Directory.GetFiles(normRoot, "*.*", SearchOption.AllDirectories))
                {
                    string fn = Path.GetFileName(f);
                    if (string.IsNullOrEmpty(fn) || fn.StartsWith("._", StringComparison.Ordinal))
                        continue;

                    string rel = f.StartsWith(rootPrefix, StringComparison.OrdinalIgnoreCase)
                        ? f.Substring(rootPrefix.Length)
                        : Path.GetFileName(f);
                    rel = rel.Replace('\\', '/').TrimStart('/');

                    string firstSeg = rel.Contains("/") ? rel.Substring(0, rel.IndexOf('/')) : "";
                    if (!string.IsNullOrEmpty(firstSeg) && IgnoredScanDirs.Contains(firstSeg))
                        continue;

                    long len = 0;
                    try { len = new FileInfo(f).Length; } catch { }
                    totalDirBytes += len;

                    string capturedPath = f;
                    entries.Add(new VirtualPkgEntry
                    {
                        RelativePath = rel,
                        FileName = fn,
                        DiskPath = capturedPath,
                        SizeBytes = len,
                        ReadBytes = () =>
                        {
                            FileInfo fi = new FileInfo(capturedPath);
                            if (!fi.Exists || fi.Length <= 0 || fi.Length > 25 * 1024 * 1024)
                                return Array.Empty<byte>();
                            return File.ReadAllBytes(capturedPath);
                        }
                    });
                }
            }
            catch { }
            return entries;
        }

        private static List<VirtualPkgEntry> CollectZipPackageEntries(ZipPackageRef zRef, out long totalZipBytes)
        {
            totalZipBytes = 0;
            List<VirtualPkgEntry> entries = new List<VirtualPkgEntry>();
            if (zRef == null || string.IsNullOrWhiteSpace(zRef.ZipPath) || !File.Exists(zRef.ZipPath))
                return entries;

            try
            {
                using (FileStream fs = new FileStream(zRef.ZipPath, FileMode.Open, FileAccess.Read, FileShare.Read))
                using (ZipArchive archive = new ZipArchive(fs, ZipArchiveMode.Read))
                {
                    foreach (ZipArchiveEntry entry in archive.Entries)
                    {
                        if (string.IsNullOrEmpty(entry.Name)) continue;
                        string normFull = entry.FullName.Replace('\\', '/').TrimStart('/');
                        if (normFull.Contains("__MACOSX/") || entry.Name.StartsWith("._", StringComparison.Ordinal))
                            continue;
                        if (!string.IsNullOrEmpty(zRef.InnerPrefix) &&
                            !normFull.StartsWith(zRef.InnerPrefix, StringComparison.OrdinalIgnoreCase))
                            continue;

                        string rel = !string.IsNullOrEmpty(zRef.InnerPrefix)
                            ? normFull.Substring(zRef.InnerPrefix.Length).TrimStart('/')
                            : normFull;
                        if (string.IsNullOrEmpty(rel)) continue;

                        long len = entry.Length;
                        totalZipBytes += len;

                        byte[] cachedXmlBytes = null;
                        string ext = Path.GetExtension(entry.Name).ToLowerInvariant();
                        string fnUp = entry.Name.ToUpperInvariant();
                        bool mayBeXml = ext == ".xml" || ext == ".pkl" || ext == ".cpl" || string.IsNullOrEmpty(ext) ||
                                        fnUp == "ASSETMAP" || fnUp == "VOLINDEX";
                        if (mayBeXml && len > 0 && len <= 20 * 1024 * 1024)
                        {
                            using (Stream es = entry.Open())
                            using (MemoryStream ms = new MemoryStream())
                            {
                                es.CopyTo(ms);
                                cachedXmlBytes = ms.ToArray();
                            }
                        }

                        byte[] capturedBytes = cachedXmlBytes;
                        entries.Add(new VirtualPkgEntry
                        {
                            RelativePath = rel,
                            FileName = entry.Name,
                            DiskPath = null,
                            SizeBytes = len,
                            ReadBytes = () => capturedBytes ?? Array.Empty<byte>()
                        });
                    }
                }
            }
            catch { }
            return entries;
        }

        private static DcpPackageQuickCheckItem ValidateDcpPackageQuick(
            string packageId,
            string packagePath,
            string folderName,
            bool isZipArchive,
            List<VirtualPkgEntry> pkgEntries,
            Dictionary<string, string> combinedDiskAssetMap,
            string lang,
            out List<CplAnalysisItem> parsedPackageCpls)
        {
            parsedPackageCpls = new List<CplAnalysisItem>();
            string badgeOk = Loc.Pick(lang, "✓ Geçerli", "✓ Valid", "✓ Gültig", "✓ Válido");
            string badgeWarn = Loc.Pick(lang, "⚠ Uyarı", "⚠ Warning", "⚠ Hinweis", "⚠ Aviso");
            string badgeMiss = Loc.Pick(lang, "✗ Eksik", "✗ Missing", "✗ Fehlt", "✗ Ausente");
            string badgeErr = Loc.Pick(lang, "✗ Geçersiz", "✗ Invalid", "✗ Ungültig", "✗ Inválido");

            DcpPackageQuickCheckItem pkg = new DcpPackageQuickCheckItem
            {
                PackageId = packageId,
                PackagePath = packagePath,
                FolderName = folderName,
                IsZipArchive = isZipArchive,
                Standard = "-",
                PackageType = "OV"
            };

            Dictionary<string, VirtualPkgEntry> entryByRel = new Dictionary<string, VirtualPkgEntry>(StringComparer.OrdinalIgnoreCase);
            Dictionary<string, VirtualPkgEntry> entryByNameOnly = new Dictionary<string, VirtualPkgEntry>(StringComparer.OrdinalIgnoreCase);
            foreach (var e in pkgEntries)
            {
                if (!entryByRel.ContainsKey(e.RelativePath))
                    entryByRel[e.RelativePath] = e;
                if (!entryByNameOnly.ContainsKey(e.FileName))
                    entryByNameOnly[e.FileName] = e;
            }

            Func<string, string, VirtualPkgEntry> resolveChunkEntry = (string amRelDir, string rawChunkPath) =>
            {
                string norm = NormalizeRelVirtualPath(rawChunkPath);
                if (string.IsNullOrEmpty(norm)) return null;
                string candidate = string.IsNullOrEmpty(amRelDir) ? norm : (amRelDir.TrimEnd('/') + "/" + norm);
                VirtualPkgEntry hit;
                if (entryByRel.TryGetValue(candidate, out hit)) return hit;
                if (entryByRel.TryGetValue(norm, out hit)) return hit;
                string leaf = Path.GetFileName(norm);
                if (!string.IsNullOrEmpty(leaf) && entryByNameOnly.TryGetValue(leaf, out hit)) return hit;
                return null;
            };

            // ==================== 1) ASSETMAP ====================
            VirtualPkgEntry amEntry = pkgEntries
                .OrderBy(e => e.RelativePath.Count(c => c == '/'))
                .FirstOrDefault(e =>
                {
                    string u = e.FileName.ToUpperInvariant();
                    return u == "ASSETMAP.XML" || u == "ASSETMAP";
                });

            string amStandard = null;
            int amVolumeCount = 1;
            string amRelDir = "";
            Dictionary<string, QuickAmAssetInfo> amAssets = new Dictionary<string, QuickAmAssetInfo>(StringComparer.OrdinalIgnoreCase);
            Dictionary<string, string> localDiskAssetMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            Dictionary<string, long> amResolvedBytesById = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);

            if (amEntry == null)
            {
                pkg.AssetMap.Present = false;
                pkg.AssetMap.Valid = false;
                pkg.AssetMap.State = "error";
                pkg.AssetMap.FileName = "-";
                pkg.AssetMap.BadgeText = badgeMiss;
                pkg.AssetMap.SummaryText = Loc.Pick(lang, "ASSETMAP dosyası yok", "ASSETMAP file missing", "ASSETMAP-Datei fehlt", "Falta archivo ASSETMAP");
                pkg.Errors.Add(Loc.Pick(lang,
                    "ASSETMAP dosyası bulunamadı (ASSETMAP.xml / ASSETMAP) — sinema sunucuları bu paketi tanıyamaz ve yükleyemez.",
                    "ASSETMAP file missing (ASSETMAP.xml / ASSETMAP) — cinema servers cannot recognize or ingest this package.",
                    "ASSETMAP-Datei fehlt (ASSETMAP.xml / ASSETMAP) — Kinoserver können dieses Paket nicht einspielen.",
                    "Falta el archivo ASSETMAP (ASSETMAP.xml / ASSETMAP) — los servidores no pueden ingerir este paquete."));
            }
            else
            {
                pkg.AssetMap.Present = true;
                pkg.AssetMap.FileName = amEntry.FileName;
                int slashIdx = amEntry.RelativePath.LastIndexOf('/');
                amRelDir = slashIdx >= 0 ? amEntry.RelativePath.Substring(0, slashIdx) : "";

                if (amEntry.SizeBytes <= 0)
                {
                    pkg.AssetMap.Valid = false;
                    pkg.AssetMap.State = "error";
                    pkg.AssetMap.BadgeText = badgeErr;
                    pkg.AssetMap.SummaryText = Loc.Pick(lang, "0 bayt (boş dosya)", "0 bytes (empty file)", "0 Bytes (leer)", "0 bytes (vacío)");
                    pkg.Errors.Add(Loc.Pick(lang, "ASSETMAP dosyası boş (0 bayt)!", "ASSETMAP file is empty (0 bytes)!", "ASSETMAP-Datei ist leer (0 Bytes)!", "¡El archivo ASSETMAP está vacío (0 bytes)!"));
                }
                else
                {
                    try
                    {
                        XmlDocument amDoc = LoadXmlBytesStrict(amEntry.ReadBytes());
                        if (amDoc.DocumentElement == null || !string.Equals(amDoc.DocumentElement.LocalName, "AssetMap", StringComparison.Ordinal))
                        {
                            pkg.AssetMap.Valid = false;
                            pkg.AssetMap.State = "error";
                            pkg.AssetMap.BadgeText = badgeErr;
                            pkg.AssetMap.SummaryText = Loc.Pick(lang, "Geçersiz XML kök etiketi", "Invalid XML root tag", "Ungültiges XML-Wurzelelement", "Etiqueta raíz XML inválida");
                            pkg.Errors.Add(Loc.Pick(lang, "ASSETMAP kök etiketi geçersiz (<AssetMap> bekleniyordu).", "Invalid ASSETMAP root element (<AssetMap> expected).", "Ungültiges ASSETMAP-Wurzelelement (<AssetMap> erwartet).", "Elemento raíz de ASSETMAP inválido (se esperaba <AssetMap>)."));
                        }
                        else
                        {
                            string amNs = amDoc.DocumentElement.NamespaceURI ?? "";
                            amStandard = amNs.Contains("smpte-ra") ? "SMPTE" : ((amNs.Contains("digicine") || amNs.Contains("PROTO-ASDCP")) ? "Interop" : "");
                            if (string.IsNullOrEmpty(amStandard))
                            {
                                pkg.AssetMap.Valid = false;
                                pkg.AssetMap.State = "error";
                                pkg.AssetMap.BadgeText = badgeErr;
                                pkg.AssetMap.SummaryText = Loc.Pick(lang, "Geçersiz XML namespace", "Invalid XML namespace", "Ungültiger XML-Namespace", "Espacio de nombres XML inválido");
                                pkg.Errors.Add(Loc.Pick(lang, "ASSETMAP XML isim alanı (xmlns) standart dışı veya eksik.", "ASSETMAP XML namespace (xmlns) is non-standard or missing.", "ASSETMAP-XML-Namespace (xmlns) fehlt oder ist ungültig.", "El espacio de nombres XML (xmlns) de ASSETMAP falta o no es válido."));
                            }
                            else
                            {
                                pkg.Standard = amStandard;
                                string amId = "";
                                foreach (XmlNode ch in amDoc.DocumentElement.ChildNodes)
                                {
                                    if (ch.LocalName == "Id") amId = MediablockParser.CleanUuid(ch.InnerText);
                                    else if (ch.LocalName == "VolumeCount") int.TryParse((ch.InnerText ?? "").Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out amVolumeCount);
                                }

                                bool amStructOk = true;
                                if (!IsValidUuidString(amId))
                                {
                                    amStructOk = false;
                                    pkg.Errors.Add(Loc.Pick(lang, "ASSETMAP <Id> alanı geçerli bir UUID formatında değil.", "ASSETMAP <Id> is not a valid UUID.", "ASSETMAP <Id> ist keine gültige UUID.", "El campo <Id> de ASSETMAP no es un UUID válido."));
                                }

                                List<string> missingChunkFiles = new List<string>();
                                List<string> sizeMismatchChunks = new List<string>();

                                foreach (XmlNode node in amDoc.GetElementsByTagName("*"))
                                {
                                    if (node.LocalName != "Asset") continue;
                                    QuickAmAssetInfo info = new QuickAmAssetInfo();
                                    foreach (XmlNode ch in node.ChildNodes)
                                    {
                                        if (ch.LocalName == "Id")
                                            info.Id = MediablockParser.CleanUuid(ch.InnerText);
                                        else if (ch.LocalName == "PackingList")
                                            info.FlaggedPackingList = string.Equals((ch.InnerText ?? "").Trim(), "true", StringComparison.OrdinalIgnoreCase) || (ch.InnerText ?? "").Trim() == "1";
                                        else if (ch.LocalName == "ChunkList")
                                        {
                                            foreach (XmlNode ck in ch.ChildNodes)
                                            {
                                                if (ck.LocalName != "Chunk") continue;
                                                string cPath = null;
                                                long cLen = -1;
                                                foreach (XmlNode pn in ck.ChildNodes)
                                                {
                                                    if (pn.LocalName == "Path" && !string.IsNullOrWhiteSpace(pn.InnerText))
                                                        cPath = pn.InnerText.Trim();
                                                    else if (pn.LocalName == "Length" && long.TryParse((pn.InnerText ?? "").Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out long parsedLen))
                                                        cLen = parsedLen;
                                                }
                                                if (!string.IsNullOrEmpty(cPath))
                                                    info.Chunks.Add(new KeyValuePair<string, long>(cPath, cLen));
                                            }
                                        }
                                    }

                                    if (!IsValidUuidString(info.Id) || info.Chunks.Count == 0)
                                    {
                                        amStructOk = false;
                                        pkg.Errors.Add(Loc.Pick(lang, "ASSETMAP içinde geçersiz UUID veya eksik <Path> içeren varlık kaydı var.", "ASSETMAP contains an <Asset> entry with invalid UUID or missing <Path>.", "ASSETMAP enthält einen <Asset>-Eintrag mit ungültiger UUID oder fehlendem <Path>.", "ASSETMAP contiene un registro <Asset> con UUID inválido o sin <Path>."));
                                        continue;
                                    }

                                    amAssets[info.Id] = info;
                                    long sumDiskBytes = 0;
                                    bool allChunksExist = true;
                                    foreach (var ck in info.Chunks)
                                    {
                                        VirtualPkgEntry resolved = resolveChunkEntry(amRelDir, ck.Key);
                                        if (resolved == null || resolved.SizeBytes <= 0)
                                        {
                                            allChunksExist = false;
                                            string dispMissing = Path.GetFileName(NormalizeRelVirtualPath(ck.Key));
                                            string dispUp = (dispMissing ?? "").ToUpperInvariant();
                                            // Attribute missing PKL or CPL files directly to the PKL / CPL pillars rather than blaming an intact ASSETMAP!
                                            bool isMissingPklOrCpl = info.FlaggedPackingList ||
                                                dispUp.StartsWith("PKL", StringComparison.Ordinal) ||
                                                dispUp.EndsWith(".PKL", StringComparison.Ordinal) ||
                                                dispUp.StartsWith("CPL", StringComparison.Ordinal) ||
                                                dispUp.EndsWith(".CPL", StringComparison.Ordinal);
                                            if (!isMissingPklOrCpl && !missingChunkFiles.Contains(dispMissing, StringComparer.OrdinalIgnoreCase))
                                                missingChunkFiles.Add(dispMissing);
                                        }
                                        else
                                        {
                                            sumDiskBytes += resolved.SizeBytes;
                                            if (!string.IsNullOrEmpty(resolved.DiskPath) && !localDiskAssetMap.ContainsKey(info.Id))
                                                localDiskAssetMap[info.Id] = resolved.DiskPath;
                                            if (ck.Value > 0 && resolved.SizeBytes != ck.Value)
                                            {
                                                sizeMismatchChunks.Add(string.Format("{0} ({1} B != {2} B)", resolved.FileName, resolved.SizeBytes, ck.Value));
                                            }
                                        }
                                    }
                                    if (allChunksExist)
                                        amResolvedBytesById[info.Id] = sumDiskBytes;
                                }

                                if (amAssets.Count == 0)
                                {
                                    amStructOk = false;
                                    pkg.Errors.Add(Loc.Pick(lang, "ASSETMAP içinde hiçbir varlık (<Asset>) tanımlı değil!", "ASSETMAP contains zero <Asset> entries!", "ASSETMAP enthält keine <Asset>-Einträge!", "¡ASSETMAP no contiene ningún activo (<Asset>)!"));
                                }
                                if (missingChunkFiles.Count > 0)
                                {
                                    amStructOk = false;
                                    pkg.Errors.Add(string.Format(
                                        Loc.Pick(lang,
                                            "ASSETMAP içinde tanımlı {0} dosya pakette bulunamadı (veya 0 bayt): {1}",
                                            "{0} file(s) referenced in ASSETMAP are missing on disk (or 0 bytes): {1}",
                                            "{0} in ASSETMAP referenzierte Datei(en) fehlen im Paket (oder 0 Bytes): {1}",
                                            "Faltan {0} archivo(s) definidos en ASSETMAP (o tienen 0 bytes): {1}"),
                                        missingChunkFiles.Count, string.Join(", ", missingChunkFiles.Take(4))));
                                }
                                if (sizeMismatchChunks.Count > 0)
                                {
                                    amStructOk = false;
                                    pkg.Errors.Add(string.Format(
                                        Loc.Pick(lang,
                                            "ASSETMAP dosya boyutu uyuşmazlığı: {0}",
                                            "ASSETMAP chunk size mismatch: {0}",
                                            "ASSETMAP-Dateigröße stimmt nicht überein: {0}",
                                            "Tamaño de archivo en ASSETMAP no coincide: {0}"),
                                        string.Join(", ", sizeMismatchChunks.Take(3))));
                                }

                                if (!amStructOk)
                                {
                                    pkg.AssetMap.Valid = false;
                                    pkg.AssetMap.State = "error";
                                    pkg.AssetMap.BadgeText = badgeErr;
                                    pkg.AssetMap.SummaryText = missingChunkFiles.Count > 0
                                        ? string.Format(Loc.Pick(lang, "{0} dosya eksik!", "{0} file(s) missing!", "{0} Datei(en) fehlen!", "¡Faltan {0} archivo(s)!"), missingChunkFiles.Count)
                                        : Loc.Pick(lang, "Yapı / Boyut hatası", "Structure / size error", "Struktur-/Größenfehler", "Error de estructura/tamaño");
                                }
                                else
                                {
                                    pkg.AssetMap.Valid = true;
                                    bool extWarn = false;
                                    if (amStandard == "SMPTE" && string.Equals(amEntry.FileName, "ASSETMAP", StringComparison.Ordinal))
                                    {
                                        extWarn = true;
                                        pkg.Warnings.Add(Loc.Pick(lang,
                                            "SMPTE paketinde ASSETMAP dosya adının .xml uzantılı (ASSETMAP.xml) olması önerilir.",
                                            "SMPTE ST 429-9 recommends naming the file ASSETMAP.xml with the .xml extension.",
                                            "SMPTE ST 429-9 empfiehlt den Dateinamen ASSETMAP.xml mit .xml-Endung.",
                                            "SMPTE ST 429-9 recomienda el nombre ASSETMAP.xml con extensión .xml."));
                                    }
                                    pkg.AssetMap.State = extWarn ? "warn" : "ok";
                                    pkg.AssetMap.BadgeText = extWarn ? badgeWarn : badgeOk;
                                    pkg.AssetMap.SummaryText = string.Format(
                                        Loc.Pick(lang, "{0} · {1} varlık doğrulandı", "{0} · {1} assets verified", "{0} · {1} Medien geprüft", "{0} · {1} activos verificados"),
                                        amStandard, amAssets.Count);
                                }
                            }
                        }
                    }
                    catch (Exception ex)
                    {
                        pkg.AssetMap.Valid = false;
                        pkg.AssetMap.State = "error";
                        pkg.AssetMap.BadgeText = badgeErr;
                        pkg.AssetMap.SummaryText = Loc.Pick(lang, "Bozuk XML yapısı", "Malformed XML", "Beschädigte XML", "XML dañado");
                        pkg.Errors.Add(Loc.Pick(lang, "ASSETMAP XML dosyası bozuk / okunamadı: ", "Malformed ASSETMAP XML: ", "Beschädigte ASSETMAP-XML: ", "XML de ASSETMAP dañado: ") + ex.Message);
                    }
                }
            }

            // ==================== 2) VOLINDEX ====================
            VirtualPkgEntry volEntry = pkgEntries
                .OrderBy(e => e.RelativePath.Count(c => c == '/'))
                .FirstOrDefault(e =>
                {
                    string u = e.FileName.ToUpperInvariant();
                    return u == "VOLINDEX.XML" || u == "VOLINDEX";
                });

            if (volEntry == null)
            {
                pkg.VolIndex.Present = false;
                pkg.VolIndex.Valid = false;
                pkg.VolIndex.State = "error";
                pkg.VolIndex.FileName = "-";
                pkg.VolIndex.BadgeText = badgeMiss;
                pkg.VolIndex.SummaryText = Loc.Pick(lang, "VOLINDEX dosyası yok", "VOLINDEX file missing", "VOLINDEX-Datei fehlt", "Falta archivo VOLINDEX");
                pkg.Errors.Add(Loc.Pick(lang,
                    "VOLINDEX dosyası bulunamadı (VOLINDEX.xml / VOLINDEX) — standart DCP paketlerinde bölüm indeksi zorunludur.",
                    "VOLINDEX file missing (VOLINDEX.xml / VOLINDEX) — volume index is mandatory in standard DCP packages.",
                    "VOLINDEX-Datei fehlt (VOLINDEX.xml / VOLINDEX) — Bandindex ist in Standard-DCP-Paketen Pflicht.",
                    "Falta el archivo VOLINDEX (VOLINDEX.xml / VOLINDEX) — el índice de volumen es obligatorio en paquetes DCP."));
            }
            else
            {
                pkg.VolIndex.Present = true;
                pkg.VolIndex.FileName = volEntry.FileName;
                if (volEntry.SizeBytes <= 0)
                {
                    pkg.VolIndex.Valid = false;
                    pkg.VolIndex.State = "error";
                    pkg.VolIndex.BadgeText = badgeErr;
                    pkg.VolIndex.SummaryText = Loc.Pick(lang, "0 bayt (boş dosya)", "0 bytes (empty file)", "0 Bytes (leer)", "0 bytes (vacío)");
                    pkg.Errors.Add(Loc.Pick(lang, "VOLINDEX dosyası boş (0 bayt)!", "VOLINDEX file is empty (0 bytes)!", "VOLINDEX-Datei ist leer (0 Bytes)!", "¡El archivo VOLINDEX está vacío (0 bytes)!"));
                }
                else
                {
                    try
                    {
                        XmlDocument volDoc = LoadXmlBytesStrict(volEntry.ReadBytes());
                        int volIdxNum;
                        string volErr;
                        DeepDcpValidator.ValidateVolIndexXmlDoc(volDoc, amStandard, out volIdxNum, out volErr);
                        if (volErr != null)
                        {
                            pkg.VolIndex.Valid = false;
                            pkg.VolIndex.State = "error";
                            pkg.VolIndex.BadgeText = badgeErr;
                            pkg.VolIndex.SummaryText = Loc.Pick(lang, "Geçersiz VOLINDEX yapısı", "Invalid VOLINDEX structure", "Ungültige VOLINDEX-Struktur", "Estructura VOLINDEX inválida");
                            pkg.Errors.Add(Loc.Pick(lang, "VOLINDEX geçersiz: ", "Invalid VOLINDEX: ", "VOLINDEX ungültig: ", "VOLINDEX inválido: ") + volErr);
                        }
                        else if (amVolumeCount > 0 && volIdxNum > amVolumeCount)
                        {
                            pkg.VolIndex.Valid = false;
                            pkg.VolIndex.State = "error";
                            pkg.VolIndex.BadgeText = badgeErr;
                            pkg.VolIndex.SummaryText = string.Format("{0} > {1}", volIdxNum, amVolumeCount);
                            pkg.Errors.Add(string.Format(
                                Loc.Pick(lang,
                                    "VOLINDEX bölüm numarası ({0}), ASSETMAP VolumeCount ({1}) değerini aşıyor!",
                                    "VOLINDEX <Index> ({0}) exceeds ASSETMAP <VolumeCount> ({1})!",
                                    "VOLINDEX <Index> ({0}) überschreitet ASSETMAP <VolumeCount> ({1})!",
                                    "¡El índice VOLINDEX ({0}) supera VolumeCount ({1}) de ASSETMAP!"),
                                volIdxNum, amVolumeCount));
                        }
                        else
                        {
                            if (pkg.Standard == "-")
                            {
                                string vns = volDoc.DocumentElement.NamespaceURI ?? "";
                                pkg.Standard = vns.Contains("smpte-ra") ? "SMPTE" : "Interop";
                            }
                            bool volExtWarn = amStandard == "SMPTE" && string.Equals(volEntry.FileName, "VOLINDEX", StringComparison.Ordinal);
                            if (volExtWarn)
                            {
                                pkg.Warnings.Add(Loc.Pick(lang,
                                    "SMPTE paketinde VOLINDEX dosya adının .xml uzantılı (VOLINDEX.xml) olması önerilir.",
                                    "SMPTE ST 429-9 recommends naming the file VOLINDEX.xml with the .xml extension.",
                                    "SMPTE ST 429-9 empfiehlt den Dateinamen VOLINDEX.xml mit .xml-Endung.",
                                    "SMPTE ST 429-9 recomienda el nombre VOLINDEX.xml con extensión .xml."));
                            }
                            pkg.VolIndex.Valid = true;
                            pkg.VolIndex.State = volExtWarn ? "warn" : "ok";
                            pkg.VolIndex.BadgeText = volExtWarn ? badgeWarn : badgeOk;
                            pkg.VolIndex.SummaryText = string.Format(
                                Loc.Pick(lang, "Bölüm {0} / {1} geçerli", "Volume {0} / {1} valid", "Band {0} / {1} gültig", "Volumen {0} / {1} válido"),
                                volIdxNum, Math.Max(1, amVolumeCount));
                        }
                    }
                    catch (Exception ex)
                    {
                        pkg.VolIndex.Valid = false;
                        pkg.VolIndex.State = "error";
                        pkg.VolIndex.BadgeText = badgeErr;
                        pkg.VolIndex.SummaryText = Loc.Pick(lang, "Bozuk XML yapısı", "Malformed XML", "Beschädigte XML", "XML dañado");
                        pkg.Errors.Add(Loc.Pick(lang, "VOLINDEX XML dosyası bozuk / okunamadı: ", "Malformed VOLINDEX XML: ", "Beschädigte VOLINDEX-XML: ", "XML de VOLINDEX dañado: ") + ex.Message);
                    }
                }
            }

            // ==================== SCAN REMAINING XML METADATA FOR PKL & CPL ====================
            HashSet<string> amFlaggedPklRelPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            HashSet<string> amReferencedNonBinaryRelPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var kv in amAssets)
            {
                foreach (var ck in kv.Value.Chunks)
                {
                    VirtualPkgEntry re = resolveChunkEntry(amRelDir, ck.Key);
                    if (re != null)
                    {
                        if (kv.Value.FlaggedPackingList)
                            amFlaggedPklRelPaths.Add(re.RelativePath);
                        string eLow = Path.GetExtension(re.FileName).ToLowerInvariant();
                        if (eLow != ".mxf" && eLow != ".ttf" && eLow != ".otf" && eLow != ".png" && eLow != ".jpg" && re.SizeBytes > 0 && re.SizeBytes <= 20 * 1024 * 1024)
                            amReferencedNonBinaryRelPaths.Add(re.RelativePath);
                    }
                }
            }

            List<Tuple<VirtualPkgEntry, XmlDocument>> pklDocs = new List<Tuple<VirtualPkgEntry, XmlDocument>>();
            List<Tuple<VirtualPkgEntry, string>> brokenPklFiles = new List<Tuple<VirtualPkgEntry, string>>();
            List<Tuple<VirtualPkgEntry, XmlDocument>> cplDocs = new List<Tuple<VirtualPkgEntry, XmlDocument>>();
            List<Tuple<VirtualPkgEntry, string>> brokenCplFiles = new List<Tuple<VirtualPkgEntry, string>>();

            foreach (var entry in pkgEntries)
            {
                if (amEntry != null && string.Equals(entry.RelativePath, amEntry.RelativePath, StringComparison.OrdinalIgnoreCase)) continue;
                if (volEntry != null && string.Equals(entry.RelativePath, volEntry.RelativePath, StringComparison.OrdinalIgnoreCase)) continue;

                string ext = Path.GetExtension(entry.FileName).ToLowerInvariant();
                string fnUp = entry.FileName.ToUpperInvariant();
                bool isFlaggedPkl = amFlaggedPklRelPaths.Contains(entry.RelativePath);
                bool looksPklName = fnUp.StartsWith("PKL", StringComparison.Ordinal) || ext == ".pkl" || isFlaggedPkl;
                bool looksCplName = fnUp.StartsWith("CPL", StringComparison.Ordinal) || ext == ".cpl";
                bool inspectAsXml = ext == ".xml" || looksPklName || looksCplName || amReferencedNonBinaryRelPaths.Contains(entry.RelativePath);

                if (!inspectAsXml) continue;

                if (entry.SizeBytes <= 0)
                {
                    if (looksPklName) brokenPklFiles.Add(Tuple.Create(entry, "0 bytes (empty file)"));
                    else if (looksCplName) brokenCplFiles.Add(Tuple.Create(entry, "0 bytes (empty file)"));
                    continue;
                }
                if (entry.SizeBytes > 25 * 1024 * 1024) continue;

                try
                {
                    byte[] raw = entry.ReadBytes();
                    if (raw == null || raw.Length == 0)
                    {
                        if (looksPklName) brokenPklFiles.Add(Tuple.Create(entry, "Unreadable XML content"));
                        else if (looksCplName) brokenCplFiles.Add(Tuple.Create(entry, "Unreadable XML content"));
                        continue;
                    }
                    XmlDocument xdoc = LoadXmlBytesStrict(raw);
                    string rootLocal = xdoc.DocumentElement != null ? (xdoc.DocumentElement.LocalName ?? "") : "";
                    if (rootLocal == "PackingList")
                        pklDocs.Add(Tuple.Create(entry, xdoc));
                    else if (rootLocal == "CompositionPlaylist")
                        cplDocs.Add(Tuple.Create(entry, xdoc));
                    else if (isFlaggedPkl)
                        brokenPklFiles.Add(Tuple.Create(entry, "Expected <PackingList>, found <" + rootLocal + ">"));
                }
                catch (Exception ex)
                {
                    if (looksPklName) brokenPklFiles.Add(Tuple.Create(entry, ex.Message));
                    else if (looksCplName) brokenCplFiles.Add(Tuple.Create(entry, ex.Message));
                }
            }

            // ==================== 3) PKL (PACKING LIST) ====================
            Dictionary<string, QuickPklAssetInfo> pklAssetsById = new Dictionary<string, QuickPklAssetInfo>(StringComparer.OrdinalIgnoreCase);

            if (pklDocs.Count == 0 && brokenPklFiles.Count == 0)
            {
                pkg.Pkl.Present = false;
                pkg.Pkl.Valid = false;
                pkg.Pkl.State = "error";
                pkg.Pkl.FileName = "-";
                pkg.Pkl.BadgeText = badgeMiss;
                pkg.Pkl.SummaryText = Loc.Pick(lang, "PKL dosyası yok!", "PKL file missing!", "PKL-Datei fehlt!", "¡Falta archivo PKL!");
                pkg.Errors.Add(Loc.Pick(lang,
                    "PKL (Packing List) dosyası bulunamadı! PKL olmayan bir DCP paketi hiçbir sinema sunucusuna yüklenemez (ingest edilemez) ve oynatılamaz.",
                    "PKL (Packing List) file is missing! A DCP package without a PKL cannot be ingested or played on any cinema server.",
                    "PKL-Datei (Packing List) fehlt! Ein DCP ohne PKL kann auf keinem Kinoserver eingespielt oder abgespielt werden.",
                    "¡Falta el archivo PKL (Packing List)! Un DCP sin PKL no puede ingerirse ni reproducirse en ningún servidor de cine."));
            }
            else
            {
                pkg.Pkl.Present = true;
                pkg.Pkl.FileName = pklDocs.Count > 0
                    ? (pklDocs.Count == 1 ? pklDocs[0].Item1.FileName : string.Format("{0} (+{1})", pklDocs[0].Item1.FileName, pklDocs.Count - 1))
                    : brokenPklFiles[0].Item1.FileName;

                bool pklOk = brokenPklFiles.Count == 0;
                bool anyPklSigned = false;
                foreach (var bp in brokenPklFiles)
                {
                    pkg.Errors.Add(string.Format(
                        Loc.Pick(lang, "PKL XML dosyası bozuk ({0}): {1}", "Malformed PKL XML ({0}): {1}", "Beschädigte PKL-XML ({0}): {1}", "XML de PKL dañado ({0}): {1}"),
                        bp.Item1.FileName, bp.Item2));
                }

                List<string> pklMissingDiskFiles = new List<string>();
                List<string> pklSizeMismatches = new List<string>();
                List<string> pklMissingInAm = new List<string>();
                int badHashCount = 0;

                foreach (var pTuple in pklDocs)
                {
                    VirtualPkgEntry pEntry = pTuple.Item1;
                    XmlDocument pDoc = pTuple.Item2;
                    string pNs = pDoc.DocumentElement.NamespaceURI ?? "";
                    string pStd = pNs.Contains("smpte-ra") ? "SMPTE" : ((pNs.Contains("digicine") || pNs.Contains("PROTO-ASDCP")) ? "Interop" : "");
                    if (string.IsNullOrEmpty(pStd))
                    {
                        pklOk = false;
                        pkg.Errors.Add(string.Format(Loc.Pick(lang, "PKL ({0}) XML isim alanı (xmlns) geçersiz.", "PKL ({0}) has an invalid XML namespace.", "PKL ({0}) hat einen ungültigen XML-Namespace.", "PKL ({0}) tiene un espacio de nombres XML inválido."), pEntry.FileName));
                    }
                    else
                    {
                        if (pkg.Standard == "-") pkg.Standard = pStd;
                        if (!string.IsNullOrEmpty(amStandard) && !string.Equals(amStandard, pStd, StringComparison.OrdinalIgnoreCase))
                        {
                            pklOk = false;
                            pkg.Errors.Add(string.Format(
                                Loc.Pick(lang, "PKL ({0}) standardı ({1}) ile ASSETMAP standardı ({2}) uyuşmuyor!", "PKL ({0}) standard ({1}) mismatches ASSETMAP standard ({2})!", "PKL ({0}) Standard ({1}) weicht von ASSETMAP ({2}) ab!", "¡El estándar de PKL ({0}: {1}) no coincide con ASSETMAP ({2})!"),
                                pEntry.FileName, pStd, amStandard));
                        }
                    }

                    string pklId = "";
                    foreach (XmlNode ch in pDoc.DocumentElement.ChildNodes)
                    {
                        if (ch.LocalName == "Id" && string.IsNullOrEmpty(pklId))
                            pklId = MediablockParser.CleanUuid(ch.InnerText);
                    }
                    if (!IsValidUuidString(pklId))
                    {
                        pklOk = false;
                        pkg.Errors.Add(string.Format(Loc.Pick(lang, "PKL ({0}) geçerli bir <Id> UUID değerine sahip değil.", "PKL ({0}) is missing a valid <Id> UUID.", "PKL ({0}) hat keine gültige <Id>-UUID.", "PKL ({0}) no tiene un UUID <Id> válido."), pEntry.FileName));
                    }
                    else if (pkg.AssetMap.Present && amAssets.Count > 0 && !amAssets.ContainsKey(pklId))
                    {
                        pklOk = false;
                        pkg.Errors.Add(string.Format(
                            Loc.Pick(lang, "PKL dosyası ({0}) ASSETMAP varlık haritasında kayıtlı değil!", "PKL file ({0}) is not registered in ASSETMAP!", "PKL-Datei ({0}) ist nicht in der ASSETMAP registriert!", "¡El archivo PKL ({0}) no está registrado en ASSETMAP!"),
                            pEntry.FileName));
                    }

                    bool hasSig, sigValid;
                    CheckXmlDigitalSignature(pDoc, out hasSig, out sigValid);
                    if (hasSig)
                    {
                        anyPklSigned = true;
                        if (!sigValid)
                        {
                            pklOk = false;
                            pkg.Errors.Add(string.Format(
                                Loc.Pick(lang, "PKL ({0}) dijital X.509 imzası bozuk veya dosya değiştirilmiş!", "PKL ({0}) X.509 digital signature is invalid / tampered!", "Digitale X.509-Signatur der PKL ({0}) ist ungültig!", "¡La firma digital X.509 de PKL ({0}) no es válida!"),
                                pEntry.FileName));
                        }
                    }

                    int thisPklAssetCount = 0;
                    foreach (XmlNode n in pDoc.GetElementsByTagName("*"))
                    {
                        if (n.LocalName != "Asset") continue;
                        thisPklAssetCount++;
                        QuickPklAssetInfo pai = new QuickPklAssetInfo { SourcePklFile = pEntry.FileName };
                        bool hasSize = false;
                        foreach (XmlNode ch in n.ChildNodes)
                        {
                            if (ch.LocalName == "Id") pai.Id = MediablockParser.CleanUuid(ch.InnerText);
                            else if (ch.LocalName == "Hash") pai.HashBase64 = (ch.InnerText ?? "").Trim();
                            else if (ch.LocalName == "Size") hasSize = long.TryParse((ch.InnerText ?? "").Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out pai.Size);
                            else if (ch.LocalName == "OriginalFileName") pai.OriginalFileName = (ch.InnerText ?? "").Trim();
                        }

                        if (!IsValidUuidString(pai.Id) || !hasSize || pai.Size <= 0)
                        {
                            pklOk = false;
                            pkg.Errors.Add(string.Format(Loc.Pick(lang, "PKL ({0}) içinde eksik UUID veya geçersiz <Size> içeren varlık kaydı var.", "PKL ({0}) contains an <Asset> with invalid UUID or <Size>.", "PKL ({0}) enthält ein <Asset> mit ungültiger UUID oder <Size>.", "PKL ({0}) contiene un <Asset> con UUID o <Size> inválido."), pEntry.FileName));
                            continue;
                        }
                        if (!IsValidShaDigestBase64(pai.HashBase64))
                        {
                            pklOk = false;
                            badHashCount++;
                        }

                        pklAssetsById[pai.Id] = pai;

                        if (amAssets.Count > 0)
                        {
                            QuickAmAssetInfo amHit;
                            if (!amAssets.TryGetValue(pai.Id, out amHit))
                            {
                                string lbl = !string.IsNullOrEmpty(pai.OriginalFileName) ? pai.OriginalFileName : pai.Id;
                                pklMissingInAm.Add(lbl);
                            }
                            else
                            {
                                long actualBytes;
                                if (!amResolvedBytesById.TryGetValue(pai.Id, out actualBytes))
                                {
                                    string lbl = !string.IsNullOrEmpty(pai.OriginalFileName)
                                        ? pai.OriginalFileName
                                        : Path.GetFileName(NormalizeRelVirtualPath(amHit.Chunks[0].Key));
                                    string lblUp = (lbl ?? "").ToUpperInvariant();
                                    // If the only missing file is the CPL itself (and 0 CPLs exist), let the CPL pillar own the missing-CPL error cleanly
                                    bool isMissingCplXml = cplDocs.Count == 0 && brokenCplFiles.Count == 0 &&
                                        (lblUp.StartsWith("CPL", StringComparison.Ordinal) || lblUp.EndsWith(".CPL", StringComparison.Ordinal));
                                    if (!isMissingCplXml && !pklMissingDiskFiles.Contains(lbl, StringComparer.OrdinalIgnoreCase))
                                        pklMissingDiskFiles.Add(lbl);
                                }
                                else if (actualBytes != pai.Size)
                                {
                                    string lbl = !string.IsNullOrEmpty(pai.OriginalFileName)
                                        ? pai.OriginalFileName
                                        : Path.GetFileName(NormalizeRelVirtualPath(amHit.Chunks[0].Key));
                                    pklSizeMismatches.Add(string.Format("{0} ({1} B != PKL {2} B)", lbl, actualBytes, pai.Size));
                                }
                            }
                        }
                    }

                    if (thisPklAssetCount == 0)
                    {
                        pklOk = false;
                        pkg.Errors.Add(string.Format(Loc.Pick(lang, "PKL ({0}) içinde hiçbir varlık (<Asset>) kaydı bulunmuyor!", "PKL ({0}) contains zero <Asset> entries!", "PKL ({0}) enthält keine <Asset>-Einträge!", "¡PKL ({0}) no contiene ningún activo (<Asset>)!"), pEntry.FileName));
                    }
                }

                if (badHashCount > 0)
                {
                    pklOk = false;
                    pkg.Errors.Add(string.Format(
                        Loc.Pick(lang, "PKL içinde {0} varlığın SHA-1 <Hash> özeti eksik veya geçersiz Base64 biçiminde!", "{0} asset(s) in PKL have missing or malformed Base64 SHA-1 <Hash> values!", "{0} Eintrag/Einträge in der PKL haben ungültige Base64-SHA-1-Prüfsummen!", "¡{0} activo(s) en PKL tienen valores <Hash> SHA-1 Base64 faltantes o dañados!"),
                        badHashCount));
                }
                if (pklMissingInAm.Count > 0)
                {
                    pklOk = false;
                    pkg.Errors.Add(string.Format(
                        Loc.Pick(lang, "PKL içinde yer alan {0} varlık ASSETMAP içinde tanımlı değil: {1}", "{0} asset(s) listed in PKL are missing from ASSETMAP: {1}", "{0} in der PKL gelistete Medien fehlen in der ASSETMAP: {1}", "{0} activo(s) del PKL no figuran en ASSETMAP: {1}"),
                        pklMissingInAm.Count, string.Join(", ", pklMissingInAm.Take(3))));
                }
                if (pklMissingDiskFiles.Count > 0)
                {
                    pklOk = false;
                    pkg.Errors.Add(string.Format(
                        Loc.Pick(lang, "PKL içinde listelenen {0} varlık dosyası klasörde eksik: {1}", "{0} asset file(s) listed in PKL are missing on disk: {1}", "{0} in der PKL gelistete Datei(en) fehlen im Ordner: {1}", "Faltan en disco {0} archivo(s) listados en PKL: {1}"),
                        pklMissingDiskFiles.Count, string.Join(", ", pklMissingDiskFiles.Take(4))));
                }
                if (pklSizeMismatches.Count > 0)
                {
                    pklOk = false;
                    pkg.Errors.Add(string.Format(
                        Loc.Pick(lang, "PKL dosya boyutu uyuşmazlığı (yarım kopyalanmış / bozuk dosya): {0}", "File size mismatch against PKL (incomplete copy / corrupted file): {0}", "Dateigröße weicht von PKL ab (unvollständige Kopie / defekt): {0}", "Tamaño en disco no coincide con PKL (copia incompleta / dañado): {0}"),
                        string.Join(", ", pklSizeMismatches.Take(3))));
                }

                pkg.Pkl.Valid = pklOk;
                pkg.Pkl.State = pklOk ? "ok" : "error";
                pkg.Pkl.BadgeText = pklOk ? badgeOk : badgeErr;
                pkg.Pkl.SummaryText = pklOk
                    ? string.Format(
                        Loc.Pick(lang, "{0} varlık · Boyutlar tam{1}", "{0} assets · Sizes matched{1}", "{0} Medien · Größen OK{1}", "{0} activos · Tamaños OK{1}"),
                        pklAssetsById.Count,
                        anyPklSigned ? Loc.Pick(lang, " · İmzalı", " · Signed", " · Signiert", " · Firmado") : "")
                    : Loc.Pick(lang, "PKL bütünlük / yapı hatası!", "PKL structure / size error!", "PKL-Struktur-/Größenfehler!", "¡Error de estructura/tamaño PKL!");
            }

            // ==================== 4) CPL (COMPOSITION PLAYLIST) ====================
            if (cplDocs.Count == 0 && brokenCplFiles.Count == 0)
            {
                pkg.Cpl.Present = false;
                pkg.Cpl.Valid = false;
                pkg.Cpl.State = "error";
                pkg.Cpl.FileName = "-";
                pkg.Cpl.BadgeText = badgeMiss;
                pkg.Cpl.SummaryText = Loc.Pick(lang, "CPL kurgu dosyası yok!", "CPL file missing!", "CPL-Datei fehlt!", "¡Falta archivo CPL!");
                pkg.Errors.Add(Loc.Pick(lang,
                    "CPL (Composition Playlist) dosyası bulunamadı! Oynatılabilir kurgu dosyası olmayan bir DCP çalıştırılamaz.",
                    "CPL (Composition Playlist) file is missing! A DCP cannot be played without a valid CompositionPlaylist.",
                    "CPL-Datei (Composition Playlist) fehlt! Ein DCP ist ohne CPL nicht abspielbar.",
                    "¡Falta el archivo CPL (Composition Playlist)! Un DCP no puede reproducirse sin un CPL."));
            }
            else
            {
                pkg.Cpl.Present = true;
                pkg.Cpl.FileName = cplDocs.Count > 0
                    ? (cplDocs.Count == 1 ? cplDocs[0].Item1.FileName : string.Format("{0} (+{1})", cplDocs[0].Item1.FileName, cplDocs.Count - 1))
                    : brokenCplFiles[0].Item1.FileName;

                bool cplOk = brokenCplFiles.Count == 0;
                foreach (var bc in brokenCplFiles)
                {
                    pkg.Errors.Add(string.Format(
                        Loc.Pick(lang, "CPL XML dosyası bozuk ({0}): {1}", "Malformed CPL XML ({0}): {1}", "Beschädigte CPL-XML ({0}): {1}", "XML de CPL dañado ({0}): {1}"),
                        bc.Item1.FileName, bc.Item2));
                }

                Dictionary<string, string> lookupMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                if (combinedDiskAssetMap != null)
                    foreach (var kv in combinedDiskAssetMap) lookupMap[kv.Key] = kv.Value;
                foreach (var kv in localDiskAssetMap) lookupMap[kv.Key] = kv.Value;

                Dictionary<string, string> ownIdMapForPkgType = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (var kv in amAssets)
                    ownIdMapForPkgType[kv.Key] = localDiskAssetMap.TryGetValue(kv.Key, out string dp) ? dp : kv.Key;

                bool anyVfDetected = false;
                foreach (var cTuple in cplDocs)
                {
                    VirtualPkgEntry cEntry = cTuple.Item1;
                    XmlDocument cDoc = cTuple.Item2;

                    string cNs = cDoc.DocumentElement.NamespaceURI ?? "";
                    string cStd = cNs.Contains("smpte-ra") ? "SMPTE" : ((cNs.Contains("digicine") || cNs.Contains("PROTO-ASDCP")) ? "Interop" : "");
                    if (string.IsNullOrEmpty(cStd))
                    {
                        cplOk = false;
                        pkg.Errors.Add(string.Format(Loc.Pick(lang, "CPL ({0}) XML isim alanı (xmlns) geçersiz.", "CPL ({0}) has an invalid XML namespace.", "CPL ({0}) hat einen ungültigen XML-Namespace.", "CPL ({0}) tiene un espacio de nombres XML inválido."), cEntry.FileName));
                    }
                    else
                    {
                        if (pkg.Standard == "-") pkg.Standard = cStd;
                        if (!string.IsNullOrEmpty(amStandard) && !string.Equals(amStandard, cStd, StringComparison.OrdinalIgnoreCase))
                        {
                            cplOk = false;
                            pkg.Errors.Add(string.Format(
                                Loc.Pick(lang, "CPL ({0}) standardı ({1}) ile ASSETMAP standardı ({2}) uyuşmuyor!", "CPL ({0}) standard ({1}) mismatches ASSETMAP standard ({2})!", "CPL ({0}) Standard ({1}) weicht von ASSETMAP ({2}) ab!", "¡El estándar de CPL ({0}: {1}) no coincide con ASSETMAP ({2})!"),
                                cEntry.FileName, cStd, amStandard));
                        }
                    }

                    bool hasSig, sigValid;
                    CheckXmlDigitalSignature(cDoc, out hasSig, out sigValid);
                    if (hasSig && !sigValid)
                    {
                        cplOk = false;
                        pkg.Errors.Add(string.Format(
                            Loc.Pick(lang, "CPL ({0}) dijital X.509 imzası bozuk veya dosya değiştirilmiş!", "CPL ({0}) X.509 digital signature is invalid / tampered!", "Digitale X.509-Signatur der CPL ({0}) ist ungültig!", "¡La firma digital X.509 de CPL ({0}) no es válida!"),
                            cEntry.FileName));
                    }

                    string pseudoPath = !string.IsNullOrEmpty(cEntry.DiskPath)
                        ? cEntry.DiskPath
                        : Path.Combine(packagePath.StartsWith("zip://", StringComparison.OrdinalIgnoreCase) ? GetZipTempDir() : packagePath, cEntry.FileName);

                    CplAnalysisItem parsedCpl = TryParseCplXml(
                        cDoc,
                        pseudoPath,
                        lookupMap.Count > 0 ? lookupMap : null,
                        lang,
                        ownIdMapForPkgType.Count > 0 ? ownIdMapForPkgType : null);

                    if (parsedCpl == null)
                    {
                        cplOk = false;
                        pkg.Errors.Add(string.Format(Loc.Pick(lang, "CPL ({0}) ayrıştırılamadı.", "Failed to parse CPL ({0}).", "CPL ({0}) konnte nicht gelesen werden.", "No se pudo analizar CPL ({0})."), cEntry.FileName));
                        continue;
                    }

                    parsedCpl.FileName = cEntry.FileName;
                    parsedCpl.SourcePackagePath = packagePath;
                    parsedCpl.IsStandaloneCplFile = false;
                    if (parsedCpl.PackageType == "VF") anyVfDetected = true;

                    if (!IsValidUuidString(parsedCpl.CplId))
                    {
                        cplOk = false;
                        pkg.Errors.Add(string.Format(Loc.Pick(lang, "CPL ({0}) geçerli bir <Id> UUID değerine sahip değil.", "CPL ({0}) has an invalid <Id> UUID.", "CPL ({0}) hat keine gültige <Id>-UUID.", "CPL ({0}) no tiene un UUID <Id> válido."), cEntry.FileName));
                    }
                    if (parsedCpl.ReelCount <= 0 || parsedCpl.TotalFrames <= 0)
                    {
                        cplOk = false;
                        pkg.Errors.Add(string.Format(Loc.Pick(lang, "CPL ({0}) içinde oynatılabilir görüntü makarası (<Reel>) bulunmuyor!", "CPL ({0}) has zero playable picture reels!", "CPL ({0}) enthält keine abspielbaren Bild-Reels!", "¡CPL ({0}) no contiene bobinas de imagen reproducibles!"), cEntry.FileName));
                    }

                    // Check reel picture/sound duration sync inside CPL
                    int rIdx = 0;
                    foreach (XmlNode rNode in cDoc.GetElementsByTagName("*"))
                    {
                        if (rNode.LocalName != "Reel") continue;
                        rIdx++;
                        long? picD = null, sndD = null, subD = null;
                        foreach (XmlNode rc in rNode.ChildNodes)
                        {
                            if (rc.LocalName != "AssetList") continue;
                            foreach (XmlNode ast in rc.ChildNodes)
                            {
                                if (DeepDcpValidator.IsInlineNonFileCplAsset(ast)) continue;
                                long dVal = 0, iDur = 0, ePt = 0;
                                bool hasD = false;
                                string rAid = "";
                                foreach (XmlNode pr in ast.ChildNodes)
                                {
                                    if (pr.LocalName == "Id") rAid = MediablockParser.CleanUuid(pr.InnerText);
                                    else if (pr.LocalName == "Duration") hasD = long.TryParse((pr.InnerText ?? "").Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out dVal);
                                    else if (pr.LocalName == "IntrinsicDuration") long.TryParse((pr.InnerText ?? "").Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out iDur);
                                    else if (pr.LocalName == "EntryPoint") long.TryParse((pr.InnerText ?? "").Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out ePt);
                                }
                                if (!hasD && iDur > 0) dVal = Math.Max(0L, iDur - ePt);
                                if (ast.LocalName.Contains("Picture")) picD = dVal;
                                else if (ast.LocalName == "MainSound") sndD = dVal;
                                else if (ast.LocalName == "MainSubtitle" || ast.LocalName.Contains("ClosedCaption")) subD = dVal;

                                // If this reel asset exists in local ASSETMAP, it MUST also exist in local PKL!
                                if (!string.IsNullOrEmpty(rAid) && amAssets.ContainsKey(rAid) && pklAssetsById.Count > 0 && !pklAssetsById.ContainsKey(rAid))
                                {
                                    cplOk = false;
                                    pkg.Errors.Add(string.Format(
                                        Loc.Pick(lang,
                                            "CPL ({0}) Makara {1} varlığı ({2}) ASSETMAP içinde var ancak PKL paketleme listesinde kayıtlı değil!",
                                            "CPL ({0}) Reel {1} asset ({2}) is in ASSETMAP but missing from PKL!",
                                            "CPL ({0}) Reel {1} Medium ({2}) ist in ASSETMAP, fehlt aber in der PKL!",
                                            "¡El activo ({2}) de la Bobina {1} en CPL ({0}) está en ASSETMAP pero falta en PKL!"),
                                        cEntry.FileName, rIdx, ast.LocalName));
                                }
                            }
                        }
                        if (picD.HasValue && sndD.HasValue && picD.Value != sndD.Value)
                        {
                            cplOk = false;
                            pkg.Errors.Add(string.Format(
                                Loc.Pick(lang, "CPL ({0}) Makara {1} görüntü ({2} kare) ve ses ({3} kare) süreleri eşit değil!", "CPL ({0}) Reel {1} picture ({2}) and sound ({3}) frame durations mismatch!", "CPL ({0}) Reel {1} Bild- ({2}) und Tondauer ({3}) stimmen nicht überein!", "¡Duración desigual de imagen ({2}) y sonido ({3}) en Bobina {1} de CPL ({0})!"),
                                cEntry.FileName, rIdx, picD.Value, sndD.Value));
                        }
                        if (picD.HasValue && subD.HasValue && subD.Value > picD.Value)
                        {
                            cplOk = false;
                            pkg.Errors.Add(string.Format(
                                Loc.Pick(lang, "CPL ({0}) Makara {1} altyazı süresi ({2}) görüntü süresini ({3}) aşıyor!", "CPL ({0}) Reel {1} subtitle duration ({2}) exceeds picture duration ({3})!", "CPL ({0}) Reel {1} Untertiteldauer ({2}) überschreitet Bilddauer ({3})!", "¡La duración del subtítulo ({2}) supera la imagen ({3}) en Bobina {1} de CPL ({0})!"),
                                cEntry.FileName, rIdx, subD.Value, picD.Value));
                        }
                    }

                    // CPL itself must be registered in ASSETMAP and PKL
                    if (amAssets.Count > 0 && IsValidUuidString(parsedCpl.CplId) && !amAssets.ContainsKey(parsedCpl.CplId))
                    {
                        cplOk = false;
                        pkg.Errors.Add(string.Format(
                            Loc.Pick(lang, "CPL dosyası ({0}) ASSETMAP varlık haritasında kayıtlı değil!", "CPL file ({0}) is not registered in ASSETMAP!", "CPL-Datei ({0}) ist nicht in der ASSETMAP registriert!", "¡El archivo CPL ({0}) no está registrado en ASSETMAP!"),
                            cEntry.FileName));
                    }
                    if (pklAssetsById.Count > 0 && IsValidUuidString(parsedCpl.CplId))
                    {
                        QuickPklAssetInfo cplPklEntry;
                        if (!pklAssetsById.TryGetValue(parsedCpl.CplId, out cplPklEntry))
                        {
                            cplOk = false;
                            pkg.Errors.Add(string.Format(
                                Loc.Pick(lang, "CPL dosyası ({0}) PKL paketleme listesinde kayıtlı değil!", "CPL file ({0}) is not listed in PKL!", "CPL-Datei ({0}) fehlt in der PKL-Paketliste!", "¡El archivo CPL ({0}) no figura en el PKL!"),
                                cEntry.FileName));
                        }
                        else if (cplPklEntry.Size > 0 && cEntry.SizeBytes != cplPklEntry.Size)
                        {
                            cplOk = false;
                            pkg.Errors.Add(string.Format(
                                Loc.Pick(lang, "CPL ({0}) dosya boyutu ({1} B) PKL kaydıyla ({2} B) uyuşmuyor!", "CPL ({0}) file size ({1} B) mismatches PKL record ({2} B)!", "CPL ({0}) Dateigröße ({1} B) weicht von PKL ({2} B) ab!", "¡El tamaño de CPL ({0}: {1} B) no coincide con PKL ({2} B)!"),
                                cEntry.FileName, cEntry.SizeBytes, cplPklEntry.Size));
                        }
                    }

                    parsedPackageCpls.Add(parsedCpl);
                }

                if (anyVfDetected) pkg.PackageType = "VF";
                pkg.Cpl.Valid = cplOk && parsedPackageCpls.Count > 0;
                pkg.Cpl.State = pkg.Cpl.Valid ? "ok" : "error";
                pkg.Cpl.BadgeText = pkg.Cpl.Valid ? badgeOk : badgeErr;
                pkg.Cpl.SummaryText = pkg.Cpl.Valid
                    ? string.Format(
                        Loc.Pick(lang, "{0} CPL · {1} · Kayıtlı", "{0} CPL · {1} · Registered", "{0} CPL · {1} · Registriert", "{0} CPL · {1} · Registrado"),
                        parsedPackageCpls.Count, pkg.PackageType)
                    : Loc.Pick(lang, "CPL geçersiz / kayıt dışı!", "CPL invalid / unregistered!", "CPL ungültig / nicht registriert!", "¡CPL inválido / no registrado!");
            }

            pkg.ErrorCount = pkg.Errors.Count;
            pkg.WarningCount = pkg.Warnings.Count;
            pkg.HasWarnings = pkg.WarningCount > 0;
            pkg.Valid = pkg.ErrorCount == 0 &&
                        pkg.AssetMap.Present && pkg.AssetMap.Valid &&
                        pkg.VolIndex.Present && pkg.VolIndex.Valid &&
                        pkg.Pkl.Present && pkg.Pkl.Valid &&
                        pkg.Cpl.Present && pkg.Cpl.Valid;

            if (pkg.Valid)
            {
                pkg.StatusBadgeText = pkg.HasWarnings
                    ? Loc.Pick(lang, "⚠ Geçerli DCP (Uyarı Var)", "⚠ Valid DCP (With Warnings)", "⚠ Gültiges DCP (Hinweise)", "⚠ DCP Válido (Con Avisos)")
                    : Loc.Pick(lang, "✓ Geçerli DCP Yapısı", "✓ Valid DCP Structure", "✓ Gültige DCP-Struktur", "✓ Estructura DCP Válida");
            }
            else
            {
                List<string> badPillars = new List<string>();
                if (!pkg.AssetMap.Present || !pkg.AssetMap.Valid) badPillars.Add("ASSETMAP");
                if (!pkg.VolIndex.Present || !pkg.VolIndex.Valid) badPillars.Add("VOLINDEX");
                if (!pkg.Pkl.Present || !pkg.Pkl.Valid) badPillars.Add("PKL");
                if (!pkg.Cpl.Present || !pkg.Cpl.Valid) badPillars.Add("CPL");
                pkg.StatusBadgeText = string.Format(
                    Loc.Pick(lang, "✗ Hatalı DCP ({0})", "✗ Invalid DCP ({0})", "✗ Fehlerhaftes DCP ({0})", "✗ DCP Inválido ({0})"),
                    string.Join(", ", badPillars));
            }

            return pkg;
        }

        private SimpleAnalysisResponse BuildResponse(string lang)
        {
            SimpleAnalysisResponse res = new SimpleAnalysisResponse();
            long totalBytes = 0;

            string statusOkTxt = Loc.Pick(lang, "Okundu", "Parsed", "Gelesen", "Leído");
            string statusValidPkgTxt = Loc.Pick(lang, "Geçerli", "Valid", "Gültig", "Válido");
            string statusErrTxt = Loc.Pick(lang, "Hatalı", "Invalid", "Fehlerhaft", "Inválido");
            string statusSkipTxt = Loc.Pick(lang, "Atlandı", "Skipped", "Übersprungen", "Omitido");

            // Pre-scan ASSETMAPs across all loaded DCP package directories & standalone CPL directories so OV MXF headers resolve for VF CPLs
            Dictionary<string, string> combinedAssetMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            HashSet<string> scannedDirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string pkgDir in _loadedPackageDirs)
            {
                if (!string.IsNullOrEmpty(pkgDir) && Directory.Exists(pkgDir) && scannedDirs.Add(pkgDir))
                {
                    foreach (var kv in ScanAdjacentAssetMap(pkgDir))
                    {
                        if (!combinedAssetMap.ContainsKey(kv.Key))
                            combinedAssetMap[kv.Key] = kv.Value;
                    }
                }
            }
            foreach (string p in _loadedPaths)
            {
                if (!File.Exists(p)) continue;
                string d = Path.GetDirectoryName(p);
                if (!string.IsNullOrEmpty(d) && scannedDirs.Add(d))
                {
                    foreach (var kv in ScanAdjacentAssetMap(d))
                    {
                        if (!combinedAssetMap.ContainsKey(kv.Key))
                            combinedAssetMap[kv.Key] = kv.Value;
                    }
                }
            }

            // 1) Validate all loaded DCP Package Folders (4-pillar ASSETMAP + VOLINDEX + PKL + CPL check)
            foreach (string pkgDir in _loadedPackageDirs)
            {
                if (!Directory.Exists(pkgDir)) continue;
                long dirBytes;
                List<VirtualPkgEntry> entries = CollectDiskPackageEntries(pkgDir, out dirBytes);
                totalBytes += dirBytes;
                string folderName = Path.GetFileName(pkgDir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
                if (string.IsNullOrEmpty(folderName)) folderName = pkgDir;

                List<CplAnalysisItem> pkgCpls;
                DcpPackageQuickCheckItem pkgItem = ValidateDcpPackageQuick(
                    pkgDir, pkgDir, folderName, false, entries, combinedAssetMap, lang, out pkgCpls);
                res.Packages.Add(pkgItem);
                res.Cpls.AddRange(pkgCpls);

                res.Files.Add(new LoadedFileItem
                {
                    Id = pkgDir,
                    FilePath = pkgDir,
                    FileName = folderName,
                    Kind = "DCP",
                    SizeBytes = dirBytes,
                    SizeHuman = MediablockParser.FormatBytes(dirBytes),
                    MetaSummary = BuildPackageFileRowSummary(pkgItem, lang),
                    StatusText = pkgItem.Valid ? statusValidPkgTxt : statusErrTxt,
                    Valid = pkgItem.Valid
                });
            }

            // 2) Validate all loaded Zipped DCP Packages
            foreach (var zPkg in _loadedZipPackages)
            {
                if (!File.Exists(zPkg.ZipPath)) continue;
                long zipBytes;
                List<VirtualPkgEntry> entries = CollectZipPackageEntries(zPkg, out zipBytes);
                totalBytes += zipBytes;

                List<CplAnalysisItem> pkgCpls;
                DcpPackageQuickCheckItem pkgItem = ValidateDcpPackageQuick(
                    zPkg.PackageId, zPkg.PackageId, zPkg.DisplayName, true, entries, combinedAssetMap, lang, out pkgCpls);
                res.Packages.Add(pkgItem);
                res.Cpls.AddRange(pkgCpls);

                res.Files.Add(new LoadedFileItem
                {
                    Id = zPkg.PackageId,
                    FilePath = zPkg.PackageId,
                    FileName = zPkg.DisplayName,
                    Kind = "DCP",
                    SizeBytes = zipBytes,
                    SizeHuman = MediablockParser.FormatBytes(zipBytes),
                    MetaSummary = BuildPackageFileRowSummary(pkgItem, lang),
                    StatusText = pkgItem.Valid ? statusValidPkgTxt : statusErrTxt,
                    Valid = pkgItem.Valid
                });
            }

            // 3) Parse standalone individual files (KDMs, PEMs, standalone emailed CPL XMLs, or standalone PKL/ASSETMAP/VOLINDEX dropped from Desktop/Downloads)
            foreach (string path in _loadedPaths)
            {
                if (!File.Exists(path)) continue;
                FileInfo fi = new FileInfo(path);
                totalBytes += fi.Length;

                string ext = fi.Extension.ToLowerInvariant();
                string fnUp = fi.Name.ToUpperInvariant();
                bool parsed = false;

                if (ext == ".xml" || fnUp == "ASSETMAP" || fnUp == "VOLINDEX")
                {
                    try
                    {
                        XmlDocument doc = LoadXmlBytesStrict(File.ReadAllBytes(path));
                        string rootLocal = doc.DocumentElement != null ? (doc.DocumentElement.LocalName ?? "") : "";
                        Dictionary<string, string> ownDirMap = ScanAdjacentAssetMap(Path.GetDirectoryName(path));
                        Dictionary<string, string> lookupMap = combinedAssetMap.Count > 0 ? combinedAssetMap : ownDirMap;
                        CplAnalysisItem cpl = TryParseCplXml(doc, path, lookupMap, lang, ownDirMap);
                        if (cpl != null)
                        {
                            cpl.IsStandaloneCplFile = true;
                            res.Cpls.Add(cpl);
                            string encWord = cpl.Encrypted
                                ? Loc.Pick(lang, "Şifreli", "Encrypted", "Verschlüsselt", "Cifrado")
                                : Loc.Pick(lang, "Şifresiz", "Unencrypted", "Unverschlüsselt", "Sin cifrar");
                            res.Files.Add(new LoadedFileItem
                            {
                                Id = path,
                                FilePath = path,
                                FileName = fi.Name,
                                Kind = "CPL",
                                SizeBytes = fi.Length,
                                SizeHuman = MediablockParser.FormatBytes(fi.Length),
                                MetaSummary = string.Format("{0} · {1} {2} · {3} · {4}",
                                    MediablockParser.FormatBytes(fi.Length),
                                    cpl.Standard,
                                    cpl.PackageType,
                                    cpl.FrameRateText,
                                    encWord),
                                StatusText = statusOkTxt,
                                Valid = true
                            });
                            parsed = true;
                        }
                        else
                        {
                            KdmAnalysisItem kdm = TryParseKdmXml(doc, path, lang);
                            if (kdm != null)
                            {
                                res.Kdms.Add(kdm);
                                string tgtWord = Loc.Pick(lang, "Hedef", "Target", "Ziel", "Destino");
                                res.Files.Add(new LoadedFileItem
                                {
                                    Id = path,
                                    FilePath = path,
                                    FileName = fi.Name,
                                    Kind = "KDM",
                                    SizeBytes = fi.Length,
                                    SizeHuman = MediablockParser.FormatBytes(fi.Length),
                                    MetaSummary = string.Format("{0} · {1}: {2} ({3})",
                                        MediablockParser.FormatBytes(fi.Length),
                                        tgtWord,
                                        kdm.Mediablock.ModelLabel,
                                        kdm.Mediablock.SerialDisplay),
                                    StatusText = statusOkTxt,
                                    Valid = true
                                });
                                parsed = true;
                            }
                            else if (rootLocal == "PackingList" || rootLocal == "AssetMap" || rootLocal == "VolumeIndex")
                            {
                                string singleKind = rootLocal == "PackingList" ? "PKL" : (rootLocal == "AssetMap" ? "AMAP" : "VOL");
                                res.Files.Add(new LoadedFileItem
                                {
                                    Id = path,
                                    FilePath = path,
                                    FileName = fi.Name,
                                    Kind = singleKind,
                                    SizeBytes = fi.Length,
                                    SizeHuman = MediablockParser.FormatBytes(fi.Length),
                                    MetaSummary = MediablockParser.FormatBytes(fi.Length) + " · " + Loc.Pick(lang,
                                        "Tekil DCP üstverisi (Tam kontrol için DCP klasörünü ekleyin)",
                                        "Standalone DCP XML (Add full DCP folder for package check)",
                                        "Einzelne DCP-XML (Für Paketprüfung gesamten DCP-Ordner laden)",
                                        "XML DCP individual (Añada la carpeta DCP completa para validar)"),
                                    StatusText = statusOkTxt,
                                    Valid = true
                                });
                                parsed = true;
                            }
                        }
                    }
                    catch { }
                }

                if (!parsed)
                {
                    PemAnalysisItem pem = MediablockParser.TryParseCertificateFile(path, lang);
                    if (pem != null)
                    {
                        res.Pems.Add(pem);
                        res.Files.Add(new LoadedFileItem
                        {
                            Id = path,
                            FilePath = path,
                            FileName = fi.Name,
                            Kind = "PEM",
                            SizeBytes = fi.Length,
                            SizeHuman = MediablockParser.FormatBytes(fi.Length),
                            MetaSummary = string.Format("{0} · {1} {2} ({3})",
                                MediablockParser.FormatBytes(fi.Length),
                                pem.Mediablock.Manufacturer,
                                pem.Mediablock.ModelLabel,
                                pem.Mediablock.SerialDisplay),
                            StatusText = statusOkTxt,
                            Valid = true
                        });
                        parsed = true;
                    }
                }

                if (!parsed)
                {
                    res.Files.Add(new LoadedFileItem
                    {
                        Id = path,
                        FilePath = path,
                        FileName = fi.Name,
                        Kind = "OTHER",
                        SizeBytes = fi.Length,
                        SizeHuman = MediablockParser.FormatBytes(fi.Length),
                        MetaSummary = MediablockParser.FormatBytes(fi.Length) + " · " + Loc.Pick(lang, "Tanınmayan biçim", "Unrecognized format", "Unbekanntes Format", "Formato desconocido"),
                        StatusText = statusSkipTxt,
                        Valid = false
                    });
                }
            }

            List<SavedScreenPemView> vaultScreens = _vault != null ? _vault.GetViews(lang, ScreenPemVault.ALL_CINEMAS_ID) : new List<SavedScreenPemView>();
            List<SavedCinemaGroupView> vaultCinemas = _vault != null ? _vault.GetCinemaViews(lang) : new List<SavedCinemaGroupView>();
            string activeCid = _vault != null ? _vault.GetActiveCinemaId() : ScreenPemVault.ALL_CINEMAS_ID;
            var activeCinemaObj = vaultCinemas.FirstOrDefault(c => c.Id == activeCid);

            res.VaultCinemaCount = vaultCinemas.Count;
            res.VaultScreenCount = vaultScreens.Count;
            res.ActiveCinemaId = activeCid;
            res.ActiveCinemaName = activeCinemaObj != null ? activeCinemaObj.CinemaName : "";

            foreach (var pemItem in res.Pems)
            {
                SavedScreenPemView hitVault = ScreenPemVault.FindMatchingScreen(pemItem.Mediablock, vaultScreens);
                if (hitVault != null)
                {
                    pemItem.MatchedCinemaId = hitVault.CinemaId;
                    pemItem.MatchedCinemaName = hitVault.CinemaName;
                    pemItem.MatchedScreenId = hitVault.Id;
                    pemItem.MatchedScreenName = !string.IsNullOrEmpty(hitVault.FullDisplayName) ? hitVault.FullDisplayName : hitVault.ScreenName;
                }
            }

            foreach (var kdmItem in res.Kdms)
            {
                SavedScreenPemView hitVault = ScreenPemVault.FindMatchingScreen(kdmItem.Mediablock, vaultScreens);
                if (hitVault != null)
                {
                    kdmItem.MatchedCinemaId = hitVault.CinemaId;
                    kdmItem.MatchedCinemaName = hitVault.CinemaName;
                    kdmItem.MatchedScreenId = hitVault.Id;
                    kdmItem.MatchedScreenName = !string.IsNullOrEmpty(hitVault.FullDisplayName) ? hitVault.FullDisplayName : hitVault.ScreenName;
                    kdmItem.MatchedScreenShortName = hitVault.ScreenName;
                    kdmItem.MatchedScreenSortOrder = hitVault.SortOrder;
                    var fRow = res.Files.FirstOrDefault(f => f.Kind == "KDM" && string.Equals(f.FilePath, kdmItem.FilePath, StringComparison.OrdinalIgnoreCase));
                    if (fRow != null)
                    {
                        fRow.MetaSummary = string.Format("✓ {0} · {1} ({2})",
                            kdmItem.MatchedScreenName,
                            kdmItem.Mediablock.ModelLabel,
                            kdmItem.Mediablock.SerialDisplay);
                    }
                }
            }

            EvaluateCompatibility(res, vaultScreens, vaultCinemas, activeCid, lang);

            string fileUnit = Loc.Pick(lang, "dosya", "file(s)", "Datei(en)", "archivo(s)");
            if (res.Files.Count == 0)
            {
                res.TotalSummaryText = "0 " + fileUnit;
                res.BottomStatusText = Loc.Pick(lang,
                    "Analiz için DCP klasörü (OV/VF), CPL (.xml), KDM (.xml) veya .PEM dosyası ekleyin",
                    "Add DCP folders (OV/VF), CPL (.xml), KDM (.xml), or .PEM files to analyze",
                    "DCP-Ordner (OV/VF), CPL (.xml), KDM (.xml) oder .PEM-Dateien zur Analyse hinzufügen",
                    "Añada carpetas DCP (OV/VF), CPL (.xml), KDM (.xml) o .PEM para analizar");
            }
            else
            {
                List<string> counts = new List<string>();
                if (res.Packages.Count > 0) counts.Add(res.Packages.Count + " DCP");
                if (res.Cpls.Count > 0) counts.Add(res.Cpls.Count + " CPL");
                if (res.Kdms.Count > 0) counts.Add(res.Kdms.Count + " KDM");
                if (res.Pems.Count > 0) counts.Add(res.Pems.Count + " PEM");
                res.TotalSummaryText = string.Format("{0} {1} · {2}",
                    res.Files.Count,
                    fileUnit,
                    counts.Count > 0 ? string.Join(", ", counts) : MediablockParser.FormatBytes(totalBytes));

                string inspectedStr = string.Format(
                    Loc.Pick(lang, "{0} öğe incelendi", "{0} item(s) inspected", "{0} Element(e) geprüft", "{0} elemento(s) analizados"),
                    res.Files.Count);

                res.BottomStatusText = res.Compatibility.Visible
                    ? (inspectedStr + " · " + res.Compatibility.Headline)
                    : inspectedStr;
            }

            return res;
        }

        private static string BuildPackageFileRowSummary(DcpPackageQuickCheckItem pkg, string lang)
        {
            if (pkg.Valid)
            {
                string stdLbl = pkg.Standard != "-" ? (pkg.Standard + " " + pkg.PackageType) : pkg.PackageType;
                return stdLbl + " · ASSETMAP ✓ · VOLINDEX ✓ · PKL ✓ · CPL ✓";
            }
            List<string> failed = new List<string>();
            if (!pkg.AssetMap.Present) failed.Add("ASSETMAP " + Loc.Pick(lang, "eksik", "missing", "fehlt", "falta"));
            else if (!pkg.AssetMap.Valid) failed.Add("ASSETMAP " + Loc.Pick(lang, "hatalı", "invalid", "ungültig", "inválido"));
            if (!pkg.VolIndex.Present) failed.Add("VOLINDEX " + Loc.Pick(lang, "eksik", "missing", "fehlt", "falta"));
            else if (!pkg.VolIndex.Valid) failed.Add("VOLINDEX " + Loc.Pick(lang, "hatalı", "invalid", "ungültig", "inválido"));
            if (!pkg.Pkl.Present) failed.Add("PKL " + Loc.Pick(lang, "eksik", "missing", "fehlt", "falta"));
            else if (!pkg.Pkl.Valid) failed.Add("PKL " + Loc.Pick(lang, "hatalı", "invalid", "ungültig", "inválido"));
            if (!pkg.Cpl.Present) failed.Add("CPL " + Loc.Pick(lang, "eksik", "missing", "fehlt", "falta"));
            else if (!pkg.Cpl.Valid) failed.Add("CPL " + Loc.Pick(lang, "hatalı", "invalid", "ungültig", "inválido"));

            return "✗ " + string.Join(" · ", failed);
        }

        private static void EvaluateDcpPackagesSummary(SimpleAnalysisResponse res, string lang, out string fatalPkgHeadline)
        {
            fatalPkgHeadline = "";
            if (res.Packages == null || res.Packages.Count == 0)
                return;

            var invalidPkgs = res.Packages.Where(p => !p.Valid).ToList();
            var warnPkgs = res.Packages.Where(p => p.Valid && p.HasWarnings).ToList();

            if (invalidPkgs.Count > 0)
            {
                res.Compatibility.DcpPkgState = "error";
                var firstBad = invalidPkgs[0];
                List<string> badNames = new List<string>();
                if (!firstBad.AssetMap.Present || !firstBad.AssetMap.Valid) badNames.Add("ASSETMAP");
                if (!firstBad.VolIndex.Present || !firstBad.VolIndex.Valid) badNames.Add("VOLINDEX");
                if (!firstBad.Pkl.Present || !firstBad.Pkl.Valid) badNames.Add("PKL");
                if (!firstBad.Cpl.Present || !firstBad.Cpl.Valid) badNames.Add("CPL");
                string badJoined = string.Join(", ", badNames);

                res.Compatibility.DcpPkgPillText = invalidPkgs.Count == 1
                    ? string.Format(
                        Loc.Pick(lang, "✗  DCP PAKET :  {0} eksik/hatalı!", "✗  DCP PACKAGE :  {0} missing/invalid!", "✗  DCP-PAKET :  {0} fehlt/fehlerhaft!", "✗  PAQUETE DCP :  ¡{0} falta/inválido!"),
                        badJoined)
                    : string.Format(
                        Loc.Pick(lang, "✗  DCP PAKET :  {0} / {1} paket hatalı!", "✗  DCP PACKAGE :  {0} / {1} package(s) invalid!", "✗  DCP-PAKET :  {0} / {1} Paket(e) fehlerhaft!", "✗  PAQUETE DCP :  ¡{0} / {1} paquete(s) inválidos!"),
                        invalidPkgs.Count, res.Packages.Count);

                fatalPkgHeadline = string.Format(
                    Loc.Pick(lang,
                        "Kritik DCP Paket Hatası: \"{0}\" içinde {1} eksik veya geçersiz — bu DCP sunucuya yüklenemez ve oynatılamaz!",
                        "Critical DCP Package Error: {1} missing or invalid in \"{0}\" — this DCP cannot be ingested or played!",
                        "Kritischer DCP-Paketfehler: {1} fehlt oder ist ungültig in „{0}“ — dieses DCP ist nicht abspielbar!",
                        "¡Error crítico de paquete DCP: {1} falta o no es válido en «{0}» — este DCP no puede ingerirse ni reproducirse!"),
                    firstBad.FolderName, badJoined);
            }
            else if (warnPkgs.Count > 0)
            {
                res.Compatibility.DcpPkgState = "warn";
                res.Compatibility.DcpPkgPillText = Loc.Pick(lang,
                    "⚠  DCP PAKET :  ASSETMAP · VOLINDEX · PKL · CPL geçerli (uyarı var)",
                    "⚠  DCP PACKAGE :  ASSETMAP · VOLINDEX · PKL · CPL valid (warnings)",
                    "⚠  DCP-PAKET :  ASSETMAP · VOLINDEX · PKL · CPL gültig (Hinweise)",
                    "⚠  PAQUETE DCP :  ASSETMAP · VOLINDEX · PKL · CPL válidos (con avisos)");
            }
            else
            {
                res.Compatibility.DcpPkgState = "ok";
                res.Compatibility.DcpPkgPillText = res.Packages.Count == 1
                    ? Loc.Pick(lang,
                        "✓  DCP PAKET :  ASSETMAP · VOLINDEX · PKL · CPL doğrulandı",
                        "✓  DCP PACKAGE :  ASSETMAP · VOLINDEX · PKL · CPL verified",
                        "✓  DCP-PAKET :  ASSETMAP · VOLINDEX · PKL · CPL bestätigt",
                        "✓  PAQUETE DCP :  ASSETMAP · VOLINDEX · PKL · CPL verificados")
                    : string.Format(
                        Loc.Pick(lang,
                            "✓  DCP PAKET ({0}) :  ASSETMAP · VOLINDEX · PKL · CPL doğrulandı",
                            "✓  DCP PACKAGES ({0}) :  ASSETMAP · VOLINDEX · PKL · CPL verified",
                            "✓  DCP-PAKETE ({0}) :  ASSETMAP · VOLINDEX · PKL · CPL bestätigt",
                            "✓  PAQUETES DCP ({0}) :  ASSETMAP · VOLINDEX · PKL · CPL verificados"),
                        res.Packages.Count);
            }
        }

        private static void EvaluateOvVfLinks(SimpleAnalysisResponse res, string lang)
        {
            var vfList = res.Cpls.Where(c => c.PackageType == "VF").ToList();
            var ovList = res.Cpls.Where(c => c.PackageType == "OV").ToList();
            if (vfList.Count == 0)
                return;

            if (ovList.Count == 0)
            {
                foreach (var vf in vfList)
                {
                    vf.OvLinkState = "needs_ov";
                    vf.OvLinkNote = Loc.Pick(lang,
                        "⚠ Bağlı Ana OV henüz eklenmedi ('+ OV Seç' ile ekleyip OV ↔ VF uyumunu doğrulayabilirsiniz)",
                        "⚠ Base OV not loaded yet (click '+ Select OV' to verify OV ↔ VF link)",
                        "⚠ Basis-OV noch nicht geladen ('+ OV wählen' für OV ↔ VF-Prüfung)",
                        "⚠ OV base aún no cargado (use '+ Elegir OV' para verificar OV ↔ VF)");
                }
                res.Compatibility.OvVfState = "warn";
                res.Compatibility.OvVfPillText = Loc.Pick(lang,
                    "⚠  OV ↔ VF :  Ana OV eklenmedi (Yalnız VF)",
                    "⚠  OV ↔ VF :  Base OV not loaded (VF only)",
                    "⚠  OV ↔ VF :  Basis-OV nicht geladen (nur VF)",
                    "⚠  OV ↔ VF :  OV base no cargado (solo VF)");
                return;
            }

            int matchedVfCount = 0;
            int mismatchedVfCount = 0;

            foreach (var vf in vfList)
            {
                bool anyOvFullMatch = false;
                int bestMissing = int.MaxValue;

                foreach (var ov in ovList)
                {
                    HashSet<string> ovPool = new HashSet<string>(
                        ov.OwnPackageAssetIds.Concat(ov.AllReelAssetIds),
                        StringComparer.OrdinalIgnoreCase);

                    if (vf.ExternalReelAssetIds.Count > 0)
                    {
                        int missing = vf.ExternalReelAssetIds.Count(id => !ovPool.Contains(id));
                        if (missing == 0)
                        {
                            anyOvFullMatch = true;
                            vf.OvLinkState = "matched";
                            vf.OvLinkNote = string.Format(
                                Loc.Pick(lang,
                                    "✓ Ana OV ile uyumlu: {0} ({1}/{1} dış varlık eşleşti)",
                                    "✓ Linked to Base OV: {0} ({1}/{1} external assets matched)",
                                    "✓ Mit Basis-OV kompatibel: {0} ({1}/{1} externe Medien stimmen)",
                                    "✓ Compatible con OV base: {0} ({1}/{1} activos externos coinciden)"),
                                ov.ContentTitle, vf.ExternalReelAssetIds.Count);
                            break;
                        }
                        if (missing < bestMissing) bestMissing = missing;
                    }
                    else
                    {
                        // Standalone CPL XMLs without ASSETMAPs: check shared picture/sound reel asset UUIDs
                        // (VF may split OV MXFs into more virtual sub-reels via EntryPoint/Duration, so reel count need not equal OV reel count)
                        int shared = vf.AllReelAssetIds.Count(id => ovPool.Contains(id));
                        if (shared > 0)
                        {
                            anyOvFullMatch = true;
                            vf.OvLinkState = "matched";
                            vf.OvLinkNote = string.Format(
                                Loc.Pick(lang,
                                    "✓ Ana OV CPL ile uyumlu: {0} ({1} ortak makara varlığı)",
                                    "✓ Compatible with Base OV CPL: {0} ({1} shared reel asset(s))",
                                    "✓ Mit Basis-OV-CPL kompatibel: {0} ({1} gemeinsame Reel-Medien)",
                                    "✓ Compatible con CPL OV base: {0} ({1} activos compartidos)"),
                                ov.ContentTitle, shared);
                            break;
                        }
                    }
                }

                if (anyOvFullMatch)
                {
                    matchedVfCount++;
                }
                else
                {
                    mismatchedVfCount++;
                    vf.OvLinkState = "mismatch";
                    vf.OvLinkNote = bestMissing != int.MaxValue
                        ? string.Format(
                            Loc.Pick(lang,
                                "✗ Yüklü Ana OV ile uyumsuz! ({0} dış varlık bu OV içinde yok)",
                                "✗ Incompatible with loaded Base OV! ({0} referenced asset(s) missing in OV)",
                                "✗ Inkompatibel mit geladenem Basis-OV! ({0} referenzierte Medien fehlen)",
                                "✗ ¡Incompatible con el OV base cargado! (Faltan {0} activos en el OV)"),
                            bestMissing)
                        : Loc.Pick(lang,
                            "✗ Yüklü Ana OV CPL ile hiçbir ortak görüntü/ses makara varlığı yok!",
                            "✗ Zero shared picture/sound reel assets with loaded Base OV CPL!",
                            "✗ Keine gemeinsamen Bild-/Ton-Assets mit der geladenen Basis-OV-CPL!",
                            "✗ ¡Ningún activo de imagen/sonido compartido con el CPL OV base cargado!");
                }
            }

            if (mismatchedVfCount == 0 && matchedVfCount > 0)
            {
                res.Compatibility.OvVfState = "ok";
                res.Compatibility.OvVfPillText = Loc.Pick(lang,
                    "✓  OV ↔ VF :  Paket varlık bağlantıları uyumlu",
                    "✓  OV ↔ VF :  Package asset links matched",
                    "✓  OV ↔ VF :  Paket-Asset-Verknüpfung stimmt",
                    "✓  OV ↔ VF :  Enlaces de activos OV/VF coinciden");
            }
            else if (matchedVfCount == 0)
            {
                res.Compatibility.OvVfState = "error";
                res.Compatibility.OvVfPillText = Loc.Pick(lang,
                    "✗  OV ↔ VF :  VF bu Ana OV paketine ait değil!",
                    "✗  OV ↔ VF :  VF does not belong to this OV!",
                    "✗  OV ↔ VF :  VF gehört nicht zu diesem OV!",
                    "✗  OV ↔ VF :  ¡El VF no pertenece a este OV!");
            }
            else
            {
                res.Compatibility.OvVfState = "warn";
                res.Compatibility.OvVfPillText = string.Format(
                    Loc.Pick(lang,
                        "⚠  OV ↔ VF :  {0} / {1} VF uyumlu",
                        "⚠  OV ↔ VF :  {0} / {1} VF matched",
                        "⚠  OV ↔ VF :  {0} / {1} VF kompatibel",
                        "⚠  OV ↔ VF :  {0} / {1} VF compatibles"),
                    matchedVfCount, vfList.Count);
            }
        }

        private static void EvaluateCompatibility(
            SimpleAnalysisResponse res,
            List<SavedScreenPemView> vaultScreens,
            List<SavedCinemaGroupView> vaultCinemas,
            string activeCinemaId,
            string lang)
        {
            string fatalPkgHeadline;
            EvaluateDcpPackagesSummary(res, lang, out fatalPkgHeadline);
            bool dcpPkgFailed = res.Compatibility.DcpPkgState == "error";

            EvaluateOvVfLinks(res, lang);

            bool hasCpl = res.Cpls.Count > 0;
            bool hasVfCpl = res.Cpls.Any(c => c.PackageType == "VF");
            bool hasOvCpl = res.Cpls.Any(c => c.PackageType == "OV");
            bool hasOvVfContext = res.Compatibility.OvVfState != "none";
            bool hasKdm = res.Kdms.Count > 0;
            bool hasLoadedPem = res.Pems.Count > 0;
            bool hasVaultPem = vaultScreens != null && vaultScreens.Count > 0;
            bool useVaultForPem = !hasLoadedPem && hasVaultPem;
            bool hasAnyPemSource = hasLoadedPem || useVaultForPem;

            Dictionary<string, CplAnalysisItem> cplById = new Dictionary<string, CplAnalysisItem>(StringComparer.OrdinalIgnoreCase);
            foreach (var c in res.Cpls)
                if (!string.IsNullOrEmpty(c.CplId)) cplById[c.CplId] = c;

            int cplMatchedCount = 0;
            int cplMissingKeyCount = 0;
            int kdmTargetingOvWhileVfPresent = 0;
            HashSet<string> unlockedCplIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            int pemMatchedCount = 0;
            PemAnalysisItem matchedPemItem = null;
            List<string> matchedScreenNames = new List<string>();
            HashSet<string> coveredScreenIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var kdm in res.Kdms)
            {
                if (hasCpl)
                {
                    CplAnalysisItem targetCpl;
                    if (cplById.TryGetValue(kdm.TargetCplId, out targetCpl))
                    {
                        kdm.MatchedCplPackageType = targetCpl.PackageType ?? "OV";
                        kdm.MatchedCplTitle = targetCpl.ContentTitle ?? "";
                        if (hasVfCpl && kdm.MatchedCplPackageType == "OV")
                            kdmTargetingOvWhileVfPresent++;

                        int missing = targetCpl.RequiredKeyIds.Count(req => !kdm.KeyIds.Contains(req, StringComparer.OrdinalIgnoreCase));
                        if (missing == 0)
                        {
                            kdm.CplMatchState = "matched";
                            kdm.CplMatchNote = string.Format(
                                Loc.Pick(lang, "{0} CPL UUID ve tüm anahtarlar eşleşti", "{0} CPL UUID & all keys matched", "{0}-CPL-UUID & alle Schlüssel stimmen", "UUID de CPL {0} y claves coinciden"),
                                kdm.MatchedCplPackageType);
                            cplMatchedCount++;
                            targetCpl.MatchedKdmCount++;
                            if (!string.IsNullOrEmpty(targetCpl.CplId))
                                unlockedCplIds.Add(targetCpl.CplId);
                        }
                        else
                        {
                            kdm.CplMatchState = "missing_keys";
                            kdm.CplMatchNote = string.Format(
                                Loc.Pick(lang, "CPL UUID eşleşti fakat {0} anahtar eksik!", "CPL UUID matched but {0} key(s) missing!", "CPL-UUID stimmt, aber {0} Schlüssel fehlen!", "¡UUID coincide pero faltan {0} claves!"),
                                missing);
                            cplMissingKeyCount++;
                        }
                    }
                    else
                    {
                        kdm.CplMatchState = "mismatch";
                        kdm.CplMatchNote = Loc.Pick(lang, "Farklı bir CPL UUID için üretilmiş", "Issued for a different CPL UUID", "Für eine andere CPL-UUID ausgestellt", "Emitido para otro UUID de CPL");
                    }
                }

                if (hasLoadedPem)
                {
                    PemAnalysisItem hitPem = res.Pems.FirstOrDefault(p =>
                        !string.IsNullOrEmpty(p.Mediablock.DeviceDnQualifier) &&
                        p.Mediablock.DeviceDnQualifier != "-" &&
                        string.Equals(p.Mediablock.DeviceDnQualifier, kdm.Mediablock.DeviceDnQualifier, StringComparison.Ordinal));

                    if (hitPem != null)
                    {
                        kdm.PemMatchState = "matched";
                        kdm.PemMatchSource = "loaded";
                        string scrPrefix = !string.IsNullOrEmpty(kdm.MatchedScreenName) ? (kdm.MatchedScreenName + " · ") : "";
                        kdm.PemMatchNote = scrPrefix + string.Format(
                            Loc.Pick(lang, "Cihaz dnQualifier eşleşti ({0})", "Device dnQualifier matched ({0})", "Geräte-dnQualifier stimmt überein ({0})", "dnQualifier del dispositivo coincide ({0})"),
                            hitPem.Mediablock.SerialDisplay);
                        pemMatchedCount++;
                        if (matchedPemItem == null) matchedPemItem = hitPem;
                        if (!string.IsNullOrEmpty(kdm.MatchedScreenName) && !matchedScreenNames.Contains(kdm.MatchedScreenName))
                            matchedScreenNames.Add(kdm.MatchedScreenName);
                        if (!string.IsNullOrEmpty(kdm.MatchedScreenId))
                            coveredScreenIds.Add(kdm.MatchedScreenId);
                    }
                    else
                    {
                        kdm.PemMatchState = "mismatch";
                        kdm.PemMatchSource = "loaded";
                        kdm.PemMatchNote = Loc.Pick(lang, "Yüklü .PEM sertifikasıyla eşleşmiyor", "Does not match loaded .PEM certificate", "Stimmt nicht mit .PEM-Zertifikat überein", "No coincide con el certificado .PEM");
                    }
                }
                else if (useVaultForPem)
                {
                    if (!string.IsNullOrEmpty(kdm.MatchedScreenId))
                    {
                        kdm.PemMatchState = "matched";
                        kdm.PemMatchSource = "vault";
                        kdm.PemMatchNote = string.Format(
                            Loc.Pick(lang,
                                "✓ {0} ile uyumlu (dnQualifier eşleşti)",
                                "✓ Compatible with {0} (dnQualifier matched)",
                                "✓ Kompatibel mit {0} (dnQualifier stimmt)",
                                "✓ Compatible con {0} (dnQualifier coincide)"),
                            kdm.MatchedScreenName);
                        pemMatchedCount++;
                        if (!matchedScreenNames.Contains(kdm.MatchedScreenName))
                            matchedScreenNames.Add(kdm.MatchedScreenName);
                        if (kdm.ValidityState != "expired" && (!hasCpl || kdm.CplMatchState == "matched"))
                            coveredScreenIds.Add(kdm.MatchedScreenId);
                    }
                    else
                    {
                        res.UnmatchedKdmCount++;
                        kdm.PemMatchState = "mismatch";
                        kdm.PemMatchSource = "vault";
                        kdm.PemMatchNote = Loc.Pick(lang,
                            "Kayıtlı hiçbir salonunuzla (.PEM) eşleşmiyor!",
                            "Does not match any saved screen (.PEM)!",
                            "Passt zu keinem gespeicherten Saal (.PEM)!",
                            "¡No coincide con ninguna sala guardada (.PEM)!");
                    }
                }
            }

            if (hasVaultPem && res.Kdms.Count >= 1 && !hasLoadedPem)
            {
                BuildChainCinemaCoverages(res, vaultScreens, vaultCinemas, activeCinemaId, coveredScreenIds, lang);
            }

            if (!hasKdm || (!hasCpl && !hasAnyPemSource))
            {
                if (dcpPkgFailed)
                {
                    res.Compatibility.Visible = true;
                    res.Compatibility.Level = "error";
                    res.Compatibility.Headline = fatalPkgHeadline;
                    return;
                }

                if (hasOvVfContext)
                {
                    res.Compatibility.Visible = true;
                    if (res.Compatibility.OvVfState == "ok")
                    {
                        res.Compatibility.Level = res.Compatibility.DcpPkgState == "warn" ? "warn" : "ok";
                        res.Compatibility.Headline = Loc.Pick(lang,
                            "OV ↔ VF Uyumluluk Kontrolü: Yüklenen VF ek paketi seçilen Ana OV paketiyle tam uyumlu",
                            "OV ↔ VF Compatibility: Loaded VF supplemental package matches the selected Base OV",
                            "OV ↔ VF-Kompatibilität: Geladenes VF-Zusatzpaket passt vollständig zum Basis-OV",
                            "Compatibilidad OV ↔ VF: El paquete suplementario VF coincide con el OV base seleccionado");
                    }
                    else if (res.Compatibility.OvVfState == "error")
                    {
                        res.Compatibility.Level = "error";
                        res.Compatibility.Headline = Loc.Pick(lang,
                            "OV ↔ VF Uyumsuzluğu: Yüklenen VF paketi seçilen Ana OV paketine ait değil!",
                            "OV ↔ VF Mismatch: Loaded VF package does not match the selected Base OV!",
                            "OV ↔ VF-Inkompatibilität: Geladenes VF-Paket gehört nicht zum gewählten Basis-OV!",
                            "¡Incompatibilidad OV ↔ VF: El paquete VF cargado no pertenece al OV base seleccionado!");
                    }
                    else
                    {
                        res.Compatibility.Level = "warn";
                        res.Compatibility.Headline = Loc.Pick(lang,
                            "VF (Ek Versiyon) Yüklendi: Bağlı Ana OV paketini de '+ OV Seç' ile ekleyerek OV ↔ VF bağlantısını doğrulayabilirsiniz",
                            "VF Package Loaded: Click '+ Select OV' to add the Base OV and verify OV ↔ VF compatibility",
                            "VF-Paket geladen: Über '+ OV wählen' Basis-OV hinzufügen, um die OV ↔ VF-Verknüpfung zu prüfen",
                            "Paquete VF cargado: Añada el OV base con '+ Elegir OV' para verificar la compatibilidad OV ↔ VF");
                    }
                    return;
                }

                if (res.Packages.Count > 0)
                {
                    res.Compatibility.Visible = true;
                    if (res.Compatibility.DcpPkgState == "warn")
                    {
                        res.Compatibility.Level = "warn";
                        res.Compatibility.Headline = Loc.Pick(lang,
                            "DCP Paket Yapısı Kontrolü: ASSETMAP, VOLINDEX, PKL ve CPL doğrulandı (uyarı mevcut)",
                            "DCP Package Check: ASSETMAP, VOLINDEX, PKL, and CPL verified (with advisory warning)",
                            "DCP-Paketprüfung: ASSETMAP, VOLINDEX, PKL und CPL geprüft (mit Hinweis)",
                            "Control de Paquete DCP: ASSETMAP, VOLINDEX, PKL y CPL verificados (con aviso)");
                    }
                    else
                    {
                        res.Compatibility.Level = "ok";
                        res.Compatibility.Headline = Loc.Pick(lang,
                            "DCP Paket Yapısı Geçerli: ASSETMAP, VOLINDEX, PKL ve CPL eksiksiz doğrulandı",
                            "Valid DCP Package Structure: ASSETMAP, VOLINDEX, PKL, and CPL verified",
                            "Gültige DCP-Paketstruktur: ASSETMAP, VOLINDEX, PKL und CPL vollständig bestätigt",
                            "Estructura DCP Válida: ASSETMAP, VOLINDEX, PKL y CPL verificados correctamente");
                    }
                    return;
                }

                res.Compatibility.Visible = false;
                return;
            }

            res.Compatibility.Visible = true;
            int totalKdms = res.Kdms.Count;

            bool cplAllOk = !hasCpl || (cplMatchedCount == totalKdms && cplMissingKeyCount == 0);
            bool cplAnyOk = !hasCpl || cplMatchedCount > 0;
            bool pemAllOk = !hasAnyPemSource || pemMatchedCount == totalKdms;
            bool pemAnyOk = !hasAnyPemSource || pemMatchedCount > 0;

            List<CplAnalysisItem> encryptedVfCpls = res.Cpls
                .Where(c => c.PackageType == "VF" && c.Encrypted && !string.IsNullOrEmpty(c.CplId))
                .ToList();
            List<CplAnalysisItem> uncoveredVfCpls = encryptedVfCpls
                .Where(c => !unlockedCplIds.Contains(c.CplId))
                .ToList();
            bool kdmOnlyUnlocksOv = encryptedVfCpls.Count > 0 &&
                                    uncoveredVfCpls.Count == encryptedVfCpls.Count &&
                                    kdmTargetingOvWhileVfPresent > 0;
            // In Multi-CPL / Multi-VF packages (e.g. 5.1 VF + 7.1 Atmos VF), unlocking the booked VF version(s) without KDMs for unbooked versions is completely normal!
            bool partialVfUncovered = false;

            if (res.Cpls.Count > 1 && unlockedCplIds.Count > 0)
            {
                var activeUnlockedCpls = res.Cpls.Where(c => c.MatchedKdmCount > 0).ToList();
                var untouchedEncryptedCpls = res.Cpls.Where(c => c.Encrypted && c.MatchedKdmCount == 0).ToList();
                if (activeUnlockedCpls.Count > 0)
                {
                    string unlockedSummary = string.Join(", ", activeUnlockedCpls.Select(c => string.Format("{0} ({1} KDM)", c.ContentTitle, c.MatchedKdmCount)));
                    res.Compatibility.Details.Add(string.Format(
                        Loc.Pick(lang, "KDM eşleşen kurgu: {0}", "Unlocked CPL cut(s): {0}", "Freigeschaltete CPL(s): {0}", "CPL(s) con KDM: {0}"),
                        unlockedSummary));
                    if (untouchedEncryptedCpls.Count > 0 && !kdmOnlyUnlocksOv)
                    {
                        res.Compatibility.Details.Add(string.Format(
                            Loc.Pick(lang, "Paketteki diğer kurgu (KDM yüklü değil): {0}", "Other CPL in package (no KDM loaded): {0}", "Weitere CPL im Paket (kein KDM geladen): {0}", "Otro CPL en el paquete (sin KDM): {0}"),
                            string.Join(", ", untouchedEncryptedCpls.Select(c => c.ContentTitle))));
                    }
                }
            }

            if (hasCpl)
            {
                if (totalKdms == 1)
                {
                    var k = res.Kdms[0];
                    if (k.CplMatchState == "matched")
                    {
                        string pkgTag = !string.IsNullOrEmpty(k.MatchedCplPackageType) ? (" (" + k.MatchedCplPackageType + ")") : "";
                        res.Compatibility.CplKdmState = (kdmOnlyUnlocksOv || partialVfUncovered) ? "warn" : "ok";
                        res.Compatibility.CplKdmPillText = Loc.Pick(lang, "✓  CPL ↔ KDM :  CPL UUID eşleşti", "✓  CPL ↔ KDM :  CPL UUID matched", "✓  CPL ↔ KDM :  CPL-UUID stimmt", "✓  CPL ↔ KDM :  UUID coincide") + pkgTag;
                    }
                    else if (k.CplMatchState == "missing_keys")
                    {
                        res.Compatibility.CplKdmState = "error";
                        res.Compatibility.CplKdmPillText = Loc.Pick(lang, "✗  CPL ↔ KDM :  Eksik KeyId var!", "✗  CPL ↔ KDM :  Missing KeyId!", "✗  CPL ↔ KDM :  KeyId fehlt!", "✗  CPL ↔ KDM :  ¡Falta KeyId!");
                    }
                    else
                    {
                        res.Compatibility.CplKdmState = "error";
                        res.Compatibility.CplKdmPillText = Loc.Pick(lang, "✗  CPL ↔ KDM :  CPL UUID uyuşmuyor!", "✗  CPL ↔ KDM :  CPL UUID mismatch!", "✗  CPL ↔ KDM :  CPL-UUID abweichend!", "✗  CPL ↔ KDM :  ¡UUID no coincide!");
                    }
                }
                else
                {
                    res.Compatibility.CplKdmState = (cplAllOk && !kdmOnlyUnlocksOv && !partialVfUncovered) ? "ok" : (cplAnyOk ? "warn" : "error");
                    res.Compatibility.CplKdmPillText = string.Format(
                        Loc.Pick(lang, "{0}  CPL ↔ KDM :  {1} / {2} KDM eşleşti", "{0}  CPL ↔ KDM :  {1} / {2} KDM matched", "{0}  CPL ↔ KDM :  {1} / {2} KDM passend", "{0}  CPL ↔ KDM :  {1} / {2} KDM coinciden"),
                        cplAllOk ? "✓" : (cplAnyOk ? "⚠" : "✗"), cplMatchedCount, totalKdms);
                }
            }

            if (hasLoadedPem)
            {
                if (pemMatchedCount > 0)
                {
                    res.Compatibility.KdmPemState = "ok";
                    string sn = matchedPemItem != null ? matchedPemItem.Mediablock.SerialDisplay : "";
                    string hallHint = matchedScreenNames.Count == 1 ? (" (" + matchedScreenNames[0] + ")") : "";
                    res.Compatibility.KdmPemPillText = totalKdms == 1
                        ? (Loc.Pick(lang, "✓  KDM ↔ PEM :  Cihaz dnQualifier eşleşti", "✓  KDM ↔ PEM :  Device dnQualifier matched", "✓  KDM ↔ PEM :  dnQualifier stimmt", "✓  KDM ↔ PEM :  dnQualifier coincide") + hallHint)
                        : string.Format(Loc.Pick(lang, "✓  KDM ↔ PEM :  MediaBlock {0} eşleşti", "✓  KDM ↔ PEM :  MediaBlock {0} matched", "✓  KDM ↔ PEM :  MediaBlock {0} stimmt", "✓  KDM ↔ PEM :  MediaBlock {0} coincide"), sn + hallHint);
                }
                else
                {
                    res.Compatibility.KdmPemState = "error";
                    res.Compatibility.KdmPemPillText = Loc.Pick(lang, "✗  KDM ↔ PEM :  Cihaz dnQualifier uyuşmuyor!", "✗  KDM ↔ PEM :  dnQualifier mismatch!", "✗  KDM ↔ PEM :  dnQualifier abweichend!", "✗  KDM ↔ PEM :  ¡dnQualifier no coincide!");
                }
            }
            else if (useVaultForPem)
            {
                if (totalKdms == 1)
                {
                    var k = res.Kdms[0];
                    if (k.PemMatchState == "matched")
                    {
                        res.Compatibility.KdmPemState = "ok";
                        res.Compatibility.KdmPemPillText = string.Format(
                            Loc.Pick(lang,
                                "✓  SALON :  {0} ile uyumlu ({1})",
                                "✓  SCREEN :  Compatible with {0} ({1})",
                                "✓  SAAL :  Kompatibel mit {0} ({1})",
                                "✓  SALA :  Compatible con {0} ({1})"),
                            k.MatchedScreenName, k.Mediablock.SerialDisplay);
                    }
                    else
                    {
                        res.Compatibility.KdmPemState = "error";
                        res.Compatibility.KdmPemPillText = Loc.Pick(lang,
                            "✗  SALON :  Kayıtlı salonlarla eşleşmedi!",
                            "✗  SCREEN :  No saved screen match!",
                            "✗  SAAL :  Kein gespeicherter Saal passt!",
                            "✗  SALA :  ¡Ninguna sala guardada coincide!");
                    }
                }
                else
                {
                    res.Compatibility.KdmPemState = pemAllOk ? "ok" : (pemAnyOk ? "warn" : "error");
                    res.Compatibility.KdmPemPillText = string.Format(
                        Loc.Pick(lang,
                            "{0}  SALONLARIM :  {1} / {2} KDM salonlarla eşleşti",
                            "{0}  MY SCREENS :  {1} / {2} KDM matched screens",
                            "{0}  MEINE SÄLE :  {1} / {2} KDM zugeordnet",
                            "{0}  MIS SALAS :  {1} / {2} KDM coinciden"),
                        pemAllOk ? "✓" : (pemAnyOk ? "⚠" : "✗"), pemMatchedCount, totalKdms);
                }
            }

            bool hasExpiredKdm = res.Kdms.Any(k => k.ValidityState == "expired");
            bool vaultPartialMismatch = useVaultForPem && totalKdms > 1 && pemAnyOk && !pemAllOk;
            bool ovVfFailed = res.Compatibility.OvVfState == "error";

            if (ovVfFailed)
            {
                res.Compatibility.Level = "error";
                res.Compatibility.Headline = Loc.Pick(lang,
                    "Uyumsuzluk: Yüklenen VF paketi seçilen Ana OV paketiyle uyuşmuyor (eksik/farklı OV)!",
                    "Mismatch: Loaded VF package does not match the selected Base OV package!",
                    "Inkompatibel: Geladenes VF-Paket passt nicht zum gewählten Basis-OV-Paket!",
                    "¡Incompatibilidad: El paquete VF cargado no coincide con el paquete OV base seleccionado!");
            }
            else if (cplAllOk && pemAnyOk && !vaultPartialMismatch && !hasExpiredKdm && !kdmOnlyUnlocksOv && !partialVfUncovered)
            {
                res.Compatibility.Level = "ok";
                if (useVaultForPem)
                {
                    if (hasCpl)
                    {
                        res.Compatibility.Headline = totalKdms == 1
                            ? string.Format(
                                Loc.Pick(lang,
                                    "3'lü Uyumluluk: KDM, yüklenen CPL ve kayıtlı \"{0}\" (.PEM) ile tam uyumlu",
                                    "3-Way Match: KDM is compatible with CPL and saved \"{0}\" (.PEM)",
                                    "3-Wege-Abgleich: KDM passt zu CPL und gespeichertem „{0}“ (.PEM)",
                                    "Triple compatibilidad: KDM coincide con CPL y «{0}» (.PEM)"),
                                res.Kdms[0].MatchedScreenName)
                            : string.Format(
                                Loc.Pick(lang,
                                    "Çoklu KDM Kontrolü: {0} KDM hem CPL hem kayıtlı salonlarınızla (.PEM) tam uyumlu",
                                    "Multi-KDM Check: All {0} KDMs match CPL and your saved screens (.PEM)",
                                    "Mehrfach-KDM: Alle {0} KDMs passen zu CPL und gespeicherten Sälen (.PEM)",
                                    "Multi-KDM: Los {0} KDMs coinciden con CPL y sus salas guardadas (.PEM)"),
                                totalKdms);
                    }
                    else
                    {
                        res.Compatibility.Headline = totalKdms == 1
                            ? string.Format(
                                Loc.Pick(lang,
                                    "Salon Eşleşmesi: KDM, kayıtlı \"{0}\" ({1}) ile tam uyumlu",
                                    "Screen Match: KDM is compatible with saved \"{0}\" ({1})",
                                    "Saal-Abgleich: KDM ist kompatibel mit „{0}“ ({1})",
                                    "Sala compatible: El KDM corresponde a «{0}» ({1})"),
                                res.Kdms[0].MatchedScreenName, res.Kdms[0].Mediablock.SerialDisplay)
                            : string.Format(
                                Loc.Pick(lang,
                                    "Çoklu KDM Salon Kontrolü: {0} KDM kayıtlı salonlarınızla (.PEM) eşleşti ({1})",
                                    "Multi-KDM Screen Check: {0} KDMs matched your saved screens ({1})",
                                    "Mehrfach-KDM-Saalprüfung: {0} KDMs zugeordnet ({1})",
                                    "Control Multi-KDM: {0} KDMs coinciden con sus salas ({1})"),
                                totalKdms, string.Join(", ", matchedScreenNames));
                    }
                }
                else if (hasCpl && hasLoadedPem)
                {
                    res.Compatibility.Headline = totalKdms == 1
                        ? Loc.Pick(lang, "Uyumluluk Kontrolü: KDM, yüklenen CPL ve PEM ile tam uyumlu", "Compatibility Check: KDM is fully compatible with CPL and PEM", "Kompatibilitätsprüfung: KDM ist vollständig mit CPL und PEM kompatibel", "Control de compatibilidad: KDM es totalmente compatible con CPL y PEM")
                        : string.Format(
                            Loc.Pick(lang, "Çoklu KDM Kontrolü: {0} KDM CPL ile uyumlu · {1} PEM doğrulandı", "Multi-KDM Check: All {0} KDMs match CPL · {1} PEM verified", "Mehrfach-KDM: Alle {0} KDMs passen zur CPL · {1} PEM bestätigt", "Multi-KDM: {0} KDMs compatibles con CPL · PEM {1} verificado"),
                            totalKdms, matchedPemItem != null ? matchedPemItem.Mediablock.SerialDisplay : "MediaBlock");
                }
                else if (hasCpl)
                {
                    res.Compatibility.Headline = totalKdms == 1
                        ? Loc.Pick(lang, "Uyumluluk Kontrolü: KDM, yüklenen CPL dosyası ile uyumlu", "Compatibility Check: KDM matches the loaded CPL", "Kompatibilitätsprüfung: KDM passt zur geladenen CPL", "Control de compatibilidad: KDM coincide con el CPL cargado")
                        : string.Format(Loc.Pick(lang, "Çoklu KDM Kontrolü: {0} KDM’in tamamı CPL ile uyumlu", "Multi-KDM Check: All {0} KDMs match the CPL", "Mehrfach-KDM: Alle {0} KDMs passen zur CPL", "Multi-KDM: Los {0} KDMs coinciden con el CPL"), totalKdms);
                }
                else
                {
                    res.Compatibility.Headline = Loc.Pick(lang,
                        "Uyumluluk Kontrolü: KDM, yüklenen PEM cihaz sertifikası ile uyumlu",
                        "Compatibility Check: KDM matches the loaded PEM device certificate",
                        "Kompatibilitätsprüfung: KDM passt zum geladenen PEM-Gerätezertifikat",
                        "Control de compatibilidad: KDM coincide con el certificado PEM cargado");
                }
            }
            else if (!cplAnyOk || !pemAnyOk)
            {
                res.Compatibility.Level = "error";
                if (hasCpl && !cplAnyOk && hasAnyPemSource && !pemAnyOk)
                    res.Compatibility.Headline = Loc.Pick(lang, "Uyumsuzluk: KDM ne yüklenen CPL ne de salon/PEM cihazıyla eşleşiyor!", "Mismatch: KDM matches neither the loaded CPL nor any screen/PEM certificate!", "Inkompatibel: KDM passt weder zur CPL noch zu einem Saal-/PEM-Zertifikat!", "¡Incompatibilidad: El KDM no coincide ni con el CPL ni con ningún PEM!");
                else if (hasCpl && !cplAnyOk)
                    res.Compatibility.Headline = Loc.Pick(lang, "Uyumsuzluk: Yüklenen KDM bu CPL kurgusu için üretilmemiş!", "Mismatch: Loaded KDM was not generated for this CPL!", "Inkompatibel: KDM wurde nicht für diese CPL erstellt!", "¡Incompatibilidad: El KDM cargado no pertenece a este CPL!");
                else if (useVaultForPem)
                    res.Compatibility.Headline = Loc.Pick(lang, "Uyumsuzluk: Yüklenen KDM kayıtlı hiçbir salonunuzla (.PEM) eşleşmiyor!", "Mismatch: Loaded KDM does not match any saved screen in My Screens (.PEM)!", "Inkompatibel: KDM passt zu keinem Ihrer gespeicherten Säle (.PEM)!", "¡Incompatibilidad: El KDM no coincide con ninguna sala guardada (.PEM)!");
                else
                    res.Compatibility.Headline = Loc.Pick(lang, "Uyumsuzluk: Yüklenen KDM bu PEM sertifikasındaki cihaza ait değil!", "Mismatch: Loaded KDM does not target this PEM MediaBlock!", "Inkompatibel: KDM gehört nicht zu diesem PEM-MediaBlock!", "¡Incompatibilidad: El KDM no pertenece al MediaBlock de este PEM!");
            }
            else
            {
                res.Compatibility.Level = "warn";
                if (kdmOnlyUnlocksOv)
                    res.Compatibility.Headline = Loc.Pick(lang,
                        "Dikkat: Yüklenen KDM yalnızca Ana OV kurgusuna ait — VF (altyazı/dublaj) kurgusunu oynatmak için VF CPL'ine kesilmiş KDM gerekir!",
                        "Warning: Loaded KDM targets only the Base OV CPL — playing the VF version requires a KDM issued for the VF CPL!",
                        "Warnung: KDM gehört nur zur Basis-OV-CPL — zum Abspielen der VF wird ein auf die VF-CPL ausgestelltes KDM benötigt!",
                        "¡Atención: El KDM cargado apunta solo al CPL OV base — para proyectar el VF se requiere un KDM emitido para el CPL VF!");
                else if (partialVfUncovered)
                    res.Compatibility.Headline = string.Format(
                        Loc.Pick(lang,
                            "Dikkat: Şifreli VF kurgularından KDM bulunmayan var: {0}",
                            "Warning: Missing KDM for loaded encrypted VF CPL: {0}",
                            "Warnung: Für folgende verschlüsselte VF-CPL fehlt ein KDM: {0}",
                            "¡Atención: Falta KDM para el siguiente CPL VF cifrado: {0}"),
                        string.Join(", ", uncoveredVfCpls.Select(c => c.ContentTitle)));
                else if (hasExpiredKdm)
                    res.Compatibility.Headline = Loc.Pick(lang, "Dikkat: Eşleşme doğrulandı ancak süresi dolmuş KDM bulunuyor!", "Warning: Match verified, but an expired KDM is present!", "Warnung: Übereinstimmung bestätigt, aber KDM ist abgelaufen!", "¡Atención: Coincidencia verificada, pero hay un KDM caducado!");
                else if (vaultPartialMismatch)
                    res.Compatibility.Headline = string.Format(
                        Loc.Pick(lang,
                            "Kısmi Salon Eşleşmesi: {0} / {1} KDM kayıtlı salonlarınıza ait (yabancı KDM var)",
                            "Partial Screen Match: {0} / {1} KDMs match your saved screens (unmatched KDM present)",
                            "Teilweiser Saal-Abgleich: {0} / {1} KDMs passen zu Ihren Sälen",
                            "Coincidencia parcial: {0} / {1} KDMs pertenecen a sus salas"),
                        pemMatchedCount, totalKdms);
                else
                    res.Compatibility.Headline = Loc.Pick(lang, "Kısmi Uyumluluk: Bazı KDM dosyaları farklı bir CPL kurgusuna ait", "Partial Match: Some KDMs belong to a different CPL", "Teilweise kompatibel: Einige KDMs gehören zu einer anderen CPL", "Compatibilidad parcial: Algunos KDM pertenecen a otro CPL");
            }

            if (res.MissingVaultScreens.Count > 0)
            {
                res.Compatibility.Details.Add(string.Format(
                    Loc.Pick(lang,
                        "Sorunlu veya KDM bulunmayan salonlar: {0}",
                        "Screens with missing or invalid KDM: {0}",
                        "Säle mit fehlendem oder ungültigem KDM: {0}",
                        "Salas con KDM faltante o no válido: {0}"),
                    string.Join(", ", res.MissingVaultScreens)));
            }

            // When a specific target cinema is selected in multi-cinema mode, focus the top banner on that selected cinema
            if (useVaultForPem && !string.IsNullOrWhiteSpace(activeCinemaId) &&
                !string.Equals(activeCinemaId, ScreenPemVault.ALL_CINEMAS_ID, StringComparison.OrdinalIgnoreCase) &&
                vaultCinemas != null && vaultCinemas.Count > 1)
            {
                var targetCov = res.CinemaCoverages.FirstOrDefault(c => string.Equals(c.CinemaId, activeCinemaId, StringComparison.OrdinalIgnoreCase));
                if (targetCov != null && !ovVfFailed)
                {
                    if (targetCov.State == "complete" && !kdmOnlyUnlocksOv && !partialVfUncovered)
                    {
                        res.Compatibility.Level = "ok";
                        res.Compatibility.Headline = string.Format(
                            Loc.Pick(lang,
                                "{0} KDM Kontrolü: {1} / {1} salonun tamamı uyumlu ve geçerli",
                                "{0} KDM Check: All {1} / {1} screens matched and valid",
                                "{0} KDM-Prüfung: Alle {1} / {1} Säle kompatibel und gültig",
                                "Control KDM {0}: Las {1} / {1} salas coinciden y son válidas"),
                            targetCov.CinemaName, targetCov.TotalScreens);
                        res.Compatibility.KdmPemState = "ok";
                        res.Compatibility.KdmPemPillText = string.Format(
                            Loc.Pick(lang, "✓  {0} :  {1} / {1} salon tamam", "✓  {0} :  {1} / {1} screens complete", "✓  {0} :  {1} / {1} Säle komplett", "✓  {0} :  {1} / {1} salas completas"),
                            targetCov.CinemaName, targetCov.TotalScreens);
                    }
                    else if (targetCov.State != "complete")
                    {
                        res.Compatibility.Level = targetCov.MatchedScreens == 0 ? "error" : "warn";
                        res.Compatibility.Headline = string.Format(
                            Loc.Pick(lang,
                                "{0} KDM Kontrolü: {1} / {2} salon hazır — Eksik / Hatalı: {3}",
                                "{0} KDM Check: {1} / {2} screens ready — Missing / Invalid: {3}",
                                "{0} KDM-Prüfung: {1} / {2} Säle bereit — Fehlend / Fehlerhaft: {3}",
                                "Control KDM {0}: {1} / {2} salas listas — Faltantes / Con error: {3}"),
                            targetCov.CinemaName,
                            targetCov.MatchedScreens,
                            targetCov.TotalScreens,
                            string.Join(", ", targetCov.MissingScreenNames));
                        res.Compatibility.KdmPemState = targetCov.MatchedScreens == 0 ? "error" : "warn";
                        res.Compatibility.KdmPemPillText = string.Format(
                            "{0}  {1} :  {2} / {3}",
                            targetCov.MatchedScreens == 0 ? "✗" : "⚠",
                            targetCov.CinemaName,
                            targetCov.MatchedScreens,
                            targetCov.TotalScreens);
                    }
                }
            }

            // CRITICAL: An unplayable / structurally broken DCP package (e.g. missing PKL/ASSETMAP/VOLINDEX/CPL) must ALWAYS surface as an ERROR even when KDMs match!
            if (dcpPkgFailed)
            {
                res.Compatibility.Visible = true;
                res.Compatibility.Level = "error";
                res.Compatibility.Headline = fatalPkgHeadline;
            }
        }

        private static void BuildChainCinemaCoverages(
            SimpleAnalysisResponse res,
            List<SavedScreenPemView> vaultScreens,
            List<SavedCinemaGroupView> vaultCinemas,
            string activeCinemaId,
            HashSet<string> coveredScreenIds,
            string lang)
        {
            if (vaultScreens == null || vaultScreens.Count == 0) return;

            var screensByCinema = vaultScreens
                .GroupBy(s => s.CinemaId ?? "")
                .ToDictionary(g => g.Key, g => g.OrderBy(x => x.SortOrder).ToList(), StringComparer.OrdinalIgnoreCase);

            HashSet<string> matchedCinemaIds = new HashSet<string>(
                res.Kdms.Where(k => !string.IsNullOrEmpty(k.MatchedCinemaId)).Select(k => k.MatchedCinemaId),
                StringComparer.OrdinalIgnoreCase);

            bool specificTarget = !string.IsNullOrWhiteSpace(activeCinemaId) &&
                                  !string.Equals(activeCinemaId, ScreenPemVault.ALL_CINEMAS_ID, StringComparison.OrdinalIgnoreCase) &&
                                  screensByCinema.ContainsKey(activeCinemaId);

            // When only 1 single KDM is inspected in "ALL" scope without a specific target cinema, don't show missing hall warnings
            if (!specificTarget && res.Kdms.Count < 2 && (vaultCinemas == null || vaultCinemas.Count <= 1))
                return;
            if (!specificTarget && res.Kdms.Count < 2 && matchedCinemaIds.Count == 0)
                return;

            // Keep stable natural cinema order so rows never jump around when clicked!
            List<string> orderedCinemaIds = new List<string>();
            foreach (var c in (vaultCinemas ?? new List<SavedCinemaGroupView>()))
            {
                if (!screensByCinema.ContainsKey(c.Id)) continue;
                bool isActiveTarget = specificTarget && string.Equals(c.Id, activeCinemaId, StringComparison.OrdinalIgnoreCase);
                if (isActiveTarget || matchedCinemaIds.Contains(c.Id) || matchedCinemaIds.Count >= 2 || (vaultCinemas.Count == 1 && res.Kdms.Count >= 2))
                {
                    orderedCinemaIds.Add(c.Id);
                }
            }
            if (specificTarget && !orderedCinemaIds.Contains(activeCinemaId, StringComparer.OrdinalIgnoreCase))
            {
                orderedCinemaIds.Add(activeCinemaId);
            }

            List<string> allCopyBlocks = new List<string>();

            foreach (string cid in orderedCinemaIds)
            {
                List<SavedScreenPemView> cScreens;
                if (!screensByCinema.TryGetValue(cid, out cScreens) || cScreens.Count == 0)
                    continue;

                SavedCinemaGroupView cMeta = (vaultCinemas ?? new List<SavedCinemaGroupView>()).FirstOrDefault(x => x.Id == cid);
                string cName = cMeta != null ? cMeta.CinemaName : cScreens[0].CinemaName;
                string kdmMail = cMeta != null ? (cMeta.KdmEmail ?? "") : (cScreens[0].KdmEmail ?? "");
                int cinKdmCnt = res.Kdms.Count(k => string.Equals(k.MatchedCinemaId, cid, StringComparison.OrdinalIgnoreCase));

                int matchedCnt = 0;
                List<string> missingNames = new List<string>();
                List<MissingScreenDetailItem> missingDetails = new List<MissingScreenDetailItem>();
                List<string> missingCopyLines = new List<string>();

                foreach (var scr in cScreens)
                {
                    if (coveredScreenIds.Contains(scr.Id))
                    {
                        matchedCnt++;
                    }
                    else
                    {
                        var scrKdms = res.Kdms.Where(k => k.MatchedScreenId == scr.Id).ToList();
                        string cleanSn = System.Text.RegularExpressions.Regex.Replace(
                            scr.Mediablock?.SerialDisplay ?? "-",
                            @"\s*\((?:H\d+\s*\/\s*)?Hex:\s*[0-9A-Fa-f]+\)",
                            "",
                            System.Text.RegularExpressions.RegexOptions.IgnoreCase).Trim();

                        string issueTag;
                        if (scrKdms.Count == 0)
                        {
                            issueTag = Loc.Pick(lang, "KDM Yok", "No KDM", "Kein KDM", "Sin KDM");
                            missingDetails.Add(new MissingScreenDetailItem
                            {
                                ScreenId = scr.Id,
                                CinemaId = cid,
                                CinemaName = cName,
                                ScreenName = scr.ScreenName,
                                FullDisplayName = !string.IsNullOrEmpty(scr.FullDisplayName) ? scr.FullDisplayName : scr.ScreenName,
                                SortOrder = scr.SortOrder,
                                Manufacturer = scr.Mediablock?.Manufacturer ?? "-",
                                ModelLabel = scr.Mediablock?.ModelLabel ?? "-",
                                SerialDisplay = cleanSn,
                                DeviceDnQualifier = scr.Mediablock?.DeviceDnQualifier ?? "-"
                            });
                        }
                        else if (scrKdms.Any(k => k.CplMatchState == "mismatch"))
                        {
                            issueTag = Loc.Pick(lang, "CPL Uyumsuz", "CPL Mismatch", "CPL abweichend", "CPL incompatible");
                        }
                        else if (scrKdms.Any(k => k.CplMatchState == "missing_keys"))
                        {
                            issueTag = Loc.Pick(lang, "Eksik KeyId", "Missing KeyId", "KeyId fehlt", "Falta KeyId");
                        }
                        else if (scrKdms.Any(k => k.ValidityState == "expired"))
                        {
                            issueTag = Loc.Pick(lang, "Süresi Dolmuş", "Expired", "Abgelaufen", "Caducado");
                        }
                        else
                        {
                            issueTag = Loc.Pick(lang, "Hatalı", "Invalid", "Ungültig", "No válido");
                        }

                        string scrIssueLabel = scrKdms.Count == 0 ? scr.ScreenName : string.Format("{0} ({1})", scr.ScreenName, issueTag);
                        missingNames.Add(scrIssueLabel);

                        string fullLabel = (vaultCinemas != null && vaultCinemas.Count > 1)
                            ? (cName + " · " + scrIssueLabel)
                            : scrIssueLabel;
                        if (!specificTarget || cid == activeCinemaId)
                            res.MissingVaultScreens.Add(fullLabel);

                        missingCopyLines.Add(string.Format("  - {0} [{1}] | {2} {3} | MediaBlock: {4}",
                            scr.ScreenName,
                            issueTag,
                            scr.Mediablock?.Manufacturer ?? "-",
                            scr.Mediablock?.ModelLabel ?? "-",
                            cleanSn));
                    }
                }

                string state = matchedCnt == cScreens.Count
                    ? "complete"
                    : (matchedCnt > 0 ? "partial" : "none");

                string copyBlock = "";
                if (missingCopyLines.Count > 0)
                {
                    string head = !string.IsNullOrWhiteSpace(kdmMail)
                        ? string.Format(Loc.Pick(lang, "Eksik / Yenilenecek KDM — {0} (KDM E-posta: {1}):", "Missing / Replacement KDM — {0} (KDM Email: {1}):", "Fehlende / Neue KDM — {0} (KDM-E-Mail: {1}):", "KDM faltante / reemplazo — {0} (Email KDM: {1}):"), cName, kdmMail)
                        : string.Format(Loc.Pick(lang, "Eksik / Yenilenecek KDM — {0}:", "Missing / Replacement KDM — {0}:", "Fehlende / Neue KDM — {0}:", "KDM faltante / reemplazo — {0}:"), cName);
                    copyBlock = head + "\n" + string.Join("\n", missingCopyLines);
                    allCopyBlocks.Add(copyBlock);
                }

                res.CinemaCoverages.Add(new CinemaKdmCoverageItem
                {
                    CinemaId = cid,
                    CinemaName = cName,
                    KdmEmail = kdmMail,
                    TotalScreens = cScreens.Count,
                    MatchedScreens = matchedCnt,
                    CinemaKdmCount = cinKdmCnt,
                    State = state,
                    MissingScreenNames = missingNames,
                    MissingScreens = missingDetails,
                    MissingCopyText = copyBlock
                });
            }

            if (allCopyBlocks.Count > 0)
                res.AllMissingCopyText = string.Join("\n\n", allCopyBlocks);
        }
    }
}
