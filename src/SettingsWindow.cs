using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

// Settings: a sidebar of topics and one scrolling page at a time, each made of titled cards. Choices that are about
// looks are pictures (a live bar preview, cursor, pop-up, size and font tiles). Every change applies live and is
// saved to topbar.ini. The window reopens on the page you used last.
class SettingsWindow : Glass
{
    static readonly int[] Heights = { 26, 30, 36 };
    static readonly int[] DbLevels = { 70, 80, 85, 90, 100 };
    static readonly string[] Pages = { "Appearance", "Top bar", "Cursors", "Pop-ups", "Widgets", "Clock & search", "System" };
    static readonly string[] PageIcons = { G.Theme, G.Bar, G.Mouse, "\uE8A7", G.Tiles, G.ClockIcon, G.Settings };
    static readonly string[] Subtitles =
    {
        "How every UpBar window looks", "Size, see-through and what sits where", "Pointer and text cursor, drawn in your accent",
        "Volume and brightness pop-ups", "Cards on your desktop", "Time format and the search bar", "Startup, backups and updates",
    };
    static int page;
    readonly Config c;
    readonly TopBar bar;
    float x, w, y, segTop;
    Segment seg;
    readonly Dictionary<string, Bitmap> cursorArt = new Dictionary<string, Bitmap>();

    public SettingsWindow(TopBar bar, float s) : base(s)
    {
        Tool = false;
        CloseOnDeactivate = false;
        ShowInTaskbar = true;
        TopMost = false;
        Text = "UpBar settings";
        Icon = TopBar.AppIcon;
        Tint = 215;
        this.bar = bar;
        c = bar.Cfg;
        var wa = Screen.PrimaryScreen.WorkingArea;
        int W = Math.Min((int)(900 * S), wa.Width), H = Math.Min((int)(760 * S), wa.Height);
        Bounds = new Rectangle(wa.X + (wa.Width - W) / 2, wa.Y + (wa.Height - H) / 2, W, H);
        FormClosed += (a, b) => FreeCursorArt();
        Build();
    }

    void Open(int i) { page = i; ResetScroll(); Build(); }
    void Rebuild() { BeginInvoke((Action)Build); } // after the click that asked for it has finished

    static Bitmap logo; // kept for the app's life: ~6 KB
    void Build()
    {
        ClearItems();
        seg = null;
        float pad = 16 * S, side = 220 * S;

        // Sidebar
        // Branding: the app icon, big and centred, with the name under it
        float lw = 72 * S, lx = pad + (side - pad - 8 * S - lw) / 2;
        if (logo == null) logo = Squircles.Monogram((int)lw);
        Add(new Caption { Img = logo, R = new RectangleF(lx, pad, lw, lw) });
        Add(new Caption { Text = "UpBar", Font = Theme.Title, Strong = true, Centered = true, R = new RectangleF(pad, pad + lw + 6 * S, side - pad - 8 * S, 30 * S) });
        float ny = pad + lw + 52 * S;
        for (int i = 0; i < Pages.Length; i++)
        {
            int idx = i;
            Add(new MenuRow { Icon = PageIcons[i], Text = Pages[i], Selected = i == page, R = new RectangleF(pad, ny, side - pad - 8 * S, 40 * S), Click = () => Open(idx) });
            ny += 42 * S;
        }
        Add(new Caption { Text = "UpBar " + Updater.Version, R = new RectangleF(pad + 14 * S, Height - pad - 24 * S, side - 2 * pad, 24 * S) });

        // Header
        x = side + 8 * S;
        w = Width - x - pad - 8 * S; // room for the scrollbar
        Add(new Caption { Text = Pages[page], Font = Theme.Title, Strong = true, R = new RectangleF(x + 6 * S, pad, w - 56 * S, 34 * S) });
        Add(new Caption { Text = Subtitles[page], R = new RectangleF(x + 6 * S, pad + 34 * S, w - 56 * S, 20 * S) });
        Add(new IconBtn { Icon = G.Close, Tip = "Close", R = new RectangleF(Width - pad - 40 * S, pad, 40 * S, 40 * S), Click = Close });
        float top = pad + 64 * S;
        y = top + 4 * S;
        int first = Items.Count;

        switch (page)
        {
            case 0: Appearance(); break;
            case 1: TopBarPage(); break;
            case 2: CursorPage(); break;
            case 3: PopupPage(); break;
            case 4: WidgetPage(); break;
            case 5: ClockPage(); break;
            default: SystemPage(); break;
        }
        if (seg != null) End();

        for (int i = first; i < Items.Count; i++) Items[i].Scrolls = true;
        SetScroll(new RectangleF(x - 6 * S, top, Width - x + 6 * S - 4 * S, Height - top - 10 * S), y + 16 * S);
        Invalidate();
    }

