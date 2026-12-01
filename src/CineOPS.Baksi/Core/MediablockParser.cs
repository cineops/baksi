using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.RegularExpressions;

namespace CineOPS.Baksi.Core
{
    public static class MediablockParser
    {
        public static string CleanUuid(string val)
        {
            if (string.IsNullOrEmpty(val)) return "";
            return val.Replace("urn:uuid:", "").Trim().ToLowerInvariant();
        }

        public static string FormatBytes(long bytes)
        {
            if (bytes < 1024) return bytes + " B";
            double kb = bytes / 1024.0;
            if (kb < 1024.0) return kb.ToString("0.#", new CultureInfo("tr-TR")) + " KB";
            double mb = kb / 1024.0;
            if (mb < 1024.0) return mb.ToString("0.0", new CultureInfo("tr-TR")) + " MB";
            double gb = mb / 1024.0;
            return gb.ToString("0.0", new CultureInfo("tr-TR")) + " GB";
        }

        private static string FormatGdcModel(string rawModel)
        {
            if (string.IsNullOrWhiteSpace(rawModel)) return "MediaBlock";
            string up = rawModel.Trim().ToUpperInvariant();
            Match m = Regex.Match(up, @"^([A-Z]{2,3})(\d{4}[A-Z]*)$");
            return m.Success ? (m.Groups[1].Value + "-" + m.Groups[2].Value) : up;
        }

        public static string ExtractDnField(string dnText, string fieldRegex)
        {
            if (string.IsNullOrWhiteSpace(dnText)) return "";
            string pattern = @"(?:^|,|\s)(?:" + fieldRegex + @")\s*=\s*((?:\\.|[^,])+)";
            Match m = Regex.Match(dnText, pattern, RegexOptions.IgnoreCase);
            if (!m.Success) return "";
            return Regex.Replace(m.Groups[1].Value, @"\\(.)", "$1").Trim();
        }

        public static string ExtractDnQualifier(string dnText)
        {
            string val = ExtractDnField(dnText, @"dnQualifier|(?:OID\.)?2\.5\.4\.46");
            return string.IsNullOrEmpty(val) ? "-" : val;
        }

        public static string ExtractIssuerCaSummary(string issuerName)
        {
            if (string.IsNullOrWhiteSpace(issuerName)) return "";
            string issCn = ExtractDnField(issuerName, "CN");
            string issOu = ExtractDnField(issuerName, "OU");
            string issO = ExtractDnField(issuerName, "O");

            if (!string.IsNullOrEmpty(issCn) && !string.IsNullOrEmpty(issOu) &&
                !string.Equals(issCn, issOu, StringComparison.OrdinalIgnoreCase))
                return issCn + " / " + issOu;
            if (!string.IsNullOrEmpty(issCn) && !string.IsNullOrEmpty(issO) &&
                !string.Equals(issCn, issO, StringComparison.OrdinalIgnoreCase))
                return issCn + " / " + issO;
            if (!string.IsNullOrEmpty(issCn)) return issCn;
            if (!string.IsNullOrEmpty(issOu)) return issOu;
            return issO;
        }

