using System.Drawing.Drawing2D;
using System.Drawing.Text;

namespace PantauListrik;

public enum Period { Today, Week, Month, Year }

/// <summary>Seluruh isi jendela utama digambar di sini; tombol tetap kontrol asli supaya bisa dipakai lewat keyboard.</summary>
public sealed class Dashboard : Panel
{
    readonly Engine _engine;
    readonly bool _demo;
    readonly Button[] _periods;
    readonly Button _settings, _export, _sensor;
    readonly Dictionary<(float, FontStyle), Font> _fonts = [];
    Theme _t = Theme.Current;
    Period _period = Period.Today;
    Point? _mouse;
    RectangleF _hero, _tiles, _live, _parts, _hist;

    public event Action? SettingsClicked, ExportClicked, SensorClicked;

    public Dashboard(Engine engine, bool demo)
    {
        _engine = engine; _demo = demo;
        DoubleBuffered = true; ResizeRedraw = true; Dock = DockStyle.Fill;
        _settings = Btn("Setelan", () => SettingsClicked?.Invoke());
        _export = Btn("Ekspor CSV", () => ExportClicked?.Invoke());
        _sensor = Btn("Aktifkan sensor CPU", () => SensorClicked?.Invoke());
        _sensor.Visible = false;
        _periods = [PeriodBtn("Hari ini", Period.Today), PeriodBtn("7 hari", Period.Week), PeriodBtn("30 hari", Period.Month), PeriodBtn("12 bulan", Period.Year)];
        ApplyTheme();
    }

    Button Btn(string text, Action click)
    {
        var b = new Button { Text = text, FlatStyle = FlatStyle.Flat, UseVisualStyleBackColor = false, Cursor = Cursors.Hand };
        b.Click += (_, _) => click();
        Controls.Add(b);
        return b;
    }

    Button PeriodBtn(string text, Period p)
    {
        return Btn(text, () => { _period = p; ApplyTheme(); Invalidate(); });
    }

    public void ApplyTheme()
    {
        _t = Theme.Current;
        BackColor = _t.Page;
        for (int i = 0; i < _periods.Length; i++) Style(_periods[i], i == (int)_period);
        Style(_settings, false); Style(_export, false); Style(_sensor, true);
        Invalidate();
    }

    void Style(Button b, bool on)
    {
        b.BackColor = on ? (_t.Dark ? Color.FromArgb(0x1b, 0x64, 0xbe) : Color.FromArgb(0x23, 0x70, 0xcd)) : _t.Surface;
        b.ForeColor = on ? Color.White : _t.Ink;
        b.FlatAppearance.BorderColor = on ? b.BackColor : _t.Axis;
    }

    float S => DeviceDpi / 96f;
    Font F(float px, FontStyle st = FontStyle.Regular)
    {
        var key = (px * S, st);
        if (!_fonts.TryGetValue(key, out var f)) _fonts[key] = f = new Font("Segoe UI", px * S, st, GraphicsUnit.Pixel);
        return f;
    }

    protected override void OnLayout(LayoutEventArgs e)
    {
        base.OnLayout(e);
        if (_periods == null || _periods.Length == 0) return;
        float s = S, m = 20 * s, g = 14 * s, w = ClientSize.Width - 2 * m;
        float top = 64 * s;
        float leftW = (w - g) * 0.40f, rightW = w - g - leftW;
        float avail = ClientSize.Height - top - m - 2 * g;
        float row1 = 178 * s, rest = avail - row1;
        float row2 = rest * 0.5f, row3 = rest - row2;
        _hero = new(m, top, leftW, row1);
        _tiles = new(m + leftW + g, top, rightW, row1);
        _parts = new(m, top + row1 + g, leftW, row2);
        _live = new(m + leftW + g, _parts.Y, rightW, row2);
        _hist = new(m, _parts.Bottom + g, w, row3);

        void Place(Button b, float right, float y, float width) { b.Font = F(13); b.SetBounds((int)(right - width * s), (int)y, (int)(width * s), (int)(30 * s)); }
        Place(_settings, ClientSize.Width - m, 18 * s, 84);
        Place(_export, _settings.Left - 8 * s, 18 * s, 104);
        Place(_sensor, _hero.Right - 16 * s, _hero.Bottom - 42 * s, 160);
        float r = _hist.Right - 14 * s;
        for (int i = _periods.Length - 1; i >= 0; i--) { Place(_periods[i], r, _hist.Y + 10 * s, 76); r = _periods[i].Left - 6 * s; }
        Invalidate();
    }