    // ---- Pages ----

    void Appearance()
    {
        Hero();
        Group("Style");
        Add(new StyleGrid { Index = c.GlassStyle, R = Line(StyleGrid.Rows * 104), Changed = i => { bool was = c.GlassStyle == 4; c.GlassStyle = i; c.Apply(); if (was != (i == 4)) Rebuild(); } }); // the glass slider comes and goes
        if (c.GlassStyle == 4)
        {
            Label("Glass transparency");
            Add(new Slider { Value = c.GlassClarity / 100f, R = Line(40), Changed = v => { c.GlassClarity = (int)Math.Round(v * 100); c.Apply(); } });
        }
        Group("Colour and text");
        Add(new SwatchRow { Text = "Accent colour", Value = c.WallAccent ? Color.Empty : c.AccentColor, Tip = "Only changes UpBar; Windows keeps its own accent", R = Line(52), Changed = col => { c.AccentColor = col; c.WallAccent = false; c.Apply(); Rebuild(); } });
        AddToggle("Take the accent from my wallpaper", c.WallAccent, v => { c.WallAccent = v; c.Apply(); Rebuild(); });
        Label("Font");
        Pictures(new[] { "Segoe UI", "Montserrat" }, c.Font, 110, 4, (g, r, i) =>
        {
            g.DrawString("Aa", Theme.Sample(i), Theme.Text, new RectangleF(r.X, r.Y, r.Width, r.Height * 0.7f), Theme.Center);
            g.DrawString("12:45  Tue", Theme.Small, Theme.Dim, new RectangleF(r.X, r.Y + r.Height * 0.6f, r.Width, r.Height * 0.4f), Theme.Center);
        }, i => { c.Font = i; c.Apply(); BeginInvoke((Action)bar.ReopenSettings); }, // this window's own text is built once
        Theme.MontserratAvailable ? null : "Montserrat needs its font files in the fonts folder; until then Segoe UI is used");
    }

