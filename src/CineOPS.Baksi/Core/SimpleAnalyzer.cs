using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Xml;

namespace CineOPS.Baksi.Core
{
    public class SimpleAnalyzer
    {
        private readonly List<string> _loadedPaths = new List<string>();
        private ScreenPemVault _vault;

        public void SetVault(ScreenPemVault vault)
        {
            _vault = vault;
        }

        public SimpleAnalysisResponse AddPaths(IEnumerable<string> rawPaths, string lang = "tr")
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
                        if (ext == ".zip")
                        {
                            ExtractXmlFromZipToTemp(full);
                            certInputs.Add(full);
                        }
                        else if (MediablockParser.IsCertFileExtension(ext))
                        {
                            certInputs.Add(full);
                        }
                        else
                        {
                            AddUniqueFile(full);
                        }
                    }
                    else if (Directory.Exists(p))
                    {
                        certInputs.Add(p);
                        try
                        {
                            foreach (string f in Directory.GetFiles(p, "*.*", SearchOption.AllDirectories))
                            {
                                string ext = Path.GetExtension(f).ToLowerInvariant();
                                string nameUp = Path.GetFileName(f).ToUpperInvariant();
                                if (ext == ".zip")
                                    ExtractXmlFromZipToTemp(f);
                                else if (ext == ".xml" && !nameUp.StartsWith("PKL") && !nameUp.StartsWith("ASSETMAP") && !nameUp.StartsWith("VOLINDEX") && IsCplOrKdmXmlFile(f))
                                    AddUniqueFile(Path.GetFullPath(f));
                            }
                        }
                        catch { }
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
                _loadedPaths.RemoveAll(p => string.Equals(p, filePath, StringComparison.OrdinalIgnoreCase));
            return BuildResponse(lang);
        }

        public SimpleAnalysisResponse Clear(string lang = "tr")
        {
            _loadedPaths.Clear();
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

        private static bool IsCplOrKdmXmlFile(string filePath)
        {
            try
            {
                FileInfo fi = new FileInfo(filePath);
                if (fi.Length <= 0 || fi.Length > 15 * 1024 * 1024) return false;
                XmlReaderSettings s = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null };
                using (FileStream fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                using (XmlReader xr = XmlReader.Create(fs, s))
                {
                    while (xr.Read())
                    {
                        if (xr.NodeType == XmlNodeType.Element)
                            return xr.LocalName == "CompositionPlaylist" || xr.LocalName == "DCinemaSecurityMessage";
                    }
                }
            }
            catch { }
            return false;
        }

        private static bool IsCplOrKdmXmlBytes(byte[] xmlBytes)
        {
            try
            {
                XmlReaderSettings s = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null };
                using (MemoryStream ms = new MemoryStream(xmlBytes))
                using (XmlReader xr = XmlReader.Create(ms, s))
                {
                    while (xr.Read())
                    {
                        if (xr.NodeType == XmlNodeType.Element)
                            return xr.LocalName == "CompositionPlaylist" || xr.LocalName == "DCinemaSecurityMessage";
                    }
                }
            }
            catch { }
            return false;
        }

        private void AddUniqueFile(string fullPath)
        {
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

        private SimpleAnalysisResponse BuildResponse(string lang)
        {
            SimpleAnalysisResponse res = new SimpleAnalysisResponse();
            long totalBytes = 0;

            string statusOkTxt = Loc.Pick(lang, "Okundu", "Parsed", "Gelesen", "Leído");
            string statusSkipTxt = Loc.Pick(lang, "Atlandı", "Skipped", "Übersprungen", "Omitido");

            // Pre-scan ASSETMAPs across all loaded directories so dropping both an OV and a VF folder resolves OV MXF specs for VF CPLs
            Dictionary<string, string> combinedAssetMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            HashSet<string> scannedDirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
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

            foreach (string path in _loadedPaths)
            {
                if (!File.Exists(path)) continue;
                FileInfo fi = new FileInfo(path);
                totalBytes += fi.Length;

                string ext = fi.Extension.ToLowerInvariant();
                bool parsed = false;

                if (ext == ".xml")
                {
                    try
                    {
                        XmlDocument doc = new XmlDocument();
                        doc.Load(path);
                        Dictionary<string, string> ownDirMap = ScanAdjacentAssetMap(Path.GetDirectoryName(path));
                        Dictionary<string, string> lookupMap = combinedAssetMap.Count > 0 ? combinedAssetMap : ownDirMap;
                        CplAnalysisItem cpl = TryParseCplXml(doc, path, lookupMap, lang, ownDirMap);
                        if (cpl != null)
                        {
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
                    "Analiz için CPL (.xml), KDM (.xml) veya .PEM dosyası ekleyin",
                    "Add CPL (.xml), KDM (.xml), or .PEM files to analyze",
                    "CPL (.xml), KDM (.xml) oder .PEM-Dateien zur Analyse hinzufügen",
                    "Añada archivos CPL (.xml), KDM (.xml) o .PEM para analizar");
            }
            else
            {
                List<string> counts = new List<string>();
                if (res.Cpls.Count > 0) counts.Add(res.Cpls.Count + " CPL");
                if (res.Kdms.Count > 0) counts.Add(res.Kdms.Count + " KDM");
                if (res.Pems.Count > 0) counts.Add(res.Pems.Count + " PEM");
                res.TotalSummaryText = string.Format("{0} {1} · {2}",
                    res.Files.Count,
                    fileUnit,
                    counts.Count > 0 ? string.Join(", ", counts) : MediablockParser.FormatBytes(totalBytes));

                string inspectedStr = string.Format(
                    Loc.Pick(lang, "{0} dosya incelendi", "{0} file(s) inspected", "{0} Datei(en) geprüft", "{0} archivo(s) analizados"),
                    res.Files.Count);

                res.BottomStatusText = res.Compatibility.Visible
                    ? (inspectedStr + " · " + res.Compatibility.Headline)
                    : inspectedStr;
            }

            return res;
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
                if (hasOvVfContext)
                {
                    res.Compatibility.Visible = true;
                    if (res.Compatibility.OvVfState == "ok")
                    {
                        res.Compatibility.Level = "ok";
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
            bool partialVfUncovered = encryptedVfCpls.Count > 0 &&
                                      uncoveredVfCpls.Count > 0 &&
                                      !kdmOnlyUnlocksOv;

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
