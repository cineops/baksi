using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Xml;

namespace CineOPS.Baksi.Core
{
    public class SimpleAnalyzer
    {
        private readonly List<string> _loadedPaths = new List<string>();

        public SimpleAnalysisResponse AddPaths(IEnumerable<string> rawPaths)
        {
            if (rawPaths != null)
            {
                foreach (string p in rawPaths)
                {
                    if (string.IsNullOrWhiteSpace(p)) continue;
                    if (File.Exists(p))
                    {
                        AddUniqueFile(Path.GetFullPath(p));
                    }
                    else if (Directory.Exists(p))
                    {
                        try
                        {
                            foreach (string f in Directory.GetFiles(p, "*.*", SearchOption.AllDirectories))
                            {
                                string ext = Path.GetExtension(f).ToLowerInvariant();
                                string nameUp = Path.GetFileName(f).ToUpperInvariant();
                                if (ext == ".pem" || ext == ".cer" || ext == ".crt")
                                    AddUniqueFile(Path.GetFullPath(f));
                                else if (ext == ".xml" && !nameUp.StartsWith("PKL") && !nameUp.StartsWith("ASSETMAP") && !nameUp.StartsWith("VOLINDEX"))
                                    AddUniqueFile(Path.GetFullPath(f));
                            }
                        }
                        catch { }
                    }
                }
            }
            return BuildResponse();
        }

        public SimpleAnalysisResponse RemoveFile(string filePath)
        {
            if (!string.IsNullOrEmpty(filePath))
            {
                _loadedPaths.RemoveAll(p => string.Equals(p, filePath, StringComparison.OrdinalIgnoreCase));
            }
            return BuildResponse();
        }

        public SimpleAnalysisResponse Clear()
        {
            _loadedPaths.Clear();
            return BuildResponse();
        }

        public SimpleAnalysisResponse GetCurrent()
        {
            return BuildResponse();
        }

        private void AddUniqueFile(string fullPath)
        {
            if (!_loadedPaths.Any(x => string.Equals(x, fullPath, StringComparison.OrdinalIgnoreCase)))
                _loadedPaths.Add(fullPath);
        }