    void TopBarPage()
    {
        Hero();
        Group("Shape");
        Label("Height");
        Pictures(new[] { "Compact", "Default", "Tall" }, Math.Max(0, Array.IndexOf(Heights, c.Height)), 96, 0, (g, r, i) =>
        {
            Wall(g, r);
            var b = new RectangleF(r.X, r.Y, r.Width, Heights[i] * 0.55f * S);
            g.FillRectangle(Theme.B(Color.FromArgb(235, 18, 18, 20)), b);
            using (var p = Native.Round(new RectangleF(b.X + 8 * S, b.Y + b.Height * 0.3f, b.Height * 1.2f, b.Height * 0.4f), b.Height * 0.2f)) Native.Fill(g, p, Theme.Accent);
        }, i => { c.Height = Heights[i]; c.Apply(); }, null);
        Label("Transparency");
        Add(new Slider { Value = c.Transparency / 100f, R = Line(40), Changed = v => { c.Transparency = (int)Math.Round(v * 100); c.Apply(); } });
        AddToggle("Floating bar (docks when a window is maximized)", c.Floating, v => { c.Floating = v; c.Apply(); });

        Group("Where things sit");
        var lcr = new[] { "Left", "Center", "Right" };
        Add(new Segmented { Text = "Activities", Options = new[] { "Left", "Center", "Right", "Hidden" }, Index = c.ActivitiesPos, R = Line(52), Changed = i => { c.ActivitiesPos = i; c.Apply(); } });
        Add(new Segmented { Text = "Status icons", Options = lcr, Index = c.StatusPos, R = Line(52), Changed = i => { c.StatusPos = i; c.Apply(); } });
        Add(new Segmented { Text = "Clock", Options = lcr, Index = c.ClockPos, R = Line(52), Changed = i => { c.ClockPos = i; c.Apply(); } });

        Group("In the bar");
        Add(new PicturePicker
        {
            Options = new[] { "File shelf", "Clipboard", "Notes", "Devices", "Media", "Search", "Battery %" },
            Icons = new[] { G.Folder, G.Paste, G.Edit, G.Phone, G.Music, G.Search, "" },
            Cols = 7, R = Line(96),
            IsOn = i => new[] { c.ShowShelf, c.ShowClipboard, c.ShowNotes, c.ShowDevices, c.ShowMedia, c.ShowSearch, c.ShowPercent }[i],
            Toggle = i =>
            {
                switch (i)
                {
                    case 0: c.ShowShelf = !c.ShowShelf; break;
                    case 1: c.ShowClipboard = !c.ShowClipboard; break;
                    case 2: c.ShowNotes = !c.ShowNotes; break;
                    case 3: c.ShowDevices = !c.ShowDevices; break;
                    case 4: c.ShowMedia = !c.ShowMedia; break;
                    case 5: c.ShowSearch = !c.ShowSearch; break;
                    default: c.ShowPercent = !c.ShowPercent; break;
                }
                c.Apply();
            },
        });
        AddToggle("Animate the media visualizer", c.MediaAnim, v => { c.MediaAnim = v; c.Apply(); });
        AddToggle("Network speed (download and upload)", c.ShowNet, v => { c.ShowNet = v; c.Apply(); });
        AddToggle("CPU, GPU and memory use", c.ShowUsage, v => { c.ShowUsage = v; c.Apply(); });

        Group("Windows");
        AddToggle("Traffic lights for maximized windows (close, minimize, restore)", c.WinControls, v => { c.WinControls = v; c.Apply(); });
        AddToggle("Match the app's colour when a window is maximized", c.MatchApp, v => { c.MatchApp = v; c.Apply(); });
        AddToggle("Transparent when no window is maximized", c.ClearBar, v => { c.ClearBar = v; c.Apply(); });
    }

    void CursorPage()
    {
        Group("Colour");
        Pictures(CustomCursors.Names, c.CursorStyle, 110, 0, (g, r, i) =>
        {
            if (i == 0) { DrawSystemArrow(g, r); return; }
            DrawCursor(g, r, "Arrow", i, c.CursorShape, c.TextCursor);
        }, i => { c.CursorStyle = i; c.Apply(); CustomCursors.Apply(i, Theme.Accent); Rebuild(); }, "Hardware Windows cursors (0% CPU); Accent, Minimal and Neon follow your accent colour");

        int st = c.CursorStyle == 0 ? 1 : c.CursorStyle; // Original has no shapes: show them in Dark
        Group("Pointer shape");
        if (c.CursorStyle == 0) Label("Pick a colour other than Original to use these.");
        var shapes = Pictures(CustomCursors.Shapes, c.CursorShape, 110, 0, (g, r, i) => DrawCursor(g, r, "Arrow", st, i, c.TextCursor),
            i => { c.CursorShape = CustomCursors.Shape = i; c.Apply(); CustomCursors.Apply(c.CursorStyle, Theme.Accent); }, null);
        shapes.Dim = c.CursorStyle == 0;
        Group("Text cursor");
        var texts = Pictures(CustomCursors.TextShapes, c.TextCursor, 110, 0, (g, r, i) => DrawCursor(g, r, "IBeam", st, c.CursorShape, i),
            i => { c.TextCursor = CustomCursors.TextShape = i; c.Apply(); CustomCursors.Apply(c.CursorStyle, Theme.Accent); }, null);
        texts.Dim = c.CursorStyle == 0;
        Group("Magnifier");
        AddToggle("Hold Left Ctrl + Left Alt to magnify around the pointer", c.CursorLens, v => { c.CursorLens = v; c.Apply(); });
        Label("Scroll while holding to zoom (" + (c.LensZoom / 100f).ToString("0.##") + "x now). Works with any pointer.");
    }

