using System.Diagnostics;
using System.Security.Cryptography;
using Hekate.Core;

// anahtar <dosya>                    parolalı imza anahtarı oluşturur (varsa dokunmaz), yalnızca açık anahtarı yazar
// parola <dosya>                     var olan anahtara parola koyar ya da parolasını değiştirir
// paket <exe> <klasör> <anahtar>     GitHub sürümüne eklenecek iki dosyayı hazırlar
Console.OutputEncoding = System.Text.Encoding.UTF8;
try
{
    switch (args)
    {
        case ["anahtar", var path]:
            using (var k = File.Exists(path) ? Load(path) : ECDsa.Create(ECCurve.NamedCurves.nistP256))
            {
                if (!File.Exists(path)) { Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!); Save(k, path, NewPassword()); }
                Console.WriteLine(PublicKey(k));
            }
            return 0;
        case ["parola", var path]:
            using (var k = Load(path)) Save(k, path, NewPassword());
            Console.WriteLine("Anahtar artık parolalı.");
            return 0;
        case ["paket", var exe, var dir, var path]:
            using (var k = Load(path))
            {
                var v = Version.Parse(FileVersionInfo.GetVersionInfo(Path.GetFullPath(exe)).FileVersion!);
                var m = new UpdateManifest(new(v.Major, v.Minor, v.Build), new FileInfo(exe).Length, UpdateManifest.HashFile(exe));
                var json = m.Sign(k);
                UpdateManifest.Read(json, PublicKey(k));
                Directory.CreateDirectory(dir);
                File.Copy(exe, Path.Combine(dir, UpdateManifest.ExeName), true);
                File.WriteAllText(Path.Combine(dir, UpdateManifest.FileName), json);
                Console.WriteLine($"v{m.Version} hazır: {dir}");
            }
            return 0;
        default: Console.WriteLine("anahtar <dosya> | parola <dosya> | paket <exe> <klasör> <anahtar>"); return 1;
    }
}
catch (Exception e) when (e is CryptographicException or IOException or UnauthorizedAccessException or InvalidOperationException) { Console.Error.WriteLine("Olmadı: " + e.Message); return 1; }

static string PublicKey(ECDsa k) => Convert.ToBase64String(k.ExportSubjectPublicKeyInfo());

static ECDsa Load(string path)
{
    var pem = File.ReadAllText(path);
    var k = ECDsa.Create();
    if (!pem.Contains("BEGIN ENCRYPTED PRIVATE KEY")) { k.ImportFromPem(pem); return k; }
    try { k.ImportFromEncryptedPem(pem, Ask("Anahtarın parolası: ")); return k; }
    catch (CryptographicException) { throw new CryptographicException("Parola yanlış ya da anahtar dosyası bozuk."); }
}

// PKCS#8, AES-256, PBKDF2-SHA256. Yeni dosya okunup doğrulanmadan eskisinin yerine geçmez.
static void Save(ECDsa k, string path, string password)
{
    var tmp = path + ".yeni";
    try
    {
        File.WriteAllText(tmp, k.ExportEncryptedPkcs8PrivateKeyPem(password, new PbeParameters(PbeEncryptionAlgorithm.Aes256Cbc, HashAlgorithmName.SHA256, 1_000_000)));
        using (var check = ECDsa.Create())
        {
            check.ImportFromEncryptedPem(File.ReadAllText(tmp), password);
            if (PublicKey(check) != PublicKey(k)) throw new CryptographicException("Yazılan anahtar doğrulanamadı.");
        }
        File.Move(tmp, path, true);
    }
    finally { File.Delete(tmp); }
}

static string NewPassword()
{
    var a = Ask("Yeni parola (en az 12 karakter): ");
    if (a.Length < 12) throw new InvalidOperationException("Parola en az 12 karakter olmalı. Dosya değişmedi.");
    if (Ask("Yeni parola (tekrar): ") != a) throw new InvalidOperationException("Parolalar aynı değil. Dosya değişmedi.");
    return a;
}

static string Ask(string prompt)
{
    Console.Error.Write(prompt);
    if (Console.IsInputRedirected) { Console.Error.WriteLine(); return Console.ReadLine() ?? ""; }
    var s = new System.Text.StringBuilder();
    for (ConsoleKeyInfo c; (c = Console.ReadKey(true)).Key != ConsoleKey.Enter;)
        if (c.Key == ConsoleKey.Backspace) { if (s.Length > 0) s.Length--; }
        else if (!char.IsControl(c.KeyChar)) s.Append(c.KeyChar);
    Console.Error.WriteLine();
    return s.ToString();
}
