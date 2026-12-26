using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace PantauListrik;

public sealed record Theme(bool Dark, Color Page, Color Surface, Color Ink, Color Muted, Color Grid, Color Axis, Color Border,
    Color Series, Color Hover, Color Hero, Color[] Parts)
{
    static Color C(int rgb) => Color.FromArgb(255, Color.FromArgb(rgb));

    // Panel meteran selalu gelap, jadi warnanya sama di kedua tema.
    public static readonly Color Amber = C(0xffb224), OnAmber = C(0x2b1c00), HeroInk = C(0xf1f8f8), HeroMuted = C(0x9dbbc0), HeroLine = C(0x21474f);

    // Urutan warna: prosesor, kartu grafis, komponen lain, rugi daya, monitor. Lolos uji buta warna di kedua tema.
    public static readonly Theme Light = new(false, C(0xecf2f2), C(0xffffff), C(0x0e2429), C(0x566a6f), C(0xe3eaea), C(0xb9c7c9), C(0xdce5e5),
        C(0x0b8f9c), C(0xe2f1f2), C(0x0c2a32), [C(0x0b8f9c), C(0xe58a00), C(0x3f6fe0), C(0xe0533d), C(0x8a5bd6)]);
    public static readonly Theme Night = new(true, C(0x07161a), C(0x10242b), C(0xe9f2f2), C(0x94a9ae), C(0x1f373f), C(0x3b555d), C(0x1b333b),
        C(0x12a5b3), C(0x18343c), C(0x0d2f38), [C(0x12a5b3), C(0xd28e05), C(0x5b86f0), C(0xe4604a), C(0xa07ae8)]);

    public static Theme Current =>
        Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", 1) is 0 ? Night : Light;

    public void ApplyTitleBar(IntPtr handle)
    {
        int on = Dark ? 1 : 0, caption = ColorTranslator.ToWin32(Page);
        // 35 mewarnai bilah judul di Windows 11 dan diabaikan di Windows 10.
        try { DwmSetWindowAttribute(handle, 20, ref on, 4); DwmSetWindowAttribute(handle, 35, ref caption, 4); } catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException) { }
    }
    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int value, int size);
}

public static class Draw
{
    public static void Gear(Graphics g, RectangleF r, Color c)
    {
        const int teeth = 8;
        float cx = r.X + r.Width / 2, cy = r.Y + r.Height / 2, outer = r.Width / 2, inner = outer * 0.74f, hole = outer * 0.34f;
        var pts = new List<PointF>();
        for (int i = 0; i < teeth; i++)
            foreach (var (at, rad) in new[] { (-0.30f, inner), (-0.19f, outer), (0.19f, outer), (0.30f, inner) })
            {
                float a = (i + at) * 2 * MathF.PI / teeth;
                pts.Add(new(cx + rad * MathF.Sin(a), cy - rad * MathF.Cos(a)));
            }
        using var p = new GraphicsPath(FillMode.Alternate);
        p.AddPolygon(pts.ToArray());
        p.AddEllipse(cx - hole, cy - hole, 2 * hole, 2 * hole);
        using var b = new SolidBrush(c);
        g.FillPath(b, p);
    }

    /// <summary>Jendela kecil di dalam jendela besar.</summary>
    public static void Pip(Graphics g, RectangleF r, Color c)
    {
        float w = r.Width;
        using var pen = new Pen(c, w * 0.1f);
        using var b = new SolidBrush(c);
        using var frame = Rounded(new(r.X + w * 0.05f, r.Y + w * 0.14f, w * 0.9f, w * 0.72f), w * 0.12f);
        g.DrawPath(pen, frame);
        g.FillRectangle(b, r.X + w * 0.48f, r.Y + w * 0.48f, w * 0.34f, w * 0.25f);
    }

    public static void Bolt(Graphics g, RectangleF r)
    {
        using var path = Rounded(r, r.Width * 0.27f);
        using var back = new SolidBrush(Theme.Amber);
        g.FillPath(back, path);
        PointF P(float x, float y) => new(r.X + r.Width * x, r.Y + r.Height * y);
        using var b = new SolidBrush(Theme.OnAmber);
        g.FillPolygon(b, [P(.58f, .14f), P(.25f, .57f), P(.47f, .57f), P(.41f, .87f), P(.76f, .42f), P(.53f, .42f)]);
    }

    public static GraphicsPath Rounded(RectangleF r, float radius, bool bottom = true, bool left = true)
    {
        float d = Math.Min(radius * 2, Math.Min(r.Width, r.Height));
        var p = new GraphicsPath();
        if (d < 1) { p.AddRectangle(r); return p; }
        if (left) p.AddArc(r.X, r.Y, d, d, 180, 90); else p.AddLine(r.X, r.Y, r.X, r.Y);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        if (bottom) p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90); else p.AddLine(r.Right, r.Bottom, r.Right, r.Bottom);
        if (bottom && left) p.AddArc(r.X, r.Bottom - d, d, d, 90, 90); else p.AddLine(r.X, r.Bottom, r.X, r.Bottom);
        p.CloseFigure();
        return p;
    }

    /// <summary>Batas atas sumbu yang bulat dengan 3 sampai 5 garis.</summary>
    public static (double max, double step) Axis(double value)
    {
        if (value <= 0) return (1, 0.25);
        double raw = value / 4, mag = Math.Pow(10, Math.Floor(Math.Log10(raw)));
        double step = new[] { 1, 2, 2.5, 5, 10 }.First(m => m * mag >= raw * 0.9999) * mag;
        return (Math.Ceiling(value / step - 1e-9) * step, step);
    }
}