        public static MediablockInfo ParseRecipient(string subjectName, string issuerName)
        {
            MediablockInfo mb = new MediablockInfo
            {
                DeviceDnQualifier = ExtractDnQualifier(subjectName),
                IssuerDnQualifier = ExtractDnQualifier(issuerName),
                IssuerCaLabel = ExtractIssuerCaSummary(issuerName)
            };

            if (string.IsNullOrWhiteSpace(subjectName))
                return mb;

            string cn = ExtractDnField(subjectName, "CN");
            if (string.IsNullOrEmpty(cn)) cn = subjectName.Trim();
            string ou = ExtractDnField(subjectName, "OU");
            string org = ExtractDnField(subjectName, "O");

            string metaUp = (cn + " " + ou + " " + org).ToUpperInvariant();

            string entity = cn;
            int dotIdx = cn.IndexOf('.');
            if (dotIdx > 0)
            {
                string prefix = cn.Substring(0, dotIdx).Trim();
                if (Regex.IsMatch(prefix, @"^(SM|LE|MD|FM|SPB|CS|LS|LD|MDI|MDA|MDE|PR|PROJ|TDL|ICMP|IMB|\s)+$", RegexOptions.IgnoreCase))
                    entity = cn.Substring(dotIdx + 1).Trim();
            }

            string entityClean = Regex.Replace(
                entity,
                @"\.(?:DC\.DOLPHIN\.DC\d+\.SMPTE.*|DC\.DOREMILABS\.COM.*|SERVERS\.PRODUCTS\.CA\.GDC-TECH\.COM.*|SERVERS\.CA\.GDC-TECH\.COM.*|PRODUCTS\.CA\.GDC-TECH\.COM.*|CA\.GDC-TECH\.COM.*|XP\.CA(?:256)?\.QUBE\.IN.*|QXI\.CA(?:256)?\.QUBE\.IN.*|CA(?:256)?\.QUBE\.IN.*|DC\..*|BARCO\.COM.*|CINIONIC\.COM.*|CHRISTIEDIGITAL\.COM.*)$",
                "",
                RegexOptions.IgnoreCase).Trim();

            mb.EntityFull = !string.IsNullOrEmpty(entityClean) ? entityClean : (!string.IsNullOrEmpty(entity) ? entity : cn);

            if (metaUp.Contains("DOREMI") || metaUp.Contains("DOLPHIN"))
            {
                mb.Manufacturer = "Dolby / Doremi";
                Match m = Regex.Match(entityClean, @"^([A-Za-z0-9]+)-(\d+)(?:-([A-Za-z0-9]+))?$");
                if (m.Success)
                {
                    string baseMod = m.Groups[1].Value;
                    string mainSn = m.Groups[2].Value;
                    string subUnit = m.Groups[3].Success ? m.Groups[3].Value : "";
                    if (!string.IsNullOrEmpty(subUnit))
                    {
                        mb.ModelLabel = baseMod + "-" + subUnit;
                        mb.SerialDisplay = mainSn + "-" + subUnit;
                    }
                    else
                    {
                        mb.ModelLabel = baseMod;
                        mb.SerialDisplay = mainSn;
                    }
                }
                else
                {
                    string[] parts = Regex.Split(entityClean, @"[-_\.\s]+");
                    if (parts.Length >= 3 && Regex.IsMatch(parts[1], @"^\d+$"))
                    {
                        mb.ModelLabel = parts[0] + "-" + parts[parts.Length - 1];
                        mb.SerialDisplay = parts[1] + "-" + parts[parts.Length - 1];
                    }
                    else if (parts.Length >= 2)
                    {
                        mb.ModelLabel = parts[0];
                        mb.SerialDisplay = parts[1];
                    }
                    else if (parts.Length == 1)
                    {
                        mb.SerialDisplay = parts[0];
                    }
                }
            }
            else if (metaUp.Contains("DOLBY") || metaUp.Contains("CINEA"))
            {
                mb.Manufacturer = "Dolby";
                string entNoCid = Regex.Replace(entityClean, @"_CID\d+.*$", "", RegexOptions.IgnoreCase);
                string entNoPrefix = Regex.Replace(entNoCid, @"^(?:Dolby(?:256)?[-_\.\s]+)", "", RegexOptions.IgnoreCase);

                string rawMod = "-", rawSn = "-";
                Match m = Regex.Match(entNoPrefix, @"^([A-Za-z0-9]+)[-_\.]([A-Za-z0-9-]+)$");
                if (m.Success)
                {
                    rawMod = m.Groups[1].Value.ToUpperInvariant();
                    rawSn = m.Groups[2].Value;
                }
                else
                {
                    string[] parts = Regex.Split(entNoPrefix, @"[-_\.\s]+");
                    if (parts.Length >= 2) { rawMod = parts[0].ToUpperInvariant(); rawSn = parts[parts.Length - 1]; }
                    else if (parts.Length == 1) { rawMod = !string.IsNullOrEmpty(ou) ? ou : "IMB"; rawSn = parts[0]; }
                }

                if (rawMod == "CAT862") mb.ModelLabel = "CAT862 (IMS3000)";
                else if (rawMod == "CAT745") mb.ModelLabel = "CAT745 (IMB)";
                else mb.ModelLabel = rawMod;

                bool isCinea8Hex = Regex.IsMatch(rawSn, @"^[0-9A-Fa-f]{8}$") &&
                                   (rawMod.StartsWith("CAT") || rawMod.StartsWith("DSP") ||
                                    Regex.IsMatch(rawSn, @"[A-Fa-f]") || rawSn.StartsWith("00"));

                ulong decVal;
                if (isCinea8Hex && ulong.TryParse(rawSn, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out decVal))
                {
                    mb.SerialDisplay = rawMod == "CAT745"
                        ? string.Format("H{0:D7} / {0} (Hex: {1})", decVal, rawSn.ToUpperInvariant())
                        : string.Format("{0} (Hex: {1})", decVal, rawSn.ToUpperInvariant());
                }
                else if (Regex.IsMatch(rawSn, @"[A-Fa-f]") && Regex.IsMatch(rawSn, @"^[0-9A-Fa-f]+$") &&
                         ulong.TryParse(rawSn, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out decVal))
                {
                    mb.SerialDisplay = string.Format("{0} (Hex: {1})", decVal, rawSn.ToUpperInvariant());
                }
                else
                {
                    mb.SerialDisplay = rawSn;
                }
            }
            else if (metaUp.Contains("SONY"))
            {
                mb.Manufacturer = "Sony";
                string entNoSony = Regex.Replace(entityClean, @"^Sony[-_\.\s]+", "", RegexOptions.IgnoreCase);
                int lastDot = entNoSony.LastIndexOf('.');
                if (lastDot > 0)
                {
                    mb.ModelLabel = entNoSony.Substring(0, lastDot).Trim().ToUpperInvariant();
                    mb.SerialDisplay = entNoSony.Substring(lastDot + 1).Trim();
                }
                else
                {
                    Match m2 = Regex.Match(entNoSony, @"^([A-Za-z0-9]+(?:-[A-Za-z0-9]+)+)[-_\.\s]+([A-Za-z0-9]+)$");
                    if (m2.Success)
                    {
                        mb.ModelLabel = m2.Groups[1].Value.ToUpperInvariant();
                        mb.SerialDisplay = m2.Groups[2].Value;
                    }
                    else
                    {
                        mb.ModelLabel = (!string.IsNullOrEmpty(ou) && ou.ToUpperInvariant() != "PRO") ? ou : "MediaBlock";
                        mb.SerialDisplay = entNoSony;
                    }
                }
            }
            else if (metaUp.Contains("BARCO") || metaUp.Contains("ICMP") || metaUp.Contains("ALCHEMY") || metaUp.Contains("CINIONIC"))
            {
                mb.Manufacturer = "Barco";
                string entNoBarco = Regex.Replace(entityClean, @"^Barco[-_\.\s]+", "", RegexOptions.IgnoreCase);
                int lastDot = entNoBarco.LastIndexOf('.');
                if (lastDot > 0)
                {
                    mb.ModelLabel = entNoBarco.Substring(0, lastDot).Trim().ToUpperInvariant();
                    mb.SerialDisplay = entNoBarco.Substring(lastDot + 1).Trim();
                }
                else
                {
                    string[] parts = Regex.Split(entNoBarco, @"[-_\.\s]+");
                    if (parts.Length >= 2)
                    {
                        mb.SerialDisplay = parts[parts.Length - 1];
                        mb.ModelLabel = string.Join("-", parts, 0, parts.Length - 1).ToUpperInvariant();
                    }
                    else
                    {
                        mb.ModelLabel = "ICMP";
                        mb.SerialDisplay = entNoBarco;
                    }
                }
            }
            else if (metaUp.Contains("GDC"))
            {
                mb.Manufacturer = "GDC";
                string[] dotParts = entityClean.Split(new char[] { '.' }, StringSplitOptions.RemoveEmptyEntries);
                Regex gdcModelRx = new Regex(@"^(SA|SR|SX|XSP|IMB|ESPEDEO)\d*", RegexOptions.IgnoreCase);
                string gdcSn = "";
                if (dotParts.Length >= 2)
                {
                    if (gdcModelRx.IsMatch(dotParts[0]) && !gdcModelRx.IsMatch(dotParts[1]))
                    {
                        mb.ModelLabel = FormatGdcModel(dotParts[0]);
                        gdcSn = dotParts[1].ToUpperInvariant();
                    }
                    else
                    {
                        gdcSn = dotParts[0].ToUpperInvariant();
                        mb.ModelLabel = FormatGdcModel(dotParts[1]);
                    }
                }
                else
                {
                    string firstTok = dotParts.Length > 0 ? dotParts[0] : entityClean;
                    Match m2 = Regex.Match(firstTok, @"^([A-Za-z0-9]+)-([A-Za-z0-9]+)$");
                    if (m2.Success)
                    {
                        mb.ModelLabel = FormatGdcModel(m2.Groups[1].Value);
                        gdcSn = m2.Groups[2].Value.ToUpperInvariant();
                    }
                    else
                    {
                        gdcSn = firstTok.ToUpperInvariant();
                        mb.ModelLabel = "MediaBlock";
                    }
                }

                Match mGdcShort = Regex.Match(gdcSn, @"^A0*(\d+)$", RegexOptions.IgnoreCase);
                mb.SerialDisplay = mGdcShort.Success ? string.Format("{0} ({1})", gdcSn, mGdcShort.Groups[1].Value) : gdcSn;
            }
            else if (metaUp.Contains("CHRISTIE"))
            {
                mb.Manufacturer = "Christie";
                string entNoChr = Regex.Replace(entityClean, @"^Christie[-_\.\s]+", "", RegexOptions.IgnoreCase);
                int lastDot = entNoChr.LastIndexOf('.');
                if (lastDot > 0)
                {
                    mb.ModelLabel = entNoChr.Substring(0, lastDot).Trim().ToUpperInvariant();
                    mb.SerialDisplay = entNoChr.Substring(lastDot + 1).Trim().ToUpperInvariant();
                }
                else
                {
                    string[] parts = Regex.Split(entNoChr, @"[-_\.\s]+");
                    mb.SerialDisplay = parts.Length > 0 ? parts[parts.Length - 1].ToUpperInvariant() : entNoChr;
                    mb.ModelLabel = parts.Length > 1 ? string.Join("-", parts, 0, parts.Length - 1).ToUpperInvariant() : "IMB";
                }
            }
            else if (metaUp.Contains("QUBE"))
            {
                mb.Manufacturer = "Qube";
                string[] rawDots = entity.Split(new char[] { '.' }, StringSplitOptions.RemoveEmptyEntries);
                mb.SerialDisplay = rawDots.Length > 0 ? rawDots[0] : entityClean;
                if (rawDots.Length >= 2)
                {
                    string qm = rawDots[1].ToUpperInvariant();
                    if (qm == "XP") mb.ModelLabel = "XP-I / XP-D";
                    else if (qm != "CA" && qm != "CA256" && qm != "QUBE" && qm != "IN") mb.ModelLabel = qm;
                    else mb.ModelLabel = "MediaBlock";
                }
                else
                {
                    mb.ModelLabel = mb.SerialDisplay.StartsWith("QCPD", StringComparison.OrdinalIgnoreCase) ? "XP-D / XP-I" : "MediaBlock";
                }
            }
            else
            {
                if (Regex.IsMatch(metaUp, @"\bNEC\b")) mb.Manufacturer = "NEC";
                else if (Regex.IsMatch(metaUp, @"\bUSL\b")) mb.Manufacturer = "USL";
                else if (metaUp.Contains("IMAX")) mb.Manufacturer = "IMAX";
                else if (!string.IsNullOrEmpty(ou)) mb.Manufacturer = ou;
                else if (!string.IsNullOrEmpty(org)) mb.Manufacturer = org;

                string entStripped = Regex.Replace(entityClean, "^" + Regex.Escape(mb.Manufacturer) + @"[-_\.\s]+", "", RegexOptions.IgnoreCase);
                int lastDot = entStripped.LastIndexOf('.');
                int lastDash = entStripped.LastIndexOf('-');
                if (lastDot > 0)
                {
                    mb.ModelLabel = entStripped.Substring(0, lastDot).Trim();
                    mb.SerialDisplay = entStripped.Substring(lastDot + 1).Trim();
                }
                else if (lastDash > 0)
                {
                    mb.ModelLabel = entStripped.Substring(0, lastDash).Trim();
                    mb.SerialDisplay = entStripped.Substring(lastDash + 1).Trim();
                }
                else
                {
                    mb.SerialDisplay = entStripped;
                }
            }

            return mb;
        }