        public static CplAnalysisItem TryParseCplXml(XmlDocument doc, string filepath, Dictionary<string, string> optionalAssetMap = null)
        {
            XmlElement root = doc.DocumentElement;
            if (root == null || root.LocalName != "CompositionPlaylist")
                return null;

            string ns = root.NamespaceURI ?? "";
            string standard = (ns.Contains("digicine") || ns.Contains("PROTO-ASDCP")) ? "Interop" :
                              (ns.Contains("smpte-ra") ? "SMPTE" : "SMPTE");

            string cplId = "", title = "", kind = "", metaSoundCfg = "";
            bool signed = false;

            foreach (XmlNode child in root.ChildNodes)
            {
                if (child.LocalName == "Id" && string.IsNullOrEmpty(cplId)) cplId = MediablockParser.CleanUuid(child.InnerText);
                else if (child.LocalName == "ContentTitleText") title = child.InnerText.Trim();
                else if (child.LocalName == "ContentKind") kind = child.InnerText.Trim();
                else if (child.LocalName == "Signature") signed = true;
            }

            Dictionary<string, string> assetMap = optionalAssetMap ?? ScanAdjacentAssetMap(Path.GetDirectoryName(filepath));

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

            foreach (XmlNode node in doc.GetElementsByTagName("*"))
            {
                if (node.LocalName == "MainSoundConfiguration" && !string.IsNullOrWhiteSpace(node.InnerText))
                {
                    metaSoundCfg = node.InnerText.Trim();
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
                            long dur = 0;
                            foreach (XmlNode prop in asset.ChildNodes)
                            {
                                if (prop.LocalName == "Id" && !string.IsNullOrWhiteSpace(prop.InnerText))
                                    aid = MediablockParser.CleanUuid(prop.InnerText);
                                else if (prop.LocalName == "KeyId" && !string.IsNullOrWhiteSpace(prop.InnerText))
                                    reqKeys.Add(MediablockParser.CleanUuid(prop.InnerText));
                                else if (prop.LocalName == "Duration")
                                    long.TryParse(prop.InnerText.Trim(), out dur);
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
                if (assetMap != null && assetMap.TryGetValue(uid, out fp) && File.Exists(fp))
                {
                    MxfHeaderSummary mh = MxfInspector.Inspect(fp);
                    if (mh.StoredWidth.HasValue && mh.StoredHeight.HasValue)
                    {
                        actualW = mh.StoredWidth;
                        actualH = mh.StoredHeight;
                        break;
                    }
                }
            }
            foreach (string uid in sndAssets)
            {
                string fp;
                if (assetMap != null && assetMap.TryGetValue(uid, out fp) && File.Exists(fp))
                {
                    MxfHeaderSummary mh = MxfInspector.Inspect(fp);
                    if (mh.ChannelCount.HasValue)
                    {
                        actualCh = mh.ChannelCount;
                        break;
                    }
                }
            }

            string resText, aspectText;
            BuildPictureDisplay(title, sarValues.FirstOrDefault(), actualW, actualH, is3D, out resText, out aspectText);
            string soundText = BuildSoundDisplay(title, sndAssets.Count, metaSoundCfg, actualCh, auxAssets.Count > 0);

            double totalSec = fps > 0 ? (totalFrames / fps) : 0.0;
            TimeSpan ts = TimeSpan.FromSeconds(Math.Round(totalSec));
            string durStr = string.Format("{0:D2}:{1:D2}:{2:D2}", (int)ts.TotalHours, ts.Minutes, ts.Seconds);

            return new CplAnalysisItem
            {
                FilePath = filepath,
                FileName = Path.GetFileName(filepath),
                CplId = cplId,
                ContentTitle = string.IsNullOrWhiteSpace(title) ? Path.GetFileNameWithoutExtension(filepath) : title,
                ContentKind = string.IsNullOrWhiteSpace(kind) ? "feature" : kind,
                Standard = standard,
                Encrypted = reqKeys.Count > 0,
                Signed = signed,
                FrameRate = fps,
                FrameRateText = string.Format(CultureInfo.InvariantCulture, "{0:0.##} kare/sn", fps),
                ResolutionText = resText,
                AspectText = aspectText,
                SoundText = soundText,
                SubtitleText = subAssets.Count > 0 ? string.Format("Altyazı Var ({0} Reel)", subAssets.Count) : "Altyazı Track Yok",
                DurationText = durStr,
                ReelCount = reelCount,
                TotalFrames = totalFrames,
                RequiredKeyIds = reqKeys.ToList()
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

        private static string BuildSoundDisplay(string title, int sndReelCount, string metaCfg, int? actualCh, bool hasAtmos)
        {
            if (sndReelCount == 0) return "Ses Yok (MOS/VF)";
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
                else label = "PCM Ses";
            }

            if (hasAtmos) label += " + Atmos";
            return label;
        }

        public static KdmAnalysisItem TryParseKdmXml(XmlDocument doc, string filepath)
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

            DateTimeOffset dtoStart, dtoEnd;
            bool hasStart = DateTimeOffset.TryParse(notValidBefore, CultureInfo.InvariantCulture, DateTimeStyles.None, out dtoStart);
            bool hasEnd = DateTimeOffset.TryParse(notValidAfter, CultureInfo.InvariantCulture, DateTimeStyles.None, out dtoEnd);

            string startLocal = hasStart ? dtoStart.ToLocalTime().ToString("dd.MM.yyyy HH:mm", CultureInfo.InvariantCulture) : notValidBefore;
            string endLocal = hasEnd ? dtoEnd.ToLocalTime().ToString("dd.MM.yyyy HH:mm", CultureInfo.InvariantCulture) : notValidAfter;

            string valState = "unknown";
            string valBadge = "Tarih Okunamadı";
            DateTimeOffset now = DateTimeOffset.Now;
            if (hasStart && hasEnd)
            {
                if (now < dtoStart)
                {
                    valState = "future";
                    TimeSpan w = dtoStart - now;
                    valBadge = string.Format("Henüz Başlamadı ({0}g {1}s var)", (int)w.TotalDays, w.Hours);
                }
                else if (now > dtoEnd)
                {
                    valState = "expired";
                    valBadge = "Süresi Dolmuş";
                }
                else
                {
                    valState = "active";
                    valBadge = "Geçerli · Aktif Pencerede";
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

        private SimpleAnalysisResponse BuildResponse()
        {
            SimpleAnalysisResponse res = new SimpleAnalysisResponse();
            long totalBytes = 0;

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
                        CplAnalysisItem cpl = TryParseCplXml(doc, path);
                        if (cpl != null)
                        {
                            res.Cpls.Add(cpl);
                            res.Files.Add(new LoadedFileItem
                            {
                                Id = path,
                                FilePath = path,
                                FileName = fi.Name,
                                Kind = "CPL",
                                SizeBytes = fi.Length,
                                SizeHuman = MediablockParser.FormatBytes(fi.Length),
                                MetaSummary = string.Format("{0} · {1} · {2} · {3}",
                                    MediablockParser.FormatBytes(fi.Length),
                                    cpl.Standard,
                                    cpl.FrameRateText,
                                    cpl.Encrypted ? "Şifreli" : "Şifresiz"),
                                StatusText = "Okundu",
                                Valid = true
                            });
                            parsed = true;
                        }
                        else
                        {
                            KdmAnalysisItem kdm = TryParseKdmXml(doc, path);
                            if (kdm != null)
                            {
                                res.Kdms.Add(kdm);
                                res.Files.Add(new LoadedFileItem
                                {
                                    Id = path,
                                    FilePath = path,
                                    FileName = fi.Name,
                                    Kind = "KDM",
                                    SizeBytes = fi.Length,
                                    SizeHuman = MediablockParser.FormatBytes(fi.Length),
                                    MetaSummary = string.Format("{0} · Hedef: {1} ({2})",
                                        MediablockParser.FormatBytes(fi.Length),
                                        kdm.Mediablock.ModelLabel,
                                        kdm.Mediablock.SerialDisplay),
                                    StatusText = "Okundu",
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
                    PemAnalysisItem pem = MediablockParser.TryParseCertificateFile(path);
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
                            StatusText = "Okundu",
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
                        MetaSummary = MediablockParser.FormatBytes(fi.Length) + " · Tanınmayan dosya biçimi",
                        StatusText = "Atlandı",
                        Valid = false
                    });
                }
            }

            EvaluateCompatibility(res);

            if (res.Files.Count == 0)
            {
                res.TotalSummaryText = "0 dosya";
                res.BottomStatusText = "Analiz için CPL (.xml), KDM (.xml) veya .PEM dosyası ekleyin";
            }
            else
            {
                List<string> counts = new List<string>();
                if (res.Cpls.Count > 0) counts.Add(res.Cpls.Count + " CPL");
                if (res.Kdms.Count > 0) counts.Add(res.Kdms.Count + " KDM");
                if (res.Pems.Count > 0) counts.Add(res.Pems.Count + " PEM");
                res.TotalSummaryText = string.Format("{0} dosya · {1}",
                    res.Files.Count,
                    counts.Count > 0 ? string.Join(", ", counts) : MediablockParser.FormatBytes(totalBytes));

                res.BottomStatusText = res.Compatibility.Visible
                    ? string.Format("{0} dosya incelendi · {1}", res.Files.Count, res.Compatibility.Headline)
                    : string.Format("{0} dosya incelendi", res.Files.Count);
            }

            return res;
        }

        private static void EvaluateCompatibility(SimpleAnalysisResponse res)
        {
            bool hasCpl = res.Cpls.Count > 0;
            bool hasKdm = res.Kdms.Count > 0;
            bool hasPem = res.Pems.Count > 0;

            Dictionary<string, CplAnalysisItem> cplById = new Dictionary<string, CplAnalysisItem>(StringComparer.OrdinalIgnoreCase);
            foreach (var c in res.Cpls)
                if (!string.IsNullOrEmpty(c.CplId)) cplById[c.CplId] = c;

            int cplMatchedCount = 0;
            int cplMissingKeyCount = 0;
            int pemMatchedCount = 0;
            PemAnalysisItem matchedPemItem = null;

            foreach (var kdm in res.Kdms)
            {
                if (hasCpl)
                {
                    CplAnalysisItem targetCpl;
                    if (cplById.TryGetValue(kdm.TargetCplId, out targetCpl))
                    {
                        int missing = targetCpl.RequiredKeyIds.Count(req => !kdm.KeyIds.Contains(req, StringComparer.OrdinalIgnoreCase));
                        if (missing == 0)
                        {
                            kdm.CplMatchState = "matched";
                            kdm.CplMatchNote = "CPL UUID ve tüm anahtarlar eşleşti";
                            cplMatchedCount++;
                        }
                        else
                        {
                            kdm.CplMatchState = "missing_keys";
                            kdm.CplMatchNote = string.Format("CPL UUID eşleşti fakat {0} anahtar eksik!", missing);
                            cplMissingKeyCount++;
                        }
                    }
                    else
                    {
                        kdm.CplMatchState = "mismatch";
                        kdm.CplMatchNote = "Farklı bir CPL UUID için üretilmiş";
                    }
                }

                if (hasPem)
                {
                    PemAnalysisItem hitPem = res.Pems.FirstOrDefault(p =>
                        !string.IsNullOrEmpty(p.Mediablock.DeviceDnQualifier) &&
                        p.Mediablock.DeviceDnQualifier != "-" &&
                        string.Equals(p.Mediablock.DeviceDnQualifier, kdm.Mediablock.DeviceDnQualifier, StringComparison.Ordinal));

                    if (hitPem != null)
                    {
                        kdm.PemMatchState = "matched";
                        kdm.PemMatchNote = string.Format("Cihaz dnQualifier eşleşti ({0})", hitPem.Mediablock.SerialDisplay);
                        pemMatchedCount++;
                        if (matchedPemItem == null) matchedPemItem = hitPem;
                    }
                    else
                    {
                        kdm.PemMatchState = "mismatch";
                        kdm.PemMatchNote = "Yüklü .PEM sertifikasıyla eşleşmiyor (Farklı cihaz)";
                    }
                }
            }

            // Show compatibility banner whenever at least 2 of (CPL, KDM, PEM) are loaded with KDM
            if (!hasKdm || (!hasCpl && !hasPem))
            {
                res.Compatibility.Visible = false;
                return;
            }

            res.Compatibility.Visible = true;
            int totalKdms = res.Kdms.Count;

            bool cplAllOk = !hasCpl || (cplMatchedCount == totalKdms && cplMissingKeyCount == 0);
            bool cplAnyOk = !hasCpl || cplMatchedCount > 0;
            bool pemAnyOk = !hasPem || pemMatchedCount > 0;

            if (hasCpl)
            {
                if (totalKdms == 1)
                {
                    var k = res.Kdms[0];
                    if (k.CplMatchState == "matched")
                    {
                        res.Compatibility.CplKdmState = "ok";
                        res.Compatibility.CplKdmPillText = "✓  CPL ↔ KDM :  CPL UUID eşleşti";
                    }
                    else if (k.CplMatchState == "missing_keys")
                    {
                        res.Compatibility.CplKdmState = "error";
                        res.Compatibility.CplKdmPillText = "✗  CPL ↔ KDM :  Eksik KeyId var!";
                    }
                    else
                    {
                        res.Compatibility.CplKdmState = "error";
                        res.Compatibility.CplKdmPillText = "✗  CPL ↔ KDM :  CPL UUID uyuşmuyor!";
                    }
                }
                else
                {
                    res.Compatibility.CplKdmState = cplAllOk ? "ok" : (cplAnyOk ? "warn" : "error");
                    res.Compatibility.CplKdmPillText = string.Format("{0}  CPL ↔ KDM :  {1} / {2} KDM eşleşti",
                        cplAllOk ? "✓" : (cplAnyOk ? "⚠" : "✗"), cplMatchedCount, totalKdms);
                }
            }

            if (hasPem)
            {
                if (pemMatchedCount > 0)
                {
                    res.Compatibility.KdmPemState = "ok";
                    string sn = matchedPemItem != null ? matchedPemItem.Mediablock.SerialDisplay : "";
                    res.Compatibility.KdmPemPillText = totalKdms == 1
                        ? "✓  KDM ↔ PEM :  Cihaz dnQualifier eşleşti"
                        : string.Format("✓  KDM ↔ PEM :  MediaBlock {0} eşleşti", sn);
                }
                else
                {
                    res.Compatibility.KdmPemState = "error";
                    res.Compatibility.KdmPemPillText = "✗  KDM ↔ PEM :  Cihaz dnQualifier uyuşmuyor!";
                }
            }

            bool hasExpiredKdm = res.Kdms.Any(k => k.ValidityState == "expired");

            if (cplAllOk && pemAnyOk && !hasExpiredKdm)
            {
                res.Compatibility.Level = "ok";
                if (hasCpl && hasPem)
                {
                    res.Compatibility.Headline = totalKdms == 1
                        ? "Uyumluluk Kontrolü: KDM, yüklenen CPL ve PEM ile tam uyumlu"
                        : string.Format("Çoklu KDM Kontrolü: {0} KDM’in tamamı CPL ile uyumlu · {1} PEM doğrulandı",
                            totalKdms, matchedPemItem != null ? matchedPemItem.Mediablock.SerialDisplay : "Cihaz");
                }
                else if (hasCpl)
                {
                    res.Compatibility.Headline = totalKdms == 1
                        ? "Uyumluluk Kontrolü: KDM, yüklenen CPL dosyası ile uyumlu"
                        : string.Format("Çoklu KDM Kontrolü: {0} KDM’in tamamı CPL ile uyumlu", totalKdms);
                }
                else
                {
                    res.Compatibility.Headline = "Uyumluluk Kontrolü: KDM, yüklenen PEM cihaz sertifikası ile uyumlu";
                }
            }
            else if (!cplAnyOk || !pemAnyOk)
            {
                res.Compatibility.Level = "error";
                if (hasCpl && !cplAnyOk && hasPem && !pemAnyOk)
                    res.Compatibility.Headline = "Uyumsuzluk Tespit Edildi: KDM ne yüklenen CPL ne de PEM cihazıyla eşleşiyor!";
                else if (hasCpl && !cplAnyOk)
                    res.Compatibility.Headline = "Uyumsuzluk Tespit Edildi: Yüklenen KDM bu CPL kurgusu için üretilmemiş!";
                else
                    res.Compatibility.Headline = "Uyumsuzluk Tespit Edildi: Yüklenen KDM bu PEM sertifikasındaki cihaza ait değil!";
            }
            else
            {
                res.Compatibility.Level = "warn";
                res.Compatibility.Headline = hasExpiredKdm
                    ? "Dikkat: Eşleşme doğrulandı ancak süresi dolmuş KDM anahtarı bulunuyor!"
                    : "Kısmi Uyumluluk: Bazı KDM dosyaları farklı bir CPL kurgusuna ait";
            }
        }
    }
}
