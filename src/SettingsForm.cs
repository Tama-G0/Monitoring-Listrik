using System.Text.Json;
using Microsoft.Win32;

namespace PantauListrik;

public sealed class SettingsForm : Form
{
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run", RunName = "PantauListrik";
    public Settings Result { get; private set; }

    public SettingsForm(Settings current, Action report, Action export, Func<Task<string>> checkUpdate)
    {
        Result = current;
        Text = $"Setelan (versi {Updater.Current})";
        Font = new Font("Segoe UI", 9.5f);
        var theme = Theme.Current;
        HandleCreated += (_, _) => theme.ApplyTitleBar(Handle);
        AutoScaleDimensions = new SizeF(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        AutoSize = true; AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Padding = new Padding(20, 12, 20, 16);
        BackColor = theme.Page; ForeColor = theme.Ink;

        var grid = new TableLayoutPanel { ColumnCount = 2, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Dock = DockStyle.Fill };
        Controls.Add(grid);

        var tariff = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 230 };
        foreach (var t in Settings.Tariffs) tariff.Items.Add(t.Id == "custom" ? t.Name : $"{t.Name} (Rp {t.PerKwh:N2})");
        tariff.SelectedIndex = Math.Max(0, Array.FindIndex(Settings.Tariffs, t => t.Id == current.TariffId));
        var custom = Num(current.CustomTariff, 0, 100000, 2);
        custom.Enabled = Settings.Tariffs[tariff.SelectedIndex].Id == "custom";
        tariff.SelectedIndexChanged += (_, _) => custom.Enabled = Settings.Tariffs[tariff.SelectedIndex].Id == "custom";
        var tax = Num(current.TaxPercent, 0, 20, 1);
        var cpu = Num(current.CpuTdpWatts, 1, 500, 0);
        var gpu = Num(current.GpuTdpWatts, 1, 1000, 0);
        var other = Num(current.OtherWatts, 0, 500, 0);
        var psu = Num(current.PsuEfficiencyPercent, 50, 100, 0);
        var monitor = Num(current.MonitorWatts, 0, 1000, 0);
        var toTray = new CheckBox { Text = "Tetap mencatat saat jendela ditutup", Checked = current.CloseToTray, AutoSize = true };
        var auto = new CheckBox { Text = "Jalankan saat Windows menyala", Checked = AutoStart, AutoSize = true };

        var update = new CheckBox { Text = "Perbarui aplikasi otomatis dari GitHub", Checked = current.AutoUpdate, AutoSize = true };

        Head("Tarif listrik");
        Row("Golongan daya PLN", tariff);
        Row("Tarif sendiri (Rp per kWh)", custom);
        Row("Pajak penerangan jalan (%)", tax);
        Head("Perangkat");
        Row("TDP prosesor (watt), untuk estimasi", cpu);
        Row("TDP kartu grafis (watt), untuk estimasi", gpu);
        Row("Komponen lain (watt)", other);
        Row("Efisiensi PSU atau adaptor (%)", psu);
        Row("Monitor (watt), 0 bila tidak dihitung", monitor);
        Head("Aplikasi");
        Wide(toTray); Wide(auto); Wide(update);

        Head("Data dan pembaruan");
        var tools = new FlowLayoutPanel { AutoSize = true, Margin = new Padding(0) };
        var csv = PillButton.ForDialog("Ekspor CSV", theme); csv.Click += (_, _) => export();
        var rep = PillButton.ForDialog("Laporan sensor", theme); rep.Click += (_, _) => report();
        var check = PillButton.ForDialog("Periksa pembaruan", theme);
        check.Click += async (_, _) =>
        {
            check.Enabled = false; check.Text = "Memeriksa…";
            string result;
            try { result = await checkUpdate(); } catch (OperationCanceledException) { return; }
            if (IsDisposed) return;
            check.Enabled = true; check.Text = "Periksa pembaruan";
            MessageBox.Show(this, result, "Pembaruan");
        };
        tools.Controls.AddRange([csv, rep, check]);
        Wide(tools);

        var buttons = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.RightToLeft, Dock = DockStyle.Fill, Margin = new Padding(0, 16, 0, 0) };
        var cancel = PillButton.ForDialog("Batal", theme); cancel.DialogResult = DialogResult.Cancel;
        var ok = PillButton.ForDialog("Simpan", theme, main: true);
        buttons.Controls.AddRange([cancel, ok]);
        Wide(buttons);
        AcceptButton = ok; CancelButton = cancel;

        ok.Click += (_, _) =>
        {
            var s = JsonSerializer.Deserialize<Settings>(JsonSerializer.Serialize(current))!;
            s.TariffId = Settings.Tariffs[tariff.SelectedIndex].Id;
            s.CustomTariff = (double)custom.Value; s.TaxPercent = (double)tax.Value;
            s.CpuTdpWatts = (double)cpu.Value; s.GpuTdpWatts = (double)gpu.Value; s.OtherWatts = (double)other.Value;
            s.PsuEfficiencyPercent = (double)psu.Value; s.MonitorWatts = (double)monitor.Value;
            s.CloseToTray = toTray.Checked; s.AutoUpdate = update.Checked;
            Result = s;
            if (auto.Checked != AutoStart) AutoStart = auto.Checked;
            DialogResult = DialogResult.OK;
        };

        void Head(string t) => Wide(new Label { Text = t, AutoSize = true, Font = new Font(Font, FontStyle.Bold), Margin = new Padding(3, 12, 3, 4) });
        void Wide(Control c) { grid.Controls.Add(c); grid.SetColumnSpan(c, 2); }
        void Row(string label, Control c)
        {
            grid.Controls.Add(new Label { Text = label, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(3, 3, 24, 3) });
            c.AccessibleName = label;
            grid.Controls.Add(c);
        }
    }


    static NumericUpDown Num(double v, int min, int max, int dec) => new()
    { Minimum = min, Maximum = max, DecimalPlaces = dec, Width = 110, ThousandsSeparator = true, Value = Math.Clamp((decimal)v, min, max) };

    static bool AutoStart
    {
        get { using var k = Registry.CurrentUser.OpenSubKey(RunKey); return k?.GetValue(RunName) != null; }
        set
        {
            using var k = Registry.CurrentUser.CreateSubKey(RunKey);
            if (value) k.SetValue(RunName, $"\"{Program.ExePath}\" --tray"); else k.DeleteValue(RunName, false);
        }
    }
}
