using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace PantauListrik;

public sealed record Theme(bool Dark, Color Page, Color Surface, Color Ink, Color Muted, Color Grid, Color Axis, Color Border, Color Series, Color Track)
{
    static Color C(int rgb) => Color.FromArgb(255, Color.FromArgb(rgb));
    public static readonly Theme Light = new(false, C(0xf4f5f7), C(0xffffff), C(0x191919), C(0x666666), C(0xe7e7e7), C(0xc2c2c2), C(0xe2e3e6), C(0x257de0), C(0xe3effc));
    public static readonly Theme Night = new(true, C(0x0b0b0b), C(0x191919), C(0xefefef), C(0x9c9c9c), C(0x303030), C(0x474747), C(0x2b2b2b), C(0x338ced), C(0x1d2b3a));

    public static Theme Current =>
        Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", 1) is 0 ? Night : Light;

    public void ApplyTitleBar(IntPtr handle)
    {
        int on = Dark ? 1 : 0;
        try { DwmSetWindowAttribute(handle, 20, ref on, 4); } catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException) { }
    }
    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int value, int size);
}

public static class Draw
{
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
