using System.IO;
using UnityEngine;

/// <summary>Minimal PNG writer (RGB8, stored deflate blocks). Used by the editor showcase and the standalone QA autotest (no ImageConversion module needed).</summary>
internal static class MiniPng
{
    private static uint[] crcTable;

    public static byte[] Encode(Color32[] px, int w, int h)
    {
        int stride = w * 3 + 1;
        byte[] raw = new byte[stride * h];
        for (int y = 0; y < h; y++)
        {
            int src = (h - 1 - y) * w; // texture rows are bottom-up
            int dst = y * stride;
            raw[dst++] = 0;
            for (int x = 0; x < w; x++)
            {
                Color32 c = px[src + x];
                raw[dst++] = c.r; raw[dst++] = c.g; raw[dst++] = c.b;
            }
        }
        var ms = new MemoryStream();
        ms.Write(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }, 0, 8);
        var ihdr = new byte[13];
        Be(ihdr, 0, (uint)w); Be(ihdr, 4, (uint)h);
        ihdr[8] = 8; ihdr[9] = 2; ihdr[10] = 0; ihdr[11] = 0; ihdr[12] = 0;
        Chunk(ms, "IHDR", ihdr);
        Chunk(ms, "IDAT", Zlib(raw));
        Chunk(ms, "IEND", new byte[0]);
        return ms.ToArray();
    }

    private static byte[] Zlib(byte[] data)
    {
        var o = new MemoryStream();
        o.WriteByte(0x78); o.WriteByte(0x01);
        int pos = 0;
        do
        {
            int len = System.Math.Min(65535, data.Length - pos);
            bool last = pos + len >= data.Length;
            o.WriteByte((byte)(last ? 1 : 0));
            o.WriteByte((byte)(len & 0xFF)); o.WriteByte((byte)(len >> 8));
            o.WriteByte((byte)(~len & 0xFF)); o.WriteByte((byte)((~len >> 8) & 0xFF));
            o.Write(data, pos, len);
            pos += len;
        } while (pos < data.Length);
        uint a = 1, b = 0;
        for (int i = 0; i < data.Length; i++) { a = (a + data[i]) % 65521; b = (b + a) % 65521; }
        var ad = new byte[4]; Be(ad, 0, (b << 16) | a); o.Write(ad, 0, 4);
        return o.ToArray();
    }

    private static void Chunk(Stream s, string type, byte[] data)
    {
        var len = new byte[4]; Be(len, 0, (uint)data.Length); s.Write(len, 0, 4);
        var t = System.Text.Encoding.ASCII.GetBytes(type); s.Write(t, 0, 4);
        s.Write(data, 0, data.Length);
        uint c = Crc(0xFFFFFFFF, t); c = Crc(c, data);
        var cb = new byte[4]; Be(cb, 0, c ^ 0xFFFFFFFF); s.Write(cb, 0, 4);
    }

    private static uint Crc(uint c, byte[] d)
    {
        if (crcTable == null)
        {
            crcTable = new uint[256];
            for (uint n = 0; n < 256; n++)
            {
                uint k = n;
                for (int j = 0; j < 8; j++) k = (k & 1) != 0 ? 0xEDB88320u ^ (k >> 1) : k >> 1;
                crcTable[n] = k;
            }
        }
        for (int i = 0; i < d.Length; i++) c = crcTable[(c ^ d[i]) & 0xFF] ^ (c >> 8);
        return c;
    }

    private static void Be(byte[] b, int o, uint v)
    {
        b[o] = (byte)(v >> 24); b[o + 1] = (byte)(v >> 16); b[o + 2] = (byte)(v >> 8); b[o + 3] = (byte)v;
    }
}

