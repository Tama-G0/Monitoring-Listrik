using System.Diagnostics;

namespace PantauListrik;

/// <summary>Mengambil sampel di utas latar, menjumlahkan energi, dan menyimpan riwayat.</summary>
public sealed class Engine : IDisposable
{
    public const int IntervalMs = 2000, HistoryPoints = 300; // 10 menit

    readonly Func<ISensorSource> _open;
    readonly Func<IAppSampler> _openApps;
    readonly ManualResetEvent _stop = new(false);
    readonly Thread _thread;
    readonly object _lock = new();
    readonly List<Snapshot> _recent = [];
    readonly object _sensorLock = new();
    ISensorSource? _sensors;

    public EnergyStore Store { get; }
    public AppStore Apps { get; }
    public volatile Settings Settings;
    public volatile string? SaveError;
    public event Action? Updated;

    public Engine(EnergyStore store, AppStore apps, Settings settings, Func<ISensorSource> open, Func<IAppSampler> openApps)
    {
        Store = store; Apps = apps; Settings = settings; _open = open; _openApps = openApps;
        _thread = new Thread(Run) { IsBackground = true, Name = "Sampler" };
    }

    public void Start() => _thread.Start();

    public Snapshot[] Recent() { lock (_lock) return [.. _recent]; }

    public string Report() { lock (_sensorLock) return _sensors?.Report() ?? "Sensor masih dibuka. Coba lagi sebentar."; }

    void Run()
    {
        lock (_sensorLock) _sensors = _open();
        using var apps = _openApps();
        var clock = Stopwatch.StartNew();
        double last = clock.Elapsed.TotalSeconds, lastSave = last;
        double? prevWatts = null;
        do
        {
            Reading r;
            lock (_sensorLock) r = _sensors.Read();
            double t = clock.Elapsed.TotalSeconds, dt = t - last;
            last = t;
            var now = DateTime.Now;
            var s = Settings;
            var snap = PowerModel.Compute(r, s, now);
            if (prevWatts is double p) Store.Add(now, (p + snap.TotalWatts) / 2, dt, s.PricePerKwh);
            Apps.Add(now, Attribution.Split(snap, s, apps.Sample()), prevWatts == null ? 0 : dt, s.PricePerKwh);
            prevWatts = snap.TotalWatts;
            lock (_lock)
            {
                _recent.Add(snap);
                if (_recent.Count > HistoryPoints) _recent.RemoveAt(0);
            }
            if (t - lastSave > 60) { lastSave = t; TrySave(); }
            Updated?.Invoke();
        } while (!_stop.WaitOne(IntervalMs));
        lock (_sensorLock) _sensors.Dispose();
    }

    void TrySave()
    {
        try { Store.Save(); Apps.Save(DateTime.Now); SaveError = null; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { SaveError = e.Message; }
    }

    public void SaveNow() => TrySave();

    public void Dispose()
    {
        _stop.Set();
        if (_thread.IsAlive) _thread.Join(4000);
        TrySave();
    }
}
