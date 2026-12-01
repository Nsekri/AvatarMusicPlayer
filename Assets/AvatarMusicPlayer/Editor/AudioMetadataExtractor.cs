using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;

namespace MusicPlayer.Editor
{
    public struct ExtractedAudioMetadata
    {
        public string title;
        public string artist;
        public string embeddedLyrics;
        public byte[] coverImageBytes;
        public string coverExtension;

        public bool HasTitle => !string.IsNullOrWhiteSpace(title);
        public bool HasArtist => !string.IsNullOrWhiteSpace(artist) && artist != "Unknown Artist";
        public bool HasLyrics => !string.IsNullOrWhiteSpace(embeddedLyrics);
        public bool HasCover => coverImageBytes != null && coverImageBytes.Length > 16;
    }

    /// <summary>
    /// Zero-dependency pure C# audio metadata extractor.
    /// Supports:
    /// - MP3: ID3v2.2 / v2.3 / v2.4 (TIT2/TT2, TPE1/TP1, TPE2, APIC/PIC, USLT/ULT, SYLT, TXXX lyrics, unsync &amp; data-length flags) + ID3v1 fallback
    /// - FLAC: VORBIS_COMMENT (TITLE, ARTIST, ALBUMARTIST, LYRICS/UNSYNCEDLYRICS/SYNCEDLYRICS, METADATA_BLOCK_PICTURE) + PICTURE block
    /// - OGG Vorbis: Comment header (TITLE, ARTIST, ALBUMARTIST, LYRICS, METADATA_BLOCK_PICTURE)
    /// - WAV / AIFF: Embedded ID3 chunk + RIFF LIST/INFO (INAM, IART)
    /// - Smart CJK decoding for mislabeled ISO-8859-1 tags (UTF-8 / GB18030 / Shift-JIS detection)
    /// </summary>
    public static class AudioMetadataExtractor
    {
        public static ExtractedAudioMetadata Extract(string filePath)
        {
            var meta = new ExtractedAudioMetadata
            {
                title = string.Empty,
                artist = string.Empty,
                embeddedLyrics = string.Empty,
                coverImageBytes = null,
                coverExtension = ".jpg"
            };

            if (string.IsNullOrEmpty(filePath) || !File.Exists(filePath))
            {
                return meta;
            }

            try
            {
                string ext = Path.GetExtension(filePath).ToLowerInvariant();
                if (ext == ".mp3")
                {
                    ParseMp3(filePath, ref meta);
                }
                else if (ext == ".flac")
                {
                    ParseFlac(filePath, ref meta);
                }
                else if (ext == ".ogg")
                {
                    ParseOggVorbis(filePath, ref meta);
                }
                else if (ext == ".wav")
                {
                    ParseWav(filePath, ref meta);
                }
                else if (ext == ".aiff" || ext == ".aif")
                {
                    ParseAiff(filePath, ref meta);
                }
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[AvatarMusicPlayer] Metadata extraction warning for '{Path.GetFileName(filePath)}': {ex.Message}");
            }

            // Fallback to filename pattern: "Artist - Title" or "Title"
            if (string.IsNullOrWhiteSpace(meta.title))
            {
                string baseName = Path.GetFileNameWithoutExtension(filePath);
                int dashIdx = baseName.IndexOf(" - ", StringComparison.Ordinal);
                if (dashIdx > 0 && dashIdx < baseName.Length - 3)
                {
                    if (string.IsNullOrWhiteSpace(meta.artist))
                    {
                        meta.artist = baseName.Substring(0, dashIdx).Trim();
                    }
                    meta.title = baseName.Substring(dashIdx + 3).Trim();
                }
                else
                {
                    meta.title = baseName.Trim();
                }
            }

            if (string.IsNullOrWhiteSpace(meta.artist))
            {
                meta.artist = "Unknown Artist";
            }

            return meta;
        }