    void PopupPage()
    {
        Group("Pop-ups");
        AddToggle("Replace Windows' volume and brightness pop-up", c.VolumeOsd, v => { c.VolumeOsd = v; c.Apply(); Rebuild(); });
        bool off = !c.VolumeOsd; // the pictures below only matter with UpBar's pop-ups
        Label("Volume");
        Pictures(VolumeOsd.Styles, c.OsdStyle, 120, 0, (g, r, i) => DrawOsd(g, r, i, G.Speaker), i => { c.OsdStyle = i; c.Apply(); }, null).Dim = off;
        Label("Brightness");
        Pictures(VolumeOsd.Styles, c.BrightStyle, 120, 0, (g, r, i) => DrawOsd(g, r, i, G.Brightness), i => { c.BrightStyle = i; c.Apply(); }, null).Dim = off;
        Label("Position on screen");
        Pictures(VolumeOsd.Positions, c.OsdPos, 110, 0, (g, r, i) =>
        {
            Wall(g, r);
            float l = r.Width * 0.3f, t = 7 * S, m = 6 * S;
            var p = i == 0 ? new RectangleF(r.X + (r.Width - l) / 2, r.Bottom - m - t, l, t) : i == 1 ? new RectangleF(r.X + (r.Width - l) / 2, r.Y + m, l, t)
                  : new RectangleF(i == 2 ? r.X + m : r.Right - m - t, r.Y + (r.Height - r.Height * 0.5f) / 2, t, r.Height * 0.5f);
            using (var path = Native.Round(p, t / 2)) Native.Fill(g, path, Theme.Accent);
        }, i => { c.OsdPos = i; c.Apply(); }, null).Dim = off;
    }

    void WidgetPage()
    {
        Group("Desktop widgets");
        var names = TopBar.WidgetNames;
        Add(new PicturePicker
        {
            Options = new[] { "Clock", "Weather", "Calendar", "System", "App grid", "Devices", "Now playing", "Notes" },
            Icons = new[] { G.ClockIcon, "", "", "", "", G.Phone, G.Music, G.Edit },
            Cols = 4, R = Line(2 * 96 + 10),
            IsOn = i => c.WidgetOn(names[i]),
            Toggle = i => { c.SetW(names[i], "on", c.WidgetOn(names[i]) ? 0 : 1); c.Apply(); },
        });
        Label("Drag widgets anywhere; right-click one for its style and size.");
        AddToggle("Lock widgets in place", c.LockWidgets, v => { c.LockWidgets = v; c.Apply(); });
        Group("Weather");
        Add(new TextField { Value = new System.Text.StringBuilder(c.City), Icon = G.Search, Placeholder = "Weather city, then Enter", Tip = "Sent to Open-Meteo to look up the place", R = Line(52),
                            Submit = v => { c.City = Config.CleanCity(v); c.Apply(); } });
        Add(new Segmented { Text = "Temperature", Options = new[] { "°C", "°F" }, Index = c.Fahrenheit ? 1 : 0, R = Line(52), Changed = i => { c.Fahrenheit = i == 1; c.Apply(); } });
    }

    void ClockPage()
    {
        Group("Clock");
        Pictures(new[] { "12-hour", "24-hour" }, c.Clock24 ? 1 : 0, 100, 4, (g, r, i) =>
            g.DrawString(DateTime.Now.ToString(i == 1 ? "HH:mm" : "h:mm tt"), Theme.Sample(c.Font), Theme.Text, r, Theme.Center),
            i => { c.Clock24 = i == 1; c.Apply(); }, null);
        AddToggle("Show the date (" + DateTime.Now.ToString("ddd d MMM") + ")", c.ShowDate, v => { c.ShowDate = v; c.Apply(); });

        Group("Search");
        AddToggle("Search bar in the center", c.ShowSearch, v => { c.ShowSearch = v; c.Apply(); });
        Add(new ChoiceRow { Text = "Search with", Options = SearchPopup.Names, Index = c.SearchEngine, R = Line(52), Changed = i => { c.SearchEngine = i; c.Apply(); Rebuild(); } });
        if (c.SearchEngine == 7)
            Add(new TextField { Value = new System.Text.StringBuilder(c.SearchUrl), Icon = G.Search, Placeholder = "https://example.com/search?q=%s, then Enter", Tip = "%s is replaced by what you type", R = Line(52),
                                Submit = v => { v = v.Trim(); if ((v.StartsWith("https://") || v.StartsWith("http://")) && v.Contains("%s")) { c.SearchUrl = v; c.Apply(); } else MessageBox.Show(this, "The address needs to start with https:// and contain %s where the search goes.", "UpBar"); } });
    }

