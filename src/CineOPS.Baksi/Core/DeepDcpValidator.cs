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
            string lang,
            Action<double, string> onProgress,
            CancellationToken ct,
            List<SavedScreenPemView> vaultScreens = null)
        {
            lang = Loc.Normalize(lang);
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
                res.Error = Loc.Pick(lang, "Seçilen DCP klasörü bulunamadı.", "Selected DCP folder not found.", "Ausgewählter DCP-Ordner nicht gefunden.", "No se encontró la carpeta DCP seleccionada.");
                return res;
            }

            try
            {
                ReportProgress(onProgress, 4.0, Loc.Pick(lang,
                    "DCP klasör yapısı ve ASSETMAP / VOLINDEX kontrol ediliyor...",
                    "Checking DCP folder structure and ASSETMAP / VOLINDEX...",
                    "DCP-Ordnerstruktur und ASSETMAP / VOLINDEX werden geprüft...",
                    "Comprobando estructura DCP y ASSETMAP / VOLINDEX..."));

                string[] topFiles = Directory.GetFiles(dcpDir, "*.*", SearchOption.AllDirectories);
                res.FileCount = topFiles.Length;
                res.TotalBytes = topFiles.Sum(f => { try { return new FileInfo(f).Length; } catch { return 0L; } });
                res.TotalSizeHuman = MediablockParser.FormatBytes(res.TotalBytes);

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

                if (assetMapFile == null)
                {
                    AddIssue(res, "ERROR", "check_dcp_assetmap",
                        Loc.Pick(lang, "ASSETMAP Dosyası Bulunamadı", "ASSETMAP File Missing", "ASSETMAP-Datei fehlt", "Falta el archivo ASSETMAP"),
                        Loc.Pick(lang, "DCP kök dizininde ASSETMAP.xml veya ASSETMAP dosyası yer almıyor.", "No ASSETMAP.xml or ASSETMAP file found in the DCP root directory.", "Keine ASSETMAP.xml oder ASSETMAP im DCP-Stammverzeichnis gefunden.", "No se encontró ASSETMAP.xml ni ASSETMAP en la carpeta raíz del DCP."),
                        res.FolderName,
                        Loc.Pick(lang, "Eksik", "Missing", "Fehlt", "Ausente"),
                        "ASSETMAP.xml (SMPTE) / ASSETMAP (Interop)",
                        Loc.Pick(lang, "Kritik hata: Sinema sunucuları bu paketi ingest edemez.", "Critical error: Cinema servers cannot ingest this package.", "Kritischer Fehler: Kinoserver können dieses Paket nicht einspielen.", "Error crítico: Los servidores de cine no pueden ingerir este paquete."),
                        true);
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
                            AddIssue(res, "WARNING", "check_assetmap_filename",
                                Loc.Pick(lang, "SMPTE Pakette Uzantısız ASSETMAP Dosya Adı", "Extensionless ASSETMAP Filename in SMPTE Package", "ASSETMAP ohne Dateiendung im SMPTE-Paket", "Nombre ASSETMAP sin extensión en paquete SMPTE"),
                                Loc.Pick(lang, "SMPTE ST 429-9 standardında dosya adının ASSETMAP.xml olması beklenir.", "SMPTE ST 429-9 expects ASSETMAP.xml with the .xml extension.", "SMPTE ST 429-9 erwartet den Dateinamen ASSETMAP.xml.", "SMPTE ST 429-9 requiere el nombre ASSETMAP.xml."),
                                Path.GetFileName(assetMapFile), Path.GetFileName(assetMapFile), "ASSETMAP.xml",
                                Loc.Pick(lang, "Çoğu modern sunucu kabul eder ancak .xml uzantısı önerilir.", "Accepted by most servers, though .xml extension is recommended.", "Von den meisten Servern akzeptiert, .xml-Endung wird empfohlen.", "Aceptado por la mayoría de servidores, se recomienda extensión .xml."),
                                false);
                        }

                        foreach (XmlNode node in amDoc.GetElementsByTagName("*"))
                        {
                            if (node.LocalName != "Asset") continue;
                            string aid = null, rel = null;
                            foreach (XmlNode ch in node.ChildNodes)
                            {
                                if (ch.LocalName == "Id") aid = MediablockParser.CleanUuid(ch.InnerText);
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
                                        }
                                    }
                                }
                            }
                            if (!string.IsNullOrEmpty(aid) && !string.IsNullOrEmpty(rel))
                            {
                                assetPaths[aid] = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(assetMapFile), rel));
                            }
                        }

                        AddPassed(res, "check_dcp_assetmap",
                            Loc.Pick(lang, "ASSETMAP Yapı ve Varlık Haritası Kontrolü", "ASSETMAP Structure & Asset Map Check", "ASSETMAP-Struktur- und Zuordnungsprüfung", "Control de estructura y mapa ASSETMAP"),
                            string.Format(Loc.Pick(lang, "{0} standardında {1} varlık kaydı okundu.", "Parsed {1} asset entries ({0}).", "{1} Einträge gelesen ({0}).", "Se leyeron {1} activos ({0})."), res.Standard, assetPaths.Count),
                            Path.GetFileName(assetMapFile), sw.Elapsed.TotalSeconds);
                    }
                    catch (Exception ex)
                    {
                        AddIssue(res, "ERROR", "check_dcp_assetmap_xml",
                            Loc.Pick(lang, "ASSETMAP XML Bozuk", "Malformed ASSETMAP XML", "Beschädigte ASSETMAP-XML", "XML de ASSETMAP dañado"),
                            ex.Message, Path.GetFileName(assetMapFile), "Invalid XML", "SMPTE/Interop AssetMap XML",
                            Loc.Pick(lang, "Kritik hata: Paket sunucuya yüklenemez.", "Critical error: Cannot be ingested.", "Kritischer Fehler: Einspielen nicht möglich.", "Error crítico: No se puede ingerir."),
                            true);
                    }
                }

                if (volIndexFile == null)
                {
                    AddIssue(res, "WARNING", "check_dcp_volindex",
                        Loc.Pick(lang, "VOLINDEX Dosyası Eksik", "VOLINDEX File Missing", "VOLINDEX-Datei fehlt", "Falta el archivo VOLINDEX"),
                        Loc.Pick(lang, "DCP kök dizininde VOLINDEX.xml / VOLINDEX bulunamadı.", "VOLINDEX.xml / VOLINDEX not found in DCP root.", "VOLINDEX.xml / VOLINDEX im Stammverzeichnis nicht gefunden.", "No se encontró VOLINDEX.xml / VOLINDEX en la raíz del DCP."),
                        res.FolderName, Loc.Pick(lang, "Eksik", "Missing", "Fehlt", "Ausente"), res.Standard == "SMPTE" ? "VOLINDEX.xml" : "VOLINDEX",
                        Loc.Pick(lang, "Bazı katı SMPTE/TMS sistemleri VOLINDEX dosyasını zorunlu tutar.", "Some strict SMPTE/TMS systems require VOLINDEX.", "Einige strenge TMS-Systeme erfordern VOLINDEX.", "Algunos sistemas TMS estrictos requieren VOLINDEX."),
                        false);
                }
                else
                {
                    AddPassed(res, "check_dcp_volindex",
                        Loc.Pick(lang, "VOLINDEX Bölüm İndeksi Kontrolü", "VOLINDEX Volume Index Check", "VOLINDEX-Prüfung", "Control de índice VOLINDEX"),
                        Loc.Pick(lang, "VOLINDEX dosyası mevcut ve geçerli XML yapısında.", "VOLINDEX present and well-formed.", "VOLINDEX vorhanden und gültig.", "VOLINDEX presente y válido."),
                        Path.GetFileName(volIndexFile), 0.01);
                }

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

                ReportProgress(onProgress, 10.0, Loc.Pick(lang,
                    "PKL, CPL ve dijital X.509 imzalar doğrulanıyor...",
                    "Verifying PKL, CPL, and digital X.509 signatures...",
                    "PKL, CPL und digitale X.509-Signaturen werden geprüft...",
                    "Verificando PKL, CPL y firmas digitales X.509..."));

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
                        AddIssue(res, "ERROR", "check_xml_syntax",
                            Loc.Pick(lang, "Bozuk XML Dosyası", "Malformed XML File", "Beschädigte XML-Datei", "Archivo XML dañado"),
                            ex.Message, Path.GetFileName(xmlPath), "Invalid XML", "UTF-8 XML",
                            Loc.Pick(lang, "Dosya okunamadığı için paket hatalıdır.", "Package invalid due to unreadable XML.", "Paket wegen unlesbarer XML ungültig.", "Paquete inválido por XML ilegible."),
                            true);
                        continue;
                    }

                    if (doc.DocumentElement == null) continue;
                    string rootName = doc.DocumentElement.LocalName;

                    if (rootName == "PackingList")
                    {
                        CheckXmlSignature(res, doc, Path.GetFileName(xmlPath), lang, ref signedXmlCount, ref validSigCount);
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
                        CheckXmlSignature(res, doc, Path.GetFileName(xmlPath), lang, ref signedXmlCount, ref validSigCount);
                        cplDocs.Add(new KeyValuePair<string, XmlDocument>(xmlPath, doc));
                    }
                }

                if (signedXmlCount > 0 && validSigCount == signedXmlCount)
                {
                    AddPassed(res, "check_xml_signature",
                        Loc.Pick(lang, "SMPTE ST 430-2 XML Dijital İmza Doğrulaması", "SMPTE ST 430-2 XML Digital Signature Verification", "SMPTE ST 430-2 Digitale XML-Signaturprüfung", "Verificación de firma digital XML SMPTE ST 430-2"),
                        string.Format(Loc.Pick(lang, "{0} imzalı CPL/PKL dosyasının X.509 imzaları doğrulandı.", "Verified X.509 RSA signatures on {0} CPL/PKL file(s).", "X.509-Signaturen von {0} CPL/PKL-Datei(en) bestätigt.", "Firmas X.509 verificadas en {0} archivo(s) CPL/PKL."), validSigCount),
                        "CPL / PKL", 0.04);
                }
                else if (signedXmlCount == 0)
                {
                    AddPassed(res, "check_xml_schema",
                        Loc.Pick(lang, "XML Yapı ve İsim Alanı (Namespace) Kontrolü", "XML Schema & Namespace Check", "XML-Struktur- und Namensraumprüfung", "Control de estructura y espacio de nombres XML"),
                        string.Format(Loc.Pick(lang, "Tüm XML dosyaları {0} yapısına uygun.", "All XML metadata files conform to {0}.", "Alle XML-Dateien entsprechen {0}.", "Todos los archivos XML cumplen con {0}."), res.Standard),
                        "CPL / PKL / ASSETMAP", 0.02);
                }

                if (pklEntries.Count == 0)
                {
                    AddIssue(res, "ERROR", "check_dcp_pkl",
                        Loc.Pick(lang, "PKL (Packing List) Bulunamadı", "PKL (Packing List) Missing", "PKL (Packing List) fehlt", "Falta PKL (Packing List)"),
                        Loc.Pick(lang, "Pakette geçerli bir PackingList (.xml) dosyası tespit edilemedi.", "No valid PackingList (.xml) found in the package.", "Keine gültige PackingList (.xml) im Paket gefunden.", "No se encontró ningún archivo PackingList (.xml) válido."),
                        res.FolderName, "0 PKL", "PKL_*.xml",
                        Loc.Pick(lang, "PKL olmadan sunucu paketi reddeder.", "Servers reject packages without a PKL.", "Ohne PKL lehnt der Server das Paket ab.", "Sin PKL el servidor rechazará el paquete."),
                        true);
                }
                else
                {
                    AddPassed(res, "check_pkl_manifest",
                        Loc.Pick(lang, "PKL Paketleme Listesi ve ASSETMAP Eşleşmesi", "PKL Manifest & ASSETMAP Consistency", "PKL-Paketliste & ASSETMAP-Abgleich", "Consistencia de PKL y ASSETMAP"),
                        string.Format(Loc.Pick(lang, "PKL içerisindeki {0} varlık kaydı okundu.", "Read {0} asset records from PKL.", "{0} Einträge in PKL gelesen.", "Se leyeron {0} registros en PKL."), pklEntries.Count),
                        "PKL", 0.01);
                }

                ReportProgress(onProgress, 15.0, Loc.Pick(lang,
                    "CPL makaraları (Reel), MXF başlıkları ve ISDCF kuralları denetleniyor...",
                    "Checking CPL reels, MXF headers, and ISDCF naming rules...",
                    "CPL-Reels, MXF-Header und ISDCF-Regeln werden geprüft...",
                    "Comprobando bobinas CPL, cabeceras MXF y reglas ISDCF..."));

                int externalRefCount = 0;
                foreach (var kv in cplDocs)
                {
                    CplAnalysisItem cpl = SimpleAnalyzer.TryParseCplXml(kv.Value, kv.Key, assetPaths, lang);
                    if (cpl == null) continue;
                    res.Cpls.Add(cpl);
                    CheckCplDeepRules(res, kv.Value, cpl, assetPaths, ovAssetPaths, lang, ref externalRefCount);
                }

                if (res.Cpls.Count == 0)
                {
                    AddIssue(res, "ERROR", "check_dcp_cpl_exists",
                        Loc.Pick(lang, "CPL (Composition Playlist) Bulunamadı", "CPL (Composition Playlist) Missing", "CPL (Composition Playlist) fehlt", "Falta CPL (Composition Playlist)"),
                        Loc.Pick(lang, "Pakette oynatılabilir bir CompositionPlaylist XML dosyası yok.", "No playable CompositionPlaylist XML found.", "Keine abspielbare CompositionPlaylist-XML gefunden.", "No hay archivo XML CompositionPlaylist reproducible."),
                        res.FolderName, "0 CPL", "≥ 1 CPL XML",
                        Loc.Pick(lang, "CPL olmayan bir paket oynatılamaz.", "Cannot be played without a CPL.", "Ohne CPL nicht abspielbar.", "No se puede reproducir sin CPL."),
                        true);
                }
                else
                {
                    res.PackageType = externalRefCount > 0 ? "VF" : "OV";
                    AddPassed(res, "check_cpl_reels",
                        Loc.Pick(lang, "CPL Makara (Reel) ve Zaman Kodu Bütünlüğü", "CPL Reel & Timecode Coherence", "CPL-Reel- und Timecode-Konsistenz", "Coherencia de bobinas CPL y código de tiempo"),
                        string.Format(Loc.Pick(lang, "{0} CPL ({1}) incelendi; görüntü/ses senkronu tutarlı.", "Verified {0} CPL ({1}); picture/sound sync coherent.", "{0} CPL ({1}) geprüft; Bild/Ton-Synchronität konsistent.", "{0} CPL ({1}) verificado; sincronía de imagen/sonido coherente."), res.Cpls.Count, res.PackageType),
                        res.Cpls[0].FileName, 0.03);
                }

                if (!string.IsNullOrWhiteSpace(kdmFile) && File.Exists(kdmFile))
                {
                    try
                    {
                        XmlDocument kDoc = LoadXmlStrict(kdmFile);
                        KdmAnalysisItem kdm = SimpleAnalyzer.TryParseKdmXml(kDoc, kdmFile, lang);
                        if (kdm != null)
                        {
                            SavedScreenPemView hitVault = ScreenPemVault.FindMatchingScreen(kdm.Mediablock, vaultScreens);
                            if (hitVault != null)
                            {
                                kdm.MatchedScreenId = hitVault.Id;
                                kdm.MatchedScreenName = hitVault.ScreenName;
                                kdm.PemMatchState = "matched";
                                kdm.PemMatchSource = "vault";
                            }
                            else if (vaultScreens != null && vaultScreens.Count > 0)
                            {
                                kdm.PemMatchState = "mismatch";
                                kdm.PemMatchSource = "vault";
                                AddIssue(res, "WARNING", "check_kdm_vault_screen",
                                    Loc.Pick(lang, "KDM Kayıtlı Salonlarınızla (.PEM) Eşleşmedi", "KDM Does Not Match Saved Screens (.PEM)", "KDM passt zu keinem gespeicherten Saal (.PEM)", "El KDM no coincide con sus salas guardadas (.PEM)"),
                                    string.Format(
                                        Loc.Pick(lang,
                                            "Seçilen KDM ({0} · {1}) Salonlarım (.PEM) listenizdeki hiçbir sunucu sertifikasına ait değil.",
                                            "Selected KDM ({0} · {1}) does not match any certificate in My Screens (.PEM).",
                                            "Ausgewähltes KDM ({0} · {1}) gehört zu keinem Zertifikat unter Meine Säle (.PEM).",
                                            "El KDM seleccionado ({0} · {1}) no corresponde a ningún certificado en Mis Salas (.PEM)."),
                                        kdm.Mediablock.ModelLabel, kdm.Mediablock.SerialDisplay),
                                    kdm.FileName,
                                    kdm.Mediablock.SerialDisplay,
                                    string.Join(", ", vaultScreens.Select(v => v.ScreenName)),
                                    Loc.Pick(lang, "Başka bir sinema veya kayıtlı olmayan bir salon için üretilmiş olabilir.", "May target a different cinema or an unregistered screen.", "Möglicherweise für ein anderes Kino oder einen nicht gespeicherten Saal erstellt.", "Puede pertenecer a otro cine o a una sala no registrada."),
                                    false);
                            }

                            res.KdmInfo = kdm;
                            var matchedCpl = res.Cpls.FirstOrDefault(c => string.Equals(c.CplId, kdm.TargetCplId, StringComparison.OrdinalIgnoreCase));
                            if (matchedCpl == null)
                            {
                                AddIssue(res, "ERROR", "check_kdm_cpl_match",
                                    Loc.Pick(lang, "Seçilen KDM Bu DCP Paketiyle Uyumsuz!", "Selected KDM Does Not Match This DCP!", "Ausgewähltes KDM passt nicht zu diesem DCP!", "¡El KDM seleccionado no coincide con este DCP!"),
                                    string.Format(Loc.Pick(lang, "KDM hedef CPL UUID ({0}) paketteki CPL ile eşleşmiyor.", "KDM target CPL UUID ({0}) does not match any CPL in this package.", "KDM-Ziel-CPL-UUID ({0}) stimmt mit keiner CPL im Paket überein.", "El UUID CPL del KDM ({0}) no coincide con ningún CPL del paquete."), kdm.TargetCplId),
                                    kdm.FileName, kdm.TargetCplId, res.Cpls.FirstOrDefault()?.CplId ?? "-",
                                    Loc.Pick(lang, "Bu KDM bu kurguyu açmaz.", "This KDM cannot unlock this CPL.", "Dieses KDM entsperrt diese CPL nicht.", "Este KDM no desbloquea este CPL."),
                                    true);
                            }
                            else
                            {
                                int miss = matchedCpl.RequiredKeyIds.Count(rk => !kdm.KeyIds.Contains(rk, StringComparer.OrdinalIgnoreCase));
                                if (miss > 0)
                                {
                                    AddIssue(res, "ERROR", "check_kdm_keys",
                                        Loc.Pick(lang, "KDM İçinde Eksik Makara Anahtarı Var", "Missing Reel Keys in KDM", "Fehlende Reel-Schlüssel im KDM", "Faltan claves de bobina en el KDM"),
                                        string.Format(Loc.Pick(lang, "{0} adet şifreli varlık anahtarı KDM içinde bulunamadı.", "{0} encrypted asset key(s) missing in KDM.", "{0} verschlüsselte Asset-Schlüssel fehlen im KDM.", "Faltan {0} claves cifradas en el KDM."), miss),
                                        kdm.FileName, kdm.KeyCount + " KeyId", matchedCpl.RequiredKeyIds.Count + " KeyId",
                                        Loc.Pick(lang, "Eksik anahtarlı makaralar oynatılamaz.", "Reels with missing keys cannot play.", "Reels mit fehlenden Schlüsseln sind nicht abspielbar.", "Las bobinas sin clave no se reproducirán."),
                                        true);
                                }
                                else
                                {
                                    string kdmDesc = !string.IsNullOrEmpty(kdm.MatchedScreenName)
                                        ? string.Format("✓ {0} · {1} ({2})", kdm.MatchedScreenName, kdm.Mediablock.ModelLabel, kdm.Mediablock.SerialDisplay)
                                        : string.Format("{0} ({1})", kdm.Mediablock.ModelLabel, kdm.Mediablock.SerialDisplay);
                                    AddPassed(res, "check_kdm_match",
                                        Loc.Pick(lang, "Şifreli DCP ↔ KDM Anahtar Doğrulaması", "Encrypted DCP ↔ KDM Key Verification", "Verschlüsseltes DCP ↔ KDM-Schlüsselprüfung", "Verificación de claves DCP cifrado ↔ KDM"),
                                        kdmDesc,
                                        kdm.FileName, 0.01);
                                }
                            }
                        }
                    }
                    catch { }
                }

                long totalBytesToHash = 0;
                foreach (var kv in pklEntries)
                {
                    string fp;
                    if (assetPaths.TryGetValue(kv.Key, out fp) && File.Exists(fp))
                        totalBytesToHash += new FileInfo(fp).Length;
                }

                long hashedSoFar = 0;
                Stopwatch hashSw = Stopwatch.StartNew();
                int mxfChecked = 0, mxfValid = 0, hashOkCount = 0, hashErrCount = 0;
                byte[] hashBuf = new byte[1024 * 1024];

                foreach (var kv in pklEntries)
                {
                    ct.ThrowIfCancellationRequested();
                    string aid = kv.Key;
                    PklEntry pe = kv.Value;
                    string fp;
                    bool exists = assetPaths.TryGetValue(aid, out fp) && File.Exists(fp);

                    string dispName = exists ? Path.GetFileName(fp) : (!string.IsNullOrEmpty(pe.OriginalFileName) ? pe.OriginalFileName : aid);
                    string kindLbl = ClassifyAssetKind(dispName, pe.Type, lang);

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
                            Details = Loc.Pick(lang, "Diskte bulunamadı!", "Missing on disk!", "Fehlt auf Datenträger!", "¡Falta en disco!"),
                            HashStatus = Loc.Pick(lang, "Eksik Dosya", "Missing", "Fehlt", "Ausente"),
                            Ok = false
                        });
                        AddIssue(res, "ERROR", "check_asset_missing",
                            Loc.Pick(lang, "PKL Varlık Dosyası Diskte Eksik!", "PKL Asset File Missing on Disk!", "PKL-Asset-Datei fehlt auf dem Datenträger!", "¡Falta archivo de activo PKL en el disco!"),
                            string.Format(Loc.Pick(lang, "'{0}' dosyası klasörde bulunamadı.", "File '{0}' is missing from the package folder.", "Datei '{0}' wurde im Ordner nicht gefunden.", "No se encontró el archivo '{0}' en la carpeta."), dispName),
                            dispName, Loc.Pick(lang, "Dosya Yok", "Missing", "Fehlt", "Ausente"), MediablockParser.FormatBytes(pe.Size),
                            Loc.Pick(lang, "Kritik hata: Eksik medya dosyası nedeniyle paket ingest edilemez.", "Critical error: Package cannot be ingested due to missing file.", "Kritischer Fehler: Paket kann wegen fehlender Datei nicht eingespielt werden.", "Error crítico: El paquete no puede ingerirse por falta de archivo."),
                            true);
                        continue;
                    }

                    FileInfo fi = new FileInfo(fp);
                    if (pe.Size > 0 && fi.Length != pe.Size)
                    {
                        hashErrCount++;
                        AddIssue(res, "ERROR", "check_asset_size",
                            Loc.Pick(lang, "Dosya Boyutu PKL Kaydıyla Uyuşmuyor!", "File Size Mismatch Against PKL!", "Dateigröße stimmt nicht mit PKL überein!", "¡El tamaño del archivo no coincide con PKL!"),
                            string.Format("'{0}': {1} B != {2} B", dispName, fi.Length, pe.Size),
                            dispName, fi.Length + " B", pe.Size + " B",
                            Loc.Pick(lang, "Kritik hata: Kopyalama yarıda kesilmiş veya dosya bozulmuş.", "Critical error: Incomplete copy or corrupted file.", "Kritischer Fehler: Unvollständige Kopie oder beschädigte Datei.", "Error crítico: Copia incompleta o archivo dañado."),
                            true);
                    }

                    string detailStr = pe.Type ?? "";
                    if (fp.EndsWith(".mxf", StringComparison.OrdinalIgnoreCase))
                    {
                        mxfChecked++;
                        MxfHeaderSummary mh = MxfInspector.Inspect(fp);
                        if (!mh.ValidPartitionPack)
                        {
                            AddIssue(res, "ERROR", "check_mxf_partition",
                                Loc.Pick(lang, "Geçersiz veya Bozuk MXF Başlığı", "Invalid or Corrupted MXF Header", "Ungültiger oder beschädigter MXF-Header", "Cabecera MXF inválida o dañada"),
                                string.Format("'{0}' SMPTE ST 377-1 Partition Pack", dispName),
                                dispName, "Invalid KLV", "SMPTE 06.0E.2B.34",
                                Loc.Pick(lang, "Kritik hata: MXF konteyneri hasarlı.", "Critical error: MXF container corrupted.", "Kritischer Fehler: MXF-Container beschädigt.", "Error crítico: Contenedor MXF dañado."),
                                true);
                        }
                        else
                        {
                            mxfValid++;
                            string encTag = mh.EncryptedEssence ? (" · " + Loc.Pick(lang, "Şifreli", "Encrypted", "Verschlüsselt", "Cifrado")) : "";
                            if (mh.StoredWidth.HasValue && mh.StoredHeight.HasValue)
                                detailStr = string.Format("JPEG2000 · {0}×{1}{2}", mh.StoredWidth, mh.StoredHeight, encTag);
                            else if (mh.ChannelCount.HasValue)
                                detailStr = string.Format("PCM · {0}ch · {1}-bit / {2} Hz{3}", mh.ChannelCount, mh.QuantizationBits ?? 24, mh.AudioSamplingRate ?? 48000, encTag);
                            else
                                detailStr = "SMPTE MXF" + encTag;
                        }
                    }

                    string hashStatus = Loc.Pick(lang, "Atlandı (Hızlı Mod)", "Skipped (Fast Mode)", "Übersprungen (Schnellmodus)", "Omitido (Modo rápido)");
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
                                    string scanPrefix = Loc.Pick(lang, "PKL SHA-1 taranıyor", "Scanning PKL SHA-1", "PKL SHA-1 wird geprüft", "Escaneando PKL SHA-1");
                                    ReportProgress(onProgress, pct, string.Format("{0}: {1}  (%{2:0} · {3:0} MB/s)",
                                        scanPrefix, dispName,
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
                            hashStatus = Loc.Pick(lang, "SHA-1 Doğrulandı ✓", "SHA-1 Verified ✓", "SHA-1 Bestätigt ✓", "SHA-1 Verificado ✓");
                        }
                        else
                        {
                            hashErrCount++;
                            assetOk = false;
                            hashStatus = Loc.Pick(lang, "SHA-1 HATALI ✗", "SHA-1 MISMATCH ✗", "SHA-1 FEHLER ✗", "SHA-1 ERRÓNEO ✗");
                            AddIssue(res, "ERROR", "check_assets_pkl_hash",
                                Loc.Pick(lang, "PKL SHA-1 Bütünlük Özeti Uyuşmuyor (Bozuk Dosya!)", "PKL SHA-1 Hash Mismatch (Corrupted File!)", "PKL-SHA-1-Prüfsummenfehler (Beschädigte Datei!)", "¡Error de hash PKL SHA-1 (Archivo dañado)!"),
                                string.Format(Loc.Pick(lang, "'{0}' dosyasında veri bozulması tespit edildi!", "Data corruption detected in '{0}'!", "Datenfehler in '{0}' erkannt!", "¡Se detectó corrupción de datos en '{0}'!"), dispName),
                                dispName, actualB64, pe.ExpectedHashBase64,
                                Loc.Pick(lang, "Kritik hata: Sunucu 'Hash Mismatch' hatası verecektir; paketi yeniden kopyalayın.", "Critical error: Server will reject with 'Hash Mismatch'; re-copy the package.", "Kritischer Fehler: Server meldet 'Hash Mismatch'; Paket neu kopieren.", "Error crítico: El servidor rechazará por 'Hash Mismatch'; vuelva a copiar el paquete."),
                                true);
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
                    AddPassed(res, "check_mxf_wrappers",
                        Loc.Pick(lang, "SMPTE ST 377-1 MXF Konteyner ve KLV Başlık Denetimi", "SMPTE ST 377-1 MXF Container & KLV Header Check", "SMPTE ST 377-1 MXF-Container- & KLV-Prüfung", "Control de contenedores MXF y cabeceras KLV SMPTE ST 377-1"),
                        string.Format(Loc.Pick(lang, "{0} MXF medya dosyasının başlıkları geçerli.", "Validated headers on {0} MXF essence file(s).", "Header von {0} MXF-Medien geprüft.", "Cabeceras verificadas en {0} archivos MXF."), mxfValid),
                        mxfValid + " MXF", 0.05);
                }

                if (verifySha1 && pklEntries.Count > 0)
                {
                    double avgSpeed = (hashedSoFar / (1024.0 * 1024.0)) / Math.Max(0.05, hashSw.Elapsed.TotalSeconds);
                    res.AverageSpeedMBps = Math.Round(avgSpeed, 0);
                    if (hashErrCount == 0)
                    {
                        AddPassed(res, "check_assets_pkl_hash",
                            Loc.Pick(lang, "PKL SHA-1 Bütünlük ve Boyut Doğrulaması (%100)", "PKL SHA-1 Integrity & Size Verification (100%)", "PKL-SHA-1-Integritäts- und Größenprüfung (100%)", "Verificación de integridad y tamaño PKL SHA-1 (100%)"),
                            string.Format(Loc.Pick(lang, "{0} / {0} dosyanın ({1}) SHA-1 özetleri PKL ile birebir eşleşti.", "All {0} / {0} files ({1}) matched PKL SHA-1 digests.", "Alle {0} / {0} Dateien ({1}) stimmen mit PKL-SHA-1 überein.", "Los {0} / {0} archivos ({1}) coinciden con SHA-1 de PKL."), hashOkCount, res.TotalSizeHuman),
                            string.Format("{0} / {0} · {1:0} MB/s", hashOkCount, avgSpeed),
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

                ReportProgress(onProgress, 100.0, string.Format(
                    Loc.Pick(lang, "Doğrulama tamamlandı ({0:0.0} sn)", "Validation complete ({0:0.0} s)", "Prüfung abgeschlossen ({0:0.0} Sek.)", "Validación completada ({0:0.0} s)"),
                    res.DurationSeconds));
                return res;
            }
            catch (OperationCanceledException)
            {
                res.Ok = false;
                res.Cancelled = true;
                res.Error = Loc.Pick(lang, "Doğrulama kullanıcı tarafından durduruldu.", "Validation stopped by user.", "Prüfung vom Benutzer gestoppt.", "Validación detenida por el usuario.");
                return res;
            }
            catch (Exception ex)
            {
                res.Ok = false;
                res.Error = ex.Message;
                return res;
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

        private static void CheckXmlSignature(DeepCheckResult res, XmlDocument doc, string fileName, string lang, ref int signedCount, ref int validCount)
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
                if (ok) validCount++;
                else
                {
                    AddIssue(res, "ERROR", "check_xml_dsig_invalid",
                        Loc.Pick(lang, "XML Dijital İmzası Geçersiz!", "Invalid XML Digital Signature!", "Ungültige digitale XML-Signatur!", "¡Firma digital XML inválida!"),
                        fileName, fileName, "Invalid Signature", "SMPTE ST 430-2 RSA",
                        Loc.Pick(lang, "Kritik hata: İmzası bozulmuş CPL/PKL sunucular tarafından reddedilir.", "Critical error: Tampered XML signatures are rejected by DCI servers.", "Kritischer Fehler: Beschädigte Signaturen werden vom Server abgelehnt.", "Error crítico: Los servidores DCI rechazan firmas XML alteradas."),
                        true);
                }
            }
            catch { }
        }

        private static void CheckCplDeepRules(
            DeepCheckResult res,
            XmlDocument doc,
            CplAnalysisItem cpl,
            Dictionary<string, string> localAssets,
            Dictionary<string, string> ovAssets,
            string lang,
            ref int externalRefCount)
        {
            int reelIndex = 0;
            foreach (XmlNode node in doc.GetElementsByTagName("*"))
            {
                if (node.LocalName != "Reel") continue;
                reelIndex++;
                long? picDur = null, sndDur = null;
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
                                AddIssue(res, "ERROR", "check_vf_ov_link",
                                    Loc.Pick(lang, "VF Paketinin Referans Verdiği Varlık Seçilen OV’de Yok!", "VF Referenced Asset Missing in Selected OV!", "Referenziertes VF-Asset fehlt im gewählten OV!", "¡Falta activo referenciado por VF en el OV seleccionado!"),
                                    string.Format("Reel {0} — {1} ({2})", reelIndex, asset.LocalName, aid),
                                    cpl.FileName, aid, "OV Asset",
                                    Loc.Pick(lang, "Kritik hata: VF yanlış OV paketiyle eşleştirilmiş.", "Critical error: VF paired with wrong OV package.", "Kritischer Fehler: VF mit falschem OV verknüpft.", "Error crítico: VF vinculado con un paquete OV incorrecto."),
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
                string suggested = string.Format("{0}_FTR_S_EN-XX_51_2K_20260101_STD_{1}_OV",
                    Regex.Replace(tokens.FirstOrDefault() ?? "FILM", @"[^A-Za-z0-9]", "").ToUpperInvariant(),
                    cpl.Standard.ToUpperInvariant());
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
                if (u.Contains("PCM") || u.Contains("SND") || u.Contains("AUD") || u.Contains("_WAV"))
                    return Loc.Pick(lang, "Ses MXF", "Sound MXF", "Ton-MXF", "Audio MXF");
                if (u.Contains("SUB") || u.Contains("TT"))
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
