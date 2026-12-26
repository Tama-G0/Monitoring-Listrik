using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace PantauListrik;

public sealed record Tariff(string Id, string Name, double PerKwh);

public sealed class Settings
{
    // Tarif PLN yang berlaku Desember 2026.
    public static readonly Tariff[] Tariffs =
    [
        new("r450", "450 VA bersubsidi", 415),
        new("r900s", "900 VA bersubsidi", 605),
        new("r900", "900 VA nonsubsidi", 1352),
        new("r1300", "1.300 VA", 1444.70),
        new("r2200", "2.200 VA", 1444.70),
        new("r3500", "3.500–5.500 VA", 1699.53),
        new("r6600", "6.600 VA ke atas", 1699.53),
        new("custom", "Isi sendiri", 0),
    ];

    public string TariffId { get; set; } = "r1300";
    public double CustomTariff { get; set; } = 1444.70;
    public double TaxPercent { get; set; }
    public double CpuTdpWatts { get; set; } = 65;
    public double GpuTdpWatts { get; set; } = 75;
    public double OtherWatts { get; set; } = 35;
    public double PsuEfficiencyPercent { get; set; } = 85;
    public double MonitorWatts { get; set; } = 25;
    public bool CloseToTray { get; set; } = true;
    public bool TrayHintShown { get; set; }
    public bool AutoUpdate { get; set; } = true;
    public bool WidgetVisible { get; set; }
    public int WidgetOffset { get; set; } = 8;
    public int WidgetOffsetSecondary { get; set; } = 8;

    public double PricePerKwh
    {
        get
        {
            var t = Tariffs.FirstOrDefault(x => x.Id == TariffId) ?? Tariffs[3];
            return (t.Id == "custom" ? CustomTariff : t.PerKwh) * (1 + TaxPercent / 100);
        }
    }

    public static Settings DefaultsFor(bool laptop) => laptop
        ? new Settings { CpuTdpWatts = 28, GpuTdpWatts = 50, OtherWatts = 10, PsuEfficiencyPercent = 88, MonitorWatts = 0 }
        : new Settings();

    public static Settings Load(string path, bool laptop)
    {
        try
        {
            if (File.Exists(path)) return JsonSerializer.Deserialize<Settings>(File.ReadAllText(path)) ?? DefaultsFor(laptop);
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { }
        return DefaultsFor(laptop);
    }

    public void Save(string path) => Files.WriteAtomic(path, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
}

public static class Files
{
    public static void WriteAtomic(string path, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, text, new UTF8Encoding(false));
        File.Move(tmp, path, true);
    }
}

public static class HardwareName
{
    /// <summary>"12th Gen Intel(R) Core(TM) i5-12400" menjadi "i5-12400", "NVIDIA GeForce RTX 3060 Ti" menjadi "RTX 3060 Ti".</summary>
    public static string Short(string name)
    {
        var s = Regex.Replace(name, @"\((R|TM|C)\)|[®™]", " ", RegexOptions.IgnoreCase);
        s = Regex.Replace(s, @"@.*$|\bwith Radeon.*$|\b\d+(st|nd|rd|th) Gen\b|\b\S+-Core\b|\b(Intel|AMD|NVIDIA|GeForce|Processor|CPU)\b", " ", RegexOptions.IgnoreCase);
        s = Regex.Replace(s, @"\bCore\s+(?=i\d)", " ", RegexOptions.IgnoreCase);
        s = Regex.Replace(s, @"\s+", " ").Trim();
        return s.Length > 0 ? s : name.Trim();
    }
}

public enum Source { Sensor, Estimate, Setting }

public enum Period { Today, Week, Month, Year }

public static class PeriodRange
{
    public static (DateTime From, DateTime To) Of(Period p, DateTime today) => (p switch
    {
        Period.Today => today,
        Period.Week => today.AddDays(-6),
        Period.Month => today.AddDays(-29),
        _ => new DateTime(today.Year, today.Month, 1).AddMonths(-11),
    }, today.AddDays(1));
}

/// <summary>Pembacaan mentah satu waktu. Null berarti sensor tidak tersedia.</summary>
public sealed record Reading(
    double CpuLoad, double? CpuWatts, string CpuName,
    double? GpuWatts, bool HasDiscreteGpu, double GpuLoad, string GpuName,
    double? BatteryDischargeWatts, bool DisplayOn);

public sealed record Part(string Name, string Detail, double Watts, Source Source);

public sealed record Snapshot(DateTime Time, double TotalWatts, IReadOnlyList<Part> Parts, bool CpuMeasured, bool OnBattery);

public static class PowerModel
{
    public static Snapshot Compute(Reading r, Settings s, DateTime now)
    {
        double cpu = r.CpuWatts ?? s.CpuTdpWatts * (0.12 + 0.88 * Math.Clamp(r.CpuLoad, 0, 1));
        double gpu = !r.HasDiscreteGpu ? 0 : r.GpuWatts ?? s.GpuTdpWatts * (0.10 + 0.90 * Math.Clamp(r.GpuLoad, 0, 1));
        double other = s.OtherWatts, loss;
        var otherSource = Source.Setting;
        if (r.BatteryDischargeWatts is double b)
        {
            // Baterai mengukur seluruh daya laptop secara langsung, jadi tidak ada rugi adaptor.
            double components = cpu + gpu;
            if (components > b) { double k = b / components; cpu *= k; gpu *= k; }
            other = b - cpu - gpu;
            loss = 0;
            otherSource = Source.Sensor;
        }
        else
        {
            double dc = cpu + gpu + other;
            loss = dc / (Math.Clamp(s.PsuEfficiencyPercent, 50, 100) / 100) - dc;
        }
        double monitor = r.DisplayOn ? s.MonitorWatts : 0;

        var parts = new List<Part> { new("Prosesor", HardwareName.Short(r.CpuName), cpu, r.CpuWatts.HasValue ? Source.Sensor : Source.Estimate) };
        if (r.HasDiscreteGpu) parts.Add(new("Kartu grafis", string.Join(" + ", r.GpuName.Split(" + ").Select(HardwareName.Short)), gpu, r.GpuWatts.HasValue ? Source.Sensor : Source.Estimate));
        parts.Add(new("Komponen lain", "Motherboard, RAM, disk, kipas", other, otherSource));
        if (r.BatteryDischargeWatts is null) parts.Add(new("Rugi daya PSU", "Panas saat mengubah AC ke DC", loss, Source.Estimate));
        if (s.MonitorWatts > 0) parts.Add(new("Monitor", r.DisplayOn ? "Layar menyala" : "Layar mati", monitor, Source.Setting));
        return new Snapshot(now, cpu + gpu + other + loss + monitor, parts, r.CpuWatts.HasValue, r.BatteryDischargeWatts.HasValue);
    }
}

public struct Usage
{
    public double Wh, Cost, Seconds;
    public readonly double Kwh => Wh / 1000;
    public void Add(Usage o) { Wh += o.Wh; Cost += o.Cost; Seconds += o.Seconds; }
}

/// <summary>Riwayat pemakaian per jam, disimpan sebagai CSV sederhana.</summary>
public sealed class EnergyStore
{
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    const string HourFormat = "yyyy-MM-dd HH";
    // Jeda lebih panjang dari ini berarti PC tidur atau aplikasi macet, jadi tidak dihitung.
    public const double MaxGapSeconds = 15;

