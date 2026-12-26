using System.Drawing.Drawing2D;
using System.Drawing.Text;

namespace PantauListrik;

/// <summary>Seluruh isi jendela utama digambar di sini; tombol tetap kontrol asli supaya bisa dipakai lewat keyboard.</summary>
public sealed class Dashboard : Panel
{
    readonly Engine _engine;
    readonly bool _demo;
    readonly PillButton[] _periods;
    readonly PillButton _settings, _sensor, _widget, _update, _byPart, _byApp, _allApps;
    bool _apps;
    readonly System.Windows.Forms.Timer _anim = new() { Interval = 40 };
    readonly Dictionary<(float, FontStyle), Font> _fonts = [];
    readonly ToolTip _tips = new();
    Theme _t = Theme.Current;
    Period _period = Period.Today;
    Point? _mouse;
    RectangleF _hero, _gauge, _tiles, _live, _parts, _hist, _segment, _segment2;
    double _shown, _from, _target, _scale = 200;
    long _animStart;

    public event Action? SettingsClicked, SensorClicked, WidgetClicked, UpdateClicked;
    public event Action<Period>? AppsClicked;

    public Dashboard(Engine engine, bool demo)
    {
        _engine = engine; _demo = demo;
        DoubleBuffered = true; ResizeRedraw = true; Dock = DockStyle.Fill;
        _settings = Btn("Setelan", () => SettingsClicked?.Invoke());
        _settings.Symbol = Draw.Gear;
        _tips.SetToolTip(_settings, "Setelan");
        _sensor = Btn("Aktifkan sensor CPU", () => SensorClicked?.Invoke());
        _sensor.Visible = false;
        _widget = Btn("Watt di taskbar", () => WidgetClicked?.Invoke());
        _widget.Symbol = Draw.Pip;
        _tips.SetToolTip(_widget, "Tampilkan atau sembunyikan watt di taskbar");
        _update = Btn("Pasang versi baru", () => UpdateClicked?.Invoke());
        _update.Visible = false;
        _byPart = Btn("Komponen", () => { _apps = false; ApplyTheme(); });
        _byApp = Btn("Aplikasi", () => { _apps = true; ApplyTheme(); });
        _allApps = Btn("Lihat semua", () => AppsClicked?.Invoke(_period));
        _periods = [PeriodBtn("Hari ini", Period.Today), PeriodBtn("7 hari", Period.Week), PeriodBtn("30 hari", Period.Month), PeriodBtn("12 bulan", Period.Year)];
        _anim.Tick += (_, _) => Animate();
        ApplyTheme();
    }

    PillButton Btn(string text, Action click)
    {
        var b = new PillButton { Text = text, Cursor = Cursors.Hand };
        b.Click += (_, _) => click();
        Controls.Add(b);
        return b;
    }

    PillButton PeriodBtn(string text, Period p) => Btn(text, () => { _period = p; ApplyTheme(); });