    void SystemPage()
    {
        Group("General");
        AddToggle("Start with Windows", Config.StartWithWindows, v => Config.StartWithWindows = v);
        AddToggle("Smart suggestions in the bar", c.SmartHints, v => { c.SmartHints = v; c.Apply(); });
        AddToggle("Show battery percentage", c.ShowPercent, v => { c.ShowPercent = v; c.Apply(); });
        int db = 0;
        for (int i = 1; i < DbLevels.Length; i++) if (Math.Abs(DbLevels[i] - c.DbAlert) < Math.Abs(DbLevels[db] - c.DbAlert)) db = i;
        Add(new Segmented { Text = "Loud sound warning", Options = Array.ConvertAll(DbLevels, v => v + " dB"), Index = db, Tip = "The sound level meter in quick settings warns above this. 85 dB for long stretches starts to harm hearing.", R = Line(52),
                            Changed = i => { c.DbAlert = DbMeter.Alert = DbLevels[i]; c.Apply(); } });
        AddToggle("Connect to my phone over Wi-Fi (the free KDE Connect app)", c.PhoneLink, v => { c.PhoneLink = v; c.Apply(); });

        if (!App.Packaged) { // Store build: Explorer can't see a package's virtualized icon files
        Group("App icons");
        Add(new Segmented { Text = "Shortcut icons", Options = new[] { "Original", "Squircle" }, Index = Squircles.Applied ? 1 : 0, Tip = "Tinted squircles for shortcuts on your desktop and in your Start menu. Original puts every icon back.", R = Line(52),
                            Changed = i => { Cursor = Cursors.WaitCursor; if (i == 1) Squircles.Apply(); else Squircles.Undo(); Cursor = Cursors.Default; } });
        Add(new MenuRow { Icon = G.Restart, Text = "Update squircles for new shortcuts", Compact = true, R = Line(40), Click = () => { Cursor = Cursors.WaitCursor; Squircles.Apply(); Cursor = Cursors.Default; } });
        }

        Group("Backup");
        Add(new MenuRow { Icon = "", Text = "Back up settings, app grid and notes…", Compact = true, R = Line(40), Click = SaveBackup });
        Add(new MenuRow { Icon = G.Restart, Text = "Restore from a backup…", Compact = true, R = Line(40), Click = RestoreBackup });
        Add(new MenuRow { Icon = G.Delete, Text = "Reset all settings…", Compact = true, R = Line(40), Click = ResetAll });

        Group("Updates");
        if (App.Packaged) Add(new MenuRow { Icon = "", Text = "Updates come from the Microsoft Store", Compact = true, R = Line(40), Click = () => Shell.Open("ms-windows-store://downloadsandupdates") }); // Store policy: no self-updating
        else Add(new MenuRow { Icon = "", Text = Updater.Status, Compact = true, R = Line(40), Click = CheckUpdate });
    }

    // ---- Pictures ----

    // A small stand-in screen: the wallpaper the pictures sit on.
    static void Wall(Graphics g, RectangleF r)
    {
        using (var b = new LinearGradientBrush(r, Theme.Mix(Theme.Accent, Color.Black, 0.35f), Color.FromArgb(44, 30, 80), LinearGradientMode.ForwardDiagonal)) g.FillRectangle(b, r);
    }