    readonly SortedDictionary<DateTime, Usage> _hours = [];
    readonly object _lock = new();
    readonly string? _path;

    public EnergyStore(string? path)
    {
        _path = path;
        if (path == null || !File.Exists(path)) return;
        foreach (var line in File.ReadAllLines(path))
        {
            var c = line.Split(',');
            if (c.Length == 4
                && DateTime.TryParseExact(c[0], HourFormat, Inv, DateTimeStyles.None, out var h)
                && double.TryParse(c[1], NumberStyles.Float, Inv, out var wh)
                && double.TryParse(c[2], NumberStyles.Float, Inv, out var cost)
                && double.TryParse(c[3], NumberStyles.Float, Inv, out var sec)
                && double.IsFinite(wh) && double.IsFinite(cost) && double.IsFinite(sec))
                Put(h, new Usage { Wh = wh, Cost = cost, Seconds = sec });
        }
    }

    void Put(DateTime hour, Usage u)
    {
        _hours.TryGetValue(hour, out var cur);
        cur.Add(u);
        _hours[hour] = cur;
    }

    public void Add(DateTime now, double watts, double seconds, double pricePerKwh)
    {
        if (seconds <= 0 || seconds > MaxGapSeconds) return;
        double wh = watts * seconds / 3600;
        lock (_lock) Put(now.Date.AddHours(now.Hour), new Usage { Wh = wh, Cost = wh / 1000 * pricePerKwh, Seconds = seconds });
    }

    public Usage Sum(DateTime from, DateTime to)
    {
        var u = new Usage();
        lock (_lock)
            foreach (var (h, v) in _hours)
                if (h >= from && h < to) u.Add(v);
        return u;
    }

    /// <summary>Perkiraan kWh dan biaya sebulan penuh dari rata-rata hari yang sudah lengkap. Null bila belum ada sehari penuh.</summary>
    public Usage? ProjectMonth(DateTime now)
    {
        DateTime first;
        lock (_lock)
        {
            if (_hours.Count == 0) return null;
            first = _hours.Keys.First().Date;
        }
        var today = now.Date;
        // Hari pertama biasanya hanya tercatat sebagian, jadi dilewati.
        var from = first.AddDays(1);
        if (from < today.AddDays(-30)) from = today.AddDays(-30);
        int days = (today - from).Days;
        if (days < 1) return null;
        var avg = Sum(from, today);
        double k = (double)DateTime.DaysInMonth(now.Year, now.Month) / days;
        return new Usage { Wh = avg.Wh * k, Cost = avg.Cost * k, Seconds = avg.Seconds * k };
    }

    public void Save()
    {
        if (_path == null) return;
        var sb = new StringBuilder("jam,wh,rupiah,detik\n");
        lock (_lock)
            foreach (var (h, u) in _hours)
                sb.Append(string.Create(Inv, $"{h.ToString(HourFormat, Inv)},{u.Wh:0.####},{u.Cost:0.####},{u.Seconds:0.#}\n"));
        Files.WriteAtomic(_path, sb.ToString());
    }

    public string ExportCsv(CultureInfo culture)
    {
        var sb = new StringBuilder("Tanggal;Jam;kWh;Biaya (Rp);Menit menyala\r\n");
        lock (_lock)
            foreach (var (h, u) in _hours)
                sb.Append(string.Create(culture, $"{h:yyyy-MM-dd};{h.Hour:00}.00;{u.Kwh:0.0000};{u.Cost:0.00};{u.Seconds / 60:0}\r\n"));
        return sb.ToString();
    }
}
