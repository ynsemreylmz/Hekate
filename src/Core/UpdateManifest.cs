using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Hekate.Core;

/// <summary>Yayınlanan sürümün imzalı künyesi. İmza tutmuyorsa hiçbir alanı kullanılmaz.</summary>
public sealed record UpdateManifest(Version Version, long Size, string Sha256)
{
    public const string FileName = "guncelleme.json", ExeName = "Hekate-by-Ladon.exe";
    public const long MaxSize = 200L << 20;
    sealed record Json(string Surum, long Boyut, string Sha256, string Imza);

    static byte[] Payload(Version v, long size, string sha) => Encoding.ASCII.GetBytes($"hekate-guncelleme|{v}|{size}|{sha}");

    /// <param name="publicKey">SubjectPublicKeyInfo, base64 (ECDSA P-256).</param>
    public static UpdateManifest Read(string json, string publicKey)
    {
        try
        {
            var j = JsonSerializer.Deserialize<Json>(json) ?? throw new FormatException("Boş künye");
            var v = Version.Parse(j.Surum);
            if (v.Build < 0 || v.Revision >= 0 || v.ToString() != j.Surum || j.Boyut is <= 0 or > MaxSize || j.Sha256.Length != 64) throw new FormatException("Geçersiz künye");
            using var key = ECDsa.Create();
            key.ImportSubjectPublicKeyInfo(Convert.FromBase64String(publicKey), out _);
            if (!key.VerifyData(Payload(v, j.Boyut, j.Sha256), Convert.FromBase64String(j.Imza), HashAlgorithmName.SHA256))
                throw new CryptographicException("Güncellemenin imzası geçersiz");
            return new(v, j.Boyut, j.Sha256);
        }
        catch (Exception e) when (e is JsonException or FormatException or ArgumentException or OverflowException or NullReferenceException)
        { throw new CryptographicException("Güncelleme künyesi okunamadı", e); }
    }

    public string Sign(ECDsa key) => JsonSerializer.Serialize(new Json(Version.ToString(), Size, Sha256,
        Convert.ToBase64String(key.SignData(Payload(Version, Size, Sha256), HashAlgorithmName.SHA256))));

    public static string HashFile(string path)
    {
        using var f = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(f));
    }
}
