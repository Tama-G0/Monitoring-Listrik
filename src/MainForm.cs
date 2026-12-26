using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;

namespace PantauListrik;

public sealed class MainForm : Form
{
    readonly Engine _engine;
    readonly string _settingsPath;
    readonly Dashboard _dash;
    readonly NotifyIcon _tray;
    readonly Updater _updater;
    readonly Widget _widget;
    readonly ToolStripMenuItem _widgetItem;
    bool _exiting;
    IntPtr _powerNotify;

    public MainForm(Engine engine, Updater updater, string settingsPath, bool demo)
    {
        _engine = engine; _updater = updater; _settingsPath = settingsPath;
        Text = "Pantau Listrik";
        using (var s = typeof(MainForm).Assembly.GetManifestResourceStream("app.ico")!) Icon = new Icon(s);
        StartPosition = FormStartPosition.CenterScreen;
        float k = DeviceDpi / 96f;
        var area = Screen.PrimaryScreen?.WorkingArea.Size ?? new Size(1280, 720);
        MinimumSize = new Size(Math.Min((int)(900 * k), area.Width), Math.Min((int)(630 * k), area.Height));
        Size = new Size(Math.Min((int)(900 * k), area.Width), Math.Min((int)(650 * k), area.Height));

        _dash = new Dashboard(engine, demo);
        _dash.SettingsClicked += OpenSettings;
        _dash.SensorClicked += EnableSensor;
        _dash.WidgetClicked += ToggleWidget;
        _dash.UpdateClicked += () => ApplyUpdate(tray: false);
        _dash.AppsClicked += p => { using var f = new AppsForm(_engine, p) { Icon = Icon }; f.ShowDialog(this); };
        Controls.Add(_dash);

        _widget = new Widget(engine);
        _widget.OpenClicked += Reveal;
        _widget.HideClicked += ToggleWidget;
        _widget.Moved += () => { _engine.Settings.WidgetX = _widget.Left; _engine.Settings.WidgetY = _widget.Top; SaveSettings(); };

        var menu = new ContextMenuStrip();
        menu.Items.Add("Buka", null, (_, _) => Reveal());
        _widgetItem = new ToolStripMenuItem("Widget", null, (_, _) => ToggleWidget());
        menu.Items.Add(_widgetItem);
        menu.Items.Add("Setelan", null, (_, _) => { Reveal(); OpenSettings(); });
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Keluar", null, (_, _) => Quit());
        _tray = new NotifyIcon { Icon = Icon, Text = "Pantau Listrik", ContextMenuStrip = menu, Visible = true };
        _tray.MouseClick += (_, e) => { if (e.Button == MouseButtons.Left) Reveal(); };

        engine.Updated += OnUpdated;
        updater.Ready += () => { try { BeginInvoke(OnUpdateReady); } catch (InvalidOperationException) { } };
        ShowWidget();
    }

    void ShowWidget()
    {
        bool on = _engine.Settings.WidgetVisible;
        _widgetItem.Checked = on;
        if (on) { _ = _widget.Handle; _widget.Place(_engine.Settings.WidgetX, _engine.Settings.WidgetY); _widget.Show(); }
        else _widget.Hide();
    }

    void ToggleWidget()
    {
        _engine.Settings.WidgetVisible = !_engine.Settings.WidgetVisible;
        SaveSettings();
        ShowWidget();
    }

    // Jendela yang sedang dilihat tidak ditutup tiba-tiba; versi baru dipasang saat jendela tersembunyi atau tombolnya ditekan.
    void OnUpdateReady()
    {
        if (Visible) _dash.OfferUpdate(_updater.ReadyVersion);
        else ApplyUpdate(tray: true);
    }