        // =========================================================================
        // MP3 (ID3v2.2 / v2.3 / v2.4 + ID3v1 fallback)
        // =========================================================================
        private static void ParseMp3(string filePath, ref ExtractedAudioMetadata meta)
        {
            using (var fs = File.OpenRead(filePath))
            {
                ParseId3v2Stream(fs, 0, ref meta);

                // Fallback to ID3v1 (last 128 bytes) if title or artist still missing
                if ((string.IsNullOrWhiteSpace(meta.title) || string.IsNullOrWhiteSpace(meta.artist)) && fs.Length >= 128)
                {
                    fs.Seek(-128, SeekOrigin.End);
                    byte[] v1 = new byte[128];
                    if (fs.Read(v1, 0, 128) == 128 && v1[0] == 'T' && v1[1] == 'A' && v1[2] == 'G')
                    {
                        if (string.IsNullOrWhiteSpace(meta.title))
                            meta.title = DecodeLegacyBytes(v1, 3, 30).Trim('\0', ' ');
                        if (string.IsNullOrWhiteSpace(meta.artist))
                            meta.artist = DecodeLegacyBytes(v1, 33, 30).Trim('\0', ' ');
                    }
                }
            }
        }

        private static void ParseId3v2Stream(Stream fs, long startOffset, ref ExtractedAudioMetadata meta)
        {
            fs.Seek(startOffset, SeekOrigin.Begin);
            byte[] header = new byte[10];
            if (fs.Read(header, 0, 10) < 10) return;
            if (header[0] != 'I' || header[1] != 'D' || header[2] != '3') return;

            byte versionMajor = header[3]; // 2 = v2.2, 3 = v2.3, 4 = v2.4
            byte flags = header[5];
            bool globalUnsync = (flags & 0x80) != 0;
            int tagSize = ReadSynchsafeInt(header, 6);
            if (tagSize <= 0 || tagSize > 32 * 1024 * 1024) return;

            byte[] tagData = new byte[tagSize];
            int read = fs.Read(tagData, 0, tagSize);
            if (read <= 0) return;

            // ID3v2.2 / v2.3 global unsynchronization applies to the entire tag body
            if (globalUnsync && versionMajor <= 3)
            {
                tagData = RemoveUnsynchronization(tagData, 0, read);
                read = tagData.Length;
            }

            int pos = 0;
            // Skip extended header if present (v2.3 / v2.4)
            if (versionMajor >= 3 && (flags & 0x40) != 0 && read >= 4)
            {
                int extSize = versionMajor >= 4 ? ReadSynchsafeInt(tagData, 0) : ReadBigEndianInt(tagData, 0);
                pos += versionMajor >= 4 ? extSize : (extSize + 4);
            }

            string albumArtistFallback = string.Empty;
            string unsyncedLyricsFallback = string.Empty;
            string syncedLyrics = string.Empty;

            int frameHeaderLen = versionMajor == 2 ? 6 : 10;

            while (pos + frameHeaderLen <= read)
            {
                if (tagData[pos] == 0) break;

                string frameId;
                int frameSize;
                byte frameFlags2 = 0;

                if (versionMajor == 2)
                {
                    frameId = Encoding.ASCII.GetString(tagData, pos, 3);
                    frameSize = (tagData[pos + 3] << 16) | (tagData[pos + 4] << 8) | tagData[pos + 5];
                    pos += 6;
                }
                else
                {
                    frameId = Encoding.ASCII.GetString(tagData, pos, 4);
                    frameSize = versionMajor >= 4
                        ? ReadSynchsafeInt(tagData, pos + 4)
                        : ReadBigEndianInt(tagData, pos + 4);
                    // Fallback: some buggy v2.4 taggers write big-endian non-synchsafe frame sizes
                    if (versionMajor >= 4 && (frameSize <= 0 || pos + 10 + frameSize > read))
                    {
                        int beSize = ReadBigEndianInt(tagData, pos + 4);
                        if (beSize > 0 && pos + 10 + beSize <= read) frameSize = beSize;
                    }
                    frameFlags2 = tagData[pos + 9];
                    pos += 10;
                }

                if (frameSize <= 0 || pos + frameSize > read) break;

                int dataOffset = pos;
                int dataLen = frameSize;
                byte[] frameBuf = tagData;

                // Handle ID3v2.4 per-frame unsynchronization & data-length indicator
                if (versionMajor >= 4)
                {
                    bool hasDataLen = (frameFlags2 & 0x01) != 0;
                    bool frameUnsync = (frameFlags2 & 0x02) != 0 || globalUnsync;
                    if (hasDataLen && dataLen >= 4)
                    {
                        dataOffset += 4;
                        dataLen -= 4;
                    }
                    if (frameUnsync && dataLen > 0)
                    {
                        frameBuf = RemoveUnsynchronization(tagData, dataOffset, dataLen);
                        dataOffset = 0;
                        dataLen = frameBuf.Length;
                    }
                }

                if (frameId == "TIT2" || frameId == "TT2")
                {
                    string val = DecodeId3Text(frameBuf, dataOffset, dataLen);
                    if (!string.IsNullOrWhiteSpace(val)) meta.title = val;
                }
                else if (frameId == "TPE1" || frameId == "TP1")
                {
                    string val = DecodeId3Text(frameBuf, dataOffset, dataLen);
                    if (!string.IsNullOrWhiteSpace(val)) meta.artist = val;
                }
                else if (frameId == "TPE2" || frameId == "TP2")
                {
                    string val = DecodeId3Text(frameBuf, dataOffset, dataLen);
                    if (!string.IsNullOrWhiteSpace(val)) albumArtistFallback = val;
                }
                else if (frameId == "USLT" || frameId == "ULT")
                {
                    string lrc = DecodeId3Uslt(frameBuf, dataOffset, dataLen);
                    if (!string.IsNullOrWhiteSpace(lrc))
                    {
                        if (ContainsLrcTimestamps(lrc)) syncedLyrics = lrc;
                        else if (string.IsNullOrEmpty(unsyncedLyricsFallback)) unsyncedLyricsFallback = lrc;
                    }
                }
                else if (frameId == "SYLT")
                {
                    string lrc = DecodeId3Sylt(frameBuf, dataOffset, dataLen);
                    if (!string.IsNullOrWhiteSpace(lrc)) syncedLyrics = lrc;
                }
                else if (frameId == "TXXX")
                {
                    DecodeId3Txxx(frameBuf, dataOffset, dataLen, out string desc, out string val);
                    if (!string.IsNullOrWhiteSpace(val) && IsLyricsTagName(desc))
                    {
                        if (ContainsLrcTimestamps(val)) syncedLyrics = val;
                        else if (string.IsNullOrEmpty(unsyncedLyricsFallback)) unsyncedLyricsFallback = val;
                    }
                }
                else if (frameId == "APIC" && meta.coverImageBytes == null)
                {
                    DecodeId3Apic(frameBuf, dataOffset, dataLen, out meta.coverImageBytes, out meta.coverExtension);
                }
                else if (frameId == "PIC" && meta.coverImageBytes == null)
                {
                    DecodeId3v22Pic(frameBuf, dataOffset, dataLen, out meta.coverImageBytes, out meta.coverExtension);
                }

                pos += frameSize;
            }

            if (string.IsNullOrWhiteSpace(meta.artist) && !string.IsNullOrWhiteSpace(albumArtistFallback))
            {
                meta.artist = albumArtistFallback;
            }

            if (string.IsNullOrWhiteSpace(meta.embeddedLyrics))
            {
                meta.embeddedLyrics = !string.IsNullOrWhiteSpace(syncedLyrics) ? syncedLyrics : unsyncedLyricsFallback;
            }
        }

