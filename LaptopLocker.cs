// Laptop Locker - lock keyboard + touchpad/mouse, toggle with Ctrl+Shift+F11.
// Build: build.cmd (uses the .NET Framework csc.exe that ships with Windows).
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;
using System.Reflection;

[assembly: AssemblyTitle("Laptop Locker")]
[assembly: AssemblyProduct("Laptop Locker")]
[assembly: AssemblyDescription("Lock keyboard and touchpad, toggle with Ctrl+Shift+F11")]
[assembly: AssemblyVersion("1.0.0.0")]
[assembly: AssemblyFileVersion("1.0.0.0")]

static class Program
{
    [STAThread]
    static void Main()
    {
        bool created;
        using (var mutex = new Mutex(true, "Local\\LaptopLocker_SingleInstance", out created))
        {
            if (!created) return; // already running
            Native.SetProcessDPIAware();
            Application.EnableVisualStyles();
            Application.Run(new LockerContext());
        }
    }
}

sealed class LockerContext : ApplicationContext
{
    const int WH_KEYBOARD_LL = 13, WH_MOUSE_LL = 14;
    const int WM_KEYDOWN = 0x100, WM_KEYUP = 0x101, WM_SYSKEYDOWN = 0x104, WM_SYSKEYUP = 0x105;
    const uint VK_F11 = 0x7A;
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    const string RunName = "LaptopLocker";

    static readonly Color LockedColor = Color.FromArgb(229, 72, 77);
    static readonly Color UnlockedColor = Color.FromArgb(48, 164, 108);

    readonly Overlay overlay;
    readonly NotifyIcon tray;
    readonly ToolStripMenuItem miLock, miStartup;
    readonly Icon iconLocked, iconUnlocked;

    // Delegates kept in fields so the GC never collects them while hooked.
    readonly Native.LowLevelProc kbProc, msProc;
    IntPtr kbHook = IntPtr.Zero, msHook = IntPtr.Zero;

    bool locked;
    bool lctrl, rctrl, lshift, rshift, lalt, ralt, hotkeyHeld;
    // Keys the system has seen go down; their key-up is let through while locked
    // so nothing ends up "stuck" (e.g. Ctrl/Shift held while pressing the hotkey).
    readonly bool[] sysDown = new bool[256];

    public LockerContext()
    {
        overlay = new Overlay();
        IntPtr unused = overlay.Handle; // create window now so BeginInvoke works

        iconLocked = Art.MakeTrayIcon(true, LockedColor);
        iconUnlocked = Art.MakeTrayIcon(false, UnlockedColor);

        var menu = new ContextMenuStrip();
        miLock = new ToolStripMenuItem("Lock now", null, delegate { SetLocked(true); });
        miLock.ShortcutKeyDisplayString = "Ctrl+Shift+F11";
        miStartup = new ToolStripMenuItem("Start with Windows", null, delegate { ToggleStartup(); });
        miStartup.Checked = StartupEnabled();
        menu.Items.Add(miLock);
        menu.Items.Add(miStartup);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Exit", null, delegate { ExitThread(); });

        tray = new NotifyIcon();
        tray.ContextMenuStrip = menu;
        tray.Visible = true;
        UpdateTray();

        kbProc = KeyboardHook;
        msProc = MouseHook;
        kbHook = Native.SetWindowsHookEx(WH_KEYBOARD_LL, kbProc, Native.GetModuleHandle(null), 0);
        if (kbHook == IntPtr.Zero)
        {
            MessageBox.Show("Could not install keyboard hook (error " + Marshal.GetLastWin32Error() + ").",
                "Laptop Locker", MessageBoxButtons.OK, MessageBoxIcon.Error);
            ExitThread();
            return;
        }

        overlay.ShowMessage("Laptop Locker is running", "Ctrl+Shift+F11 to lock", false, UnlockedColor);
    }

    void Toggle() { SetLocked(!locked); }

    void SetLocked(bool value)
    {
        if (value == locked) return;
        locked = value;
        if (locked)
        {
            if (msHook == IntPtr.Zero)
                msHook = Native.SetWindowsHookEx(WH_MOUSE_LL, msProc, Native.GetModuleHandle(null), 0);
        }
        else if (msHook != IntPtr.Zero)
        {
            Native.UnhookWindowsHookEx(msHook);
            msHook = IntPtr.Zero;
        }
        UpdateTray();
        if (locked)
            overlay.ShowMessage("Keyboard & touchpad locked", "Ctrl+Shift+F11 to unlock", true, LockedColor);
        else
            overlay.ShowMessage("Unlocked", "Ctrl+Shift+F11 to lock", false, UnlockedColor);
    }

