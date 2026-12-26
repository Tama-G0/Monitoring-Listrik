using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace PantauListrik;

public sealed record UpdateInfo(
    [property: JsonPropertyName("versi")] string Version,
    [property: JsonPropertyName("url")] string Url,
    [property: JsonPropertyName("sha256")] string Sha256);

/// <summary>
/// Mengunduh versi baru dari GitHub ke sebelah file .exe, memeriksa sidik jari dan kemampuannya berjalan,
/// lalu menyerahkan penggantian file kepada versi baru itu.
/// </summary>
public sealed class Updater : IDisposable
{
    const string Repo = "https://raw.githubusercontent.com/Tama-G0/Monitoring-Listrik/";
    const long MaxBytes = 300L * 1024 * 1024;
    static readonly TimeSpan FirstCheck = TimeSpan.FromSeconds(20), Interval = TimeSpan.FromHours(6);

    readonly string _manifest, _allowed, _exe, _staged, _old;
    readonly Func<bool> _enabled;
    readonly HttpClient _http = new() { Timeout = TimeSpan.FromMinutes(15) };
    readonly CancellationTokenSource _stop = new();
    readonly SemaphoreSlim _one = new(1, 1);

    /// <summary>Versi yang sudah diunduh, lolos pemeriksaan, dan siap dipasang.</summary>
    public volatile string? ReadyVersion;
    public event Action? Ready;

    public static Version Current { get; } = Trim(typeof(Updater).Assembly.GetName().Version!);
    static Version Trim(Version v) => new(v.Major, v.Minor, Math.Max(0, v.Build));

    /// <param name="testManifest">Hanya untuk uji: alamat pengganti, yang juga menjadi satu-satunya asal unduhan.</param>
    public Updater(string exe, Func<bool> enabled, string? testManifest)
    {
        _exe = exe; _enabled = enabled;
        _manifest = testManifest ?? Repo + "main/unduhan/versi.json";
        _allowed = testManifest == null ? Repo : new Uri(testManifest).GetLeftPart(UriPartial.Authority) + "/";
        _staged = Path.ChangeExtension(exe, ".baru.exe");
        _old = Path.ChangeExtension(exe, ".lama.exe");
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("PantauListrik/" + Current);
    }

    public void Start() => _ = Task.Run(async () =>
    {
        try
        {
            await Task.Delay(_manifest.StartsWith(Repo) ? FirstCheck : TimeSpan.FromSeconds(3), _stop.Token);
            // Versi baru sudah berjalan, jadi cadangan dan file pemasangnya tidak diperlukan lagi.
            TryDelete(_old);
            TryDelete(_staged);
            while (true)
            {
                if (_enabled() && ReadyVersion == null) await Check();
                await Task.Delay(Interval, _stop.Token);
            }
        }
        catch (OperationCanceledException) { }
    });

    /// <summary>Memeriksa sekarang. Hasilnya kalimat untuk ditampilkan kepada pengguna.</summary>
    public async Task<string> Check()
    {
        await _one.WaitAsync(_stop.Token);
        try
        {
            if (ReadyVersion is string ready) return $"Versi {ready} sudah siap dipasang.";
            var info = JsonSerializer.Deserialize<UpdateInfo>(await _http.GetStringAsync(_manifest, _stop.Token));
            if (info == null || !Version.TryParse(info.Version, out var v)) return "Informasi versi di GitHub tidak terbaca.";
            if (Trim(v) <= Current) return $"Versi {Current} sudah yang terbaru.";
            if (!info.Url.StartsWith(_allowed, StringComparison.Ordinal)) return "Alamat unduhan versi baru tidak dikenal, jadi tidak dipasang.";

            await Download(info);
            if (!Runs(_staged)) { TryDelete(_staged); return "Versi baru gagal dijalankan di PC ini, jadi tidak dipasang."; }
            ReadyVersion = info.Version;
            Ready?.Invoke();
            return $"Versi {info.Version} sudah siap dipasang.";
        }
        catch (Exception e) when (e is HttpRequestException or IOException or UnauthorizedAccessException or JsonException or InvalidDataException
            || (e is OperationCanceledException && !_stop.IsCancellationRequested))
        {
            TryDelete(_staged);
            return "Pembaruan belum berhasil: " + e.Message;
        }
        finally { _one.Release(); }
    }