        private static byte[] RemoveUnsynchronization(byte[] data, int offset, int length)
        {
            var outBuf = new List<byte>(length);
            int end = offset + length;
            for (int i = offset; i < end; i++)
            {
                byte b = data[i];
                outBuf.Add(b);
                if (b == 0xFF && i + 1 < end && data[i + 1] == 0x00)
                {
                    i++; // skip inserted 0x00
                }
            }
            return outBuf.ToArray();
        }

        private static string DecodeId3Text(byte[] data, int offset, int length)
        {
            if (length <= 1) return string.Empty;
            byte enc = data[offset];
            // ID3v2.4 may separate multi-value strings with null characters -> join cleanly with " / "
            string raw = DecodeStringByEncoding(enc, data, offset + 1, length - 1).Trim('\0', ' ');
            if (raw.IndexOf('\0') >= 0)
            {
                string[] parts = raw.Split(new[] { '\0' }, StringSplitOptions.RemoveEmptyEntries);
                return string.Join(" / ", parts).Trim();
            }
            return raw;
        }

        private static void DecodeId3Txxx(byte[] data, int offset, int length, out string desc, out string value)
        {
            desc = string.Empty;
            value = string.Empty;
            if (length <= 2) return;
            byte enc = data[offset];
            bool utf16 = enc == 1 || enc == 2;
            int end = offset + length;
            int start = offset + 1;
            int next = SkipNullTerminated(data, start, end, utf16);
            int descLen = Math.Max(0, next - start - (utf16 ? 2 : 1));
            desc = DecodeStringByEncoding(enc, data, start, descLen).Trim('\0', ' ');
            if (next < end)
            {
                value = DecodeStringByEncoding(enc, data, next, end - next).Trim('\0', ' ');
            }
        }

