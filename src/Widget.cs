using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace PantauListrik;

/// <summary>
/// Ikon petir dan watt saat ini, melayang tanpa latar di atas taskbar di sebelah kiri area jam. Windows 11 tidak lagi
/// menerima isi dari aplikasi lain di dalam taskbar, jadi jendela ini mengikuti letak taskbar dan menjaga dirinya tetap di atasnya.
/// Geser ke kiri atau kanan untuk memindahkan, klik dua kali untuk membuka aplikasi.
/// </summary>
public sealed class Widget : Form
{
    readonly Engine _engine;
    readonly System.Windows.Forms.Timer _follow = new() { Interval = 500 };
    readonly ContextMenuStrip _menu = new();
    readonly WinEventProc _onForeground; // disimpan supaya tidak dibuang pengumpul sampah selama dipakai Windows
    IntPtr _hook;
    (string Text, bool Light, Size Size) _drawn;
    int _offset, _grabX, _grabOffset;
    bool _on, _dragging, _pressed;

    public event Action? OpenClicked, HideClicked, Moved;
    /// <summary>Jarak dari area jam, dalam piksel pada skala 100%.</summary>
    public int Offset => _offset;

    public Widget(Engine engine)
    {
        _engine = engine;
        Text = "Widget Pantau Listrik";
        FormBorderStyle = FormBorderStyle.None;
        AutoScaleMode = AutoScaleMode.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        _menu.Items.Add("Buka Pantau Listrik", null, (_, _) => OpenClicked?.Invoke());
        _menu.Items.Add("Sembunyikan widget", null, (_, _) => HideClicked?.Invoke());
        ContextMenuStrip = _menu;
        _follow.Tick += (_, _) => Follow();
        _onForeground = (_, _, _, _, _, _, _) => Follow();
    }

    protected override bool ShowWithoutActivation => true;
    protected override CreateParams CreateParams
    {
        get
        {
            var p = base.CreateParams;
            p.ExStyle |= 0x80000 /* LAYERED */ | 0x80 /* TOOLWINDOW */ | 0x08000000 /* NOACTIVATE */ | 0x8 /* TOPMOST */;
            return p;
        }
    }

    public void TurnOn(int offset)
    {
        _offset = offset;
        _on = true;
        _ = Handle;
        if (_hook == 0) _hook = SetWinEventHook(3, 3 /* EVENT_SYSTEM_FOREGROUND */, 0, _onForeground, 0, 0, 0);
        _follow.Start();
        Follow();
    }

    public void TurnOff()
    {
        _on = false;
        _follow.Stop();
        if (_hook != 0) UnhookWinEvent(_hook);
        _hook = 0;
        Hide();
    }