    void UpdateTray()
    {
        tray.Icon = locked ? iconLocked : iconUnlocked;
        tray.Text = locked ? "Laptop Locker - LOCKED (Ctrl+Shift+F11)" : "Laptop Locker - unlocked (Ctrl+Shift+F11)";
        miLock.Enabled = !locked;
    }

    IntPtr KeyboardHook(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0)
        {
            int msg = wParam.ToInt32();
            uint vk = (uint)Marshal.ReadInt32(lParam); // KBDLLHOOKSTRUCT.vkCode
            bool down = msg == WM_KEYDOWN || msg == WM_SYSKEYDOWN;
            bool up = msg == WM_KEYUP || msg == WM_SYSKEYUP;

            if (down || up)
            {
                switch (vk)
                {
                    case 0xA2: lctrl = down; break;
                    case 0xA3: rctrl = down; break;
                    case 0xA0: lshift = down; break;
                    case 0xA1: rshift = down; break;
                    case 0xA4: lalt = down; break;
                    case 0xA5: ralt = down; break;
                }
            }

            // Hotkey: Ctrl+Shift+F11 (always swallowed, works locked or unlocked).
            if (vk == VK_F11)
            {
                if (down && (lctrl || rctrl) && (lshift || rshift) && !(lalt || ralt))
                {
                    if (!hotkeyHeld)
                    {
                        hotkeyHeld = true;
                        overlay.BeginInvoke((MethodInvoker)Toggle);
                    }
                    return (IntPtr)1;
                }
                if (up && hotkeyHeld)
                {
                    hotkeyHeld = false;
                    return (IntPtr)1;
                }
            }

            if (locked)
            {
                if (up && vk < 256 && sysDown[vk])
                {
                    sysDown[vk] = false; // release a key the system thinks is held
                    return Native.CallNextHookEx(kbHook, nCode, wParam, lParam);
                }
                return (IntPtr)1; // block
            }

            if (vk < 256)
            {
                if (down) sysDown[vk] = true;
                else if (up) sysDown[vk] = false;
            }
        }
        return Native.CallNextHookEx(kbHook, nCode, wParam, lParam);
    }

    IntPtr MouseHook(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0 && locked) return (IntPtr)1; // block move, click, scroll
        return Native.CallNextHookEx(msHook, nCode, wParam, lParam);
    }

    static bool StartupEnabled()
    {
        using (var k = Registry.CurrentUser.OpenSubKey(RunKey))
            return k != null && k.GetValue(RunName) != null;
    }

    void ToggleStartup()
    {
        bool enable = !StartupEnabled();
        using (var k = Registry.CurrentUser.CreateSubKey(RunKey))
        {
            if (enable) k.SetValue(RunName, "\"" + Application.ExecutablePath + "\"");
            else k.DeleteValue(RunName, false);
        }
        miStartup.Checked = StartupEnabled();
    }

    protected override void ExitThreadCore()
    {
        if (msHook != IntPtr.Zero) { Native.UnhookWindowsHookEx(msHook); msHook = IntPtr.Zero; }
        if (kbHook != IntPtr.Zero) { Native.UnhookWindowsHookEx(kbHook); kbHook = IntPtr.Zero; }
        tray.Visible = false;
        tray.Dispose();
        overlay.Dispose();
        base.ExitThreadCore();
    }
}

// Click-through, non-activating, per-pixel-alpha pill shown near the bottom of the screen.
sealed class Overlay : Form
{
    const int FadeInMs = 140, HoldMs = 1500, FadeOutMs = 400;

    readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer();
    Bitmap bmp;
    Point pos;
    bool shown;
    int phase, phaseStart;
    double alpha, startAlpha, rise;
    float scale = 1f;