    public void Tick()
    {
        var last = _engine.Recent().LastOrDefault();
        bool offer = last is { CpuMeasured: false } && !_demo;
        if (_sensor.Visible != offer) _sensor.Visible = offer;
        Invalidate();
    }

    protected override void OnMouseMove(MouseEventArgs e) { base.OnMouseMove(e); _mouse = e.Location; Invalidate(); }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); _mouse = null; Invalidate(); }

    static string Rp(double v) => v is > 0 and < 100 ? $"Rp {v:0.0}" : $"Rp {v:N0}";
    static string Kwh(double v) => v < 10 ? $"{v:0.000} kWh" : v < 100 ? $"{v:0.00} kWh" : $"{v:N0} kWh";
    static string Watt(double v) => v < 10 ? $"{v:0.0} W" : $"{v:N0} W";

    new void Text(Graphics g, string t, Font f, Color c, float x, float y, StringAlignment a = StringAlignment.Near, float width = 0)
    {
        using var b = new SolidBrush(c);
        using var sf = new StringFormat(StringFormat.GenericTypographic) { Alignment = a, FormatFlags = StringFormatFlags.NoWrap, Trimming = StringTrimming.EllipsisCharacter };
        if (width > 0) g.DrawString(t, f, b, new RectangleF(x, y, width, f.Height * 1.3f), sf);
        else g.DrawString(t, f, b, x, y, sf);
    }
    static new float Width(Graphics g, string t, Font f) => g.MeasureString(t, f, 10000, StringFormat.GenericTypographic).Width;

    void Card(Graphics g, RectangleF r)
    {
        using var p = Draw.Rounded(r, 10 * S);
        using var b = new SolidBrush(_t.Surface);
        using var pen = new Pen(_t.Border, 1);
        g.FillPath(b, p); g.DrawPath(pen, p);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
        float s = S;
        var recent = _engine.Recent();
        var now = recent.LastOrDefault();
        Text(g, "Pantau Listrik" + (_demo ? " (data contoh)" : ""), F(20, FontStyle.Bold), _t.Ink, 20 * s, 18 * s);
        PaintHero(g, now);
        PaintTiles(g);
        PaintParts(g, now);
        var live = PaintLive(g, recent);
        var hist = PaintHistory(g);
        if ((live ?? hist) is Tip tip) PaintTip(g, tip);
    }

    void PaintHero(Graphics g, Snapshot? now)
    {
        float s = S, x = _hero.X + 18 * s, w = _hero.Width - 36 * s;
        Card(g, _hero);
        Text(g, "Daya saat ini", F(13), _t.Muted, x, _hero.Y + 14 * s);
        if (now == null) { Text(g, "Membuka sensor…", F(22, FontStyle.Bold), _t.Ink, x, _hero.Y + 48 * s); return; }
        var big = F(58, FontStyle.Bold);
        string v = now.TotalWatts.ToString("N0");
        Text(g, v, big, _t.Ink, x, _hero.Y + 32 * s);
        Text(g, "watt", F(18), _t.Muted, x + Width(g, v, big) + 8 * s, _hero.Y + 72 * s);
        double price = _engine.Settings.PricePerKwh;
        Text(g, $"Setara {Rp(now.TotalWatts / 1000 * price)} per jam", F(13), _t.Ink, x, _hero.Y + 112 * s, width: w);
        string note = _engine.SaveError is string err ? "Riwayat gagal disimpan: " + err
            : now.OnBattery ? "Diukur dari baterai"
            : now.CpuMeasured ? "CPU diukur sensor" : "CPU masih estimasi";
        Text(g, note, F(12), _t.Muted, x, _hero.Bottom - 34 * s, width: _sensor.Visible ? w - 165 * s : w);
    }

    void PaintTiles(Graphics g)
    {
        float s = S, gap = 14 * s, w = (_tiles.Width - gap) / 2, h = (_tiles.Height - gap) / 2;
        var t = DateTime.Now;
        var today = _engine.Store.Sum(t.Date, t.Date.AddDays(1));
        var month = _engine.Store.Sum(new DateTime(t.Year, t.Month, 1), new DateTime(t.Year, t.Month, 1).AddMonths(1));
        var proj = _engine.Store.ProjectMonth(t);
        var on = TimeSpan.FromSeconds(today.Seconds);
        (string, string, string)[] tiles =
        [
            ("Hari ini", Rp(today.Cost), Kwh(today.Kwh)),
            ("Bulan ini", Rp(month.Cost), Kwh(month.Kwh)),
            ("Perkiraan sebulan", proj is Usage p ? Rp(p.Cost) : "Belum ada", proj is Usage q ? Kwh(q.Kwh) : "Perlu satu hari penuh data"),
            ("Waktu terpantau hari ini", $"{(int)on.TotalHours} jam {on.Minutes} mnt", today.Seconds > 0 ? $"Rata-rata {Watt(today.Wh / (today.Seconds / 3600))}" : "Baru dimulai"),
        ];
        for (int i = 0; i < 4; i++)
        {
            var r = new RectangleF(_tiles.X + i % 2 * (w + gap), _tiles.Y + i / 2 * (h + gap), w, h);
            Card(g, r);
            float x = r.X + 14 * s, tw = w - 28 * s;
            Text(g, tiles[i].Item1, F(12), _t.Muted, x, r.Y + 8 * s, width: tw);
            Text(g, tiles[i].Item2, F(21, FontStyle.Bold), _t.Ink, x, r.Y + 24 * s, width: tw);
            Text(g, tiles[i].Item3, F(12), _t.Muted, x, r.Y + 54 * s, width: tw);
        }
    }

    void PaintParts(Graphics g, Snapshot? now)
    {
        float s = S, x = _parts.X + 18 * s, w = _parts.Width - 36 * s;
        Card(g, _parts);
        Text(g, "Rincian daya", F(14, FontStyle.Bold), _t.Ink, x, _parts.Y + 12 * s);
        if (now == null) return;
        float y = _parts.Y + 40 * s, rowH = (_parts.Bottom - 8 * s - y) / now.Parts.Count;
        double max = Math.Max(1, now.Parts.Max(p => p.Watts));
        foreach (var p in now.Parts)
        {
            string src = p.Source switch { Source.Sensor => "sensor", Source.Estimate => "estimasi", _ => "dari setelan" };
            string val = Watt(p.Watts);
            Text(g, p.Name, F(13), _t.Ink, x, y);
            Text(g, src, F(11.5f), _t.Muted, x + Width(g, p.Name, F(13)) + 8 * s, y + 1.5f * s);
            Text(g, val, F(13, FontStyle.Bold), _t.Ink, x + w - 90 * s, y, StringAlignment.Far, 90 * s);
            float bh = 6 * s, by = y + 20 * s;
            using (var tp = Draw.Rounded(new(x, by, w, bh), 3 * s)) using (var tb = new SolidBrush(_t.Track)) g.FillPath(tb, tp);
            float bw = (float)(p.Watts / max) * w;
            if (bw > 1) using (var bp = Draw.Rounded(new(x, by, bw, bh), 3 * s)) using (var bb = new SolidBrush(_t.Series)) g.FillPath(bb, bp);
            y += rowH;
        }
    }

    sealed record Tip(PointF At, string Head, string[] Lines);

    void Grid(Graphics g, RectangleF plot, double max, double step)
    {
        using var pen = new Pen(_t.Grid, 1); using var axis = new Pen(_t.Axis, 1);
        string fmt = step >= 1 ? "N0" : step >= 0.1 ? "0.0" : step >= 0.01 ? "0.00" : step >= 0.001 ? "0.000" : "0.0000";
        if (step is 2.5 or 0.25 or 0.025) fmt = step == 2.5 ? "0.0" : step == 0.25 ? "0.00" : "0.000";
        for (double v = 0; v <= max + step / 2; v += step)
        {
            float y = plot.Bottom - (float)(v / max) * plot.Height;
            g.DrawLine(v == 0 ? axis : pen, plot.X, y, plot.Right, y);
            Text(g, v.ToString(fmt), F(11), _t.Muted, plot.X - 58 * S, y - 7 * S, StringAlignment.Far, 50 * S);
        }
    }

    Tip? PaintLive(Graphics g, Snapshot[] data)
    {
        float s = S;
        Card(g, _live);
        Text(g, "Daya 10 menit terakhir (watt)", F(14, FontStyle.Bold), _t.Ink, _live.X + 18 * s, _live.Y + 12 * s);
        var plot = RectangleF.FromLTRB(_live.X + 64 * s, _live.Y + 48 * s, _live.Right - 20 * s, _live.Bottom - 30 * s);
        var (max, step) = Draw.Axis(Math.Max(20, data.Length == 0 ? 0 : data.Max(d => d.TotalWatts) * 1.05));
        Grid(g, plot, max, step);
        const double span = 600;
        foreach (int min in new[] { 10, 5, 0 })
        {
            float x = plot.Right - (float)(min * 60 / span) * plot.Width;
            var a = min == 10 ? StringAlignment.Near : min == 0 ? StringAlignment.Far : StringAlignment.Center;
            Text(g, min == 0 ? "sekarang" : $"{min} menit lalu", F(11), _t.Muted, a == StringAlignment.Near ? x : a == StringAlignment.Far ? x - 100 * s : x - 50 * s, plot.Bottom + 6 * s, a, 100 * s);
        }
        if (data.Length == 0) return null;
        var end = data[^1].Time;
        var vis = data.Where(d => (end - d.Time).TotalSeconds is >= 0 and <= span).ToArray();
        var pts = vis.Select(d => new PointF(plot.Right - (float)((end - d.Time).TotalSeconds / span) * plot.Width, plot.Bottom - (float)(d.TotalWatts / max) * plot.Height)).ToArray();
        using var pen = new Pen(_t.Series, 2 * s) { LineJoin = LineJoin.Round, StartCap = LineCap.Round, EndCap = LineCap.Round };
        // Jeda panjang (PC tidur) memutus garis.
        for (int i = 0, from = 0; i < pts.Length; i++)
        {
            if (i + 1 < pts.Length && (vis[i + 1].Time - vis[i].Time).TotalSeconds <= EnergyStore.MaxGapSeconds) continue;
            var seg = pts[from..(i + 1)];
            if (seg.Length > 1)
            {
                using var wash = new SolidBrush(Color.FromArgb(26, _t.Series));
                g.FillPolygon(wash, [new(seg[0].X, plot.Bottom), .. seg, new(seg[^1].X, plot.Bottom)]);
                g.DrawLines(pen, seg);
            }
            from = i + 1;
        }
        Dot(g, pts[^1]);
        if (_mouse is not Point m || !_live.Contains(m)) return null;
        int n = Enumerable.Range(0, pts.Length).MinBy(i => Math.Abs(pts[i].X - m.X));
        using (var ax = new Pen(_t.Axis, 1)) g.DrawLine(ax, pts[n].X, plot.Y, pts[n].X, plot.Bottom);
        Dot(g, pts[n]);
        return new Tip(pts[n], vis[n].Time.ToString("HH.mm.ss"), [Watt(vis[n].TotalWatts), .. vis[n].Parts.Select(p => $"{p.Name}: {Watt(p.Watts)}")]);
    }

    void Dot(Graphics g, PointF p)
    {
        float r = 4 * S, o = r + 2 * S;
        using var ring = new SolidBrush(_t.Surface); using var fill = new SolidBrush(_t.Series);
        g.FillEllipse(ring, p.X - o, p.Y - o, 2 * o, 2 * o);
        g.FillEllipse(fill, p.X - r, p.Y - r, 2 * r, 2 * r);
    }

    List<(string Label, string Full, Usage U)> Buckets()
    {
        var today = DateTime.Today;
        var store = _engine.Store;
        var list = new List<(string, string, Usage)>();
        switch (_period)
        {
            case Period.Today:
                for (int h = 0; h < 24; h++)
                {
                    var a = today.AddHours(h);
                    list.Add(($"{h:00}", $"Pukul {h:00}.00–{h:00}.59", store.Sum(a, a.AddHours(1))));
                }
                break;
            case Period.Week or Period.Month:
                int n = _period == Period.Week ? 7 : 30;
                for (int i = n - 1; i >= 0; i--)
                {
                    var d = today.AddDays(-i);
                    list.Add((_period == Period.Week ? d.ToString("ddd d/M") : d.ToString("d/M"), d.ToString("dddd, d MMMM"), store.Sum(d, d.AddDays(1))));
                }
                break;
            default:
                for (int i = 11; i >= 0; i--)
                {
                    var d = new DateTime(today.Year, today.Month, 1).AddMonths(-i);
                    list.Add((d.ToString("MMM yy"), d.ToString("MMMM yyyy"), store.Sum(d, d.AddMonths(1))));
                }
                break;
        }
        return list;
    }

    Tip? PaintHistory(Graphics g)
    {
        float s = S;
        Card(g, _hist);
        var data = Buckets();
        var total = new Usage();
        foreach (var d in data) total.Add(d.U);
        Text(g, "Riwayat pemakaian (kWh)", F(14, FontStyle.Bold), _t.Ink, _hist.X + 18 * s, _hist.Y + 12 * s);
        Text(g, $"Total {Kwh(total.Kwh)}, {Rp(total.Cost)}", F(12), _t.Muted, _hist.X + 18 * s, _hist.Y + 32 * s);
        var plot = RectangleF.FromLTRB(_hist.X + 64 * s, _hist.Y + 64 * s, _hist.Right - 20 * s, _hist.Bottom - 28 * s);
        var (max, step) = Draw.Axis(Math.Max(0.004, data.Max(d => d.U.Kwh)));
        Grid(g, plot, max, step);
        float band = plot.Width / data.Count, bw = Math.Min(24 * s, band - 2 * s);
        float widest = data.Max(d => Width(g, d.Label, F(11))) + 8 * s;
        int every = Math.Max(1, (int)Math.Ceiling(widest / band));
        Tip? tip = null;
        for (int i = 0; i < data.Count; i++)
        {
            float cx = plot.X + band * (i + 0.5f), h = (float)(data[i].U.Kwh / max) * plot.Height;
            bool hot = _mouse is Point m && m.Y >= plot.Y && m.Y <= plot.Bottom && m.X >= cx - band / 2 && m.X < cx + band / 2;
            if (hot) using (var hb = new SolidBrush(_t.Track)) g.FillRectangle(hb, cx - band / 2, plot.Y, band, plot.Height);
            if (h > 0.5f)
                using (var p = Draw.Rounded(new(cx - bw / 2, plot.Bottom - h, bw, h), Math.Min(4 * s, h / 2), bottom: false))
                using (var b = new SolidBrush(_t.Series)) g.FillPath(b, p);
            // Dihitung dari kanan supaya periode terbaru selalu berlabel.
            if ((data.Count - 1 - i) % every == 0) Text(g, data[i].Label, F(11), _t.Muted, cx - widest / 2 - 10 * s, plot.Bottom + 6 * s, StringAlignment.Center, widest + 20 * s);
            if (hot) tip = new Tip(new(cx, plot.Bottom - h), data[i].Full, [Kwh(data[i].U.Kwh), Rp(data[i].U.Cost), $"Menyala {data[i].U.Seconds / 3600:0.0} jam"]);
        }
        return tip;
    }

    void PaintTip(Graphics g, Tip t)
    {
        float s = S, pad = 10 * s, lh = 18 * s;
        float w = Math.Max(Width(g, t.Head, F(12)), t.Lines.Max(l => Width(g, l, F(12, FontStyle.Bold)))) + 2 * pad + 4 * s;
        float h = lh * (t.Lines.Length + 1) + 2 * pad - 4 * s;
        float x = t.At.X + 14 * s, y = t.At.Y - h / 2;
        if (x + w > ClientSize.Width - 8 * s) x = t.At.X - 14 * s - w;
        y = Math.Clamp(y, 8 * s, Math.Max(8 * s, ClientSize.Height - h - 8 * s));
        using var p = Draw.Rounded(new(x, y, w, h), 6 * s);
        using var b = new SolidBrush(_t.Surface); using var pen = new Pen(_t.Axis, 1);
        g.FillPath(b, p); g.DrawPath(pen, p);
        Text(g, t.Head, F(12), _t.Muted, x + pad, y + pad - 2 * s);
        for (int i = 0; i < t.Lines.Length; i++)
            Text(g, t.Lines[i], F(12, i == 0 ? FontStyle.Bold : FontStyle.Regular), _t.Ink, x + pad, y + pad - 2 * s + lh * (i + 1));
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) foreach (var f in _fonts.Values) f.Dispose();
        base.Dispose(disposing);
    }
}
