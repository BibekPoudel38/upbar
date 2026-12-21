using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Threading;

// Pointer magnifier: hold Left Ctrl + Left Alt and a round lens opens around the pointer, showing what's under it
// zoomed (Windows Magnification API, drawn by DWM). Scroll while holding to change the zoom; let go to close.
// Runs on its own thread with its own keyboard hook, so it costs nothing until the keys are held. Left Alt is
// required (not any Alt) so AltGr, which Windows sends as Ctrl + Right Alt, never opens it.
static class Lens
{
    delegate IntPtr WndProc(IntPtr h, uint msg, IntPtr w, IntPtr l);
    delegate IntPtr HookProc(int code, IntPtr w, IntPtr l);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct WNDCLASSEX { public int cbSize, style; public WndProc lpfnWndProc; public int cbClsExtra, cbWndExtra; public IntPtr hInstance, hIcon, hCursor, hbrBackground; public string lpszMenuName, lpszClassName; public IntPtr hIconSm; }
    [StructLayout(LayoutKind.Sequential)] struct MSG { public IntPtr hwnd; public uint message; public IntPtr wParam, lParam; public uint time; public int x, y; }
    [StructLayout(LayoutKind.Sequential)] struct PT { public int x, y; }
    [StructLayout(LayoutKind.Sequential)] struct SZ { public int cx, cy; }
    [StructLayout(LayoutKind.Sequential)] struct BLEND { public byte op, flags, alpha, format; }
    [StructLayout(LayoutKind.Sequential)] struct MAGTRANSFORM { public float m00, m01, m02, m10, m11, m12, m20, m21, m22; }
    [StructLayout(LayoutKind.Sequential)] struct KBD { public int vk, scan, flags, time; public IntPtr extra; }
    [StructLayout(LayoutKind.Sequential)] struct MOUSE { public PT pt; public int data, flags, time; public IntPtr extra; }