    void DrawOsd(Graphics g, RectangleF r, int style, string icon)
    {
        Wall(g, r);
        var card = Color.FromArgb(235, 24, 24, 28);
        var white = Theme.B(Color.White);
        float cx = r.X + r.Width / 2, cy = r.Y + r.Height / 2;
        if (style == 0) // ring
        {
            float d = r.Height * 0.66f;
            var o = new RectangleF(cx - d / 2, cy - d / 2, d, d);
            g.FillEllipse(Theme.B(card), o);
            var ring = RectangleF.Inflate(o, -5 * S, -5 * S);
            using (var pen = new Pen(Color.FromArgb(60, 255, 255, 255), 4 * S)) g.DrawArc(pen, ring, 0, 360);
            using (var pen = new Pen(Theme.Accent, 4 * S) { StartCap = LineCap.Round, EndCap = LineCap.Round }) g.DrawArc(pen, ring, -90, 240);
            g.DrawString(icon, Theme.Icon, white, o, Theme.Center);
        }
        else if (style == 1) // bar
        {
            var o = new RectangleF(cx - r.Width * 0.38f, cy - 13 * S, r.Width * 0.76f, 26 * S);
            using (var p = Native.Round(o, o.Height / 2)) Native.Fill(g, p, card);
            g.DrawString(icon, Theme.IconSmall, white, new RectangleF(o.X + 8 * S, o.Y, 14 * S, o.Height), Theme.Center);
            var t = new RectangleF(o.X + 28 * S, cy - 3 * S, o.Width - 40 * S, 6 * S);
            using (var p = Native.Round(t, 3 * S)) Native.Fill(g, p, Color.FromArgb(60, 255, 255, 255));
            using (var p = Native.Round(new RectangleF(t.X, t.Y, t.Width * 0.65f, t.Height), 3 * S)) Native.Fill(g, p, Theme.Accent);
        }
        else // vertical
        {
            var o = new RectangleF(cx - 13 * S, r.Y + 6 * S, 26 * S, r.Height - 12 * S);
            using (var p = Native.Round(o, 13 * S)) Native.Fill(g, p, card);
            var t = new RectangleF(cx - 3 * S, o.Y + 10 * S, 6 * S, o.Height - 36 * S);
            using (var p = Native.Round(t, 3 * S)) Native.Fill(g, p, Color.FromArgb(60, 255, 255, 255));
            using (var p = Native.Round(new RectangleF(t.X, t.Bottom - t.Height * 0.65f, t.Width, t.Height * 0.65f), 3 * S)) Native.Fill(g, p, Theme.Accent);
            g.DrawString(icon, Theme.IconSmall, white, new RectangleF(o.X, o.Bottom - 24 * S, o.Width, 20 * S), Theme.Center);
        }
    }