    public Overlay()
    {
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        timer.Interval = 15;
        timer.Tick += delegate { Step(); };
    }

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            // LAYERED | TRANSPARENT (click-through) | TOPMOST | TOOLWINDOW (no Alt+Tab) | NOACTIVATE
            cp.ExStyle |= 0x80000 | 0x20 | 0x8 | 0x80 | 0x08000000;
            return cp;
        }
    }

    protected override bool ShowWithoutActivation { get { return true; } }

    public void ShowMessage(string title, string sub, bool locked, Color accent)
    {
        using (var g = Graphics.FromHwnd(IntPtr.Zero)) scale = g.DpiX / 96f;
        if (bmp != null) bmp.Dispose();
        bmp = Art.RenderPill(title, sub, locked, accent, scale);

        Rectangle wa = Screen.FromPoint(Cursor.Position).WorkingArea;
        pos = new Point(wa.Left + (wa.Width - bmp.Width) / 2, wa.Bottom - bmp.Height - (int)(64 * scale));

        startAlpha = shown ? alpha : 0;
        alpha = startAlpha;
        rise = shown ? 0 : 10 * scale;
        phase = 0;
        phaseStart = Environment.TickCount;
        Apply();
        if (!shown)
        {
            Native.ShowWindow(Handle, 4); // SW_SHOWNOACTIVATE
            shown = true;
        }
        Native.SetWindowPos(Handle, (IntPtr)(-1), 0, 0, 0, 0, 0x1 | 0x2 | 0x10); // TOPMOST, NOSIZE|NOMOVE|NOACTIVATE
        timer.Start();
    }

    void Step()
    {
        int t = Environment.TickCount - phaseStart;
        if (phase == 0)
        {
            double p = Math.Min(1.0, t / (double)FadeInMs);
            double e = 1 - Math.Pow(1 - p, 3); // ease-out
            alpha = startAlpha + (1 - startAlpha) * e;
            rise = rise > 0 ? 10 * scale * (1 - e) : 0;
            if (p >= 1) { phase = 1; phaseStart = Environment.TickCount; rise = 0; }
        }
        else if (phase == 1)
        {
            if (t < HoldMs) return;
            phase = 2;
            phaseStart = Environment.TickCount;
        }
        else
        {
            double p = Math.Min(1.0, t / (double)FadeOutMs);
            alpha = 1 - p * p;
            if (p >= 1)
            {
                timer.Stop();
                Native.ShowWindow(Handle, 0); // SW_HIDE
                shown = false;
                alpha = 0;
                return;
            }
        }
        Apply();
    }

    void Apply()
    {
        IntPtr screenDc = Native.GetDC(IntPtr.Zero);
        IntPtr memDc = Native.CreateCompatibleDC(screenDc);
        IntPtr hBmp = bmp.GetHbitmap(Color.FromArgb(0));
        IntPtr old = Native.SelectObject(memDc, hBmp);
        try
        {
            var dst = new Native.POINT { x = pos.X, y = pos.Y + (int)rise };
            var size = new Native.SIZE { cx = bmp.Width, cy = bmp.Height };
            var src = new Native.POINT();
            var blend = new Native.BLENDFUNCTION
            {
                BlendOp = 0, BlendFlags = 0, AlphaFormat = 1, // AC_SRC_ALPHA
                SourceConstantAlpha = (byte)Math.Max(0, Math.Min(255, (int)(alpha * 255)))
            };
            Native.UpdateLayeredWindow(Handle, screenDc, ref dst, ref size, memDc, ref src, 0, ref blend, 2 /*ULW_ALPHA*/);
        }
        finally
        {
            Native.SelectObject(memDc, old);
            Native.DeleteObject(hBmp);
            Native.DeleteDC(memDc);
            Native.ReleaseDC(IntPtr.Zero, screenDc);
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { timer.Dispose(); if (bmp != null) bmp.Dispose(); }
        base.Dispose(disposing);
    }
}

static class Art
{
    public static Bitmap RenderPill(string title, string sub, bool locked, Color accent, float s)
    {
        using (var fTitle = new Font("Segoe UI Semibold", 15f * s, GraphicsUnit.Pixel))
        using (var fSub = new Font("Segoe UI", 12.5f * s, GraphicsUnit.Pixel))
        {
            var fmt = StringFormat.GenericTypographic;
            SizeF tz, sz;
            using (var tmp = new Bitmap(1, 1))
            using (var g = Graphics.FromImage(tmp))
            {
                g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                tz = g.MeasureString(title, fTitle, PointF.Empty, fmt);
                sz = g.MeasureString(sub, fSub, PointF.Empty, fmt);
            }

            float pad = 12 * s, d = 40 * s, gap = 13 * s, rightPad = 26 * s, lineGap = 2 * s;
            int H = (int)Math.Round(64 * s);
            int W = (int)Math.Ceiling(pad + d + gap + Math.Max(tz.Width, sz.Width) + rightPad);

            var bmp = new Bitmap(W, H, PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;

                var rect = new RectangleF(0.5f, 0.5f, W - 1.5f, H - 1.5f);
                using (var path = RoundRect(rect, rect.Height / 2f))
                using (var bg = new SolidBrush(Color.FromArgb(238, 30, 30, 32)))
                using (var border = new Pen(Color.FromArgb(46, 255, 255, 255), 1f))
                {
                    g.FillPath(bg, path);
                    g.DrawPath(border, path);
                }

                var circle = new RectangleF(pad, (H - d) / 2f, d, d);
                using (var b = new SolidBrush(accent)) g.FillEllipse(b, circle);
                float inset = d * 0.24f;
                DrawLock(g, RectangleF.Inflate(circle, -inset, -inset), locked, Color.White, accent);

                float textX = pad + d + gap;
                float total = tz.Height + lineGap + sz.Height;
                float ty = (H - total) / 2f;
                using (var white = new SolidBrush(Color.White))
                using (var dim = new SolidBrush(Color.FromArgb(165, 255, 255, 255)))
                {
                    g.DrawString(title, fTitle, white, textX, ty, fmt);
                    g.DrawString(sub, fSub, dim, textX, ty + tz.Height + lineGap, fmt);
                }
            }
            return bmp;
        }
    }

