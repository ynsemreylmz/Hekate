using System.Buffers.Binary;

namespace Hekate.Core;

/// <summary>TLS ClientHello kaydından SNI (site adı) konumunu bulur.</summary>
public static class ClientHello
{
    public const int HeaderSize = 5;
    public const int MaxRecord = 16384 + 256;

    public static bool LooksLikeHandshake(ReadOnlySpan<byte> h) =>
        h.Length >= HeaderSize && h[0] == 0x16 && h[1] == 0x03;

    public static bool TryFindSni(ReadOnlySpan<byte> r, out int offset, out int length)
    {
        offset = length = 0;
        if (!TryFindExtension(r, 0, out int p, out int len)) return false;
        if (len < 5 || r[p + 2] != 0) return false;
        int n = BinaryPrimitives.ReadUInt16BigEndian(r[(p + 3)..]);
        if (n == 0 || n + 5 > len) return false;
        offset = p + 5; length = n;
        return true;
    }

    /// <summary>İstemci TLS 1.3 önermiyorsa true. Bazı engeller TLS 1.2'nin açık giden sertifikasını da denetler.</summary>
    public static bool IsLegacy(ReadOnlySpan<byte> r)
    {
        if (!TryFindExtension(r, 43, out int p, out int len)) return true;
        for (int i = p + 1; i + 1 < p + len; i += 2) if (r[i] == 3 && r[i + 1] == 4) return false;
        return true;
    }

    static bool TryFindExtension(ReadOnlySpan<byte> r, int wanted, out int offset, out int length)
    {
        offset = length = 0;
        if (!LooksLikeHandshake(r)) return false;
        int p = HeaderSize;
        if (r.Length < p + 4 || r[p] != 1) return false;
        p += 4 + 2 + 32;                                   // tür+uzunluk, sürüm, random
        if (p >= r.Length) return false;
        p += 1 + r[p];                                     // session id
        if (p + 2 > r.Length) return false;
        p += 2 + BinaryPrimitives.ReadUInt16BigEndian(r[p..]); // şifre takımları
        if (p >= r.Length) return false;
        p += 1 + r[p];                                     // sıkıştırma
        return FindInList(r, p, wanted, out offset, out length);
    }

    static bool FindInList(ReadOnlySpan<byte> r, int p, int wanted, out int offset, out int length)
    {
        offset = length = 0;
        if (p + 2 > r.Length) return false;
        int end = Math.Min(r.Length, p + 2 + BinaryPrimitives.ReadUInt16BigEndian(r[p..]));
        p += 2;
        while (p + 4 <= end)
        {
            int type = BinaryPrimitives.ReadUInt16BigEndian(r[p..]);
            int len = BinaryPrimitives.ReadUInt16BigEndian(r[(p + 2)..]);
            p += 4;
            if (p + len > end) return false;
            if (type == wanted) { offset = p; length = len; return true; }
            p += len;
        }
        return false;
    }

    /// <summary>
    /// Sunucunun açılış yanıtı tamam mı? TLS 1.3'te ServerHello yeter; TLS 1.2'de ServerHelloDone beklenir,
    /// çünkü engel bağlantıyı sertifikanın ortasında kesebiliyor.
    /// </summary>
    public static bool ServerReplyComplete(ReadOnlySpan<byte> b)
    {
        var hs = new List<byte>();
        for (int p = 0; p + HeaderSize <= b.Length;)
        {
            if (b[p] != 0x16) return true;                 // ChangeCipherSpec / alert / veri
            int len = BinaryPrimitives.ReadUInt16BigEndian(b[(p + 3)..]);
            if (p + HeaderSize + len > b.Length) break;
            hs.AddRange(b.Slice(p + HeaderSize, len));
            p += HeaderSize + len;
        }
        ReadOnlySpan<byte> h = hs.ToArray();
        for (int p = 0; p + 4 <= h.Length;)
        {
            int type = h[p], len = h[p + 1] << 16 | h[p + 2] << 8 | h[p + 3];
            if (type == 14) return true;
            if (p + 4 + len > h.Length) return false;
            if (type == 2)
            {
                var m = h.Slice(p + 4, len);
                if (m.Length < 35) return true;
                if (FindInList(m, 35 + m[34] + 3, 43, out _, out _)) return true; // TLS 1.3
            }
            p += 4 + len;
        }
        return false;
    }
}