    public void ApplyTheme()
    {
        _t = Theme.Current;
        BackColor = _t.Page;
        for (int i = 0; i < _periods.Length; i++)
        {
            bool on = i == (int)_period;
            _periods[i].Colors(_t.Page, on ? _t.Series : _t.Page, on ? (_t.Dark ? Color.FromArgb(4, 24, 28) : Color.White) : _t.Muted, null);
        }
        foreach (var (b, on) in new[] { (_byPart, !_apps), (_byApp, _apps) })
            b.Colors(_t.Page, on ? _t.Series : _t.Page, on ? (_t.Dark ? Color.FromArgb(4, 24, 28) : Color.White) : _t.Muted, null);
        _allApps.Colors(_t.Surface, _t.Surface, _t.Ink, _t.Border);
        _allApps.Visible = _apps;
        _update.Colors(_t.Page, Theme.Amber, Theme.OnAmber, null);
        foreach (var b in new[] { _settings, _widget }) b.Colors(_t.Page, _t.Surface, _t.Ink, _t.Border);
        _sensor.Colors(_t.Hero, _t.Hero, Theme.Amber, Theme.Amber);
        Invalidate();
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
        float s = S, m = 18 * s, g = 14 * s, w = ClientSize.Width - 2 * m;
        float top = 62 * s, tileH = 84 * s;
        float free = ClientSize.Height - top - tileH - 2 * g - m;
        float heroH = Math.Clamp(free * 0.46f, 190 * s, 300 * s);
        _hero = new(m, top, w, heroH);
        float gaugeW = Math.Min(heroH * 1.35f, w * 0.36f);
        _gauge = new(m + 10 * s, top, gaugeW, heroH);
        _live = RectangleF.FromLTRB(_gauge.Right + 6 * s, top, _hero.Right, _hero.Bottom);
        _tiles = new(m, _hero.Bottom + g, w, tileH);
        float y = _tiles.Bottom + g, h = ClientSize.Height - m - y, leftW = (w - g) * 0.42f;
        _parts = new(m, y, leftW, h);
        _hist = new(m + leftW + g, y, w - g - leftW, h);

        void Place(PillButton b, float right, float y, float width, float height = 32) { b.Font = F(13); b.SetBounds((int)(right - width * s), (int)y, (int)(width * s), (int)(height * s)); }
        Place(_settings, ClientSize.Width - m, 16 * s, 36);
        Place(_widget, _settings.Left - 8 * s, 16 * s, 36);
        Place(_update, _widget.Left - 8 * s, 16 * s, 160);
        Place(_byApp, _parts.Right - 17 * s, _parts.Y + 15 * s, 76, 26);
        Place(_byPart, _byApp.Left - 1 * s, _parts.Y + 15 * s, 86, 26);
        _segment2 = RectangleF.FromLTRB(_byPart.Left - 3 * s, _parts.Y + 12 * s, _parts.Right - 14 * s, _parts.Y + 44 * s);
        Place(_allApps, _parts.Right - 16 * s, _parts.Bottom - 38 * s, 104, 28);
        Place(_sensor, _hero.Right - 18 * s, _hero.Y + 14 * s, 166, 30);
        float r = _hist.Right - 17 * s;
        for (int i = _periods.Length - 1; i >= 0; i--) { Place(_periods[i], r, _hist.Y + 15 * s, 70, 26); r = _periods[i].Left - 1 * s; }
        _segment = RectangleF.FromLTRB(r - 2 * s, _hist.Y + 12 * s, _hist.Right - 14 * s, _hist.Y + 44 * s);
        Invalidate();
    }

    public void OfferUpdate(string? version)
    {
        _update.Text = $"Pasang versi {version}";
        _update.Visible = version != null;
    }

    public void Tick()
    {
        var last = _engine.Recent().LastOrDefault();
        bool offer = last is { CpuMeasured: false } && !_demo;
        if (_sensor.Visible != offer) _sensor.Visible = offer;
        if (last != null && last.TotalWatts != _target)
        {
            _from = _shown; _target = last.TotalWatts; _animStart = Environment.TickCount64;
            double peak = _engine.Recent().Max(r => r.TotalWatts);
            _scale = new double[] { 100, 200, 300, 400, 600, 800, 1000, 1500, 2000 }.FirstOrDefault(v => v >= peak * 1.1, 4000);
            // Perubahan kecil langsung ditampilkan karena geraknya tidak terlihat.
            if (SystemInformation.UIEffectsEnabled && Math.Abs(_target - _from) > _scale * 0.03) _anim.Start();
            else { _anim.Stop(); _shown = _target; }
        }
        Invalidate();
    }

