using System.ComponentModel;
using System.Runtime.InteropServices;

namespace Hekate;

/// <summary>Windows kullanıcı vekil ayarına PAC adresi yazar ve eski hâline döndürür.</summary>
public static class SystemProxy
{
    const int FlagDirect = 1, FlagProxy = 2, FlagPac = 4;
    const int OptFlags = 1, OptPac = 4;
    const string Mark = "/proxy.pac?hekate=";

    [StructLayout(LayoutKind.Sequential)] struct Opt { public int Id; public nint Value; }
    [StructLayout(LayoutKind.Sequential)] struct OptList { public int Size; public nint Connection; public int Count; public int Error; public nint Options; }

    [DllImport("wininet.dll", SetLastError = true, EntryPoint = "InternetSetOptionW")]
    static extern bool InternetSetOption(nint h, int option, nint buf, int len);
    [DllImport("wininet.dll", SetLastError = true, EntryPoint = "InternetQueryOptionW")]
    static extern bool InternetQueryOption(nint h, int option, nint buf, ref int len);
    [DllImport("kernel32.dll")] static extern nint GlobalFree(nint p);

    static string TrialFile => Path.Combine(Program.Trial!, "vekil.txt");   // deneme kipi Windows ayarına dokunmaz

    public static (int Flags, string Pac) Read()
    {
        if (Program.Trial != null) return File.Exists(TrialFile) && File.ReadAllText(TrialFile).Split(' ') is [var f, var u] ? (int.Parse(f), u) : (9, "");
        var o = Call([new() { Id = OptFlags }, new() { Id = OptPac }], set: false);
        var pac = Marshal.PtrToStringUni(o[1].Value) ?? "";
        if (o[1].Value != 0) GlobalFree(o[1].Value);
        return ((int)o[0].Value, pac);
    }

    public static bool IsOurs(string pac) => pac.StartsWith("http://127.0.0.1:", StringComparison.Ordinal) && (pac.Contains(Mark) || pac.Contains("/proxy.pac?dpitepsi=")); // ikincisi: uygulamanın eski adı

    /// <returns>Başka bir vekil (ör. şirket) ayarlıysa dokunmaz ve false döner.</returns>
    public static bool Enable(int port, Settings settings)
    {
        var (flags, pac) = Read();
        bool ours = (flags & FlagPac) != 0 && IsOurs(pac);
        if (!ours)
        {
            if ((flags & (FlagProxy | FlagPac)) != 0) return false;
            settings.OriginalProxyFlags = flags;
            settings.Save();
        }
        // Değişen sayı, tarayıcıların eski listeyi önbellekten kullanmasını önler.
        Write(FlagDirect | FlagPac, $"http://127.0.0.1:{port}{Mark}{DateTime.UtcNow.Ticks}");
        return true;
    }

    public static void Restore(Settings settings)
    {
        var (_, pac) = Read();
        if (!IsOurs(pac)) return;
        Write((settings.OriginalProxyFlags ?? FlagDirect) & ~(FlagPac | FlagProxy) | FlagDirect, "");
        settings.OriginalProxyFlags = null;
        settings.Save();
    }

    static void Write(int flags, string pac)
    {
        if (Program.Trial != null) { File.WriteAllText(TrialFile, $"{flags} {pac}"); return; }
        nint p = Marshal.StringToHGlobalUni(pac);
        try { Call([new() { Id = OptFlags, Value = flags }, new() { Id = OptPac, Value = p }], set: true); }
        finally { Marshal.FreeHGlobal(p); }
        InternetSetOption(0, 39, 0, 0); // SETTINGS_CHANGED
        InternetSetOption(0, 37, 0, 0); // REFRESH
    }

    static Opt[] Call(Opt[] opts, bool set)
    {
        int os = Marshal.SizeOf<Opt>(), ls = Marshal.SizeOf<OptList>();
        nint a = Marshal.AllocHGlobal(os * opts.Length), l = Marshal.AllocHGlobal(ls);
        try
        {
            for (int i = 0; i < opts.Length; i++) Marshal.StructureToPtr(opts[i], a + i * os, false);
            Marshal.StructureToPtr(new OptList { Size = ls, Count = opts.Length, Options = a }, l, false);
            int len = ls;
            if (!(set ? InternetSetOption(0, 75, l, ls) : InternetQueryOption(0, 75, l, ref len)))
                throw new Win32Exception(Marshal.GetLastWin32Error(), "Windows vekil ayarına erişilemedi");
            for (int i = 0; i < opts.Length; i++) opts[i] = Marshal.PtrToStructure<Opt>(a + i * os);
            return opts;
        }
        finally { Marshal.FreeHGlobal(a); Marshal.FreeHGlobal(l); }
    }
}