        // ---------------- ASN.1 DER X.509 CERTIFICATE (.PEM / .CER / .CRT) PARSER ----------------
        private static int ReadAsn1Length(byte[] buf, ref int pos)
        {
            if (pos >= buf.Length) return -1;
            int b = buf[pos++];
            if ((b & 0x80) == 0) return b;
            int numBytes = b & 0x7F;
            if (numBytes <= 0 || numBytes > 4 || pos + numBytes > buf.Length) return -1;
            int len = 0;
            for (int i = 0; i < numBytes; i++)
                len = (len << 8) | buf[pos++];
            return len;
        }

        private static void WalkAsn1DerName(byte[] buf, int start, int end, List<string> attrs)
        {
            int p = start;
            while (p < end)
            {
                byte tag = buf[p++];
                int len = ReadAsn1Length(buf, ref p);
                if (len < 0 || p + len > end) break;

                if (tag == 0x30)
                {
                    int q = p;
                    if (q < p + len && buf[q] == 0x06)
                    {
                        q++;
                        int oidLen = ReadAsn1Length(buf, ref q);
                        if (oidLen == 3 && q + 3 <= p + len && buf[q] == 0x55 && buf[q + 1] == 0x04)
                        {
                            byte subId = buf[q + 2];
                            q += 3;
                            if (q < p + len)
                            {
                                byte vTag = buf[q++];
                                int vLen = ReadAsn1Length(buf, ref q);
                                if (vLen >= 0 && q + vLen <= p + len)
                                {
                                    string key = null;
                                    if (subId == 0x2E) key = "dnQualifier";
                                    else if (subId == 0x03) key = "CN";
                                    else if (subId == 0x0B) key = "OU";
                                    else if (subId == 0x0A) key = "O";
                                    else if (subId == 0x06) key = "C";

                                    if (key != null)
                                    {
                                        string val = (vTag == 0x1E)
                                            ? Encoding.BigEndianUnicode.GetString(buf, q, vLen)
                                            : Encoding.UTF8.GetString(buf, q, vLen);
                                        attrs.Add(key + "=" + val.Replace(",", @"\,"));
                                    }
                                }
                            }
                        }
                    }
                    else
                    {
                        WalkAsn1DerName(buf, p, p + len, attrs);
                    }
                }
                else if (tag == 0x31)
                {
                    WalkAsn1DerName(buf, p, p + len, attrs);
                }

                p += len;
            }
        }