        private static string DecodeId3Uslt(byte[] data, int offset, int length)
        {
            if (length <= 5) return string.Empty;
            byte enc = data[offset];
            int cursor = offset + 4; // encoding (1) + language (3)
            int end = offset + length;
            cursor = SkipNullTerminated(data, cursor, end, enc == 1 || enc == 2);
            if (cursor >= end) return string.Empty;
            return DecodeStringByEncoding(enc, data, cursor, end - cursor).Trim('\0');
        }

        /// <summary>
        /// Decodes ID3v2 SYLT (Synchronized Lyrics) directly into standard [mm:ss.xx] LRC format.
        /// </summary>
        private static string DecodeId3Sylt(byte[] data, int offset, int length)
        {
            if (length <= 7) return string.Empty;
            byte enc = data[offset];
            bool utf16 = enc == 1 || enc == 2;
            byte timestampFormat = data[offset + 4]; // 2 = milliseconds
            if (timestampFormat != 2) return string.Empty;

            int end = offset + length;
            int cursor = offset + 6; // encoding(1) + lang(3) + tsFormat(1) + contentType(1)
            cursor = SkipNullTerminated(data, cursor, end, utf16); // skip content descriptor

            var sb = new StringBuilder();
            while (cursor < end)
            {
                int textStart = cursor;
                int nextAfterNull = SkipNullTerminated(data, cursor, end, utf16);
                if (nextAfterNull + 4 > end) break;

                int textByteLen = Math.Max(0, nextAfterNull - textStart - (utf16 ? 2 : 1));
                string lineText = DecodeStringByEncoding(enc, data, textStart, textByteLen)
                    .Replace("\r", "").Replace("\n", " ").Trim();
                int ms = ReadBigEndianInt(data, nextAfterNull);
                cursor = nextAfterNull + 4;

                if (!string.IsNullOrWhiteSpace(lineText) && ms >= 0)
                {
                    int mins = ms / 60000;
                    int secs = (ms / 1000) % 60;
                    int cs = (ms % 1000) / 10;
                    sb.AppendFormat("[{0:00}:{1:00}.{2:00}]{3}\n", mins, secs, cs, lineText);
                }
            }
            return sb.ToString().Trim();
        }

        private static void DecodeId3Apic(byte[] data, int offset, int length, out byte[] imgBytes, out string ext)
        {
            imgBytes = null;
            ext = ".jpg";
            if (length <= 4) return;

            byte enc = data[offset];
            int end = offset + length;
            int cursor = offset + 1;

            int mimeStart = cursor;
            while (cursor < end && data[cursor] != 0) cursor++;
            string mime = Encoding.ASCII.GetString(data, mimeStart, cursor - mimeStart).ToLowerInvariant();
            if (mime.Contains("png")) ext = ".png";
            else if (mime.Contains("webp")) ext = ".webp";
            cursor++; // skip null

            if (cursor >= end) return;
            cursor++; // picture type byte

            cursor = SkipNullTerminated(data, cursor, end, enc == 1 || enc == 2);
            if (cursor >= end) return;

            int imgLen = end - cursor;
            if (imgLen > 16)
            {
                imgBytes = new byte[imgLen];
                Buffer.BlockCopy(data, cursor, imgBytes, 0, imgLen);
                ext = DetectImageExtension(imgBytes, ext);
            }
        }

