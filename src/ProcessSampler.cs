using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace PantauListrik;

public interface IAppSampler : IDisposable
{
    /// <summary>Pemakaian CPU dan GPU tiap aplikasi sejak pemanggilan sebelumnya.</summary>
    IReadOnlyCollection<AppLoad> Sample();
}

/// <summary>Membaca waktu CPU semua proses dalam satu panggilan, dan pemakaian GPU dari penghitung "GPU Engine". Tidak perlu admin.</summary>
public sealed unsafe class ProcessSampler : IAppSampler
{
    const string WindowsGroup = "Windows";
    readonly Dictionary<(long Pid, long Created), long> _times = [];
    readonly Dictionary<(long Pid, long Created), string> _names = [];
    readonly string _windowsDir = Environment.GetFolderPath(Environment.SpecialFolder.Windows) + "\\";
    byte[] _buffer = new byte[512 * 1024];
    IntPtr _query, _gpu;
    bool _first = true;

    public ProcessSampler()
    {
        try
        {
            if (PdhOpenQueryW(null, 0, out _query) != 0) { _query = 0; return; }
            if (PdhAddEnglishCounterW(_query, @"\GPU Engine(*)\Utilization Percentage", 0, out _gpu) != 0) _gpu = 0;
            else PdhCollectQueryData(_query);
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException) { _query = _gpu = 0; }
    }

    public IReadOnlyCollection<AppLoad> Sample()
    {
        var cpu = new Dictionary<string, double>();
        var pidName = new Dictionary<long, string>();
        var alive = new HashSet<(long, long)>();
        foreach (var (pid, created, time, image) in Processes())
        {
            var key = (pid, created);
            alive.Add(key);
            if (!_names.TryGetValue(key, out var app)) _names[key] = app = NameOf(pid, image);
            pidName[pid] = app;
            // Proses yang baru muncul dihitung sejak ia mulai, kecuali pada pembacaan pertama.
            long before = _times.TryGetValue(key, out var t) ? t : _first ? time : 0;
            _times[key] = time;
            if (time > before) cpu[app] = cpu.GetValueOrDefault(app) + (time - before);
        }
        foreach (var gone in _times.Keys.Where(k => !alive.Contains(k)).ToArray()) { _times.Remove(gone); _names.Remove(gone); }
        _first = false;

        var gpu = new Dictionary<string, double>();
        foreach (var (pid, use) in GpuByProcess())
            if (pidName.TryGetValue(pid, out var app)) gpu[app] = gpu.GetValueOrDefault(app) + use;
        return [.. cpu.Keys.Union(gpu.Keys).Select(a => new AppLoad(a, cpu.GetValueOrDefault(a), gpu.GetValueOrDefault(a)))];
    }

    List<(long Pid, long Created, long Time, string Image)> Processes()
    {
        var list = new List<(long, long, long, string)>();
        const int SystemProcessInformation = 5, StatusInfoLengthMismatch = unchecked((int)0xC0000004);
        int status, needed;
        while ((status = NtQuerySystemInformation(SystemProcessInformation, _buffer, _buffer.Length, out needed)) == StatusInfoLengthMismatch)
            _buffer = new byte[Math.Max(needed, _buffer.Length) + 128 * 1024];
        if (status != 0) return list;
        fixed (byte* start = _buffer)
        {
            // Penunjuk nama di dalam hasil mengarah ke buffer ini, jadi pembacaan diulang saat buffer sudah terkunci di tempat.
            if (NtQuerySystemInformation(SystemProcessInformation, start, _buffer.Length, out _) != 0) return list;
            for (byte* p = start; ;)
            {
                // Letak kolom SYSTEM_PROCESS_INFORMATION untuk Windows 64-bit.
                uint next = *(uint*)p;
                long created = *(long*)(p + 0x20), user = *(long*)(p + 0x28), kernel = *(long*)(p + 0x30);
                int nameBytes = *(ushort*)(p + 0x38);
                char* name = *(char**)(p + 0x40);
                long pid = *(long*)(p + 0x50);
                if (pid != 0) list.Add((pid, created, user + kernel, name == null ? "" : new string(name, 0, nameBytes / 2)));
                if (next == 0) break;
                p += next;
            }
        }
        return list;
    }

