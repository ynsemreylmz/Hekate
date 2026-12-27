using System.Buffers.Binary;
using System.Runtime.InteropServices;

namespace Hekate.Core;

/// <summary>Bir programın ölçüm süresince indirdiği ve yüklediği bayt.</summary>
public readonly record struct AppBytes(int Pid, long Down, long Up);

/// <summary>
/// Windows'un ağ olaylarını (ETW, Microsoft-Windows-Kernel-Network) kısa süre dinleyip program başına kullanımı sayar.
/// Yönetici izni ister. Paketlerin içeriğini görmez; olaylarda yalnızca program numarası, boyut ve adres vardır.
/// </summary>
public sealed class NetUsage(int proxyPid, int proxyPort)
{
    static readonly Guid Network = new("7dd42a49-5329-4832-8dfd-43d979153a88");
    const string Session = "Hekate ag olcumu";
    readonly Dictionary<int, (long Down, long Up)> _sum = [];

    public IReadOnlyList<AppBytes> Result => [.. _sum.Select(x => new AppBytes(x.Key, x.Value.Down, x.Value.Up))];

    /// <summary>
    /// Bilgisayarın kendi içindeki trafik sayılmaz. Tek ayrıcalık Hekate'nin vekili: oradan geçen trafik onu kullanan programa yazılır, Hekate'ye değil.
    /// </summary>
    public void Add(ushort id, ReadOnlySpan<byte> d)
    {
        // TCP 10/11, UDP 42/43; IPv6'da 26/27 ve 58/59. Yerleşim: program (4), boyut (4), karşı adres, kendi adresi, karşı kapı (2), kendi kapısı (2)
        if (id is not (10 or 11 or 26 or 27 or 42 or 43 or 58 or 59)) return;
        int ip = id is 10 or 11 or 42 or 43 ? 4 : 16;
        if (d.Length < 12 + 2 * ip) return;
        int pid = BinaryPrimitives.ReadInt32LittleEndian(d); long size = BinaryPrimitives.ReadUInt32LittleEndian(d[4..]);
        if (pid == proxyPid) return;
        var to = d.Slice(8, ip);
        if (Local(to) && BinaryPrimitives.ReadUInt16BigEndian(d[(8 + 2 * ip)..]) != proxyPort) return;
        ref var s = ref CollectionsMarshal.GetValueRefOrAddDefault(_sum, pid, out _);
        if (id % 2 == 0) s.Up += size; else s.Down += size;
    }

    static bool Local(ReadOnlySpan<byte> ip) => ip.Length == 4 ? ip[0] == 127 : ip[..15].IndexOfAnyExcept((byte)0) < 0 && ip[15] == 1 || ip[..10].IndexOfAnyExcept((byte)0) < 0 && ip[10] == 255 && ip[12] == 127;

    /// <summary>Süre boyunca dinler. Başaramazsa Windows hata kodunu fırlatır.</summary>
    public void Listen(TimeSpan time)
    {
        nint p = Properties();
        try
        {
            _ = ControlTraceW(0, Session, p, 1);                 // yarım kalmış eski ölçüm
            Fill(p);
            Check(StartTraceW(out ulong session, Session, p));
            try
            {
                var id = Network;
                Check(EnableTraceEx2(session, ref id, 1, 4, 0x30, 0, 0, 0));
                using var stop = new System.Threading.Timer(_ => ControlTraceW(session, null, p, 1), null, time, Timeout.InfiniteTimeSpan);
                Read(null, Session);                             // ölçüm durdurulunca döner
            }
            finally { _ = ControlTraceW(0, Session, p, 1); }
        }
        finally { Marshal.FreeHGlobal(p); }
    }

