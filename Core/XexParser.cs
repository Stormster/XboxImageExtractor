using System;
using System.IO;
using System.Text;

namespace XboxImageExtractor.Core
{
    public class XexInfo
    {
        public string TitleId { get; set; }
        public string MediaId { get; set; }
        public string TitleName { get; set; } 
    }

    public static class XexParser
    {
        // Upper limit for the header bytes read from a stream
        private const int MaxHeaderBytes = 16 * 1024 * 1024;

        // Reads only the XEX header from a stream (e.g. default.xex inside an ISO)
        public static XexInfo ParseFromStream(Stream s, long offset, long length)
        {
            if (s == null) throw new ArgumentNullException(nameof(s));
            if (length < 0x18)
                throw new Exception("XEX file is too short.");

            s.Position = offset;
            byte[] head = new byte[0x0C];
            s.ReadExactly(head, 0, head.Length);

            // Header size (big endian) sits at 0x08; cap it to the file and the 16 MB limit
            long headerSize = ReadU32(head, 0x08);
            long toRead = Math.Min(Math.Min(headerSize, length), MaxHeaderBytes);
            if (toRead < head.Length) toRead = Math.Min(length, head.Length);

            byte[] data = new byte[toRead];
            s.Position = offset;
            s.ReadExactly(data, 0, data.Length);
            return Parse(data);
        }

        public static XexInfo Parse(byte[] xexData)
        {
            if (xexData == null || xexData.Length < 0x18)
                throw new Exception("XEX file is too short.");

            // Magic "XEX2" (big endian)
            if (Encoding.ASCII.GetString(xexData, 0, 4) != "XEX2")
                throw new Exception("Invalid header. Expected XEX2.");

            // 0x04 module flags, 0x08 header size, 0x0C reserved, 0x10 security info, 0x14 header count
            long numHeaders = ReadU32(xexData, 0x14);

            string titleId = "00000000";
            string mediaId = "00000000";

            // Optional headers are (key, value) pairs of 8 bytes, starting at 0x18
            for (long i = 0; i < numHeaders; i++)
            {
                long entry = 0x18 + i * 8;
                if (entry + 8 > xexData.Length) break;

                uint key = ReadU32(xexData, (int)entry);
                uint val = ReadU32(xexData, (int)entry + 4);

                // Execution info (0x00040006): the value is the offset of the structure
                if (key == 0x00040006)
                {
                    // media_id u32, version u32, base_version u32, title_id u32 (big endian)
                    if ((long)val + 0x10 <= xexData.Length)
                    {
                        mediaId = ReadU32(xexData, (int)val).ToString("X8");
                        titleId = ReadU32(xexData, (int)val + 0x0C).ToString("X8");
                    }
                    break;
                }
            }

            return new XexInfo 
            { 
                TitleId = titleId, 
                MediaId = mediaId,
                TitleName = "Unknown (Requires SPA Parse)" 
            };
        }

        private static uint ReadU32(byte[] b, int pos)
        {
            return (uint)(b[pos] << 24 | b[pos + 1] << 16 | b[pos + 2] << 8 | b[pos + 3]);
        }
    }
}
