using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using LibreHardwareMonitor.Hardware;
using LibreHardwareMonitor.PawnIo;
using Microsoft.Win32;

namespace PantauListrik;

public interface ISensorSource : IDisposable
{
    Reading Read();
    string Report();
}

/// <summary>
/// Membaca daya dari sensor PC. Urutan untuk CPU: Energy Meter bawaan Windows (tanpa admin),
/// lalu LibreHardwareMonitor (perlu admin dan driver PawnIO), lalu null supaya model memakai estimasi.
/// </summary>
public sealed partial class HardwareSensors : ISensorSource
{
    readonly List<PerformanceCounter> _energyMeter = [];
    readonly Computer? _computer;
    readonly string _cpuName;
    readonly List<string> _errors = [];
    ulong _idle, _busy;

    public static volatile bool DisplayOn = true;

    public HardwareSensors()
    {
        _cpuName = (Registry.GetValue(@"HKEY_LOCAL_MACHINE\HARDWARE\DESCRIPTION\System\CentralProcessor\0", "ProcessorNameString", null) as string)?.Trim() ?? "CPU";
        CpuLoad();
        try { OpenEnergyMeter(); } catch (Exception e) { _errors.Add("Energy Meter: " + e.Message); }
        try { _computer = new Computer(); _computer.Open(); }
        catch (Exception e) { _errors.Add("LibreHardwareMonitor: " + e.Message); }
        // Dinyalakan satu per satu supaya kegagalan satu perangkat tidak mematikan yang lain.
        Enable("CPU", c => c.IsCpuEnabled = _energyMeter.Count == 0);
        Enable("GPU", c => c.IsGpuEnabled = true);
        Enable("Baterai", c => c.IsBatteryEnabled = IsLaptop);
    }

    void Enable(string what, Action<Computer> set)
    {
        if (_computer == null) return;
        try { set(_computer); } catch (Exception e) { _errors.Add($"{what}: {e.Message}"); }
    }

    void OpenEnergyMeter()
    {
        const string category = "Energy Meter";
        if (!PerformanceCounterCategory.Exists(category)) return;
        foreach (var name in new PerformanceCounterCategory(category).GetInstanceNames())
            if (PackageMeter().IsMatch(name))
                _energyMeter.Add(new PerformanceCounter(category, "Power", name, true));
        // Meter yang ada tetapi selalu nol tidak berguna.
        double? w = null;
        for (int i = 0; i < 5 && w == null && _energyMeter.Count > 0; i++) { Thread.Sleep(300); w = EnergyMeterWatts(); }
        if (w == null) { foreach (var c in _energyMeter) c.Dispose(); _energyMeter.Clear(); }
    }

    double? EnergyMeterWatts()
    {
        if (_energyMeter.Count == 0) return null;
        try
        {
            double w = _energyMeter.Sum(c => (double)c.NextValue()) / 1000; // miliwatt
            return Plausible(w);
        }
        catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { return null; }
    }

    static double? Plausible(double? w) => w is > 0.3 and < 1500 ? w : null;

    public Reading Read()
    {
        double load = CpuLoad();
        double? cpu = EnergyMeterWatts(), gpuWatts = null, battery = null;
        double lhmCpu = 0, gpuSum = 0, gpuLoad = 0;
        bool gpuMissing = false;
        var gpuNames = new List<string>();

        foreach (var hw in _computer?.Hardware ?? [])
        {
            try { hw.Update(); } catch (Exception) { continue; }
            switch (hw.HardwareType)
            {
                case HardwareType.Cpu:
                    lhmCpu += Power(hw, "Package", "CPU Package") ?? 0;
                    break;
                // Grafis terintegrasi sudah termasuk dalam daya paket CPU, jadi jangan dihitung dua kali.
                case HardwareType.GpuNvidia or HardwareType.GpuAmd or HardwareType.GpuIntel when !IsIntegrated(hw):
                    gpuNames.Add(hw.Name);
                    if (Plausible(Power(hw, "GPU Total", "GPU Package", "GPU PPT", "GPU Core")) is double g) gpuSum += g;
                    else gpuMissing = true;
                    gpuLoad = Math.Max(gpuLoad, (hw.Sensors.FirstOrDefault(s => s.SensorType == SensorType.Load && s.Name == "GPU Core")?.Value ?? 0) / 100);
                    break;
                case HardwareType.Battery:
                    if (Plausible(Power(hw, "Discharge Rate")) is double d) battery = (battery ?? 0) + d;
                    break;
            }
        }
        cpu ??= Plausible(lhmCpu);
        if (gpuNames.Count > 0 && !gpuMissing) gpuWatts = gpuSum;
        return new Reading(load, cpu, _cpuName, gpuWatts, gpuNames.Count > 0, gpuLoad, string.Join(" + ", gpuNames), battery, DisplayOn);
    }

    static double? Power(IHardware hw, params string[] names)
    {
        foreach (var n in names)
            if (hw.Sensors.FirstOrDefault(s => s.SensorType == SensorType.Power && s.Name == n)?.Value is float v && float.IsFinite(v))
                return v;
        return null;
    }