    // A cursor bitmap, kept while the window is open (keyed by everything that changes how it looks).
    void DrawCursor(Graphics g, RectangleF r, string role, int style, int shape, int text)
    {
        var accent = Theme.Accent;
        int size = (int)(r.Height * 1.15f);
        string key = role + style + "|" + shape + "|" + text + "|" + accent.ToArgb() + "|" + size;
        Bitmap b;
        if (!cursorArt.TryGetValue(key, out b)) // scaled once: rescaling fifteen of them every frame cost ~10 ms
        {
            if (cursorArt.Count > 40) FreeCursorArt(); // the accent changed a few times
            b = new Bitmap(size, size, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
            b.SetResolution(g.DpiX, g.DpiY);
            using (var full = CustomCursors.Preview(role, style, shape, text, accent))
            using (var bg = Graphics.FromImage(b)) { bg.InterpolationMode = InterpolationMode.HighQualityBicubic; bg.DrawImage(full, 0, 0, size, size); }
            cursorArt[key] = b;
        }
        bool centred = role == "IBeam" || shape == 4;
        float bx = r.X + r.Width / 2 - size * (centred ? 0.5f : 0.38f), by = r.Y + r.Height / 2 - size * (centred ? 0.5f : 0.42f);
        g.DrawImageUnscaled(b, (int)bx, (int)by);
    }

    // Windows' own arrow, drawn rather than taken from the system (which shows whatever cursor is in use).
    static void DrawSystemArrow(Graphics g, RectangleF r)
    {
        float size = r.Height * 1.15f, k = size / 128, bx = r.X + r.Width / 2 - size * 0.38f, by = r.Y + r.Height / 2 - size * 0.42f;
        var pts = new[] { new PointF(16, 12), new PointF(16, 92), new PointF(36, 74), new PointF(50, 104), new PointF(64, 98), new PointF(50, 68), new PointF(76, 66) };
        for (int i = 0; i < pts.Length; i++) pts[i] = new PointF(bx + pts[i].X * k, by + pts[i].Y * k);
        g.FillPolygon(Brushes.White, pts);
        using (var pen = new Pen(Color.Black, 4 * k) { LineJoin = LineJoin.Round }) g.DrawPolygon(pen, pts);
    }

    void FreeCursorArt() { foreach (var b in cursorArt.Values) b.Dispose(); cursorArt.Clear(); }

    // ---- Layout helpers ----

    void Hero() { Add(new BarPreview { Cfg = c, R = new RectangleF(x, y, w, 170 * S) }); y += 178 * S; }

    void Group(string title)
    {
        if (seg != null) End();
        y += 8 * S;
        Add(new Caption { Text = title, Font = Theme.Body, Strong = true, R = new RectangleF(x + 8 * S, y, w - 16 * S, 30 * S) });
        y += 32 * S;
        Begin();
    }

    void Label(string text) { Add(new Caption { Text = text, Font = Theme.Body, Brush = Theme.Text, R = Line(32) }); }

    PicturePicker Pictures(string[] options, int index, float h, int cols, Action<Graphics, RectangleF, int> draw, Action<int> changed, string tip)
    {
        var p = Add(new PicturePicker { Options = options, Index = index, Cols = cols, Draw = draw, Changed = changed, Tip = tip, R = Line(h) });
        y += 6 * S;
        return p;
    }

    void Begin() { segTop = y; seg = Add(new Segment()); y += 8 * S; }

    RectangleF Line(float h) { var r = new RectangleF(x + 16 * S, y, w - 32 * S, h * S); y += h * S; return r; }

    void End() { y += 8 * S; seg.R = new RectangleF(x, segTop, w, y - segTop); seg = null; }

    void AddToggle(string text, bool on, Action<bool> set) { Add(new Toggle { Text = text, On = on, R = Line(48), Changed = set }); }

    // ---- Actions ----

    void CheckUpdate()
    {
        Action refresh = () => { try { if (IsHandleCreated && !IsDisposed) BeginInvoke((Action)Build); } catch (InvalidOperationException) { } };
        if (Updater.LatestTag != null) Updater.Install(refresh);
        else Updater.Check(refresh);
    }

    void SaveBackup()
    {
        using (var d = new SaveFileDialog { Title = "Back up UpBar", Filter = "UpBar backup|*.zip", FileName = "UpBar backup " + DateTime.Now.ToString("yyyy-MM-dd") + ".zip" })
        {
            if (d.ShowDialog(this) != DialogResult.OK) return;
            try { int n = Backup.Save(d.FileName); MessageBox.Show(this, "Saved " + n + " files to " + d.FileName, "UpBar"); }
            catch (Exception e) { MessageBox.Show(this, "Couldn't save the backup: " + e.Message, "UpBar"); }
        }
    }

    void RestoreBackup()
    {
        using (var d = new OpenFileDialog { Title = "Restore UpBar", Filter = "UpBar backup|*.zip" })
        {
            if (d.ShowDialog(this) != DialogResult.OK) return;
            int n;
            try { n = Backup.Restore(d.FileName); }
            catch (Exception e) { MessageBox.Show(this, "Couldn't read that backup: " + e.Message, "UpBar"); return; }
            bar.Restored();
            MessageBox.Show(this, "Restored " + n + " files. Your previous settings are in topbar.ini.before-restore.", "UpBar");
            BeginInvoke((Action)bar.ReopenSettings); // this window shows the restored settings
        }
    }

    void ResetAll()
    {
        if (MessageBox.Show(this, "Put every UpBar setting back to how it came, widget positions included? Your notes, clipboard pins and app grid stay. A backup first is a good idea.",
                            "UpBar", MessageBoxButtons.OKCancel, MessageBoxIcon.Warning) != DialogResult.OK) return;
        c.Reset();
        c.Apply();
        CustomCursors.Shape = CustomCursors.TextShape = 0;
        CustomCursors.Apply(c.CursorStyle, Theme.Accent);
        bar.Restored(); // closes widgets and makes everything follow
        BeginInvoke((Action)bar.ReopenSettings);
    }

    // Drag the window by its header strip.
    protected override void WndProc(ref Message m)
    {
        base.WndProc(ref m);
        if (m.Msg != 0x84 || (int)m.Result != 1) return; // WM_NCHITTEST on client area
        long lp = m.LParam.ToInt64();
        var p = PointToClient(new Point((short)(lp & 0xFFFF), (short)((lp >> 16) & 0xFFFF)));
        if (p.Y < 64 * S && p.X < Width - 72 * S) m.Result = (IntPtr)2; // HTCAPTION
    }
}