    string NameOf(long pid, string image)
    {
        if (!image.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) return WindowsGroup; // System, Registry, dan sejenisnya
        string fallback = image[..^4];
        IntPtr h = OpenProcess(0x1000 /* PROCESS_QUERY_LIMITED_INFORMATION */, false, (uint)pid);
        if (h == 0) return fallback;
        try
        {
            var sb = new StringBuilder(1024);
            int len = sb.Capacity;
            if (!QueryFullProcessImageNameW(h, 0, sb, ref len)) return fallback;
            var path = sb.ToString();
            if (path.StartsWith(_windowsDir, StringComparison.OrdinalIgnoreCase)) return WindowsGroup;
            var name = AppStore.Clean(FileVersionInfo.GetVersionInfo(path).FileDescription ?? "");
            return name.Length > 1 ? name : fallback;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { return fallback; }
        finally { CloseHandle(h); }
    }

    Dictionary<long, double> GpuByProcess()
    {
        var result = new Dictionary<long, double>();
        if (_gpu == 0 || PdhCollectQueryData(_query) != 0) return result;
        const uint FormatDouble = 0x200, MoreData = 0x800007D2;
        uint size = 0, count = 0;
        if (PdhGetFormattedCounterArrayW(_gpu, FormatDouble, ref size, ref count, null) != MoreData) return result;
        var buf = new byte[size];
        fixed (byte* b = buf)
        {
            if (PdhGetFormattedCounterArrayW(_gpu, FormatDouble, ref size, ref count, b) != 0) return result;
            for (uint i = 0; i < count; i++)
            {
                // PDH_FMT_COUNTERVALUE_ITEM_W: nama (8), status (4), jeda (4), nilai (8).
                byte* item = b + i * 24;
                if (*(uint*)(item + 8) > 1) continue;
                double value = *(double*)(item + 16);
                if (!(value > 0)) continue;
                // Bentuk nama: pid_1234_luid_0x..._phys_0_eng_0_engtype_3D
                var name = new string(*(char**)item);
                if (name.StartsWith("pid_") && long.TryParse(name.AsSpan(4, Math.Max(0, name.IndexOf('_', 4) - 4)), out long pid))
                    result[pid] = result.GetValueOrDefault(pid) + value;
            }
        }
        return result;
    }

    public void Dispose()
    {
        if (_query != 0) PdhCloseQuery(_query);
        _query = _gpu = 0;
    }

    [DllImport("ntdll.dll")] static extern int NtQuerySystemInformation(int cls, byte[] buffer, int size, out int needed);
    [DllImport("ntdll.dll")] static extern int NtQuerySystemInformation(int cls, byte* buffer, int size, out int needed);
    [DllImport("kernel32.dll")] static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool QueryFullProcessImageNameW(IntPtr h, uint flags, StringBuilder name, ref int size);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
    [DllImport("pdh.dll", CharSet = CharSet.Unicode)] static extern uint PdhOpenQueryW(string? source, IntPtr user, out IntPtr query);
    [DllImport("pdh.dll", CharSet = CharSet.Unicode)] static extern uint PdhAddEnglishCounterW(IntPtr query, string path, IntPtr user, out IntPtr counter);
    [DllImport("pdh.dll")] static extern uint PdhCollectQueryData(IntPtr query);
    [DllImport("pdh.dll")] static extern uint PdhGetFormattedCounterArrayW(IntPtr counter, uint format, ref uint size, ref uint count, byte* items);
    [DllImport("pdh.dll")] static extern uint PdhCloseQuery(IntPtr query);
}

public sealed class DemoApps : IAppSampler
{
    static readonly AppLoad[] Loads = [new("Cyberpunk 2077", 40, 80), new("Google Chrome", 25, 8), new("Discord", 8, 2), new("OBS Studio", 12, 7), new("Windows", 10, 3), new("Spotify", 3, 0)];
    public IReadOnlyCollection<AppLoad> Sample() => Loads;
    public void Dispose() { }

    public static void Fill(AppStore store, double price)
    {
        var r = new Random(5);
        for (int d = 1; d < 150; d++)
            for (int i = 0; i < 240; i++)
                store.Add(DateTime.Today.AddDays(-d), Loads.ToDictionary(l => l.App, l => (l.Cpu + l.Gpu) * (0.3 + r.NextDouble()) * 3), 15, price);
    }
}