    // Hanya area meteran yang digambar ulang selama jarum bergerak supaya aplikasi tetap hemat daya.
    void Animate()
    {
        double t = Math.Min(1, (Environment.TickCount64 - _animStart) / 450.0);
        _shown = _from + (_target - _from) * (1 - Math.Pow(1 - t, 3));
        if (t >= 1) _anim.Stop();
        Invalidate(Rectangle.Round(_gauge));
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

    void Card(Graphics g, RectangleF r) => Fill(g, r, _t.Surface, _t.Border);

    void Fill(Graphics g, RectangleF r, Color c, Color? border = null, float radius = 12)
    {
        using var p = Draw.Rounded(r, radius * S);
        using var b = new SolidBrush(c);
        g.FillPath(b, p);
        if (border is Color bc) using (var pen = new Pen(bc, 1)) g.DrawPath(pen, p);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        float s = S;
        var recent = _engine.Recent();
        var now = recent.LastOrDefault();
        Fill(g, _hero, _t.Hero, null, 16);
        PaintGauge(g, now);
        if (RectangleF.Inflate(_gauge, 2, 2).Contains(e.ClipRectangle)) return;

        Draw.Bolt(g, new(18 * s, 17 * s, 30 * s, 30 * s));
        Text(g, "Pantau Listrik" + (_demo ? " (data contoh)" : ""), F(20, FontStyle.Bold), _t.Ink, 58 * s, 19 * s);
        PaintTiles(g);
        PaintParts(g, now);
        var live = PaintLive(g, recent);
        var hist = PaintHistory(g);
        if ((live ?? hist) is Tip tip) PaintTip(g, tip);
    }

    void PaintGauge(Graphics g, Snapshot? now)
    {
        float s = S, note = 30 * s;
        float r = Math.Min((_gauge.Width - 24 * s) / 2, (_gauge.Height - note - 20 * s) / 1.42f);
        float cx = _gauge.X + _gauge.Width / 2, cy = _gauge.Y + 16 * s + r;
        const float start = 155, sweep = 230;
        PointF At(float deg, float rad) => new(cx + rad * MathF.Cos(deg * MathF.PI / 180), cy + rad * MathF.Sin(deg * MathF.PI / 180));

        float band = 11 * s, ar = r - band / 2;
        var box = new RectangleF(cx - ar, cy - ar, 2 * ar, 2 * ar);
        using (var track = new Pen(Theme.HeroLine, band)) g.DrawArc(track, box, start, sweep);
        float part = (float)Math.Clamp(_shown / _scale, 0, 1);
        if (part > 0.004f) using (var fill = new Pen(Theme.Amber, band)) g.DrawArc(fill, box, start, sweep * part);

        const int ticks = 20;
        for (int i = 0; i <= ticks; i++)
        {
            bool major = i % 5 == 0;
            float deg = start + sweep * i / ticks, outer = r - band - 5 * s;
            using var tp = new Pen(major ? Theme.HeroMuted : Theme.HeroLine, major ? 2 * s : 1.5f * s);
            g.DrawLine(tp, At(deg, outer), At(deg, outer - (major ? 9 : 6) * s));
            if (!major) continue;
            var lp = At(deg, outer - 21 * s);
            Text(g, (_scale * i / ticks).ToString("N0"), F(10.5f), Theme.HeroMuted, lp.X - 25 * s, lp.Y - 7 * s, StringAlignment.Center, 50 * s);
        }
        // Jarum pendek di tepi busur, supaya angka di tengah tetap terbaca.
        float nd = start + sweep * part;
        using (var needle = new Pen(Theme.HeroInk, 3 * s) { StartCap = LineCap.Round, EndCap = LineCap.Round })
            g.DrawLine(needle, At(nd, r + 2 * s), At(nd, r - band - 9 * s));

        if (now == null) { Text(g, "Membuka sensor…", F(14), Theme.HeroMuted, _gauge.X, cy - 8 * s, StringAlignment.Center, _gauge.Width); return; }
        var big = F(r / s * 0.42f, FontStyle.Bold);
        Text(g, _shown.ToString("N0"), big, Theme.HeroInk, _gauge.X, cy - big.Height * 0.62f, StringAlignment.Center, _gauge.Width);
        Text(g, "watt", F(14), Theme.HeroMuted, _gauge.X, cy + big.Height * 0.27f, StringAlignment.Center, _gauge.Width);
        Text(g, $"{Rp(now.TotalWatts / 1000 * _engine.Settings.PricePerKwh)} per jam", F(14, FontStyle.Bold), Theme.Amber, _gauge.X, _gauge.Bottom - 33 * s, StringAlignment.Center, _gauge.Width);
    }

    void PaintTiles(Graphics g)
    {
        float s = S, gap = 14 * s, w = (_tiles.Width - 3 * gap) / 4;
        var t = DateTime.Now;
        var today = _engine.Store.Sum(t.Date, t.Date.AddDays(1));
        var month = _engine.Store.Sum(new DateTime(t.Year, t.Month, 1), new DateTime(t.Year, t.Month, 1).AddMonths(1));
        var proj = _engine.Store.ProjectMonth(t);
        var on = TimeSpan.FromSeconds(today.Seconds);
        (string, string, string)[] tiles =
        [
            ("Biaya hari ini", Rp(today.Cost), Kwh(today.Kwh)),
            ("Biaya bulan ini", Rp(month.Cost), Kwh(month.Kwh)),
            ("Perkiraan sebulan", proj is Usage p ? Rp(p.Cost) : "Belum ada", proj is Usage q ? Kwh(q.Kwh) : "Perlu satu hari penuh data"),
            ("Terpantau hari ini", $"{(int)on.TotalHours} jam {on.Minutes} mnt", today.Seconds > 0 ? $"Rata-rata {Watt(today.Wh / (today.Seconds / 3600))}" : "Baru dimulai"),
        ];
        for (int i = 0; i < 4; i++)
        {
            var r = new RectangleF(_tiles.X + i * (w + gap), _tiles.Y, w, _tiles.Height);
            bool hot = i == 0;
            if (hot) Fill(g, r, Theme.Amber); else Card(g, r);
            Color ink = hot ? Theme.OnAmber : _t.Ink, soft = hot ? Color.FromArgb(0x5c, 0x40, 0x06) : _t.Muted;
            float x = r.X + 16 * s, tw = w - 28 * s;
            Text(g, tiles[i].Item1, F(12.5f), soft, x, r.Y + 11 * s, width: tw);
            Text(g, tiles[i].Item2, F(23, FontStyle.Bold), ink, x, r.Y + 28 * s, width: tw);
            Text(g, tiles[i].Item3, F(12), soft, x, r.Y + 62 * s, width: tw);
        }
    }

    Color PartColor(string name) => _t.Parts[name switch { "Prosesor" => 0, "Kartu grafis" => 1, "Komponen lain" => 2, "Rugi daya PSU" => 3, _ => 4 }];

    void PaintParts(Graphics g, Snapshot? now)
    {
        float s = S, x = _parts.X + 18 * s, w = _parts.Width - 36 * s;
        Card(g, _parts);
        Fill(g, _segment2, _t.Page, null, 9);
        Text(g, "Rincian", F(15, FontStyle.Bold), _t.Ink, x, _parts.Y + 16 * s);
        if (_apps) { PaintApps(g, x, w); return; }
        if (now == null || now.TotalWatts <= 0) return;

        float by = _parts.Y + 48 * s, bh = 16 * s, gap = 2 * s;
        var some = now.Parts.Where(p => p.Watts > 0).ToArray();
        float usable = w - gap * (some.Length - 1), bx = x;
        foreach (var p in some)
        {
            float bw = (float)(p.Watts / now.TotalWatts) * usable;
            Fill(g, new(bx, by, Math.Max(1, bw), bh), PartColor(p.Name), null, 4);
            bx += bw + gap;
        }

        float y = by + bh + 10 * s, rowH = Math.Min(40 * s, (_parts.Bottom - 10 * s - y) / now.Parts.Count);
        foreach (var p in now.Parts)
        {
            float ty = y + (rowH - 18 * s) / 2;
            string src = p.Source switch { Source.Sensor => "sensor", Source.Estimate => "estimasi", _ => "setelan" };
            // Prosesor dan kartu grafis memakai nama hardware; "estimasi" tetap disebut bila angkanya bukan dari sensor.
            if (p.Name is "Prosesor" or "Kartu grafis") src = p.Source == Source.Sensor ? p.Detail : $"{p.Detail}, {src}";
            float nameEnd = x + 18 * s + Width(g, p.Name, F(13)) + 7 * s, wattStart = x + w - 42 * s - Width(g, Watt(p.Watts), F(13, FontStyle.Bold)) - 8 * s;
            Fill(g, new(x, ty + 4 * s, 10 * s, 10 * s), PartColor(p.Name), null, 3);
            Text(g, p.Name, F(13), _t.Ink, x + 18 * s, ty);
            Text(g, src, F(11.5f), _t.Muted, nameEnd, ty + 1.5f * s, width: Math.Max(1, wattStart - nameEnd));
            Text(g, Watt(p.Watts), F(13, FontStyle.Bold), _t.Ink, x + w - 130 * s, ty, StringAlignment.Far, 88 * s);
            Text(g, (p.Watts / now.TotalWatts).ToString("0%"), F(12), _t.Muted, x + w - 40 * s, ty + 1 * s, StringAlignment.Far, 40 * s);
            y += rowH;
        }
    }

    void PaintApps(Graphics g, float x, float w)
    {
        float s = S;
        var (from, to) = PeriodRange.Of(_period, DateTime.Today);
        var top = _engine.Apps.Top(from, to);
        float y = _parts.Y + 56 * s, end = _allApps.Top - 6 * s;
        int rows = Math.Clamp((int)((end - y) / (32 * s)), 1, 12);
        float rowH = Math.Min(44 * s, (end - y) / Math.Max(4, rows));
        Text(g, _periods[(int)_period].Text, F(12), _t.Muted, x, _allApps.Top + 6 * s);
        if (top.Count == 0) { Text(g, "Belum ada data untuk periode ini", F(13), _t.Muted, x, y); return; }
        double max = Math.Max(top[0].Use.Wh, 1e-9);
        foreach (var (app, u) in top.Take(rows))
        {
            string cost = Rp(u.Cost), kwh = Kwh(u.Kwh);
            float kwhW = 78 * s, costW = Width(g, cost, F(13, FontStyle.Bold)) + 2 * s;
            Text(g, app, F(13), _t.Ink, x, y, width: Math.Max(1, w - kwhW - costW - 12 * s));
            Text(g, cost, F(13, FontStyle.Bold), _t.Ink, x + w - kwhW - costW, y, StringAlignment.Far, costW);
            Text(g, kwh, F(12), _t.Muted, x + w - kwhW, y + 1 * s, StringAlignment.Far, kwhW);
            float bw = (float)(u.Wh / max) * w;
            Fill(g, new(x, y + 20 * s, w, 4 * s), _t.Hover, null, 2);
            if (bw >= 1) Fill(g, new(x, y + 20 * s, bw, 4 * s), _t.Series, null, 2);
            y += rowH;
        }
    }

    sealed record Tip(PointF At, string Head, string[] Lines);

    void Grid(Graphics g, RectangleF plot, double max, double step, Color grid, Color axisColor, Color text)
    {
        using var pen = new Pen(grid, 1); using var axis = new Pen(axisColor, 1);
        string fmt = step >= 1 ? "N0" : step >= 0.1 ? "0.0" : step >= 0.01 ? "0.00" : step >= 0.001 ? "0.000" : "0.0000";
        if (step is 2.5 or 0.25 or 0.025) fmt = step == 2.5 ? "0.0" : step == 0.25 ? "0.00" : "0.000";
        for (double v = 0; v <= max + step / 2; v += step)
        {
            float y = plot.Bottom - (float)(v / max) * plot.Height;
            g.DrawLine(v == 0 ? axis : pen, plot.X, y, plot.Right, y);
            Text(g, v.ToString(fmt), F(11), text, plot.X - 58 * S, y - 7 * S, StringAlignment.Far, 50 * S);
        }
    }

    Tip? PaintLive(Graphics g, Snapshot[] data)
    {
        float s = S;
        Text(g, "10 menit terakhir (watt)", F(15, FontStyle.Bold), Theme.HeroInk, _live.X + 18 * s, _live.Y + 19 * s);
        var plot = RectangleF.FromLTRB(_live.X + 58 * s, _live.Y + 58 * s, _live.Right - 26 * s, _live.Bottom - 34 * s);
        var (max, step) = Draw.Axis(Math.Max(20, data.Length == 0 ? 0 : data.Max(d => d.TotalWatts) * 1.05));
        Grid(g, plot, max, step, Theme.HeroLine, Theme.HeroLine, Theme.HeroMuted);
        string note = _engine.SaveError is string err ? "Riwayat gagal disimpan: " + err
            : data.Length == 0 ? "" : data[^1].OnBattery ? "Diukur dari baterai" : data[^1].CpuMeasured ? "CPU diukur sensor" : "CPU masih estimasi";
        float noteX = _live.X + 18 * s + Width(g, "10 menit terakhir (watt)", F(15, FontStyle.Bold)) + 14 * s;
        Text(g, note, F(12), Theme.HeroMuted, noteX, _live.Y + 22 * s, width: Math.Max(1, (_sensor.Visible ? _sensor.Left : _live.Right) - 12 * s - noteX));
        const double span = 600;
        foreach (int min in new[] { 10, 5, 0 })
        {
            float x = plot.Right - (float)(min * 60 / span) * plot.Width;
            var a = min == 10 ? StringAlignment.Near : min == 0 ? StringAlignment.Far : StringAlignment.Center;
            Text(g, min == 0 ? "sekarang" : $"{min} menit lalu", F(11), Theme.HeroMuted, a == StringAlignment.Near ? x : a == StringAlignment.Far ? x - 100 * s : x - 50 * s, plot.Bottom + 6 * s, a, 100 * s);
        }
        if (data.Length == 0) return null;
        var end = data[^1].Time;
        var vis = data.Where(d => (end - d.Time).TotalSeconds is >= 0 and <= span).ToArray();
        var pts = vis.Select(d => new PointF(plot.Right - (float)((end - d.Time).TotalSeconds / span) * plot.Width, plot.Bottom - (float)(d.TotalWatts / max) * plot.Height)).ToArray();
        using var pen = new Pen(Theme.Amber, 2.5f * s) { LineJoin = LineJoin.Round, StartCap = LineCap.Round, EndCap = LineCap.Round };
        // Jeda panjang (PC tidur) memutus garis.
        for (int i = 0, from = 0; i < pts.Length; i++)
        {
            if (i + 1 < pts.Length && (vis[i + 1].Time - vis[i].Time).TotalSeconds <= EnergyStore.MaxGapSeconds) continue;
            var seg = pts[from..(i + 1)];
            if (seg.Length > 1)
            {
                using var wash = new LinearGradientBrush(new PointF(0, plot.Y - 1), new PointF(0, plot.Bottom + 1), Color.FromArgb(90, Theme.Amber), Color.FromArgb(0, Theme.Amber));
                g.FillPolygon(wash, [new(seg[0].X, plot.Bottom), .. seg, new(seg[^1].X, plot.Bottom)]);
                g.DrawLines(pen, seg);
            }
            from = i + 1;
        }
        Dot(g, pts[^1]);
        if (_mouse is not Point m || !_live.Contains(m)) return null;
        int n = Enumerable.Range(0, pts.Length).MinBy(i => Math.Abs(pts[i].X - m.X));
        using (var ax = new Pen(Theme.HeroMuted, 1)) g.DrawLine(ax, pts[n].X, plot.Y, pts[n].X, plot.Bottom);
        Dot(g, pts[n]);
        return new Tip(pts[n], vis[n].Time.ToString("HH.mm.ss"), [Watt(vis[n].TotalWatts), .. vis[n].Parts.Select(p => $"{p.Name}: {Watt(p.Watts)}")]);
    }

    void Dot(Graphics g, PointF p)
    {
        float r = 4 * S, o = r + 2 * S;
        using var ring = new SolidBrush(_t.Hero); using var fill = new SolidBrush(Theme.Amber);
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
        Fill(g, _segment, _t.Page, null, 9);
        var data = Buckets();
        var total = new Usage();
        foreach (var d in data) total.Add(d.U);
        Text(g, "Riwayat (kWh)", F(15, FontStyle.Bold), _t.Ink, _hist.X + 18 * s, _hist.Y + 16 * s);
        Text(g, $"{Kwh(total.Kwh)}, {Rp(total.Cost)}", F(12), _t.Muted, _hist.X + 18 * s, _hist.Y + 37 * s);
        var plot = RectangleF.FromLTRB(_hist.X + 58 * s, _hist.Y + 72 * s, _hist.Right - 20 * s, _hist.Bottom - 28 * s);
        var (max, step) = Draw.Axis(Math.Max(0.004, data.Max(d => d.U.Kwh)));
        Grid(g, plot, max, step, _t.Grid, _t.Axis, _t.Muted);
        float band = plot.Width / data.Count, bw = Math.Min(14 * s, band * 0.65f);
        float widest = data.Max(d => Width(g, d.Label, F(11))) + 8 * s;
        int every = Math.Max(1, (int)Math.Ceiling(widest / band));
        Tip? tip = null;
        for (int i = 0; i < data.Count; i++)
        {
            float cx = plot.X + band * (i + 0.5f), h = (float)(data[i].U.Kwh / max) * plot.Height;
            bool hot = _mouse is Point m && m.Y >= plot.Y && m.Y <= plot.Bottom && m.X >= cx - band / 2 && m.X < cx + band / 2;
            if (hot) using (var hb = new SolidBrush(_t.Hover)) g.FillRectangle(hb, cx - band / 2, plot.Y, band, plot.Height);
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
        if (disposing) { _anim.Dispose(); _tips.Dispose(); }
        if (disposing) foreach (var f in _fonts.Values) f.Dispose();
        base.Dispose(disposing);
    }
}

/// <summary>
/// Tombol bersudut bulat yang tetap bisa dipakai lewat keyboard dan pembaca layar. Bukan turunan Button, karena pada tema gelap
/// Windows 11 Button digambar oleh Windows sendiri dan OnPaint diabaikan.
/// </summary>
public sealed class PillButton : Control, IButtonControl
{
    // Dipakai dialog untuk tombol Enter dan Esc.
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public DialogResult DialogResult { get; set; }
    public void NotifyDefault(bool value) { }
    public void PerformClick() { if (CanSelect) OnClick(EventArgs.Empty); }

    protected override void OnClick(EventArgs e)
    {
        if (DialogResult != DialogResult.None && FindForm() is Form f) f.DialogResult = DialogResult;
        base.OnClick(e);
    }

    /// <summary>Tombol dialog yang lebarnya mengikuti tulisan.</summary>
    public static PillButton ForDialog(string text, Theme t, bool main = false)
    {
        var b = new PillButton { Text = text, Cursor = Cursors.Hand, AutoSize = true, Margin = new Padding(3, 3, 6, 3) };
        if (main) b.Colors(t.Page, t.Series, t.Dark ? Color.FromArgb(4, 24, 28) : Color.White, null);
        else b.Colors(t.Page, t.Surface, t.Ink, t.Axis);
        return b;
    }

    public override Size GetPreferredSize(Size proposed)
    {
        float s = DeviceDpi / 96f;
        return new Size(TextRenderer.MeasureText(Text, Font).Width + (int)(22 * s), (int)(32 * s));
    }

    Color _behind, _fill, _ink;
    Color? _border;
    bool _over, _down;

    /// <summary>Ikon pengganti tulisan. Text tetap dibaca pembaca layar.</summary>
    public Action<Graphics, RectangleF, Color>? Symbol;

    public PillButton()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.Selectable, true);
        SetStyle(ControlStyles.StandardDoubleClick, false); // dua klik cepat tetap dihitung dua kali
        TabStop = true;
        AccessibleRole = AccessibleRole.PushButton;
    }

