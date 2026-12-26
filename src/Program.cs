using System.Globalization;

namespace PantauListrik;

static class Program
{
    public static string DataDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "PantauListrik");

    public static readonly string ExePath = Environment.ProcessPath!;

    [STAThread]
    static void Main(string[] args)
    {
        string? Arg(string name) { int i = Array.IndexOf(args, name); return i >= 0 && i + 1 < args.Length ? args[i + 1] : null; }
        if (args.Contains("--check")) return; // dipakai pembaruan untuk memastikan file baru bisa berjalan
        if (Arg("--install") is string target && int.TryParse(Arg("--pid"), out int pid))
        {
            Updater.Install(target, pid, Arg("--data") ?? DataDir, args.Contains("--open"), args.Contains("--tray"));
            return;
        }
        ApplicationConfiguration.Initialize();
        Application.SetColorMode(SystemColorMode.System); // dialog Setelan ikut tema gelap
        var culture = CultureInfo.GetCultureInfo("id-ID");
        CultureInfo.DefaultThreadCurrentCulture = CultureInfo.CurrentCulture = culture;

        if (Arg("--data") is string dir) DataDir = Path.GetFullPath(dir);
        if (Arg("--diag") is string diag)
        {
            using var s = new HardwareSensors();
            Thread.Sleep(1000);
            File.WriteAllText(diag, s.Report());
            return;
        }

        bool demo = args.Contains("--demo");
        using var show = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\PantauListrik.Show" + (demo ? ".Demo" : ""), out bool first);
        if (!first)
        {
            // Proses lama mungkin sedang menutup diri saat dimulai ulang sebagai administrator.
            if (!args.Contains("--restart")) { show.Set(); return; }
            for (int i = 0; i < 50 && !first; i++)
            {
                Thread.Sleep(200);
                using var probe = new Mutex(false, @"Local\PantauListrik.Alive", out first);
            }
            if (!first) return;
        }
        using var alive = new Mutex(false, @"Local\PantauListrik.Alive");

        var settingsPath = Path.Combine(DataDir, "setelan.json");
        var settings = demo ? new Settings() : Settings.Load(settingsPath, HardwareSensors.IsLaptop);
        EnergyStore store;
        AppStore apps;
        try
        {
            store = new EnergyStore(demo ? null : Path.Combine(DataDir, "riwayat.csv"));
            apps = new AppStore(demo ? null : Path.Combine(DataDir, "aplikasi.csv"));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show("Riwayat pemakaian tidak bisa dibaca, jadi aplikasi ditutup supaya data lama tidak tertimpa.\n\n" + e.Message, "Pantau Listrik", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }
        if (demo) { DemoSensors.Fill(store, settings.PricePerKwh); DemoApps.Fill(apps, settings.PricePerKwh); }

        using var engine = new Engine(store, apps, settings, () => demo ? new DemoSensors() : new HardwareSensors(), () => demo ? new DemoApps() : new ProcessSampler());
        using var updater = new Updater(ExePath, () => engine.Settings.AutoUpdate && !args.Contains("--skip-update"), Arg("--update-url"));
        using var form = new MainForm(engine, updater, settingsPath, demo);
        _ = form.Handle; // dibuat lebih awal supaya notifikasi layar dan tray jalan walau jendela tersembunyi
        var waiter = ThreadPool.RegisterWaitForSingleObject(show, (_, _) => { try { form.BeginInvoke(form.Reveal); } catch (InvalidOperationException) { } }, null, -1, false);
        engine.Start();
        if (!demo) updater.Start();
        if (!args.Contains("--tray")) form.Show();
        Application.Run();
        waiter.Unregister(null);
    }
}
