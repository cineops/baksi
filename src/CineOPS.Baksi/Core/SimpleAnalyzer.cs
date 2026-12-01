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

        public SimpleAnalysisResponse AddPaths(IEnumerable<string> rawPaths, string lang = "tr")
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
            return BuildResponse(lang);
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
            return BuildResponse(lang);
        }

        public SimpleAnalysisResponse GetCurrent(string lang = "tr")
        {
            return BuildResponse(lang);
        }

        private void AddUniqueFile(string fullPath)
        {
            if (!_loadedPaths.Any(x => string.Equals(x, fullPath, StringComparison.OrdinalIgnoreCase)))
                _loadedPaths.Add(fullPath);
        }

        public static CplAnalysisItem TryParseCplXml(XmlDocument doc, string filepath, Dictionary<string, string> optionalAssetMap = null, string lang = "tr")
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
            string soundText = BuildSoundDisplay(title, sndAssets.Count, metaSoundCfg, actualCh, auxAssets.Count > 0, lang);

            double totalSec = fps > 0 ? (totalFrames / fps) : 0.0;
            TimeSpan ts = TimeSpan.FromSeconds(Math.Round(totalSec));
            string durStr = string.Format("{0:D2}:{1:D2}:{2:D2}", (int)ts.TotalHours, ts.Minutes, ts.Seconds);

            string fpsUnit = Loc.Pick(lang, "kare/sn", "fps", "BpS", "fps");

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
                        CplAnalysisItem cpl = TryParseCplXml(doc, path, null, lang);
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
                                MetaSummary = string.Format("{0} · {1} · {2} · {3}",
                                    MediablockParser.FormatBytes(fi.Length),
                                    cpl.Standard,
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

            EvaluateCompatibility(res, lang);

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

        private static void EvaluateCompatibility(SimpleAnalysisResponse res, string lang)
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
                            kdm.CplMatchNote = Loc.Pick(lang, "CPL UUID ve tüm anahtarlar eşleşti", "CPL UUID & all keys matched", "CPL-UUID & alle Schlüssel stimmen überein", "UUID de CPL y claves coinciden");
                            cplMatchedCount++;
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

                if (hasPem)
                {
                    PemAnalysisItem hitPem = res.Pems.FirstOrDefault(p =>
                        !string.IsNullOrEmpty(p.Mediablock.DeviceDnQualifier) &&
                        p.Mediablock.DeviceDnQualifier != "-" &&
                        string.Equals(p.Mediablock.DeviceDnQualifier, kdm.Mediablock.DeviceDnQualifier, StringComparison.Ordinal));

                    if (hitPem != null)
                    {
                        kdm.PemMatchState = "matched";
                        kdm.PemMatchNote = string.Format(
                            Loc.Pick(lang, "Cihaz dnQualifier eşleşti ({0})", "Device dnQualifier matched ({0})", "Geräte-dnQualifier stimmt überein ({0})", "dnQualifier del dispositivo coincide ({0})"),
                            hitPem.Mediablock.SerialDisplay);
                        pemMatchedCount++;
                        if (matchedPemItem == null) matchedPemItem = hitPem;
                    }
                    else
                    {
                        kdm.PemMatchState = "mismatch";
                        kdm.PemMatchNote = Loc.Pick(lang, "Yüklü .PEM sertifikasıyla eşleşmiyor", "Does not match loaded .PEM certificate", "Stimmt nicht mit .PEM-Zertifikat überein", "No coincide con el certificado .PEM");
                    }
                }
            }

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
                        res.Compatibility.CplKdmPillText = Loc.Pick(lang, "✓  CPL ↔ KDM :  CPL UUID eşleşti", "✓  CPL ↔ KDM :  CPL UUID matched", "✓  CPL ↔ KDM :  CPL-UUID stimmt", "✓  CPL ↔ KDM :  UUID coincide");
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
                    res.Compatibility.CplKdmState = cplAllOk ? "ok" : (cplAnyOk ? "warn" : "error");
                    res.Compatibility.CplKdmPillText = string.Format(
                        Loc.Pick(lang, "{0}  CPL ↔ KDM :  {1} / {2} KDM eşleşti", "{0}  CPL ↔ KDM :  {1} / {2} KDM matched", "{0}  CPL ↔ KDM :  {1} / {2} KDM passend", "{0}  CPL ↔ KDM :  {1} / {2} KDM coinciden"),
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
                        ? Loc.Pick(lang, "✓  KDM ↔ PEM :  Cihaz dnQualifier eşleşti", "✓  KDM ↔ PEM :  Device dnQualifier matched", "✓  KDM ↔ PEM :  dnQualifier stimmt", "✓  KDM ↔ PEM :  dnQualifier coincide")
                        : string.Format(Loc.Pick(lang, "✓  KDM ↔ PEM :  MediaBlock {0} eşleşti", "✓  KDM ↔ PEM :  MediaBlock {0} matched", "✓  KDM ↔ PEM :  MediaBlock {0} stimmt", "✓  KDM ↔ PEM :  MediaBlock {0} coincide"), sn);
                }
                else
                {
                    res.Compatibility.KdmPemState = "error";
                    res.Compatibility.KdmPemPillText = Loc.Pick(lang, "✗  KDM ↔ PEM :  Cihaz dnQualifier uyuşmuyor!", "✗  KDM ↔ PEM :  dnQualifier mismatch!", "✗  KDM ↔ PEM :  dnQualifier abweichend!", "✗  KDM ↔ PEM :  ¡dnQualifier no coincide!");
                }
            }

            bool hasExpiredKdm = res.Kdms.Any(k => k.ValidityState == "expired");

            if (cplAllOk && pemAnyOk && !hasExpiredKdm)
            {
                res.Compatibility.Level = "ok";
                if (hasCpl && hasPem)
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
                if (hasCpl && !cplAnyOk && hasPem && !pemAnyOk)
                    res.Compatibility.Headline = Loc.Pick(lang, "Uyumsuzluk: KDM ne yüklenen CPL ne de PEM cihazıyla eşleşiyor!", "Mismatch: KDM matches neither the loaded CPL nor the PEM certificate!", "Inkompatibel: KDM passt weder zur CPL noch zum PEM-Zertifikat!", "¡Incompatibilidad: El KDM no coincide ni con el CPL ni con el PEM!");
                else if (hasCpl && !cplAnyOk)
                    res.Compatibility.Headline = Loc.Pick(lang, "Uyumsuzluk: Yüklenen KDM bu CPL kurgusu için üretilmemiş!", "Mismatch: Loaded KDM was not generated for this CPL!", "Inkompatibel: KDM wurde nicht für diese CPL erstellt!", "¡Incompatibilidad: El KDM cargado no pertenece a este CPL!");
                else
                    res.Compatibility.Headline = Loc.Pick(lang, "Uyumsuzluk: Yüklenen KDM bu PEM sertifikasındaki cihaza ait değil!", "Mismatch: Loaded KDM does not target this PEM MediaBlock!", "Inkompatibel: KDM gehört nicht zu diesem PEM-MediaBlock!", "¡Incompatibilidad: El KDM no pertenece al MediaBlock de este PEM!");
            }
            else
            {
                res.Compatibility.Level = "warn";
                res.Compatibility.Headline = hasExpiredKdm
                    ? Loc.Pick(lang, "Dikkat: Eşleşme doğrulandı ancak süresi dolmuş KDM bulunuyor!", "Warning: Match verified, but an expired KDM is present!", "Warnung: Übereinstimmung bestätigt, aber KDM ist abgelaufen!", "¡Atención: Coincidencia verificada, pero hay un KDM caducado!")
                    : Loc.Pick(lang, "Kısmi Uyumluluk: Bazı KDM dosyaları farklı bir CPL kurgusuna ait", "Partial Match: Some KDMs belong to a different CPL", "Teilweise kompatibel: Einige KDMs gehören zu einer anderen CPL", "Compatibilidad parcial: Algunos KDM pertenecen a otro CPL");
            }
        }
    }
}