        private static void DecodeId3v22Pic(byte[] data, int offset, int length, out byte[] imgBytes, out string ext)
        {
            imgBytes = null;
            ext = ".jpg";
            if (length <= 6) return;

            byte enc = data[offset];
            string fmt = Encoding.ASCII.GetString(data, offset + 1, 3).ToUpperInvariant();
            if (fmt == "PNG") ext = ".png";

            int end = offset + length;
            int cursor = offset + 5; // enc(1) + fmt(3) + picType(1)
            cursor = SkipNullTerminated(data, cursor, end, enc == 1 || enc == 2);
            if (cursor >= end) return;

            int imgLen = end - cursor;
            if (imgLen > 16)
            {
                imgBytes = new byte[imgLen];
                Buffer.BlockCopy(data, cursor, imgBytes, 0, imgLen);
                ext = DetectImageExtension(imgBytes, ext);
            }
        }

        private static int SkipNullTerminated(byte[] data, int cursor, int end, bool utf16)
        {
            if (utf16)
            {
                while (cursor + 1 < end)
                {
                    if (data[cursor] == 0 && data[cursor + 1] == 0) return cursor + 2;
                    cursor += 2;
                }
                return end;
            }
            while (cursor < end && data[cursor] != 0) cursor++;
            return Math.Min(end, cursor + 1);
        }

        private static string DecodeStringByEncoding(byte enc, byte[] data, int offset, int count)
        {
            if (count <= 0) return string.Empty;
            switch (enc)
            {
                case 0: // ISO-8859-1 (often actually UTF-8 or GBK/Shift-JIS in CJK MP3s!)
                    return DecodeLegacyBytes(data, offset, count);
                case 1: // UTF-16 with BOM
                    if (count >= 2 && data[offset] == 0xFE && data[offset + 1] == 0xFF)
                        return Encoding.BigEndianUnicode.GetString(data, offset + 2, count - 2);
                    if (count >= 2 && data[offset] == 0xFF && data[offset + 1] == 0xFE)
                        return Encoding.Unicode.GetString(data, offset + 2, count - 2);
                    return Encoding.Unicode.GetString(data, offset, count);
                case 2: // UTF-16BE
                    return Encoding.BigEndianUnicode.GetString(data, offset, count);
                case 3: // UTF-8
                default:
                    return Encoding.UTF8.GetString(data, offset, count);
            }
        }

        private static string DecodeLegacyBytes(byte[] data, int offset, int count)
        {
            bool hasHighByte = false;
            for (int i = offset; i < offset + count; i++)
            {
                if (data[i] >= 0x80) { hasHighByte = true; break; }
            }
            if (!hasHighByte)
            {
                return Encoding.ASCII.GetString(data, offset, count);
            }

            // 1. Check strict UTF-8 first
            try
            {
                var strictUtf8 = new UTF8Encoding(false, true);
                return strictUtf8.GetString(data, offset, count);
            }
            catch { }

            // 2. Try GB18030 / GBK (common for Chinese MP3s tagged with code page 936)
            try
            {
                return Encoding.GetEncoding(54936).GetString(data, offset, count);
            }
            catch { }

            try
            {
                return Encoding.GetEncoding(936).GetString(data, offset, count);
            }
            catch { }

            return Encoding.GetEncoding("ISO-8859-1").GetString(data, offset, count);
        }

        // =========================================================================
        // FLAC (VORBIS_COMMENT + PICTURE)
        // =========================================================================
        private static void ParseFlac(string filePath, ref ExtractedAudioMetadata meta)
        {
            using (var fs = File.OpenRead(filePath))
            {
                byte[] sig = new byte[4];
                if (fs.Read(sig, 0, 4) < 4) return;
                if (sig[0] != 'f' || sig[1] != 'L' || sig[2] != 'a' || sig[3] != 'C') return;

                bool isLast = false;
                byte[] blockHeader = new byte[4];
                while (!isLast && fs.Read(blockHeader, 0, 4) == 4)
                {
                    isLast = (blockHeader[0] & 0x80) != 0;
                    int blockType = blockHeader[0] & 0x7F;
                    int blockLen = (blockHeader[1] << 16) | (blockHeader[2] << 8) | blockHeader[3];
                    if (blockLen <= 0 || blockLen > 32 * 1024 * 1024) break;

                    if (blockType == 4) // VORBIS_COMMENT
                    {
                        byte[] buf = new byte[blockLen];
                        if (fs.Read(buf, 0, blockLen) == blockLen)
                        {
                            ParseVorbisComment(buf, 0, blockLen, ref meta);
                        }
                    }
                    else if (blockType == 6 && meta.coverImageBytes == null) // PICTURE
                    {
                        byte[] buf = new byte[blockLen];
                        if (fs.Read(buf, 0, blockLen) == blockLen)
                        {
                            ParseFlacPicture(buf, out meta.coverImageBytes, out meta.coverExtension);
                        }
                    }
                    else
                    {
                        fs.Seek(blockLen, SeekOrigin.Current);
                    }
                }
            }
        }