    [DllImport("Magnification.dll")] static extern bool MagInitialize();
    [DllImport("Magnification.dll")] static extern bool MagUninitialize();
    [DllImport("Magnification.dll")] static extern bool MagSetWindowSource(IntPtr h, Native.RECT r);
    [DllImport("Magnification.dll")] static extern bool MagSetWindowTransform(IntPtr h, ref MAGTRANSFORM t);
    [DllImport("Magnification.dll")] static extern bool MagSetWindowFilterList(IntPtr h, int mode, int count, IntPtr[] list);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern ushort RegisterClassEx(ref WNDCLASSEX c);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr CreateWindowEx(int ex, string cls, string title, uint style, int x, int y, int w, int h, IntPtr parent, IntPtr menu, IntPtr inst, IntPtr param);
    [DllImport("user32.dll")] static extern bool DestroyWindow(IntPtr h);
    [DllImport("user32.dll")] static extern IntPtr DefWindowProc(IntPtr h, uint msg, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] static extern bool SetLayeredWindowAttributes(IntPtr h, uint key, byte alpha, uint flags);
    [DllImport("user32.dll")] static extern bool UpdateLayeredWindow(IntPtr h, IntPtr dst, ref PT pos, ref SZ size, IntPtr src, ref PT srcPos, uint key, ref BLEND b, uint flags);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr h, int cmd);
    [DllImport("user32.dll")] static extern int SetWindowRgn(IntPtr h, IntPtr rgn, bool redraw);
    [DllImport("user32.dll")] static extern bool InvalidateRect(IntPtr h, IntPtr r, bool erase);
    [DllImport("user32.dll")] static extern bool GetCursorPos(out PT p);
    [DllImport("user32.dll")] static extern bool PeekMessage(out MSG m, IntPtr h, uint min, uint max, uint remove);
    [DllImport("user32.dll")] static extern bool TranslateMessage(ref MSG m);
    [DllImport("user32.dll")] static extern IntPtr DispatchMessage(ref MSG m);
    [DllImport("user32.dll")] static extern uint MsgWaitForMultipleObjects(uint n, IntPtr[] handles, bool all, uint ms, uint mask);
    [DllImport("user32.dll")] static extern bool PostThreadMessage(uint thread, uint msg, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] static extern IntPtr SetWindowsHookEx(int id, HookProc proc, IntPtr mod, uint thread);
    [DllImport("user32.dll")] static extern bool UnhookWindowsHookEx(IntPtr h);
    [DllImport("user32.dll")] static extern IntPtr CallNextHookEx(IntPtr h, int code, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr h);
    [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr h, IntPtr dc);
    [DllImport("gdi32.dll")] static extern IntPtr CreateEllipticRgn(int l, int t, int r, int b);
    [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr dc, IntPtr obj);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr obj);
    [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr dc);
    [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
    [DllImport("kernel32.dll")] static extern IntPtr GetModuleHandle(string name);
    [DllImport("dwmapi.dll")] static extern int DwmFlush();
    [DllImport("user32.dll")] static extern IntPtr SetThreadDpiAwarenessContext(IntPtr ctx);

    const int LCtrl = 0xA2, LAlt = 0xA4, OpenDelayMs = 180;
    public const int MinZoom = 125, MaxZoom = 500, ZoomStep = 25; // percent

    static Thread thread;
    static uint threadId;
    static Color ringColor;
    static int diameter;
    public static int Zoom = 200;           // percent; changed by scrolling while open
    public static Action<int> ZoomChanged;  // called on the lens thread when the lens closes after a zoom change

    // UI thread. on: the setting; accent: the ring colour; scale: display scale (1 = 96 dpi).
    public static void Enable(bool on, Color accent, float scale)
    {
        int d = (int)Math.Round(180 * scale);
        if (thread != null && (!on || accent != ringColor || d != diameter)) { PostThreadMessage(threadId, 0x12, IntPtr.Zero, IntPtr.Zero); thread.Join(1000); thread = null; } // WM_QUIT
        if (!on || thread != null) return;
        ringColor = accent; diameter = d;
        var ready = new ManualResetEvent(false);
        thread = new Thread(() => Run(ready)) { IsBackground = true, Name = "Lens" };
        thread.Start();
        ready.WaitOne(1000); // threadId is set before PostThreadMessage can be needed
    }

    // ---- lens thread
    static IntPtr host, mag, ring, kbHook, mouseHook;
    static WndProc wndProc = DefWindowProc;
    static HookProc kbProc = OnKey, mouseProc = OnMouse;
    static bool ctrl, alt, spoilt, open;
    static int armedAt, zoomAtOpen, drawnZoom; // TickCount when both keys went down (0: not armed)

    static void Run(ManualResetEvent ready)
    {
        threadId = GetCurrentThreadId();
        ready.Set();
        // Per-monitor aware: the app is only system-DPI aware, so on a screen with another scale the pointer
        // position and window placement are scaled while the magnifier reads raw pixels, and the lens shows the wrong spot.
        try { SetThreadDpiAwarenessContext((IntPtr)(-4)); } catch (EntryPointNotFoundException) { } // PER_MONITOR_AWARE_V2; Windows 10 1703+
        if (!MagInitialize()) return;
        try
        {
            var inst = GetModuleHandle(null);
            var wc = new WNDCLASSEX { cbSize = Marshal.SizeOf(typeof(WNDCLASSEX)), lpfnWndProc = wndProc, hInstance = inst, lpszClassName = "UpbarLens" };
            RegisterClassEx(ref wc); // fails harmlessly when a previous lens thread registered it
            const int ex = 0x8 | 0x80000 | 0x20 | 0x80 | 0x8000000; // TOPMOST | LAYERED | TRANSPARENT | TOOLWINDOW | NOACTIVATE
            int pad = Pad, D = diameter;
            host = CreateWindowEx(ex, "UpbarLens", "", 0x80000000, 0, 0, D, D, IntPtr.Zero, IntPtr.Zero, inst, IntPtr.Zero); // WS_POPUP
            SetLayeredWindowAttributes(host, 0, 255, 2); // LWA_ALPHA: the magnifier needs a layered host
            mag = CreateWindowEx(0, "Magnifier", "", 0x40000000 | 0x10000000, 0, 0, D, D, host, IntPtr.Zero, inst, IntPtr.Zero); // WS_CHILD | WS_VISIBLE
            SetWindowRgn(host, CreateEllipticRgn(0, 0, D + 1, D + 1), false); // the system owns the region now
            ring = CreateWindowEx(ex, "UpbarLens", "", 0x80000000, 0, 0, D + 2 * pad, D + 2 * pad, IntPtr.Zero, IntPtr.Zero, inst, IntPtr.Zero);
            DrawRing();
            MagSetWindowFilterList(mag, 0, 2, new[] { host, ring }); // MW_FILTERMODE_EXCLUDE: never magnify the lens itself
            kbHook = SetWindowsHookEx(13, kbProc, inst, 0); // WH_KEYBOARD_LL: only Left Ctrl / Left Alt are acted on
            while (true)
            {
                if (open) { DwmFlush(); Frame(); } // one frame per display refresh, only while the keys are held
                else
                {
                    uint wait = armedAt == 0 ? 0xFFFFFFFF : (uint)Math.Max(0, OpenDelayMs - (Environment.TickCount - armedAt));
                    MsgWaitForMultipleObjects(0, null, false, wait, 0x04FF); // QS_ALLINPUT: sleeps until a key or the delay
                    if (armedAt != 0 && Environment.TickCount - armedAt >= OpenDelayMs) { armedAt = 0; Show(); }
                }
                MSG m;
                while (PeekMessage(out m, IntPtr.Zero, 0, 0, 1))
                {
                    if (m.message == 0x12) return; // WM_QUIT from Enable(false)
                    TranslateMessage(ref m); DispatchMessage(ref m);
                }
            }
        }
        finally
        {
            Hide();
            if (kbHook != IntPtr.Zero) { UnhookWindowsHookEx(kbHook); kbHook = IntPtr.Zero; }
            if (ring != IntPtr.Zero) DestroyWindow(ring);
            if (host != IntPtr.Zero) DestroyWindow(host); // takes the magnifier child with it
            host = mag = ring = IntPtr.Zero;
            ctrl = alt = spoilt = false; armedAt = 0;
            MagUninitialize();
        }
    }

    static int Pad { get { return Math.Max(4, diameter / 30); } }

    static void Show()
    {
        if (open) return;
        open = true;
        zoomAtOpen = Zoom;
        mouseHook = SetWindowsHookEx(14, mouseProc, GetModuleHandle(null), 0); // WH_MOUSE_LL, only while open: scroll = zoom
        Frame();
        ShowWindow(host, 4); ShowWindow(ring, 4); // SW_SHOWNOACTIVATE
    }

    static void Hide()
    {
        if (!open) return;
        open = false;
        if (mouseHook != IntPtr.Zero) { UnhookWindowsHookEx(mouseHook); mouseHook = IntPtr.Zero; }
        ShowWindow(ring, 0); ShowWindow(host, 0);
        if (Zoom != zoomAtOpen && ZoomChanged != null) ZoomChanged(Zoom);
    }

    static void Frame()
    {
        if (drawnZoom != Zoom) DrawRing(); // the gauge follows the wheel
        PT p;
        if (!GetCursorPos(out p)) return;
        int D = diameter, pad = Pad;
        float z = Zoom / 100f;
        var t = new MAGTRANSFORM { m00 = z, m11 = z, m22 = 1 };
        MagSetWindowTransform(mag, ref t);
        int src = (int)Math.Round(D / z);
        MagSetWindowSource(mag, new Native.RECT { l = p.x - src / 2, t = p.y - src / 2, r = p.x - src / 2 + src, b = p.y - src / 2 + src });
        const uint flags = 0x1 | 0x10; // NOSIZE | NOACTIVATE
        SetWindowPos(host, (IntPtr)(-1), p.x - D / 2, p.y - D / 2, 0, 0, flags);
        SetWindowPos(ring, (IntPtr)(-1), p.x - D / 2 - pad, p.y - D / 2 - pad, 0, 0, flags);
        InvalidateRect(mag, IntPtr.Zero, false);
    }

    // The frame: a soft shadow and an accent rim over the lens's hard-edged region.
    static void DrawRing()
    {
        int pad = Pad, S = diameter + 2 * pad;
        using (var b = new Bitmap(S, S, PixelFormat.Format32bppPArgb))
        {
            using (var g = Graphics.FromImage(b))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                float w = Math.Max(2f, diameter / 70f);
                for (int i = 3; i >= 1; i--)
                    using (var sh = new Pen(Color.FromArgb(28, 0, 0, 0), w + i * pad / 2f)) g.DrawEllipse(sh, pad, pad, diameter, diameter);
                using (var rim = new Pen(ringColor, w)) g.DrawEllipse(rim, pad, pad, diameter, diameter);
                using (var inner = new Pen(Color.FromArgb(90, 255, 255, 255), 1f)) g.DrawEllipse(inner, pad + w, pad + w, diameter - 2 * w, diameter - 2 * w);

                // Zoom gauge: a circular progress arc just inside the rim (MinZoom empty .. MaxZoom full), and a label pill.
                float tw = Math.Max(3f, diameter / 40f), inset = w + tw * 1.4f;
                var arc = new RectangleF(pad + inset, pad + inset, diameter - 2 * inset, diameter - 2 * inset);
                using (var under = new Pen(Color.FromArgb(70, 0, 0, 0), tw + 2)) g.DrawEllipse(under, arc);
                using (var track = new Pen(Color.FromArgb(80, 255, 255, 255), tw)) g.DrawEllipse(track, arc);
                float sweep = 360f * GaugeFraction(drawnZoom = Zoom);
                if (sweep > 0.5f)
                    using (var fill = new Pen(ringColor, tw) { StartCap = LineCap.Round, EndCap = LineCap.Round }) g.DrawArc(fill, arc, -90, sweep);
                string label = (Zoom / 100f).ToString("0.##") + "\u00D7";
                using (var f = new Font("Segoe UI Semibold", Math.Max(8f, diameter / 15f), GraphicsUnit.Pixel))
                {
                    var ts = g.MeasureString(label, f);
                    float pw = ts.Width + f.Size * 0.6f, ph = ts.Height + f.Size * 0.1f;
                    var pill = new RectangleF(pad + (diameter - pw) / 2, pad + diameter - inset - tw - ph - diameter / 30f, pw, ph);
                    using (var path = new GraphicsPath())
                    {
                        path.AddArc(pill.X, pill.Y, ph, ph, 90, 180);
                        path.AddArc(pill.Right - ph, pill.Y, ph, ph, 270, 180);
                        path.CloseFigure();
                        using (var bg = new SolidBrush(Color.FromArgb(170, 20, 20, 24))) g.FillPath(bg, path);
                    }
                    g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
                    using (var fg = new SolidBrush(Color.White))
                    using (var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                        g.DrawString(label, f, fg, pill, sf);
                }
            }
            IntPtr screen = GetDC(IntPtr.Zero), dc = CreateCompatibleDC(screen), bmp = b.GetHbitmap(Color.FromArgb(0)), old = SelectObject(dc, bmp);
            var pos = new PT(); var size = new SZ { cx = S, cy = S }; var zero = new PT();
            var blend = new BLEND { op = 0, alpha = 255, format = 1 }; // AC_SRC_OVER, AC_SRC_ALPHA
            UpdateLayeredWindow(ring, screen, ref pos, ref size, dc, ref zero, 0, ref blend, 2); // ULW_ALPHA
            SelectObject(dc, old); DeleteObject(bmp); DeleteDC(dc); ReleaseDC(IntPtr.Zero, screen);
        }
    }

    static IntPtr OnKey(int code, IntPtr w, IntPtr l)
    {
        if (code >= 0)
        {
            var k = (KBD)Marshal.PtrToStructure(l, typeof(KBD));
            bool down = w == (IntPtr)0x100 || w == (IntPtr)0x104; // WM_KEYDOWN, WM_SYSKEYDOWN
            if (k.vk == LCtrl) ctrl = down;
            else if (k.vk == LAlt) alt = down;
            else if (down && (ctrl || alt)) spoilt = true; // a shortcut like Ctrl+Alt+T: not for the lens
            if (!ctrl && !alt) spoilt = false;
            bool held = ctrl && alt && !spoilt;
            if (!held) { armedAt = 0; Hide(); }
            else if (!open && armedAt == 0) armedAt = Environment.TickCount | 1;
        }
        return CallNextHookEx(IntPtr.Zero, code, w, l);
    }

    static IntPtr OnMouse(int code, IntPtr w, IntPtr l)
    {
        if (code >= 0 && open && w == (IntPtr)0x20A) // WM_MOUSEWHEEL: zoom instead of scrolling the window below
        {
            var m = (MOUSE)Marshal.PtrToStructure(l, typeof(MOUSE));
            Zoom = Step(Zoom, (short)(m.data >> 16));
            return (IntPtr)1;
        }
        return CallNextHookEx(IntPtr.Zero, code, w, l);
    }

    // How full the zoom gauge is: 0 at MinZoom, 1 at MaxZoom.
    public static float GaugeFraction(int zoom) { return Math.Max(0f, Math.Min(1f, (zoom - MinZoom) / (float)(MaxZoom - MinZoom))); }

    // Next zoom for a wheel delta: one step per notch, within MinZoom..MaxZoom.
    public static int Step(int zoom, int delta)
    {
        if (delta == 0) return zoom;
        return Math.Max(MinZoom, Math.Min(MaxZoom, zoom + (delta > 0 ? ZoomStep : -ZoomStep)));
    }
}