    void ApplyUpdate(bool tray)
    {
        if (_updater.ReadyVersion == null || _exiting) return;
        if (!_updater.Launch(Program.DataDir, open: true, tray, out var error))
        {
            if (!tray) MessageBox.Show(this, "Versi baru tidak bisa dipasang.\n\n" + error, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        Quit();
    }

    void OnUpdated()
    {
        try { BeginInvoke(Tick); } catch (InvalidOperationException) { } // jendela sedang ditutup
    }

    void Tick()
    {
        if (_engine.Recent().LastOrDefault() is Snapshot n)
        {
            var today = _engine.Store.Sum(DateTime.Today, DateTime.Today.AddDays(1));
            _tray.Text = $"Pantau Listrik: {n.TotalWatts:N0} W\nHari ini {today.Kwh:0.00} kWh, Rp {today.Cost:N0}";
        }
        if (_widget.Visible) _widget.Invalidate();
        if (Visible && WindowState != FormWindowState.Minimized) _dash.Tick();
    }

    public void Reveal()
    {
        Show();
        if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
        Activate();
        _dash.Tick();
    }

    void Quit()
    {
        _exiting = true;
        if (_updater.ReadyVersion != null) _updater.Launch(Program.DataDir, open: false, tray: false, out _); // dipakai saat aplikasi dibuka lagi
        _tray.Visible = false;
        Application.Exit();
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (e.CloseReason == CloseReason.UserClosing && !_exiting)
        {
            e.Cancel = true;
            if (!_engine.Settings.CloseToTray) { BeginInvoke(Quit); return; }
            Hide();
            if (_updater.ReadyVersion != null) { BeginInvoke(() => ApplyUpdate(tray: true)); return; }
            if (!_engine.Settings.TrayHintShown)
            {
                _engine.Settings.TrayHintShown = true;
                SaveSettings();
                _tray.ShowBalloonTip(5000, "Pantau Listrik tetap mencatat", "Aplikasi berjalan di dekat jam. Klik kanan ikonnya untuk keluar.", ToolTipIcon.Info);
            }
        }
        else _engine.SaveNow(); // Windows dimatikan
        base.OnFormClosing(e);
    }

    bool SaveSettings()
    {
        try { _engine.Settings.Save(_settingsPath); return true; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(this, "Setelan tidak bisa disimpan.\n\n" + e.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return false;
        }
    }

    void OpenSettings()
    {
        if (OwnedForms.Length > 0) return;
        using var f = new SettingsForm(_engine.Settings, ShowReport, Export, _updater.Check);
        f.Icon = Icon;
        if (f.ShowDialog(this) != DialogResult.OK) return;
        _engine.Settings = f.Result;
        SaveSettings();
        _dash.Tick();
    }

    void ShowReport()
    {
        try
        {
            var path = Path.Combine(Program.DataDir, "laporan-sensor.txt");
            Directory.CreateDirectory(Program.DataDir);
            File.WriteAllText(path, _engine.Report(), Encoding.UTF8);
            Process.Start(new ProcessStartInfo("notepad.exe", $"\"{path}\"") { UseShellExecute = true });
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or Win32Exception)
        {
            MessageBox.Show(this, "Laporan tidak bisa dibuat.\n\n" + e.Message, Text);
        }
    }

    void Export()
    {
        using var d = new SaveFileDialog { Filter = "CSV (*.csv)|*.csv", FileName = $"pemakaian-listrik-{DateTime.Now:yyyy-MM-dd}.csv" };
        if (d.ShowDialog(this) != DialogResult.OK) return;
        try { File.WriteAllText(d.FileName, _engine.Store.ExportCsv(CultureInfo.CurrentCulture), new UTF8Encoding(true)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { MessageBox.Show(this, "File tidak bisa disimpan.\n\n" + e.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning); }
    }

    void EnableSensor()
    {
        if (!HardwareSensors.IsPawnIoInstalled)
        {
            var r = MessageBox.Show(this,
                "Windows di PC ini tidak menyediakan data daya CPU, jadi angkanya masih estimasi dari beban CPU.\n\n" +
                "Untuk mengukurnya, pasang driver gratis PawnIO dari pawnio.eu, lalu tekan tombol ini lagi.\n\nBuka situsnya sekarang?",
                "Aktifkan sensor CPU", MessageBoxButtons.YesNo, MessageBoxIcon.Information);
            if (r == DialogResult.Yes) Open("https://pawnio.eu/");
            // Status pemasangan hanya dibaca saat aplikasi mulai.
            if (r == DialogResult.Yes) MessageBox.Show(this, "Setelah PawnIO terpasang, keluar dari Pantau Listrik lewat ikon di dekat jam, buka lagi, lalu tekan tombol yang sama.", "Aktifkan sensor CPU");
            return;
        }
        if (Environment.IsPrivilegedProcess)
        {
            MessageBox.Show(this, "PawnIO sudah terpasang dan aplikasi berjalan sebagai administrator, tetapi CPU ini tidak memberi data daya. Angka CPU tetap estimasi. Buka Setelan lalu Laporan sensor untuk rinciannya.", "Aktifkan sensor CPU");
            return;
        }
        if (MessageBox.Show(this, "Sensor CPU perlu izin administrator. Mulai ulang aplikasi sebagai administrator?", "Aktifkan sensor CPU", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
        try
        {
            Process.Start(new ProcessStartInfo(Program.ExePath, $"--restart --data \"{Program.DataDir}\"") { UseShellExecute = true, Verb = "runas" });
            Quit();
        }
        catch (Win32Exception) { } // izin ditolak, aplikasi tetap berjalan seperti semula
    }

    static void Open(string url)
    {
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); } catch (Win32Exception) { }
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        Theme.Current.ApplyTitleBar(Handle);
        var guid = new Guid("6fe69556-704a-47a0-8f24-c28d936fda47"); // GUID_CONSOLE_DISPLAY_STATE
        _powerNotify = RegisterPowerSettingNotification(Handle, ref guid, 0);
    }

    protected override void OnHandleDestroyed(EventArgs e)
    {
        if (_powerNotify != IntPtr.Zero) UnregisterPowerSettingNotification(_powerNotify);
        _powerNotify = IntPtr.Zero;
        base.OnHandleDestroyed(e);
    }

    protected override void WndProc(ref Message m)
    {
        const int WM_POWERBROADCAST = 0x218, PBT_POWERSETTINGCHANGE = 0x8013, WM_SETTINGCHANGE = 0x1A;
        if (m.Msg == WM_POWERBROADCAST && m.WParam == PBT_POWERSETTINGCHANGE && m.LParam != 0)
            HardwareSensors.DisplayOn = Marshal.ReadInt32(m.LParam, 20) != 0; // 0 mati, 1 menyala, 2 redup
        base.WndProc(ref m);
        if (m.Msg == WM_SETTINGCHANGE && _dash != null) { _dash.ApplyTheme(); Theme.Current.ApplyTitleBar(Handle); }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { _engine.Updated -= OnUpdated; _tray.Dispose(); _widget.Dispose(); }
        base.Dispose(disposing);
    }

    [DllImport("user32.dll", SetLastError = true)] static extern IntPtr RegisterPowerSettingNotification(IntPtr h, ref Guid g, int flags);
    [DllImport("user32.dll")] static extern bool UnregisterPowerSettingNotification(IntPtr h);
}
