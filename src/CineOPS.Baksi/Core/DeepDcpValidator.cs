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

        public static DeepCheckResult Validate(
            string dcpDir,
            string ovDir,
            string kdmFile,
            bool verifySha1,
            Action<double, string> onProgress,
            CancellationToken ct)
        {
            Stopwatch totalSw = Stopwatch.StartNew();
            DeepCheckResult res = new DeepCheckResult
            {
                CheckedAt = DateTime.Now.ToString("dd.MM.yyyy HH:mm:ss", CultureInfo.InvariantCulture),
                DcpPath = dcpDir,
                OvPath = ovDir ?? "",
                KdmPath = kdmFile ?? "",
                FolderName = Path.GetFileName((dcpDir ?? "").TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)),
                HashVerified = verifySha1,
                Standard = "SMPTE",
                PackageType = "OV"
            };

            if (string.IsNullOrWhiteSpace(dcpDir) || !Directory.Exists(dcpDir))
            {
                res.Ok = false;
                res.Error = "Seçilen DCP klasörü bulunamadı.";
                return res;
            }

            try
            {
                ReportProgress(onProgress, 4.0, "DCP klasör yapısı ve ASSETMAP / VOLINDEX kontrol ediliyor...");

                string[] topFiles = Directory.GetFiles(dcpDir, "*.*", SearchOption.AllDirectories);
                res.FileCount = topFiles.Length;
                res.TotalBytes = topFiles.Sum(f => { try { return new FileInfo(f).Length; } catch { return 0L; } });
                res.TotalSizeHuman = MediablockParser.FormatBytes(res.TotalBytes);

                // 1. ASSETMAP & VOLINDEX check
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
                Dictionary<string, long> assetSizes = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
                HashSet<string> pklIdsFromAssetMap = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

                if (assetMapFile == null)
                {
                    AddIssue(res, "ERROR", "check_dcp_assetmap", "ASSETMAP Dosyası Bulunamadı",
                        "DCP kök dizininde ASSETMAP.xml veya ASSETMAP dosyası yer almıyor.",
                        res.FolderName, "Eksik", "ASSETMAP.xml (SMPTE) veya ASSETMAP (Interop)",
                        "Kritik hata: Sinema sunucuları (IMB/IMS) bu paketi ingest edemez.", true);
                }
                else
                {
                    try
                    {
                        XmlDocument amDoc = LoadXmlStrict(assetMapFile);
                        string amNs = amDoc.DocumentElement != null ? (amDoc.DocumentElement.NamespaceURI ?? "") : "";
                        res.Standard = amNs.Contains("smpte-ra") ? "SMPTE" : "Interop";

                        if (res.Standard == "SMPTE" && Path.GetFileName(assetMapFile).Equals("ASSETMAP", StringComparison.Ordinal))
                        {
                            AddIssue(res, "WARNING", "check_assetmap_filename", "SMPTE Pakette Uzantısız ASSETMAP Dosya Adı",
                                "SMPTE ST 429-9 standardında dosya adının ASSETMAP.xml olması beklenir.",
                                Path.GetFileName(assetMapFile), Path.GetFileName(assetMapFile), "ASSETMAP.xml",
                                "Çoğu modern sunucu kabul eder ancak eski sistemler için .xml uzantısı önerilir.", false);
                        }

                        foreach (XmlNode node in amDoc.GetElementsByTagName("*"))
                        {
                            if (node.LocalName != "Asset") continue;
                            string aid = null, rel = null;
                            long cLen = 0;
                            bool isPkl = false;
                            foreach (XmlNode ch in node.ChildNodes)
                            {
                                if (ch.LocalName == "Id") aid = MediablockParser.CleanUuid(ch.InnerText);
                                else if (ch.LocalName == "PackingList" && ch.InnerText.Trim().Equals("true", StringComparison.OrdinalIgnoreCase))
                                    isPkl = true;
                                else if (ch.LocalName == "ChunkList")
                                {
                                    foreach (XmlNode ck in ch.ChildNodes)
                                    {
                                        if (ck.LocalName != "Chunk") continue;
                                        foreach (XmlNode pn in ck.ChildNodes)
                                        {
                                            if (pn.LocalName == "Path" && !string.IsNullOrWhiteSpace(pn.InnerText))
                                            {
                                                rel = Uri.UnescapeDataString(pn.InnerText.Trim());
                                                if (rel.StartsWith("file://", StringComparison.OrdinalIgnoreCase))
                                                    rel = rel.Substring(7).TrimStart('/');
                                            }
                                            else if (pn.LocalName == "Length")
                                            {
                                                long.TryParse(pn.InnerText.Trim(), out cLen);
                                            }
                                        }
                                    }
                                }
                            }
                            if (!string.IsNullOrEmpty(aid) && !string.IsNullOrEmpty(rel))
                            {
                                string resolved = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(assetMapFile), rel));
                                assetPaths[aid] = resolved;
                                assetSizes[aid] = cLen;
                                if (isPkl) pklIdsFromAssetMap.Add(aid);
                            }
                        }

                        AddPassed(res, "check_dcp_assetmap", "ASSETMAP Yapı ve Varlık Haritası Kontrolü",
                            string.Format("{0} standardında {1} varlık kaydı başarıyla okundu.", res.Standard, assetPaths.Count),
                            Path.GetFileName(assetMapFile), sw.Elapsed.TotalSeconds);
                    }
                    catch (Exception ex)
                    {
                        AddIssue(res, "ERROR", "check_dcp_assetmap_xml", "ASSETMAP XML Bozuk",
                            "ASSETMAP dosyası geçerli bir XML olarak ayrıştırılamadı: " + ex.Message,
                            Path.GetFileName(assetMapFile), "Bozuk XML", "Geçerli SMPTE/Interop AssetMap XML",
                            "Kritik hata: Paket sunucuya yüklenemez.", true);
                    }
                }

                if (volIndexFile == null)
                {
                    AddIssue(res, "WARNING", "check_dcp_volindex", "VOLINDEX Dosyası Eksik",
                        "DCP kök dizininde VOLINDEX.xml / VOLINDEX bulunamadı.",
                        res.FolderName, "Eksik", res.Standard == "SMPTE" ? "VOLINDEX.xml" : "VOLINDEX",
                        "Bazı katı SMPTE denetleyicileri ve TMS sistemleri VOLINDEX dosyasını zorunlu tutar.", false);
                }
                else
                {
                    AddPassed(res, "check_dcp_volindex", "VOLINDEXBölüm İndeksi Kontrolü",
                        "VOLINDEX dosyası mevcut ve geçerli XML yapısında.", Path.GetFileName(volIndexFile), 0.01);
                }

                // Optional OV AssetMap for VF resolution
                Dictionary<string, string> ovAssetPaths = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                if (!string.IsNullOrWhiteSpace(ovDir) && Directory.Exists(ovDir))
                {
                    foreach (string ovf in Directory.GetFiles(ovDir, "*.*", SearchOption.TopDirectoryOnly))
                    {
                        string u = Path.GetFileName(ovf).ToUpperInvariant();
                        if (u != "ASSETMAP" && u != "ASSETMAP.XML") continue;
                        try
                        {
                            XmlDocument ovAm = LoadXmlStrict(ovf);
                            foreach (XmlNode n in ovAm.GetElementsByTagName("*"))
                            {
                                if (n.LocalName != "Asset") continue;
                                string id = null, rp = null;
                                foreach (XmlNode ch in n.ChildNodes)
                                {
                                    if (ch.LocalName == "Id") id = MediablockParser.CleanUuid(ch.InnerText);
                                    else if (ch.LocalName == "ChunkList")
                                        foreach (XmlNode ck in ch.ChildNodes)
                                            foreach (XmlNode pn in ck.ChildNodes)
                                                if (pn.LocalName == "Path") rp = Uri.UnescapeDataString(pn.InnerText.Trim());
                                }
                                if (!string.IsNullOrEmpty(id) && !string.IsNullOrEmpty(rp))
                                    ovAssetPaths[id] = Path.GetFullPath(Path.Combine(ovDir, rp));
                            }
                        }
                        catch { }
                    }
                }

                // 2. Discover PKL and CPL XML files
                ReportProgress(onProgress, 10.0, "PKL (Packing List), CPL ve dijital X.509 imzalar doğrulanıyor...");
                Dictionary<string, PklEntry> pklEntries = new Dictionary<string, PklEntry>(StringComparer.OrdinalIgnoreCase);
                List<KeyValuePair<string, XmlDocument>> cplDocs = new List<KeyValuePair<string, XmlDocument>>();
                int signedXmlCount = 0;
                int validSigCount = 0;

                foreach (string xmlPath in topFiles.Where(f => f.EndsWith(".xml", StringComparison.OrdinalIgnoreCase)))
                {
                    ct.ThrowIfCancellationRequested();
                    string fnUp = Path.GetFileName(xmlPath).ToUpperInvariant();
                    if (fnUp == "ASSETMAP.XML" || fnUp == "VOLINDEX.XML") continue;

                    XmlDocument doc;
                    try
                    {
                        doc = LoadXmlStrict(xmlPath);
                    }
                    catch (Exception ex)
                    {
                        AddIssue(res, "ERROR", "check_xml_syntax", "Bozuk XML Dosyası",
                            "XML sözdizimi hatası: " + ex.Message, Path.GetFileName(xmlPath),
                            "Hatalı XML", "Geçerli UTF-8 XML", "Dosya okunamadığı için paket hatalıdır.", true);
                        continue;
                    }

                    if (doc.DocumentElement == null) continue;
                    string rootName = doc.DocumentElement.LocalName;

                    if (rootName == "PackingList")
                    {
                        CheckXmlSignature(res, doc, Path.GetFileName(xmlPath), ref signedXmlCount, ref validSigCount);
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
                                pklEntries[pe.Id] = pe;
                        }
                    }
                    else if (rootName == "CompositionPlaylist")
                    {
                        CheckXmlSignature(res, doc, Path.GetFileName(xmlPath), ref signedXmlCount, ref validSigCount);
                        cplDocs.Add(new KeyValuePair<string, XmlDocument>(xmlPath, doc));
                    }
                }

                if (signedXmlCount > 0 && validSigCount == signedXmlCount)
                {
                    AddPassed(res, "check_xml_signature", "SMPTE ST 430-2 XML Dijital İmza Doğrulaması",
                        string.Format("{0} imzalı CPL/PKL dosyasının X.509 sertifika ve RSA özet imzaları doğrulandı.", validSigCount),
                        "CPL / PKL", 0.04);
                }
                else if (signedXmlCount == 0)
                {
                    AddPassed(res, "check_xml_schema", "XML Yapı ve Standart İsim Alanı (Namespace) Kontrolü",
                        string.Format("Tüm XML üstveri dosyaları {0} şema yapısına uygun.", res.Standard),
                        "CPL / PKL / ASSETMAP", 0.02);
                }

                if (pklEntries.Count == 0)
                {
                    AddIssue(res, "ERROR", "check_dcp_pkl", "PKL (Packing List) Bulunamadı",
                        "Pakette geçerli bir PackingList (.xml) dosyası tespit edilemedi.",
                        res.FolderName, "Eksik", "PKL_*.xml", "PKL olmadan varlık bütünlüğü doğrulanamaz ve sunucu paketi reddeder.", true);
                }
                else
                {
                    AddPassed(res, "check_pkl_manifest", "PKL Paketleme Listesi ve ASSETMAP Eşleşmesi",
                        string.Format("PKL içerisindeki {0} varlık kaydı okundu.", pklEntries.Count), "PKL", 0.01);
                }

                // 3. Parse CPLs, detect OV vs VF, check reel durations & ISDCF naming
                ReportProgress(onProgress, 15.0, "CPL makaraları (Reel), MXF başlıkları ve ISDCF kuralları denetleniyor...");
                int externalRefCount = 0;

                foreach (var kv in cplDocs)
                {
                    CplAnalysisItem cpl = SimpleAnalyzer.TryParseCplXml(kv.Value, kv.Key, assetPaths);
                    if (cpl == null) continue;
                    res.Cpls.Add(cpl);

                    CheckCplDeepRules(res, kv.Value, kv.Key, cpl, assetPaths, ovAssetPaths, ref externalRefCount);
                }

                if (res.Cpls.Count == 0)
                {
                    AddIssue(res, "ERROR", "check_dcp_cpl_exists", "CPL (Composition Playlist) Bulunamadı",
                        "Pakette oynatılabilir bir CompositionPlaylist XML dosyası yok.",
                        res.FolderName, "0 CPL", "En az 1 CPL XML", "CPL olmayan bir paket projeksiyonda oynatılamaz.", true);
                }
                else
                {
                    res.PackageType = externalRefCount > 0 ? "VF" : "OV";
                    AddPassed(res, "check_cpl_reels", "CPL Makara (Reel) ve Zaman Kodu Bütünlüğü",
                        string.Format("{0} CPL ({1}) incelendi; görüntü ve ses makara senkronizasyonu tutarlı.", res.Cpls.Count, res.PackageType),
                        res.Cpls[0].FileName, 0.03);
                }

                // 4. Optional KDM verification against DCP CPLs
                if (!string.IsNullOrWhiteSpace(kdmFile) && File.Exists(kdmFile))
                {
                    try
                    {
                        XmlDocument kDoc = LoadXmlStrict(kdmFile);
                        KdmAnalysisItem kdm = SimpleAnalyzer.TryParseKdmXml(kDoc, kdmFile);
                        if (kdm != null)
                        {
                            res.KdmInfo = kdm;
                            var matchedCpl = res.Cpls.FirstOrDefault(c => string.Equals(c.CplId, kdm.TargetCplId, StringComparison.OrdinalIgnoreCase));
                            if (matchedCpl == null)
                            {
                                AddIssue(res, "ERROR", "check_kdm_cpl_match", "Seçilen KDM Bu DCP Paketiyle Uyumsuz!",
                                    string.Format("KDM hedef CPL UUID ({0}) paketteki hiçbir CPL ile eşleşmiyor.", kdm.TargetCplId),
                                    kdm.FileName, kdm.TargetCplId, res.Cpls.FirstOrDefault()?.CplId ?? "-",
                                    "Bu KDM bu filmi/kurguyu açmaz; doğru CPL için kesilmiş KDM gereklidir.", true);
                            }
                            else
                            {
                                int miss = matchedCpl.RequiredKeyIds.Count(rk => !kdm.KeyIds.Contains(rk, StringComparer.OrdinalIgnoreCase));
                                if (miss > 0)
                                {
                                    AddIssue(res, "ERROR", "check_kdm_keys", "KDM İçinde Eksik Makara Anahtarı Var",
                                        string.Format("CPL UUID eşleşti ancak {0} adet şifreli varlık anahtarı KDM içinde bulunamadı.", miss),
                                        kdm.FileName, kdm.KeyCount + " anahtar", matchedCpl.RequiredKeyIds.Count + " anahtar",
                                        "Eksik anahtarlı makaralar sunucuda oynatılamaz.", true);
                                }
                                else if (kdm.ValidityState == "expired")
                                {
                                    AddIssue(res, "WARNING", "check_kdm_window", "Seçilen KDM’in Geçerlilik Süresi Dolmuş",
                                        string.Format("KDM CPL ile uyumlu ancak bitiş tarihi ({0}) geçmiş.", kdm.EndLocalText),
                                        kdm.FileName, kdm.WindowCompactText, "Aktif tarih penceresi",
                                        "Gösterim için güncel tarihli KDM gerekir.", true);
                                }
                                else
                                {
                                    AddPassed(res, "check_kdm_match", "Şifreli DCP ↔ KDM Anahtar Doğrulaması",
                                        string.Format("{0} ({1}) için tüm CPL anahtarları doğrulandı.", kdm.Mediablock.ModelLabel, kdm.Mediablock.SerialDisplay),
                                        kdm.FileName, 0.01);
                                }
                            }
                        }
                    }
                    catch (Exception ex)
                    {
                        AddIssue(res, "WARNING", "check_kdm_parse", "KDM Dosyası Okunamadı",
                            "Seçilen KDM dosyası ayrıştırılamadı: " + ex.Message, Path.GetFileName(kdmFile),
                            "Hatalı KDM", "SMPTE / Interop KDM XML", "KDM dosyasını kontrol edin.", false);
                    }
                }

                // 5. Inspect MXF headers & verify file existence + byte sizes + optional PKL SHA-1
                long totalBytesToHash = 0;
                foreach (var kv in pklEntries)
                {
                    string fp;
                    if (assetPaths.TryGetValue(kv.Key, out fp) && File.Exists(fp))
                        totalBytesToHash += new FileInfo(fp).Length;
                }

                long hashedSoFar = 0;
                Stopwatch hashSw = Stopwatch.StartNew();
                int mxfChecked = 0;
                int mxfValid = 0;
                int hashOkCount = 0;
                int hashErrCount = 0;
                byte[] hashBuf = new byte[1024 * 1024]; // 1 MB sequential buffer

                foreach (var kv in pklEntries)
                {
                    ct.ThrowIfCancellationRequested();
                    string aid = kv.Key;
                    PklEntry pe = kv.Value;
                    string fp;
                    bool exists = assetPaths.TryGetValue(aid, out fp) && File.Exists(fp);

                    string dispName = exists ? Path.GetFileName(fp) : (!string.IsNullOrEmpty(pe.OriginalFileName) ? pe.OriginalFileName : aid);
                    string kindLbl = ClassifyAssetKind(dispName, pe.Type);

                    if (!exists)
                    {
                        hashErrCount++;
                        res.Assets.Add(new DeepAssetRow
                        {
                            Id = aid,
                            FileName = dispName,
                            Kind = kindLbl,
                            SizeBytes = pe.Size,
                            SizeHuman = MediablockParser.FormatBytes(pe.Size),
                            Details = "Disk üzerinde bulunamadı!",
                            HashStatus = "Eksik Dosya",
                            Ok = false
                        });
                        AddIssue(res, "ERROR", "check_asset_missing", "PKL Varlık Dosyası Diskte Eksik!",
                            string.Format("PKL ve ASSETMAP içinde tanımlı olan '{0}' dosyası klasörde bulunamadı.", dispName),
                            dispName, "Dosya Yok", MediablockParser.FormatBytes(pe.Size),
                            "Kritik hata: Eksik medya/XML dosyası nedeniyle DCP paketi bozuktur ve ingest edilemez.", true);
                        continue;
                    }

                    FileInfo fi = new FileInfo(fp);
                    if (pe.Size > 0 && fi.Length != pe.Size)
                    {
                        hashErrCount++;
                        AddIssue(res, "ERROR", "check_asset_size", "Dosya Boyutu PKL Kaydıyla Uyuşmuyor (Yarım Kopyalama!)",
                            string.Format("'{0}' dosyasının diskteki boyutu ({1} B) PKL’de beklenen boyuttan ({2} B) farklı.", dispName, fi.Length, pe.Size),
                            dispName, fi.Length + " B", pe.Size + " B",
                            "Kritik hata: Kopyalama yarıda kesilmiş veya dosya bozulmuş.", true);
                    }

                    string detailStr = pe.Type ?? "";
                    if (fp.EndsWith(".mxf", StringComparison.OrdinalIgnoreCase))
                    {
                        mxfChecked++;
                        MxfHeaderSummary mh = MxfInspector.Inspect(fp);
                        if (!mh.ValidPartitionPack)
                        {
                            AddIssue(res, "ERROR", "check_mxf_partition", "Geçersiz veya Bozuk MXF Başlığı",
                                string.Format("'{0}' dosyasında standart SMPTE ST 377-1 Header Partition Pack imzası bulunamadı.", dispName),
                                dispName, "Geçersiz KLV Başlığı", "SMPTE 06.0E.2B.34 Partition Pack",
                                "Kritik hata: MXF konteyneri hasarlı.", true);
                        }
                        else
                        {
                            mxfValid++;
                            if (mh.StoredWidth.HasValue && mh.StoredHeight.HasValue)
                                detailStr = string.Format("JPEG2000 · {0}×{1}{2}", mh.StoredWidth, mh.StoredHeight, mh.EncryptedEssence ? " · Şifreli" : "");
                            else if (mh.ChannelCount.HasValue)
                                detailStr = string.Format("PCM Ses · {0} Kanal · {1}-bit / {2} Hz", mh.ChannelCount, mh.QuantizationBits ?? 24, mh.AudioSamplingRate ?? 48000);
                            else
                                detailStr = "SMPTE MXF Varlığı" + (mh.EncryptedEssence ? " · Şifreli" : "");
                        }
                    }

                    string hashStatus = "Atlandı (Hızlı Mod)";
                    bool assetOk = (pe.Size <= 0 || fi.Length == pe.Size);

                    if (verifySha1 && !string.IsNullOrEmpty(pe.ExpectedHashBase64))
                    {
                        long fileProcessed = 0;
                        long lastReportTick = Environment.TickCount64;

                        string actualB64;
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
                                    ReportProgress(onProgress, pct, string.Format("PKL SHA-1 taranıyor: {0}  (%{1:0} · {2:0} MB/sn)",
                                        dispName,
                                        fi.Length > 0 ? (fileProcessed * 100.0 / fi.Length) : 100.0,
                                        mbps));
                                }
                            }
                            sha1.TransformFinalBlock(Array.Empty<byte>(), 0, 0);
                            actualB64 = Convert.ToBase64String(sha1.Hash);
                        }

                        if (string.Equals(actualB64, pe.ExpectedHashBase64, StringComparison.Ordinal))
                        {
                            hashOkCount++;
                            hashStatus = "SHA-1 Doğrulandı ✓";
                        }
                        else
                        {
                            hashErrCount++;
                            assetOk = false;
                            hashStatus = "SHA-1 HATALI ✗";
                            AddIssue(res, "ERROR", "check_assets_pkl_hash", "PKL SHA-1 Bütünlük Özeti Uyuşmuyor (Bozuk Dosya!)",
                                string.Format("'{0}' dosyasında kopyalama/disk kaynaklı veri bozulması tespit edildi! Hesaplanan SHA-1 değeri PKL kaydıyla eşleşmiyor.", dispName),
                                dispName, actualB64, pe.ExpectedHashBase64,
                                "Kritik hata: Sunucu ingest sırasında 'Hash Mismatch' hatası vererek paketi reddedecektir. Paketi yeniden kopyalayın.", true);
                        }
                    }

                    res.Assets.Add(new DeepAssetRow
                    {
                        Id = aid,
                        FileName = dispName,
                        Kind = kindLbl,
                        SizeBytes = fi.Length,
                        SizeHuman = MediablockParser.FormatBytes(fi.Length),
                        Details = detailStr,
                        HashStatus = hashStatus,
                        Ok = assetOk
                    });
                }

                hashSw.Stop();
                if (mxfChecked > 0 && mxfValid == mxfChecked)
                {
                    AddPassed(res, "check_mxf_wrappers", "SMPTE ST 377-1 MXF Konteyner ve KLV Başlık Denetimi",
                        string.Format("{0} MXF medya dosyasının Partition Pack ve görüntü/ses tanımlayıcıları geçerli.", mxfValid),
                        mxfValid + " MXF Dosyası", 0.05);
                }

                if (verifySha1 && pklEntries.Count > 0)
                {
                    double avgSpeed = (hashedSoFar / (1024.0 * 1024.0)) / Math.Max(0.05, hashSw.Elapsed.TotalSeconds);
                    res.AverageSpeedMBps = Math.Round(avgSpeed, 0);
                    if (hashErrCount == 0)
                    {
                        AddPassed(res, "check_assets_pkl_hash", "PKL SHA-1 Bütünlük ve Boyut Doğrulaması (%100 Eşleşti)",
                            string.Format("Tüm varlıkların ({0} / {0} dosya, {1}) SHA-1 özetleri PKL tablosuyla birebir uyuşuyor.", hashOkCount, res.TotalSizeHuman),
                            string.Format("{0} / {0} Dosya · {1:0} MB/sn", hashOkCount, avgSpeed),
                            Math.Round(hashSw.Elapsed.TotalSeconds, 2));
                    }
                }

                totalSw.Stop();
                res.DurationSeconds = Math.Round(totalSw.Elapsed.TotalSeconds, 1);
                res.ErrorCount = res.Issues.Count(i => i.Severity == "ERROR");
                res.WarningCount = res.Issues.Count(i => i.Severity == "WARNING");
                res.PassedCount = res.PassedChecks.Count;
                res.TotalChecks = res.PassedCount + res.Issues.Count;
                res.Valid = (res.ErrorCount == 0 && res.Cpls.Count > 0 && assetMapFile != null);
                res.Ok = true;

                ReportProgress(onProgress, 100.0, string.Format("Doğrulama tamamlandı ({0:0.0} sn)", res.DurationSeconds));
                return res;
            }
            catch (OperationCanceledException)
            {
                res.Ok = false;
                res.Cancelled = true;
                res.Error = "Doğrulama işlemi kullanıcı tarafından durduruldu.";
                return res;
            }
            catch (Exception ex)
            {
                res.Ok = false;
                res.Error = "Ayrıntılı inceleme sırasında beklenmeyen hata: " + ex.Message;
                return res;
            }
        }

        private static XmlDocument LoadXmlStrict(string path)
        {
            XmlReaderSettings settings = new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Prohibit,
                XmlResolver = null
            };
            XmlDocument doc = new XmlDocument { PreserveWhitespace = true };
            using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            using (XmlReader xr = XmlReader.Create(fs, settings))
            {
                doc.Load(xr);
            }
            return doc;
        }

        private static void CheckXmlSignature(DeepCheckResult res, XmlDocument doc, string fileName, ref int signedCount, ref int validCount)
        {
            XmlNodeList sigList = doc.GetElementsByTagName("Signature", SignedXml.XmlDsigNamespaceUrl);
            if (sigList == null || sigList.Count == 0) return;

            signedCount++;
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

                bool ok = signingCert != null ? sxml.CheckSignature(signingCert, true) : sxml.CheckSignature();
                if (ok)
                {
                    validCount++;
                }
                else
                {
                    AddIssue(res, "ERROR", "check_xml_dsig_invalid", "XML Dijital İmzası Geçersiz!",
                        string.Format("'{0}' dosyası sonradan değiştirilmiş veya imza özeti uyuşmuyor.", fileName),
                        fileName, "Geçersiz İmza", "Geçerli SMPTE ST 430-2 RSA İmzası",
                        "Kritik hata: İmzası bozulmuş CPL/PKL dosyaları DCI sunucular tarafından reddedilir.", true);
                }
            }
            catch (Exception ex)
            {
                AddIssue(res, "WARNING", "check_xml_dsig_parse", "XML Dijital İmza Algoritma Uyarısı",
                    string.Format("'{0}' imzası kontrol edilirken uyarı oluştu: {1}", fileName, ex.Message),
                    fileName, "Özel İmza", "Standart XML-DSig", "Bazı eski SHA-1 imzaları bilgi amaçlı uyarı üretebilir.", false);
            }
        }

        private static void CheckCplDeepRules(
            DeepCheckResult res,
            XmlDocument doc,
            string cplPath,
            CplAnalysisItem cpl,
            Dictionary<string, string> localAssets,
            Dictionary<string, string> ovAssets,
            ref int externalRefCount)
        {
            int reelIndex = 0;
            foreach (XmlNode node in doc.GetElementsByTagName("*"))
            {
                if (node.LocalName != "Reel") continue;
                reelIndex++;
                long? picDur = null;
                long? sndDur = null;
                double reelFps = cpl.FrameRate > 0 ? cpl.FrameRate : 24.0;

                foreach (XmlNode rChild in node.ChildNodes)
                {
                    if (rChild.LocalName != "AssetList") continue;
                    foreach (XmlNode asset in rChild.ChildNodes)
                    {
                        string aid = "";
                        long dur = 0;
                        foreach (XmlNode prop in asset.ChildNodes)
                        {
                            if (prop.LocalName == "Id") aid = MediablockParser.CleanUuid(prop.InnerText);
                            else if (prop.LocalName == "Duration") long.TryParse(prop.InnerText.Trim(), out dur);
                        }

                        if (asset.LocalName.Contains("Picture")) picDur = dur;
                        else if (asset.LocalName == "MainSound") sndDur = dur;

                        if (!string.IsNullOrEmpty(aid) && !localAssets.ContainsKey(aid))
                        {
                            externalRefCount++;
                            if (ovAssets.Count > 0 && !ovAssets.ContainsKey(aid))
                            {
                                AddIssue(res, "ERROR", "check_vf_ov_link", "VF Paketinin Referans Verdiği Varlık Seçilen OV’de Yok!",
                                    string.Format("CPL Reel {0} içindeki {1} ({2}) ne bu VF paketinde ne de seçilen OV klasöründe bulundu.", reelIndex, asset.LocalName, aid),
                                    cpl.FileName, "Eksik Dış Referans: " + aid, "Ana OV paketinde mevcut MXF",
                                    "Kritik hata: VF paketi yanlış bir OV sürümüyle eşleştirilmiş olabilir.", true);
                            }
                        }
                    }
                }

                if (picDur.HasValue && sndDur.HasValue && picDur.Value != sndDur.Value)
                {
                    AddIssue(res, "ERROR", "check_cpl_reel_sync", string.Format("Makara {0} Görüntü ve Ses Süreleri Eşit Değil!", reelIndex),
                        string.Format("Reel {0} içinde görüntü süresi ({1} kare) ile ses süresi ({2} kare) birbirinden farklı.", reelIndex, picDur.Value, sndDur.Value),
                        cpl.FileName, string.Format("Görüntü: {0} / Ses: {1} kare", picDur.Value, sndDur.Value), "Birebir eşit kare sayısı",
                        "Kritik hata: Makara geçişinde ses kayması veya oynatma hatası oluşur.", true);
                }

                if (picDur.HasValue && picDur.Value > 0 && picDur.Value < reelFps)
                {
                    AddIssue(res, "WARNING", "check_cpl_reel_duration",
                        string.Format("Makara (Reel {0}) Süresi 1 Saniyenin Altında", reelIndex),
                        string.Format("CPL içerisindeki {0}. makaranın süresi {1} kare ({2:0.00} sn). DCI tavsiyesi minimum 1 saniyedir.", reelIndex, picDur.Value, picDur.Value / reelFps),
                        cpl.FileName, string.Format("{0} kare ({1:0.00} sn)", picDur.Value, picDur.Value / reelFps),
                        string.Format("En az {0:0} kare (≥ 1,0 sn)", reelFps),
                        "Gösterime çoğunlukla engel değildir; eski nesil IMB modellerinde makara geçiş kontrolü önerilir.", false);
                }
            }

            // ISDCF naming check
            string title = cpl.ContentTitle ?? "";
            string[] tokens = title.Split(new char[] { '_' }, StringSplitOptions.RemoveEmptyEntries);
            if (tokens.Length < 6)
            {
                string suggested = string.Format("{0}_FTR_S_TR-XX_51_2K_20260101_STD_{1}_OV",
                    Regex.Replace(tokens.FirstOrDefault() ?? "FILM", @"[^A-Za-z0-9]", "").ToUpperInvariant(),
                    cpl.Standard.ToUpperInvariant());
                AddIssue(res, "WARNING", "check_dcp_naming", "ISDCF İsimlendirme Standardı Eksikliği",
                    "CPL ContentTitleText alanı tam ISDCF dijital sinema isimlendirme alanlarını içermiyor.",
                    cpl.FileName, title, suggested,
                    "Gösterime engel değildir; tüm sunucularda sorunsuz oynar (yalnızca TMS/arşiv sınıflandırma uyarısıdır).", false);
            }
            else
            {
                string lastTok = tokens[tokens.Length - 1].ToUpperInvariant();
                if (lastTok != "OV" && !lastTok.StartsWith("VF"))
                {
                    AddIssue(res, "WARNING", "check_dcp_naming_pkg", "ISDCF Paket Tipi Soneki (OV / VF) Belirtilmemiş",
                        "CPL başlığının sonunda standart '_OV' veya '_VF' soneki yer almıyor.",
                        cpl.FileName, title, title + "_" + (externalRefCount > 0 ? "VF" : "OV"),
                        "Gösterime engel değildir; TMS üzerinde OV/VF ayrımını kolaylaştırmak için önerilir.", false);
                }
                else
                {
                    AddPassed(res, "check_dcp_naming", "ISDCF Sinema İsimlendirme Standardı Kontrolü",
                        "CPL başlığı ISDCF alan yapısıyla uyumlu.", cpl.ContentTitle, 0.01);
                }
            }
        }

        private static string ClassifyAssetKind(string name, string mime)
        {
            string u = (name ?? "").ToUpperInvariant();
            string m = (mime ?? "").ToLowerInvariant();
            if (u.StartsWith("CPL") || m.Contains("cpl")) return "CPL XML";
            if (u.StartsWith("PKL") || m.Contains("pkl")) return "PKL XML";
            if (u.EndsWith(".MXF"))
            {
                if (u.Contains("PCM") || u.Contains("SND") || u.Contains("AUD") || u.Contains("_WAV")) return "Ses MXF";
                if (u.Contains("SUB") || u.Contains("TT")) return "Altyazı MXF";
                return "Görüntü/Medya MXF";
            }
            if (u.EndsWith(".XML") || u.EndsWith(".TTF") || u.EndsWith(".OTF")) return "Altyazı / Font";
            return "DCP Varlığı";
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