    public static Icon MakeTrayIcon(bool locked, Color accent)
    {
        using (var bmp = new Bitmap(32, 32, PixelFormat.Format32bppArgb))
        {
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                using (var b = new SolidBrush(accent)) g.FillEllipse(b, 1, 1, 30, 30);
                DrawLock(g, new RectangleF(8, 7, 16, 17), locked, Color.White, Color.Empty);
            }
            IntPtr h = bmp.GetHicon();
            Icon icon = (Icon)Icon.FromHandle(h).Clone();
            Native.DestroyIcon(h);
            return icon;
        }
    }

    static void DrawLock(Graphics g, RectangleF r, bool closed, Color c, Color hole)
    {
        float w = r.Width, h = r.Height;
        var body = new RectangleF(r.X + w * 0.14f, r.Y + h * 0.44f, w * 0.72f, h * 0.54f);
        float pw = Math.Max(1.5f, w * 0.12f);
        float sw = w * 0.44f;
        float sx = r.X + (w - sw) / 2f;
        float lift = closed ? 0 : h * 0.12f;
        float sy = r.Y + pw / 2f - lift + (closed ? 0 : h * 0.04f);
        float midY = sy + sw / 2f;

        using (var pen = new Pen(c, pw))
        using (var shackle = new GraphicsPath())
        {
            pen.StartCap = LineCap.Round;
            pen.EndCap = LineCap.Round;
            shackle.AddLine(sx, body.Y + pw, sx, midY);
            shackle.AddArc(sx, sy, sw, sw, 180, 180);
            if (closed) shackle.AddLine(sx + sw, midY, sx + sw, body.Y + pw);
            else shackle.AddLine(sx + sw, midY, sx + sw, midY + h * 0.06f);
            g.DrawPath(pen, shackle);
        }
        using (var path = RoundRect(body, w * 0.14f))
        using (var b = new SolidBrush(c))
            g.FillPath(b, path);
        if (!hole.IsEmpty)
        {
            float k = w * 0.16f;
            using (var b = new SolidBrush(hole))
                g.FillEllipse(b, body.X + (body.Width - k) / 2f, body.Y + (body.Height - k) / 2f, k, k);
        }
    }

    static GraphicsPath RoundRect(RectangleF r, float radius)
    {
        float d = Math.Min(radius * 2, Math.Min(r.Width, r.Height));
        var p = new GraphicsPath();
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }
}

static class Native
{
    public delegate IntPtr LowLevelProc(int nCode, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", SetLastError = true)]
    public static extern IntPtr SetWindowsHookEx(int idHook, LowLevelProc lpfn, IntPtr hMod, uint dwThreadId);
    [DllImport("user32.dll")] public static extern bool UnhookWindowsHookEx(IntPtr hhk);
    [DllImport("user32.dll")] public static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr GetModuleHandle(string name);
    [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
    [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);
    [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr hWnd, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll")] public static extern IntPtr GetDC(IntPtr hWnd);
    [DllImport("user32.dll")] public static extern int ReleaseDC(IntPtr hWnd, IntPtr hdc);
    [DllImport("user32.dll")] public static extern bool DestroyIcon(IntPtr hIcon);
    [DllImport("gdi32.dll")] public static extern IntPtr CreateCompatibleDC(IntPtr hdc);
    [DllImport("gdi32.dll")] public static extern bool DeleteDC(IntPtr hdc);
    [DllImport("gdi32.dll")] public static extern IntPtr SelectObject(IntPtr hdc, IntPtr obj);
    [DllImport("gdi32.dll")] public static extern bool DeleteObject(IntPtr obj);

    [StructLayout(LayoutKind.Sequential)] public struct POINT { public int x, y; }
    [StructLayout(LayoutKind.Sequential)] public struct SIZE { public int cx, cy; }
    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    public struct BLENDFUNCTION { public byte BlendOp, BlendFlags, SourceConstantAlpha, AlphaFormat; }

    [DllImport("user32.dll")]
    public static extern bool UpdateLayeredWindow(IntPtr hwnd, IntPtr hdcDst, ref POINT pptDst, ref SIZE psize,
        IntPtr hdcSrc, ref POINT pptSrc, int crKey, ref BLENDFUNCTION pblend, int dwFlags);
}