        public static string BuildDnFromX500Name(X500DistinguishedName x500)
        {
            if (x500 == null) return "";
            byte[] raw = x500.RawData;
            if (raw != null && raw.Length > 0)
            {
                List<string> attrs = new List<string>();
                WalkAsn1DerName(raw, 0, raw.Length, attrs);
                if (attrs.Count > 0)
                    return string.Join(",", attrs.ToArray());
            }
            return x500.Name ?? "";
        }

        private static bool IsCaCertificate(X509Certificate2 cert)
        {
            foreach (X509Extension ext in cert.Extensions)
            {
                X509BasicConstraintsExtension bc = ext as X509BasicConstraintsExtension;
                if (bc != null)
                    return bc.CertificateAuthority;
            }
            return false;
        }

        public static PemAnalysisItem TryParseCertificateFile(string filepath, string lang = "tr")
        {
            if (string.IsNullOrEmpty(filepath) || !File.Exists(filepath)) return null;

            List<X509Certificate2> certs = new List<X509Certificate2>();
            try
            {
                byte[] rawBytes = File.ReadAllBytes(filepath);
                string asText = Encoding.ASCII.GetString(rawBytes);
                if (asText.Contains("-----BEGIN CERTIFICATE-----"))
                {
                    MatchCollection matches = Regex.Matches(
                        asText,
                        @"-----BEGIN CERTIFICATE-----\s*([A-Za-z0-9+/=\r\n\s]+?)\s*-----END CERTIFICATE-----");
                    foreach (Match m in matches)
                    {
                        string b64 = Regex.Replace(m.Groups[1].Value, @"\s+", "");
                        byte[] der = Convert.FromBase64String(b64);
                        certs.Add(new X509Certificate2(der));
                    }
                }
                else
                {
                    certs.Add(new X509Certificate2(rawBytes));
                }
            }
            catch
            {
                return null;
            }

            if (certs.Count == 0) return null;

            X509Certificate2 leaf = null;
            foreach (X509Certificate2 c in certs)
            {
                if (!IsCaCertificate(c))
                {
                    leaf = c;
                    break;
                }
            }
            if (leaf == null) leaf = certs[0];

            string subjStr = BuildDnFromX500Name(leaf.SubjectName);
            string issStr = BuildDnFromX500Name(leaf.IssuerName);
            MediablockInfo mb = ParseRecipient(subjStr, issStr);
            if (mb.Manufacturer == "Bilinmiyor")
                mb.Manufacturer = Loc.Pick(lang, "Bilinmiyor", "Unknown", "Unbekannt", "Desconocido");

            DateTime nbUtc = leaf.NotBefore.ToUniversalTime();
            DateTime naUtc = leaf.NotAfter.ToUniversalTime();
            DateTime nowUtc = DateTime.UtcNow;

            string state;
            string badge;
            if (nowUtc > naUtc)
            {
                state = "expired";
                badge = string.Format(
                    Loc.Pick(lang, "Süresi Dolmuş · {0:yyyy}", "Expired · {0:yyyy}", "Abgelaufen · {0:yyyy}", "Caducado · {0:yyyy}"),
                    naUtc);
            }
            else if (nowUtc < nbUtc)
            {
                state = "future";
                badge = string.Format(
                    Loc.Pick(lang, "Henüz Başlamadı · {0:yyyy}", "Not Yet Valid · {0:yyyy}", "Noch nicht gültig · {0:yyyy}", "Aún no válido · {0:yyyy}"),
                    nbUtc);
            }
            else
            {
                state = "valid";
                badge = string.Format(
                    Loc.Pick(lang, "Sertifika Geçerli · Bitiş: {0:yyyy}", "Certificate Valid · Exp: {0:yyyy}", "Zertifikat gültig · Bis: {0:yyyy}", "Certificado válido · Exp: {0:yyyy}"),
                    naUtc);
            }

            return new PemAnalysisItem
            {
                FilePath = filepath,
                FileName = Path.GetFileName(filepath),
                ChainCount = certs.Count,
                NotBeforeText = nbUtc.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture),
                NotAfterText = naUtc.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture),
                ExpiryYear = naUtc.Year,
                ValidityState = state,
                ValidityBadgeText = badge,
                Mediablock = mb
            };
        }
    }
}