    public void Colors(Color behind, Color fill, Color ink, Color? border)
    {
        (_behind, _fill, _ink, _border) = (behind, fill, ink, border);
        Invalidate();
    }

    protected override void OnMouseEnter(EventArgs e) { _over = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _over = _down = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnMouseDown(MouseEventArgs e) { if (e.Button == MouseButtons.Left) { _down = true; Focus(); } Invalidate(); base.OnMouseDown(e); }
    protected override void OnMouseUp(MouseEventArgs e) { _down = false; Invalidate(); base.OnMouseUp(e); }
    protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
    protected override void OnLostFocus(EventArgs e) { _down = false; Invalidate(); base.OnLostFocus(e); }
    protected override void OnTextChanged(EventArgs e) { if (AutoSize) Size = GetPreferredSize(Size.Empty); Invalidate(); base.OnTextChanged(e); }
    protected override bool IsInputKey(Keys key) => key == Keys.Enter || base.IsInputKey(key);
    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.KeyCode == Keys.Enter) { e.Handled = true; OnClick(EventArgs.Empty); }
        else if (e.KeyCode == Keys.Space) { e.Handled = true; _down = true; Invalidate(); }
        base.OnKeyDown(e);
    }
    protected override void OnKeyUp(KeyEventArgs e)
    {
        if (e.KeyCode == Keys.Space && _down) { e.Handled = true; _down = false; Invalidate(); OnClick(EventArgs.Empty); }
        base.OnKeyUp(e);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(_behind);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        float s = DeviceDpi / 96f;
        float mix = _down ? 0.16f : _over ? 0.08f : 0;
        int Mix(int a, int b) => (int)(a + (b - a) * mix);
        var fill = Color.FromArgb(Mix(_fill.R, _ink.R), Mix(_fill.G, _ink.G), Mix(_fill.B, _ink.B));
        var r = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
        using var p = Draw.Rounded(r, 7 * s);
        if (!Enabled) fill = _behind;
        using var b = new SolidBrush(fill);
        g.FillPath(b, p);
        if (Focused && ShowFocusCues) using (var pen = new Pen(_ink, 2 * s) { Alignment = PenAlignment.Inset }) g.DrawPath(pen, p);
        else if (_border is Color c) using (var pen = new Pen(c, 1)) g.DrawPath(pen, p);
        if (Symbol != null)
        {
            float d = 18 * s;
            Symbol(g, new((Width - d) / 2, (Height - d) / 2, d, d), _ink);
            return;
        }
        using var ink = new SolidBrush(_ink);
        using var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center, FormatFlags = StringFormatFlags.NoWrap };
        g.DrawString(Text, Font, ink, new RectangleF(0, 0, Width, Height), sf);
    }
}
