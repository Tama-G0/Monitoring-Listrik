using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Runtime.InteropServices;

namespace PantauListrik;

/// <summary>Kotak kecil yang selalu di atas jendela lain. Geser untuk memindahkan, klik dua kali untuk membuka aplikasi.</summary>
public sealed class Widget : Form
{
    readonly Engine _engine;
    Point _grab;
    bool _dragging;
    public event Action? OpenClicked, HideClicked, Moved;

    public Widget(Engine engine)
    {
        _engine = engine;
        Text = "Widget Pantau Listrik";
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false; TopMost = true; DoubleBuffered = true;
        StartPosition = FormStartPosition.Manual;
        BackColor = Theme.Night.Hero;
        Opacity = 0.94;
        Cursor = Cursors.SizeAll;
        var menu = new ContextMenuStrip();
        menu.Items.Add("Buka Pantau Listrik", null, (_, _) => OpenClicked?.Invoke());
        menu.Items.Add("Sembunyikan widget", null, (_, _) => HideClicked?.Invoke());
        ContextMenuStrip = menu;
    }

    float S => DeviceDpi / 96f;
    protected override bool ShowWithoutActivation => true;
    protected override CreateParams CreateParams
    {
        get { var p = base.CreateParams; p.ExStyle |= 0x80 /* TOOLWINDOW */ | 0x08000000 /* NOACTIVATE */ | 0x8 /* TOPMOST */; return p; }
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        int round = 2; // sudut bulat, Windows 11
        try { DwmSetWindowAttribute(Handle, 33, ref round, 4); } catch (Exception x) when (x is DllNotFoundException or EntryPointNotFoundException) { }
    }

    /// <summary>Menaruh widget di posisi tersimpan, atau pojok kanan bawah bila belum ada atau monitornya sudah dilepas.</summary>
    public void Place(int? x, int? y)
    {
        Size = new Size((int)(178 * S), (int)(58 * S));
        var at = new Rectangle(x ?? int.MinValue / 2, y ?? int.MinValue / 2, Width, Height);
        if (x == null || y == null || !Screen.AllScreens.Any(s => s.WorkingArea.Contains(new Point(at.X + Width / 2, at.Y + Height / 2))))
        {
            var area = Screen.PrimaryScreen?.WorkingArea ?? new Rectangle(0, 0, 1280, 720);
            at.Location = new Point(area.Right - Width - (int)(16 * S), area.Bottom - Height - (int)(16 * S));
        }
        Location = at.Location;
    }

    protected override void OnDpiChanged(DpiChangedEventArgs e) { base.OnDpiChanged(e); Size = new Size((int)(178 * S), (int)(58 * S)); Invalidate(); }

    protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); if (e.Button == MouseButtons.Left) { _grab = e.Location; _dragging = false; } }
    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (e.Button != MouseButtons.Left) return;
        if (!_dragging && Math.Abs(e.X - _grab.X) + Math.Abs(e.Y - _grab.Y) < 4) return;
        _dragging = true;
        Location = new Point(Left + e.X - _grab.X, Top + e.Y - _grab.Y);
    }
    protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); if (_dragging) { _dragging = false; Moved?.Invoke(); } }
    protected override void OnMouseDoubleClick(MouseEventArgs e) { base.OnMouseDoubleClick(e); if (e.Button == MouseButtons.Left) OpenClicked?.Invoke(); }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (e.CloseReason == CloseReason.UserClosing) { e.Cancel = true; HideClicked?.Invoke(); }
        base.OnFormClosing(e);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        float s = S;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        var now = _engine.Recent().LastOrDefault();
        var today = _engine.Store.Sum(DateTime.Today, DateTime.Today.AddDays(1));
        Draw.Bolt(g, new(12 * s, 14 * s, 30 * s, 30 * s));
        using var big = new Font("Segoe UI", 20 * s, FontStyle.Bold, GraphicsUnit.Pixel);
        using var small = new Font("Segoe UI", 12 * s, FontStyle.Regular, GraphicsUnit.Pixel);
        using var ink = new SolidBrush(Theme.HeroInk);
        using var muted = new SolidBrush(Theme.HeroMuted);
        g.DrawString(now == null ? "…" : $"{now.TotalWatts:N0} W", big, ink, 52 * s, 5 * s, StringFormat.GenericTypographic);
        g.DrawString($"Rp {today.Cost:N0} hari ini", small, muted, 52 * s, 33 * s, StringFormat.GenericTypographic);
    }

    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int value, int size);
}
