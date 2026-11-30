using System;
using System.Collections.Generic;
using System.IO;

namespace CineOPS.Baksi.Core
{
    public class MxfHeaderSummary
    {
        public bool ValidPartitionPack { get; set; }
        public bool IsOpAtom { get; set; }
        public bool EncryptedEssence { get; set; }
        public int? StoredWidth { get; set; }
        public int? StoredHeight { get; set; }
        public int? ChannelCount { get; set; }
        public int? AudioSamplingRate { get; set; }
        public int? QuantizationBits { get; set; }
        public long FileSize { get; set; }
    }

    public static class MxfInspector
    {
        private static uint ReadBEUInt32(byte[] data, int offset)
        {
            return ((uint)data[offset] << 24) | ((uint)data[offset + 1] << 16) |
                   ((uint)data[offset + 2] << 8) | data[offset + 3];
        }

        private static int ReadBEInt32(byte[] data, int offset)
        {
            return (data[offset] << 24) | (data[offset + 1] << 16) |
                   (data[offset + 2] << 8) | data[offset + 3];
        }

        private static ushort ReadBEUInt16(byte[] data, int offset)
        {
            return (ushort)((data[offset] << 8) | data[offset + 1]);
        }

        public static MxfHeaderSummary Inspect(string filepath)
        {
            MxfHeaderSummary info = new MxfHeaderSummary();
            if (string.IsNullOrEmpty(filepath) || !File.Exists(filepath))
                return info;

            byte[] data;
            try
            {
                FileInfo fi = new FileInfo(filepath);
                info.FileSize = fi.Length;
                if (fi.Length < 64) return info;

                int toRead = (int)Math.Min(524288L, fi.Length);
                data = new byte[toRead];
                using (FileStream fs = new FileStream(filepath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                {
                    int readTotal = 0;
                    while (readTotal < toRead)
                    {
                        int r = fs.Read(data, readTotal, toRead - readTotal);
                        if (r <= 0) break;
                        readTotal += r;
                    }
                    if (readTotal < toRead)
                        Array.Resize(ref data, readTotal);
                }
            }
            catch
            {
                return info;
            }

            Dictionary<ushort, string> tagMap = new Dictionary<ushort, string>
            {
                { 0x3203, "StoredWidth" },
                { 0x3202, "StoredHeight" },
                { 0x3D07, "ChannelCount" },
                { 0x3D03, "AudioSamplingRate" },
                { 0x3D01, "QuantizationBits" }
            };

            int n = data.Length;
            int pos = 0;
            while (pos <= n - 20)
            {
                int idx = -1;
                for (int i = pos; i <= n - 17; i++)
                {
                    if (data[i] == 0x06 && data[i + 1] == 0x0E && data[i + 2] == 0x2B && data[i + 3] == 0x34)
                    {
                        idx = i;
                        break;
                    }
                }
                if (idx == -1) break;

                byte b0 = data[idx + 16];
                int valOffset = idx + 17;
                long length = 0;
                if (b0 < 0x80)
                {
                    length = b0;
                }
                else
                {
                    int numBytes = b0 & 0x7F;
                    if (numBytes == 0 || numBytes > 8 || valOffset + numBytes > n) { pos = idx + 4; continue; }
                    for (int k = 0; k < numBytes; k++) length = (length << 8) | data[valOffset + k];
                    valOffset += numBytes;
                }
                if (length < 0 || valOffset + length > n) { pos = idx + 4; continue; }

                // Header Partition Pack: 06 0E 2B 34 02 05 01 01 0D 01 02 01 01 02 ...
                if (data[idx + 4] == 0x02 && data[idx + 5] == 0x05 && data[idx + 6] == 0x01 &&
                    data[idx + 8] == 0x0D && data[idx + 9] == 0x01 && data[idx + 10] == 0x02 &&
                    data[idx + 11] == 0x01 && data[idx + 12] == 0x01 && data[idx + 13] == 0x02)
                {
                    info.ValidPartitionPack = true;
                    // Operational pattern UL sits at offset + 64 inside partition pack value
                    if (length >= 80)
                    {
                        int opOff = valOffset + 64;
                        if (data[opOff] == 0x06 && data[opOff + 1] == 0x0E && data[opOff + 12] == 0x10)
                            info.IsOpAtom = true;
                    }
                }
                // Cryptographic Context / Encrypted Essence Container UL
                else if (data[idx + 4] == 0x02 && data[idx + 5] == 0x04 && data[idx + 8] == 0x0D &&
                         data[idx + 9] == 0x01 && data[idx + 10] == 0x03 && data[idx + 11] == 0x01 &&
                         data[idx + 12] == 0x02 && data[idx + 13] == 0x7E)
                {
                    info.EncryptedEssence = true;
                }
                // Primer Pack (local tag -> UL mapping)
                else if (data[idx + 4] == 0x02 && data[idx + 5] == 0x05 && data[idx + 6] == 0x01 &&
                         data[idx + 8] == 0x0D && data[idx + 9] == 0x01 && data[idx + 10] == 0x02 &&
                         data[idx + 11] == 0x01 && data[idx + 12] == 0x01 && data[idx + 13] == 0x05 &&
                         data[idx + 14] == 0x01 && length >= 8)
                {
                    uint count = ReadBEUInt32(data, valOffset);
                    uint itemLen = ReadBEUInt32(data, valOffset + 4);
                    if (itemLen == 18 && 8L + (long)count * 18L <= length)
                    {
                        for (int c = 0; c < count; c++)
                        {
                            int off = valOffset + 8 + c * 18;
                            ushort localTag = ReadBEUInt16(data, off);
                            int u = off + 2;
                            if (data[u] == 0x06 && data[u + 1] == 0x0E && data[u + 2] == 0x2B && data[u + 3] == 0x34 &&
                                data[u + 4] == 0x01 && data[u + 5] == 0x01 && data[u + 6] == 0x01)
                            {
                                if (data[u + 8] == 0x04 && data[u + 9] == 0x01 && data[u + 10] == 0x05 && data[u + 11] == 0x02 && data[u + 12] == 0x02 && data[u + 13] == 0x00) tagMap[localTag] = "StoredWidth";
                                else if (data[u + 8] == 0x04 && data[u + 9] == 0x01 && data[u + 10] == 0x05 && data[u + 11] == 0x02 && data[u + 12] == 0x01 && data[u + 13] == 0x00) tagMap[localTag] = "StoredHeight";
                                else if (data[u + 8] == 0x04 && data[u + 9] == 0x02 && data[u + 10] == 0x01 && data[u + 11] == 0x01 && data[u + 12] == 0x04 && data[u + 13] == 0x00) tagMap[localTag] = "ChannelCount";
                                else if (data[u + 8] == 0x04 && data[u + 9] == 0x02 && data[u + 10] == 0x01 && data[u + 11] == 0x01 && data[u + 12] == 0x01 && data[u + 13] == 0x00) tagMap[localTag] = "AudioSamplingRate";
                                else if (data[u + 8] == 0x04 && data[u + 9] == 0x02 && data[u + 10] == 0x03 && data[u + 11] == 0x01 && data[u + 12] == 0x04 && data[u + 13] == 0x00) tagMap[localTag] = "QuantizationBits";
                            }
                        }
                    }
                }
                // Picture / Sound Essence Descriptor Sets
                else if (data[idx + 4] == 0x02 && data[idx + 5] == 0x53 &&
                         data[idx + 8] == 0x0D && data[idx + 9] == 0x01 && data[idx + 10] == 0x01 &&
                         data[idx + 11] == 0x01 && data[idx + 12] == 0x01)
                {
                    byte clsId = data[idx + 14];
                    if (clsId == 0x27 || clsId == 0x28 || clsId == 0x29 || clsId == 0x42 || clsId == 0x47 || clsId == 0x48)
                    {
                        int p = valOffset, endP = valOffset + (int)length;
                        while (p + 4 <= endP)
                        {
                            ushort tId = ReadBEUInt16(data, p);
                            ushort tLen = ReadBEUInt16(data, p + 2);
                            p += 4;
                            if (p + tLen > endP) break;
                            string fName;
                            if (tagMap.TryGetValue(tId, out fName))
                            {
                                if ((fName == "StoredWidth" || fName == "StoredHeight" || fName == "ChannelCount" || fName == "QuantizationBits") && tLen == 4)
                                {
                                    int v = (int)ReadBEUInt32(data, p);
                                    if (v > 0)
                                    {
                                        if (fName == "StoredWidth") info.StoredWidth = v;
                                        else if (fName == "StoredHeight") info.StoredHeight = v;
                                        else if (fName == "ChannelCount") info.ChannelCount = v;
                                        else if (fName == "QuantizationBits") info.QuantizationBits = v;
                                    }
                                }
                                else if (fName == "AudioSamplingRate" && tLen == 8)
                                {
                                    int num = ReadBEInt32(data, p), den = ReadBEInt32(data, p + 4);
                                    if (den > 0 && num > 0) info.AudioSamplingRate = (int)Math.Round((double)num / den);
                                }
                            }
                            p += tLen;
                        }
                    }
                }
                pos = valOffset + (int)length;
            }

            return info;
        }
    }
}
