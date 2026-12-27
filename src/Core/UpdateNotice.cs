namespace Hekate.Core;

/// <summary>Yeni sürüm bildirimi: aynı sürüm için bir kez, sürümler sık çıksa da en çok haftada bir.</summary>
public static class UpdateNotice
{
    static readonly TimeSpan Rest = TimeSpan.FromDays(7);

    public static bool Due(string version, string? told, DateTime? toldAt, DateTime now) =>
        version != told && (toldAt is not { } t || t > now || now - t >= Rest);     // ileri tarih: saat sonradan düzeltilmiş
}