        // =========================================================================
        // OGG Vorbis (OggS pages -> \x03vorbis Comment Header + METADATA_BLOCK_PICTURE)
        // =========================================================================
        private static void ParseOggVorbis(string filePath, ref ExtractedAudioMetadata meta)
        {
            using (var fs = File.OpenRead(filePath))
            {
                var packetBuf = new MemoryStream();
                bool capturingComment = false;
                byte[] pageHdr = new byte[27];

                for (int pageIdx = 0; pageIdx < 64; pageIdx++)
                {
                    if (fs.Read(pageHdr, 0, 27) < 27) break;
                    if (pageHdr[0] != 'O' || pageHdr[1] != 'g' || pageHdr[2] != 'g' || pageHdr[3] != 'S') break;

                    int segCount = pageHdr[26];
                    byte[] segTable = new byte[segCount];
                    if (fs.Read(segTable, 0, segCount) < segCount) break;

                    int bodyLen = 0;
                    for (int s = 0; s < segCount; s++) bodyLen += segTable[s];

                    byte[] body = new byte[bodyLen];
                    if (fs.Read(body, 0, bodyLen) < bodyLen) break;

                    int bodyOffset = 0;
                    for (int s = 0; s < segCount; s++)
                    {
                        int segLen = segTable[s];
                        if (!capturingComment)
                        {
                            // Look for Vorbis Comment packet header: 0x03 + "vorbis"
                            if (segLen >= 7 &&
                                body[bodyOffset] == 0x03 &&
                                body[bodyOffset + 1] == 'v' && body[bodyOffset + 2] == 'o' &&
                                body[bodyOffset + 3] == 'r' && body[bodyOffset + 4] == 'b' &&
                                body[bodyOffset + 5] == 'i' && body[bodyOffset + 6] == 's')
                            {
                                capturingComment = true;
                                packetBuf.SetLength(0);
                                packetBuf.Write(body, bodyOffset + 7, segLen - 7);
                            }
                        }
                        else
                        {
                            packetBuf.Write(body, bodyOffset, segLen);
                        }

                        bodyOffset += segLen;

                        if (capturingComment && segLen < 255)
                        {
                            // Packet complete!
                            byte[] commentBytes = packetBuf.ToArray();
                            ParseVorbisComment(commentBytes, 0, commentBytes.Length, ref meta);
                            return;
                        }
                    }
                }
            }
        }

        private static void ParseVorbisComment(byte[] data, int start, int length, ref ExtractedAudioMetadata meta)
        {
            int pos = start;
            int end = start + length;
            if (length < 8) return;

            int vendorLen = BitConverter.ToInt32(data, pos);
            pos += 4 + Math.Max(0, vendorLen);
            if (pos + 4 > end) return;

            int commentCount = BitConverter.ToInt32(data, pos);
            pos += 4;

            var artists = new List<string>();
            string albumArtist = string.Empty;
            string syncedLyrics = string.Empty;
            string unsyncedLyrics = string.Empty;

            for (int i = 0; i < commentCount && pos + 4 <= end; i++)
            {
                int len = BitConverter.ToInt32(data, pos);
                pos += 4;
                if (len <= 0 || pos + len > end) break;

                string entry = Encoding.UTF8.GetString(data, pos, len);
                pos += len;

                int eq = entry.IndexOf('=');
                if (eq <= 0) continue;
                string key = entry.Substring(0, eq).Trim().ToUpperInvariant();
                string val = entry.Substring(eq + 1).Trim();
                if (string.IsNullOrEmpty(val)) continue;

                if (key == "TITLE") meta.title = val;
                else if (key == "ARTIST") artists.Add(val);
                else if (key == "ALBUMARTIST" || key == "ALBUM ARTIST") albumArtist = val;
                else if (IsLyricsTagName(key))
                {
                    if (ContainsLrcTimestamps(val)) syncedLyrics = val;
                    else if (string.IsNullOrEmpty(unsyncedLyrics)) unsyncedLyrics = val;
                }
                else if (key == "METADATA_BLOCK_PICTURE" && meta.coverImageBytes == null)
                {
                    try
                    {
                        byte[] picBlock = Convert.FromBase64String(val);
                        ParseFlacPicture(picBlock, out meta.coverImageBytes, out meta.coverExtension);
                    }
                    catch { }
                }
            }

            if (artists.Count > 0) meta.artist = string.Join(" / ", artists);
            else if (!string.IsNullOrWhiteSpace(albumArtist)) meta.artist = albumArtist;

            if (string.IsNullOrWhiteSpace(meta.embeddedLyrics))
            {
                meta.embeddedLyrics = !string.IsNullOrWhiteSpace(syncedLyrics) ? syncedLyrics : unsyncedLyrics;
            }
        }