    async Task Download(UpdateInfo info)
    {
        using var res = await _http.GetAsync(info.Url, HttpCompletionOption.ResponseHeadersRead, _stop.Token);
        res.EnsureSuccessStatusCode();
        if (res.Content.Headers.ContentLength > MaxBytes) throw new InvalidDataException("ukuran file tidak wajar.");
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        await using (var from = await res.Content.ReadAsStreamAsync(_stop.Token))
        await using (var to = File.Create(_staged))
        {
            var buf = new byte[128 * 1024];
            long total = 0;
            for (int n; (n = await from.ReadAsync(buf, _stop.Token)) > 0;)
            {
                if ((total += n) > MaxBytes) throw new InvalidDataException("ukuran file tidak wajar.");
                hash.AppendData(buf, 0, n);
                await to.WriteAsync(buf.AsMemory(0, n), _stop.Token);
            }
        }
        if (!Convert.ToHexString(hash.GetHashAndReset()).Equals(info.Sha256, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("isi file tidak cocok dengan sidik jarinya.");
    }

    static bool Runs(string exe)
    {
        try
        {
            using var p = Process.Start(new ProcessStartInfo(exe, "--check") { UseShellExecute = false, CreateNoWindow = true });
            if (p == null) return false;
            if (p.WaitForExit(60000)) return p.ExitCode == 0;
            p.Kill();
            return false;
        }
        catch (System.ComponentModel.Win32Exception) { return false; }
    }

    /// <summary>
    /// Menjalankan versi baru sebagai pemasang. Aplikasi ini harus segera keluar setelahnya: penukaran file menunggu proses ini
    /// berakhir, karena .exe tunggal masih membaca pustaka dari filenya sendiri selama berjalan.
    /// </summary>
    public bool Launch(string dataDir, bool open, bool tray, out string? error)
    {
        error = null;
        var start = new ProcessStartInfo(_staged) { UseShellExecute = false };
        foreach (var arg in new[] { "--install", _exe, "--pid", Environment.ProcessId.ToString(), "--data", dataDir }) start.ArgumentList.Add(arg);
        if (open) start.ArgumentList.Add("--open");
        if (tray) start.ArgumentList.Add("--tray");
        try { using var p = Process.Start(start); ReadyVersion = null; return true; }
        catch (System.ComponentModel.Win32Exception e) { error = e.Message; return false; }
    }

    /// <summary>Dijalankan oleh versi baru: menunggu versi lama keluar, menggantikan filenya, lalu membuka aplikasi lagi.</summary>
    public static void Install(string target, int pid, string dataDir, bool open, bool tray)
    {
        try { using var old = Process.GetProcessById(pid); if (!old.WaitForExit(30000)) return; }
        catch (ArgumentException) { } // sudah keluar
        string backup = Path.ChangeExtension(target, ".lama.exe");
        bool ok = false;
        for (int i = 0; i < 20 && !ok; i++)
        {
            try
            {
                File.Copy(target, backup, true);
                File.Copy(Environment.ProcessPath!, target, true);
                ok = true;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Thread.Sleep(500); } // masih dipindai antivirus
        }
        if (!ok) try { File.Copy(backup, target, true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        if (!open) return;
        var start = new ProcessStartInfo(target) { UseShellExecute = false };
        start.ArgumentList.Add("--data"); start.ArgumentList.Add(dataDir);
        if (tray) start.ArgumentList.Add("--tray");
        // Versi yang gagal dipasang tidak dicoba otomatis lagi sampai aplikasi dibuka ulang, supaya tidak berputar terus.
        if (!ok) { start.ArgumentList.Add("--skip-update"); }
        try { using var p = Process.Start(start); } catch (System.ComponentModel.Win32Exception) { }
    }

    static void TryDelete(string path)
    {
        try { File.Delete(path); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    public void Dispose() { _stop.Cancel(); _http.Dispose(); }
}