    /// <summary>Menyesuaikan letak, isi, dan urutan jendela dengan taskbar.</summary>
    public void Follow()
    {
        if (!_on || IsDisposed) return;
        var (bar, notify, dpi) = Taskbar();
        var screen = Screen.PrimaryScreen?.Bounds ?? new Rectangle(0, 0, 1280, 720);
        var seen = Rectangle.Intersect(bar, screen);
        // Taskbar yang sedang sembunyi otomatis, atau tertutup game dan video layar penuh, ikut menyembunyikan widget.
        if (Math.Min(seen.Width, seen.Height) < 12 * dpi || FullScreenApp(screen)) { if (Visible) Hide(); return; }

        bool upright = bar.Height > bar.Width;
        var size = new Size((int)(84 * dpi), upright ? (int)(32 * dpi) : bar.Height);
        Point at;
        if (upright) at = new(bar.X + (bar.Width - size.Width) / 2, notify.Top - size.Height - (int)(_offset * dpi));
        else
        {
            int x = notify.Left - size.Width - (int)(_offset * dpi);
            at = new(Math.Clamp(x, bar.Left, Math.Max(bar.Left, bar.Right - size.Width)), bar.Top);
        }

        var watts = _engine.Recent().LastOrDefault()?.TotalWatts;
        bool light = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "SystemUsesLightTheme", 0) is 1;
        var look = (watts is double w ? w.ToString("N0") : "…", light, size);
        if (look != _drawn || Location != at)
        {
            using var image = Render(look.Item1, light, size, dpi);
            Push(image, at);
            _drawn = look;
        }
        if (!Visible) Show();
        // Mengklik taskbar menaikkannya ke atas widget, jadi urutannya dipulihkan.
        if (!_menu.Visible) SetWindowPos(Handle, -1 /* HWND_TOPMOST */, 0, 0, 0, 0, 0x1 | 0x2 | 0x10 | 0x200);
    }

    public static Bitmap Render(string value, bool light, Size size, float s)
    {
        var image = new Bitmap(size.Width, size.Height, PixelFormat.Format32bppPArgb);
        using var g = Graphics.FromImage(image);
        // Nyaris tembus pandang, supaya seluruh kotak tetap bisa diklik dan digeser.
        g.Clear(Color.FromArgb(1, light ? Color.White : Color.Black));
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.TextRenderingHint = TextRenderingHint.AntiAlias;
        Color ink = light ? Color.FromArgb(0x1a, 0x1a, 0x1a) : Color.White, soft = light ? Color.FromArgb(0x5a, 0x5a, 0x5a) : Color.FromArgb(0xb4, 0xb4, 0xb4);

        float mid = size.Height / 2f, h = 20 * s, x = 6 * s, y = mid - h / 2, w = 13 * s;
        PointF P(float px, float py) => new(x + w * px, y + h * py);
        using (var pen = new Pen(ink, 1.6f * s) { LineJoin = LineJoin.Round })
            g.DrawPolygon(pen, [P(.62f, 0), P(0, .58f), P(.45f, .58f), P(.38f, 1), P(1, .40f), P(.55f, .40f)]);

        using var big = new Font("Segoe UI", 17 * s, FontStyle.Bold, GraphicsUnit.Pixel);
        using var small = new Font("Segoe UI", 11 * s, FontStyle.Regular, GraphicsUnit.Pixel);
        using var b1 = new SolidBrush(ink);
        using var b2 = new SolidBrush(soft);
        float Ascent(Font f) => f.Size * f.FontFamily.GetCellAscent(f.Style) / f.FontFamily.GetEmHeight(f.Style);
        // Angka ditengahkan menurut tinggi hurufnya (sekitar 0,7 em), dan satuan duduk di garis dasar yang sama.
        float baseline = mid + big.Size * 0.35f, tx = x + w + 7 * s;
        g.DrawString(value, big, b1, tx, baseline - Ascent(big), StringFormat.GenericTypographic);
        float vw = g.MeasureString(value, big, 1000, StringFormat.GenericTypographic).Width;
        g.DrawString("W", small, b2, tx + vw + 2 * s, baseline - Ascent(small), StringFormat.GenericTypographic);
        return image;
    }

    static (Rectangle Bar, Rectangle Notify, float Dpi) Taskbar()
    {
        IntPtr tray = FindWindowExW(0, 0, "Shell_TrayWnd", null);
        if (tray != 0 && GetWindowRect(tray, out var r) && r.Right > r.Left && r.Bottom > r.Top)
        {
            float dpi = Math.Max(96, GetDpiForWindow(tray)) / 96f;
            var bar = Rectangle.FromLTRB(r.Left, r.Top, r.Right, r.Bottom);
            IntPtr notify = FindWindowExW(tray, 0, "TrayNotifyWnd", null);
            if (notify != 0 && GetWindowRect(notify, out var n) && n.Right > n.Left && n.Left > r.Left)
                return (bar, Rectangle.FromLTRB(n.Left, n.Top, n.Right, n.Bottom), dpi);
            int room = (int)(240 * dpi); // perkiraan lebar area jam bila Windows tidak memberitahukannya
            return (bar, new Rectangle(bar.Right - room, bar.Top, room, bar.Height), dpi);
        }
        var area = Screen.PrimaryScreen?.Bounds ?? new Rectangle(0, 0, 1280, 720);
        var guess = new Rectangle(area.Left, area.Bottom - 48, area.Width, 48);
        return (guess, new Rectangle(guess.Right - 240, guess.Top, 240, 48), 1);
    }

    static bool FullScreenApp(Rectangle screen)
    {
        IntPtr top = GetForegroundWindow();
        if (top == 0 || !GetWindowRect(top, out var r)) return false;
        if (r.Left > screen.Left || r.Top > screen.Top || r.Right < screen.Right || r.Bottom < screen.Bottom) return false;
        var name = new char[64];
        int n = GetClassNameW(top, name, name.Length);
        // Desktop dan panel milik Windows sendiri juga selebar layar tetapi tidak menutupi taskbar.
        if (new string(name, 0, n) is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Windows.UI.Core.CoreWindow" or "XamlExplorerHostIslandWindow") return false;
        // Jendela yang dimaksimalkan juga melewati tepi layar bila taskbar sembunyi otomatis, tetapi masih punya bilah judul.
        return (GetWindowLongW(top, -16) & 0xC00000 /* WS_CAPTION */) != 0xC00000;
    }

    void Push(Bitmap image, Point at)
    {
        IntPtr screen = GetDC(0), mem = CreateCompatibleDC(screen), bmp = image.GetHbitmap(Color.FromArgb(0)), old = SelectObject(mem, bmp);
        try
        {
            var size = image.Size; var src = Point.Empty;
            var blend = new BlendFunction { SourceConstantAlpha = 255, AlphaFormat = 1 };
            UpdateLayeredWindow(Handle, screen, ref at, ref size, mem, ref src, 0, ref blend, 2 /* ULW_ALPHA */);
        }
        finally { SelectObject(mem, old); DeleteObject(bmp); DeleteDC(mem); ReleaseDC(0, screen); }
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left) return;
        _pressed = true; _dragging = false;
        _grabX = Cursor.Position.X; _grabOffset = _offset;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (!_pressed) return;
        int moved = Cursor.Position.X - _grabX;
        if (!_dragging && Math.Abs(moved) < 4) return;
        _dragging = true;
        var (bar, notify, dpi) = Taskbar();
        int max = (int)((notify.Left - bar.Left - Width) / dpi);
        _offset = Math.Clamp(_grabOffset - (int)(moved / dpi), 0, Math.Max(0, max));
        Follow();
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        _pressed = false;
        if (_dragging) { _dragging = false; Moved?.Invoke(); }
    }

    protected override void OnMouseDoubleClick(MouseEventArgs e) { base.OnMouseDoubleClick(e); if (e.Button == MouseButtons.Left) OpenClicked?.Invoke(); }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (e.CloseReason == CloseReason.UserClosing) { e.Cancel = true; HideClicked?.Invoke(); }
        base.OnFormClosing(e);
    }

    protected override void Dispose(bool disposing)
    {
        if (_hook != 0) UnhookWinEvent(_hook);
        _hook = 0; _on = false;
        if (disposing) { _follow.Dispose(); _menu.Dispose(); }
        base.Dispose(disposing);
    }

    delegate void WinEventProc(IntPtr hook, uint ev, IntPtr hwnd, int obj, int child, uint thread, uint time);
    [StructLayout(LayoutKind.Sequential)] struct Rect { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential, Pack = 1)] struct BlendFunction { public byte BlendOp, BlendFlags, SourceConstantAlpha, AlphaFormat; }
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindowExW(IntPtr parent, IntPtr after, string cls, string? title);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out Rect r);
    [DllImport("user32.dll")] static extern uint GetDpiForWindow(IntPtr h);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassNameW(IntPtr h, [Out] char[] name, int max);
    [DllImport("user32.dll")] static extern int GetWindowLongW(IntPtr h, int index);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int w, int hh, uint flags);
    [DllImport("user32.dll")] static extern IntPtr SetWinEventHook(uint min, uint max, IntPtr module, WinEventProc proc, uint process, uint thread, uint flags);
    [DllImport("user32.dll")] static extern bool UnhookWinEvent(IntPtr hook);
    [DllImport("user32.dll")] static extern bool UpdateLayeredWindow(IntPtr h, IntPtr screen, ref Point at, ref Size size, IntPtr src, ref Point srcAt, int key, ref BlendFunction blend, int flags);
    [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr h);
    [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr h, IntPtr dc);
    [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr dc);
    [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr dc, IntPtr obj);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr obj);
}