        private static void ParseFlacPicture(byte[] data, out byte[] imgBytes, out string ext)
        {
            imgBytes = null;
            ext = ".jpg";
            if (data == null || data.Length < 32) return;

            int pos = 4; // skip picture type
            int mimeLen = ReadBigEndianInt(data, pos);
            pos += 4;
            if (mimeLen < 0 || pos + mimeLen > data.Length) return;
            string mime = Encoding.ASCII.GetString(data, pos, mimeLen).ToLowerInvariant();
            if (mime.Contains("png")) ext = ".png";
            else if (mime.Contains("webp")) ext = ".webp";
            pos += mimeLen;

            if (pos + 4 > data.Length) return;
            int descLen = ReadBigEndianInt(data, pos);
            if (descLen < 0) return;
            pos += 4 + descLen;

            pos += 16; // width, height, depth, indexed colors
            if (pos + 4 > data.Length) return;
            int imgLen = ReadBigEndianInt(data, pos);
            pos += 4;
            if (imgLen > 16 && pos + imgLen <= data.Length)
            {
                imgBytes = new byte[imgLen];
                Buffer.BlockCopy(data, pos, imgBytes, 0, imgLen);
                ext = DetectImageExtension(imgBytes, ext);
            }
        }

        // =========================================================================
        // WAV (RIFF LIST/INFO + embedded ID3 chunk)
        // =========================================================================
        private static void ParseWav(string filePath, ref ExtractedAudioMetadata meta)
        {
            using (var fs = File.OpenRead(filePath))
            {
                byte[] hdr = new byte[12];
                if (fs.Read(hdr, 0, 12) < 12) return;
                if (Encoding.ASCII.GetString(hdr, 0, 4) != "RIFF" || Encoding.ASCII.GetString(hdr, 8, 4) != "WAVE") return;

                byte[] chunkHdr = new byte[8];
                while (fs.Position + 8 <= fs.Length)
                {
                    if (fs.Read(chunkHdr, 0, 8) < 8) break;
                    string chunkId = Encoding.ASCII.GetString(chunkHdr, 0, 4);
                    uint chunkSize = BitConverter.ToUInt32(chunkHdr, 4);
                    long dataPos = fs.Position;
                    long nextPos = dataPos + chunkSize + (chunkSize % 2);
                    if (nextPos > fs.Length) break;

                    if (chunkId.Equals("id3 ", StringComparison.OrdinalIgnoreCase))
                    {
                        ParseId3v2Stream(fs, dataPos, ref meta);
                    }
                    else if (chunkId == "LIST" && chunkSize >= 4)
                    {
                        byte[] listType = new byte[4];
                        if (fs.Read(listType, 0, 4) == 4 && Encoding.ASCII.GetString(listType) == "INFO")
                        {
                            long infoEnd = dataPos + chunkSize;
                            while (fs.Position + 8 <= infoEnd)
                            {
                                byte[] subHdr = new byte[8];
                                if (fs.Read(subHdr, 0, 8) < 8) break;
                                string subId = Encoding.ASCII.GetString(subHdr, 0, 4);
                                uint subSize = BitConverter.ToUInt32(subHdr, 4);
                                if (subSize > 65536 || fs.Position + subSize > infoEnd) break;
                                byte[] valBytes = new byte[subSize];
                                fs.Read(valBytes, 0, (int)subSize);
                                if (subSize % 2 == 1 && fs.Position < infoEnd) fs.Seek(1, SeekOrigin.Current);

                                string val = DecodeLegacyBytes(valBytes, 0, valBytes.Length).Trim('\0', ' ');
                                if (subId == "INAM" && string.IsNullOrWhiteSpace(meta.title)) meta.title = val;
                                else if (subId == "IART" && string.IsNullOrWhiteSpace(meta.artist)) meta.artist = val;
                            }
                        }
                    }

                    fs.Seek(nextPos, SeekOrigin.Begin);
                }
            }
        }