    static bool IsIntegrated(IHardware hw) =>
        hw.GetType().Name == "IntelIntegratedGpu" || (hw.HardwareType == HardwareType.GpuAmd && AmdIntegrated().IsMatch(hw.Name));

    [GeneratedRegex(@"^RAPL_Package\d+_PKG$", RegexOptions.IgnoreCase)] private static partial Regex PackageMeter();
    // "AMD Radeon(TM) Graphics", "Radeon Vega 8 Graphics", "Radeon 780M" adalah grafis bawaan prosesor.
    [GeneratedRegex(@"Radeon\s*(\(TM\)|™)?\s*((RX\s*)?Vega\s*\d+\s*|R\d\s*)?Graphics$|Radeon\s*(\(TM\)|™)?\s*\d{3}M\b|Vega\s*\d+\s*Mobile", RegexOptions.IgnoreCase)] private static partial Regex AmdIntegrated();

    double CpuLoad()
    {
        if (!GetSystemTimes(out ulong idle, out ulong kernel, out ulong user)) return 0;
        ulong total = kernel + user; // waktu kernel sudah mencakup idle
        ulong di = idle - _idle, dt = total - _busy;
        _idle = idle; _busy = total;
        return dt == 0 ? 0 : Math.Clamp(1 - (double)di / dt, 0, 1);
    }

    public string Report()
    {
        var sb = new StringBuilder();
        sb.AppendLine($"Pantau Listrik {Application.ProductVersion}, laporan sensor {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
        sb.AppendLine($"Windows: {Environment.OSVersion.Version}  Administrator: {(Environment.IsPrivilegedProcess ? "ya" : "tidak")}  Laptop: {(IsLaptop ? "ya" : "tidak")}");
        sb.AppendLine($"CPU: {_cpuName}");
        sb.AppendLine($"PawnIO: {(PawnIo.IsInstalled ? PawnIo.Version.ToString() : "tidak terpasang")}");
        sb.AppendLine($"Energy Meter Windows: {(_energyMeter.Count > 0 ? string.Join(", ", _energyMeter.Select(c => c.InstanceName)) : "tidak tersedia")}");
        foreach (var e in _errors) sb.AppendLine("Galat " + e);
        sb.AppendLine().AppendLine("Hasil baca: " + Read()).AppendLine();
        foreach (var hw in _computer?.Hardware ?? [])
        {
            sb.AppendLine($"[{hw.HardwareType}] {hw.Name}{(hw.HardwareType != HardwareType.Cpu && IsIntegrated(hw) ? " (terintegrasi, sudah termasuk CPU)" : "")}");
            foreach (var s in hw.Sensors.Where(s => s.SensorType is SensorType.Power or SensorType.Load))
                sb.AppendLine($"   {s.SensorType} | {s.Name} = {s.Value:0.0}");
        }
        return sb.ToString();
    }

    public void Dispose()
    {
        foreach (var c in _energyMeter) c.Dispose();
        try { _computer?.Close(); } catch (Exception) { }
    }

    public static bool IsPawnIoInstalled => PawnIo.IsInstalled;

    // Peran platform dipakai, bukan keberadaan baterai, karena UPS USB juga tampil sebagai baterai.
    public static readonly bool IsLaptop = DetectLaptop();
    static bool DetectLaptop()
    {
        try { return PowerDeterminePlatformRoleEx(2) is 2 or 8; } catch (EntryPointNotFoundException) { return false; }
    }

    [DllImport("powrprof.dll")] static extern int PowerDeterminePlatformRoleEx(uint version);
    [DllImport("kernel32.dll")] [return: MarshalAs(UnmanagedType.Bool)] static extern bool GetSystemTimes(out ulong idle, out ulong kernel, out ulong user);
}

public sealed class DemoSensors : ISensorSource
{
    double _t;
    readonly Random _r = new(7);
    public Reading Read()
    {
        _t += 0.05;
        double l = Math.Clamp(0.35 + 0.25 * Math.Sin(_t) + 0.1 * _r.NextDouble(), 0, 1);
        return new Reading(l, 12 + 70 * l, "12th Gen Intel(R) Core(TM) i5-12400", 18 + 120 * Math.Max(0, Math.Sin(_t * 0.7)) + 4 * _r.NextDouble(), true, l, "NVIDIA GeForce RTX 3060 Ti", null, true);
    }
    public string Report() => "Mode demo";
    public void Dispose() { }

    public static void Fill(EnergyStore store, double price)
    {
        var r = new Random(3);
        var now = DateTime.Now;
        for (var h = now.Date.AddDays(-150); h < now.AddHours(-1); h = h.AddHours(1))
            if (h.Hour is >= 8 and <= 22 && r.NextDouble() < 0.8)
                for (int i = 0; i < 240; i++) store.Add(h, 90 + 90 * r.NextDouble() + (h.Hour > 18 ? 80 : 0), 15, price);
    }
}
