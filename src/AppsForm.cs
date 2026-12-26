namespace PantauListrik;

/// <summary>Daftar lengkap pemakaian per aplikasi untuk satu periode.</summary>
public sealed class AppsForm : Form
{
    public AppsForm(Engine engine, Period period)
    {
        Text = "Pemakaian per aplikasi";
        Font = new Font("Segoe UI", 9.5f);
        AutoScaleDimensions = new SizeF(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(560, 460);
        MinimumSize = new Size(460, 320);
        MaximizeBox = MinimizeBox = ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;

        var list = new ListView { View = View.Details, FullRowSelect = true, Dock = DockStyle.Fill, BorderStyle = BorderStyle.None, HeaderStyle = ColumnHeaderStyle.Nonclickable };
        list.Columns.Add("Aplikasi", 250);
        list.Columns.Add("Biaya", 100, HorizontalAlignment.Right);
        list.Columns.Add("kWh", 90, HorizontalAlignment.Right);
        list.Columns.Add("Porsi", 80, HorizontalAlignment.Right);
        var pick = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 140, Location = new Point(12, 11), AccessibleName = "Periode" };
        pick.Items.AddRange(["Hari ini", "7 hari", "30 hari", "12 bulan"]);
        var top = new Panel { Dock = DockStyle.Top, Height = 48 };
        top.Controls.Add(pick);
        var note = new Label
        {
            Dock = DockStyle.Bottom, Height = 80, Padding = new Padding(12, 8, 12, 8),
            Text = "Perkiraan dari porsi CPU dan kartu grafis yang dipakai tiap aplikasi. Daya dasar adalah listrik yang tetap terpakai walau PC menganggur: monitor, motherboard, kipas, dan sejenisnya.",
        };
        Controls.Add(list); Controls.Add(top); Controls.Add(note);

        void Fill()
        {
            var (from, to) = PeriodRange.Of((Period)pick.SelectedIndex, DateTime.Today);
            var apps = engine.Apps.Top(from, to);
            var total = engine.Store.Sum(from, to);
            var rest = new Usage { Wh = Math.Max(0, total.Wh - apps.Sum(a => a.Use.Wh)), Cost = Math.Max(0, total.Cost - apps.Sum(a => a.Use.Cost)) };
            list.BeginUpdate();
            list.Items.Clear();
            foreach (var (name, u) in apps.Append(("Daya dasar PC", rest)))
                list.Items.Add(new ListViewItem([name, $"Rp {u.Cost:N0}", $"{u.Kwh:0.000}", total.Wh > 0 ? (u.Wh / total.Wh).ToString("0.0%") : "–"]));
            list.EndUpdate();
        }
        pick.SelectedIndexChanged += (_, _) => Fill();
        pick.SelectedIndex = (int)period;
    }
}