        // =========================================================================
        // AIFF (embedded ID3 chunk)
        // =========================================================================
        private static void ParseAiff(string filePath, ref ExtractedAudioMetadata meta)
        {
            using (var fs = File.OpenRead(filePath))
            {
                byte[] hdr = new byte[12];
                if (fs.Read(hdr, 0, 12) < 12) return;
                if (Encoding.ASCII.GetString(hdr, 0, 4) != "FORM") return;

                byte[] chunkHdr = new byte[8];
                while (fs.Position + 8 <= fs.Length)
                {
                    if (fs.Read(chunkHdr, 0, 8) < 8) break;
                    string chunkId = Encoding.ASCII.GetString(chunkHdr, 0, 4);
                    int chunkSize = ReadBigEndianInt(chunkHdr, 4);
                    if (chunkSize < 0) break;
                    long dataPos = fs.Position;
                    long nextPos = dataPos + chunkSize + (chunkSize % 2);
                    if (nextPos > fs.Length) break;

                    if (chunkId.Equals("ID3 ", StringComparison.OrdinalIgnoreCase))
                    {
                        ParseId3v2Stream(fs, dataPos, ref meta);
                        break;
                    }

                    fs.Seek(nextPos, SeekOrigin.Begin);
                }
            }
        }

        // =========================================================================
        // Shared Utilities
        // =========================================================================
        private static bool IsLyricsTagName(string key)
        {
            if (string.IsNullOrWhiteSpace(key)) return false;
            string k = key.Trim().ToUpperInvariant();
            return k == "LYRICS" || k == "LYRIC" || k == "UNSYNCEDLYRICS" || k == "UNSYNCED LYRICS" ||
                   k == "SYNCEDLYRICS" || k == "SYNCED LYRICS" || k == "LRC" || k == "USLT";
        }

        private static bool ContainsLrcTimestamps(string text)
        {
            return !string.IsNullOrEmpty(text) && text.IndexOf("[0", StringComparison.Ordinal) >= 0 && text.IndexOf(':', StringComparison.Ordinal) >= 0;
        }

        private static string DetectImageExtension(byte[] imgBytes, string fallback)
        {
            if (imgBytes != null && imgBytes.Length >= 12)
            {
                if (imgBytes[0] == 0x89 && imgBytes[1] == 0x50 && imgBytes[2] == 0x4E && imgBytes[3] == 0x47)
                    return ".png";
                if (imgBytes[0] == 0xFF && imgBytes[1] == 0xD8 && imgBytes[2] == 0xFF)
                    return ".jpg";
                if (imgBytes[0] == 'R' && imgBytes[1] == 'I' && imgBytes[2] == 'F' && imgBytes[3] == 'F' &&
                    imgBytes[8] == 'W' && imgBytes[9] == 'E' && imgBytes[10] == 'B' && imgBytes[11] == 'P')
                    return ".webp";
            }
            return fallback;
        }

        private static int ReadSynchsafeInt(byte[] data, int offset)
        {
            return ((data[offset] & 0x7F) << 21)
                 | ((data[offset + 1] & 0x7F) << 14)
                 | ((data[offset + 2] & 0x7F) << 7)
                 | (data[offset + 3] & 0x7F);
        }

        private static int ReadBigEndianInt(byte[] data, int offset)
        {
            return (data[offset] << 24)
                 | (data[offset + 1] << 16)
                 | (data[offset + 2] << 8)
                 | data[offset + 3];
        }
    }
}
