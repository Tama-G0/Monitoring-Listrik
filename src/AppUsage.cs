using System.Globalization;
using System.Text;

namespace PantauListrik;

/// <summary>Bobot pemakaian CPU dan GPU satu aplikasi dalam satu selang waktu.</summary>
public readonly record struct AppLoad(string App, double Cpu, double Gpu);

public static class Attribution
{
    // Daya CPU dan GPU saat menganggur, sebagai bagian dari TDP. Bagian ini tidak dibebankan ke aplikasi mana pun.
    public const double CpuIdle = 0.12, GpuIdle = 0.08;

    /// <summary>
    /// Membagi daya CPU dan GPU di atas kondisi menganggur ke tiap aplikasi menurut porsi pemakaiannya,
    /// termasuk rugi PSU yang ditimbulkannya. Sisanya adalah daya dasar PC.
    /// </summary>
    public static Dictionary<string, double> Split(Snapshot snap, Settings s, IReadOnlyCollection<AppLoad> loads)
    {
        double Watts(string part) => snap.Parts.FirstOrDefault(p => p.Name == part)?.Watts ?? 0;
        double eff = snap.OnBattery ? 1 : Math.Clamp(s.PsuEfficiencyPercent, 50, 100) / 100;
        double cpu = Math.Max(0, Watts("Prosesor") - CpuIdle * s.CpuTdpWatts) / eff;
        double gpu = Math.Max(0, Watts("Kartu grafis") - GpuIdle * s.GpuTdpWatts) / eff;
        double sumCpu = loads.Sum(l => l.Cpu), sumGpu = loads.Sum(l => l.Gpu);
        var result = new Dictionary<string, double>();
        foreach (var l in loads)
        {
            double w = (sumCpu > 0 ? cpu * l.Cpu / sumCpu : 0) + (sumGpu > 0 ? gpu * l.Gpu / sumGpu : 0);
            if (w > 0) result[l.App] = result.GetValueOrDefault(l.App) + w;
        }
        return result;
    }
}

/// <summary>Pemakaian per aplikasi per hari, disimpan sebagai CSV sederhana.</summary>
public sealed class AppStore
{
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    public const string Others = "Aplikasi kecil lainnya";
    const double SmallWh = 0.5;

    readonly SortedDictionary<DateTime, Dictionary<string, Usage>> _days = [];
    readonly object _lock = new();
    readonly string? _path;

    public AppStore(string? path)
    {
        _path = path;
        if (path == null || !File.Exists(path)) return;
        foreach (var line in File.ReadAllLines(path))
        {
            var c = line.Split(',');
            if (c.Length == 4
                && DateTime.TryParseExact(c[0], "yyyy-MM-dd", Inv, DateTimeStyles.None, out var d)
                && double.TryParse(c[2], NumberStyles.Float, Inv, out var wh)
                && double.TryParse(c[3], NumberStyles.Float, Inv, out var cost)
                && double.IsFinite(wh) && double.IsFinite(cost))
                Put(d, c[1], new Usage { Wh = wh, Cost = cost });
        }
    }

    public static string Clean(string name)
    {
        var s = new string([.. name.Select(ch => ch == ',' || char.IsControl(ch) ? ' ' : ch)]).Trim();
        return s.Length > 48 ? s[..48].TrimEnd() : s;
    }

    void Put(DateTime day, string app, Usage u)
    {
        if (!_days.TryGetValue(day, out var apps)) _days[day] = apps = [];
        var cur = apps.GetValueOrDefault(app);
        cur.Add(u);
        apps[app] = cur;
    }

    public void Add(DateTime now, IReadOnlyDictionary<string, double> watts, double seconds, double pricePerKwh)
    {
        if (seconds <= 0 || seconds > EnergyStore.MaxGapSeconds) return;
        lock (_lock)
            foreach (var (app, w) in watts)
            {
                double wh = w * seconds / 3600;
                Put(now.Date, Clean(app), new Usage { Wh = wh, Cost = wh / 1000 * pricePerKwh });
            }
    }

    /// <summary>Pemakaian per aplikasi dalam rentang tanggal, terbesar lebih dulu.</summary>
    public List<(string App, Usage Use)> Top(DateTime from, DateTime to)
    {
        var sum = new Dictionary<string, Usage>();
        lock (_lock)
            foreach (var (d, apps) in _days)
                if (d >= from && d < to)
                    foreach (var (app, u) in apps)
                    {
                        var cur = sum.GetValueOrDefault(app);
                        cur.Add(u);
                        sum[app] = cur;
                    }
        return [.. sum.OrderByDescending(p => p.Value.Wh).Select(p => (p.Key, p.Value))];
    }

    public void Save(DateTime today)
    {
        if (_path == null) return;
        var sb = new StringBuilder("tanggal,aplikasi,wh,rupiah\n");
        lock (_lock)
            foreach (var (d, apps) in _days)
            {
                // Aplikasi yang nyaris tidak memakai daya digabung setelah harinya lewat supaya file tetap kecil.
                if (d < today.Date)
                    foreach (var small in apps.Where(a => a.Value.Wh < SmallWh && a.Key != Others).ToArray())
                    {
                        apps.Remove(small.Key);
                        Put(d, Others, small.Value);
                    }
                foreach (var (app, u) in apps)
                    sb.Append(string.Create(Inv, $"{d:yyyy-MM-dd},{app},{u.Wh:0.####},{u.Cost:0.####}\n"));
            }
        Files.WriteAtomic(_path, sb.ToString());
    }
}