    /// <summary>Canlı ölçümü ya da kayıt dosyasını okur; olay sayısını döndürür.</summary>
    public int Read(string? file, string? live)
    {
        int seen = 0;
        RecordCallback onRecord = r =>
        {
            seen++;
            if (Marshal.PtrToStructure<Guid>(r + 24) != Network) return;
            int n = (ushort)Marshal.ReadInt16(r + 86);
            unsafe { Add((ushort)Marshal.ReadInt16(r + 40), new((void*)Marshal.ReadIntPtr(r + 96), n)); }
        };
        nint log = Marshal.AllocHGlobal(448), name = Marshal.StringToHGlobalUni(file ?? live);
        try
        {
            Clear(log, 448);                                     // EVENT_TRACE_LOGFILEW, 64 bit yerleşimi
            Marshal.WriteIntPtr(log, file != null ? 0 : 8, name);
            Marshal.WriteInt32(log, 28, 0x10000000 | (file != null ? 0 : 0x100));
            Marshal.WriteIntPtr(log, 424, Marshal.GetFunctionPointerForDelegate(onRecord));
            ulong h = OpenTraceW(log);
            if (h == ulong.MaxValue) throw new System.ComponentModel.Win32Exception(Marshal.GetLastPInvokeError());
            try { Check(ProcessTrace([h], 1, 0, 0)); } finally { _ = CloseTrace(h); }
            GC.KeepAlive(onRecord);
            return seen;
        }
        finally { Marshal.FreeHGlobal(name); Marshal.FreeHGlobal(log); }
    }

    const int PropertiesSize = 120 + 256;
    static nint Properties() { nint p = Marshal.AllocHGlobal(PropertiesSize); Fill(p); return p; }
    static void Fill(nint p)
    {
        Clear(p, PropertiesSize);                                // EVENT_TRACE_PROPERTIES, ardından ad için yer
        Marshal.WriteInt32(p, 0, PropertiesSize); Marshal.WriteInt32(p, 40, 1); Marshal.WriteInt32(p, 44, 0x20000);
        Marshal.WriteInt32(p, 48, 256); Marshal.WriteInt32(p, 52, 16); Marshal.WriteInt32(p, 56, 64);
        Marshal.WriteInt32(p, 64, 0x100); Marshal.WriteInt32(p, 68, 1); Marshal.WriteInt32(p, 116, 120);
    }
    static void Clear(nint p, int n) { for (int i = 0; i < n; i++) Marshal.WriteByte(p, i, 0); }
    static void Check(int e) { if (e != 0) throw new System.ComponentModel.Win32Exception(e); }

    // ---- sonucun izinsiz çalışan Hekate'ye aktarılması ----
    public static string Pack(IEnumerable<(string Name, AppBytes Use)> apps, double seconds) =>
        string.Join('\n', apps.Select(a => $"{a.Use.Pid}\t{a.Name.Replace('\t', ' ').Replace('\n', ' ')}\t{(long)(a.Use.Down / seconds)}\t{(long)(a.Use.Up / seconds)}"));

    /// <summary>Aynı programın süreçlerini birleştirir, en çok kullananı başa alır. Hızlar bayt/saniye.</summary>
    public static List<AppRate> Unpack(string text, Func<int, string, string> nameOf)
    {
        var rows = new List<(string Name, long Down, long Up)>();
        foreach (var line in text.Split('\n'))
            if (line.Split('\t') is [var pid, var name, var down, var up] && int.TryParse(pid, out int id) && long.TryParse(down, out long d) && long.TryParse(up, out long u) && d >= 0 && u >= 0)
                rows.Add((nameOf(id, name), d, u));
        return [.. rows.GroupBy(r => r.Name).Select(g => new AppRate(g.Key, g.Sum(x => x.Down), g.Sum(x => x.Up))).Where(a => a.Down + a.Up >= 1000).OrderByDescending(a => a.Down + a.Up).Take(4)];
    }

    delegate void RecordCallback(nint record);
    [DllImport("advapi32.dll", CharSet = CharSet.Unicode)] static extern int StartTraceW(out ulong session, string name, nint properties);
    [DllImport("advapi32.dll", CharSet = CharSet.Unicode)] static extern int ControlTraceW(ulong session, string? name, nint properties, uint code);
    [DllImport("advapi32.dll")] static extern int EnableTraceEx2(ulong session, ref Guid provider, uint code, byte level, ulong any, ulong all, uint timeout, nint parameters);
    [DllImport("advapi32.dll", SetLastError = true)] static extern ulong OpenTraceW(nint log);
    [DllImport("advapi32.dll")] static extern int ProcessTrace(ulong[] handles, uint count, nint start, nint end);
    [DllImport("advapi32.dll")] static extern int CloseTrace(ulong handle);
}

public sealed record AppRate(string Name, long Down, long Up);
