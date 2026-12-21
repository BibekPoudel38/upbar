using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;

// Material Symbols drawn as vector paths in place of Segoe Fluent glyphs: the code keeps using G.* glyph strings, and
// Symbols.Draw swaps in the matching Material icon at paint time (anything unmapped, e.g. battery levels, stays a glyph).
static partial class Symbols
{
    static readonly string[,] Pairs =
    {
        { G.Wifi, "wifi" }, { G.Wifi1, "wifi" }, { G.Wifi2, "wifi" }, { G.Wifi3, "wifi" }, { G.Bluetooth, "bluetooth" }, { G.Cast, "cast" },
        { G.Speed, "speed" }, { G.Share, "share" }, { G.Speaker, "speaker" }, { G.Headphones, "headphones" }, { G.Mic, "mic" },
        { G.MicOff, "mic_off" }, { G.Camera, "videocam" }, { G.Theme, "contrast" }, { G.Sleep, "bedtime" }, { G.NightLight, "nightlight" },
        { "\uE709", "flight" }, { "\uE88A", "wifi_tethering" }, { "\uE767", "graphic_eq" }, { G.Keyboard, "keyboard" }, { "\uE81D", "location_on" },
        { "\uE7A8", "screenshot_region" }, { "\uE7F4", "desktop_windows" }, { "\uE7F0", "closed_caption" }, { G.Brightness, "brightness_medium" },
        { "\uE993", "volume_mute" }, { "\uE994", "volume_down" }, { "\uE995", "volume_up" }, { G.Mute, "volume_off" },
        { G.Power, "power_settings_new" }, { G.Lock, "lock" }, { G.SignOut, "logout" }, { G.Restart, "restart_alt" }, { G.Close, "close" },
        { G.Settings, "settings" }, { G.Edit, "edit" }, { G.Check, "check" }, { G.Up, "keyboard_arrow_up" }, { G.Down, "keyboard_arrow_down" },
        { G.Folder, "folder" }, { G.Phone, "smartphone" }, { "\uEC3B", "signal_cellular_alt" }, { "\uEE65", "do_not_disturb_on" },
        { "\uE7AD", "screen_rotation" }, { "\uE83E", "battery_saver" }, { "\uE724", "send" }, { "\uEA8F", "notifications" },
        { G.Visible, "visibility" }, { G.Hidden, "visibility_off" }, { G.Add, "add" }, { G.Search, "search" },
        { G.Paste, "content_paste" }, { "\uE71B", "link" }, { "\uF0E3", "link_off" }, { "\uEA8E", "ring_volume" },
        { G.Bar, "toolbar" }, { G.Mouse, "mouse" }, { G.Tiles, "widgets" }, { G.ClockIcon, "schedule" }, { G.Music, "music_note" }, { "\uE8A7", "picture_in_picture" },
    };
    static readonly Dictionary<string, string> ByGlyph = Map();
    static Dictionary<string, string> Map()
    {
        var m = new Dictionary<string, string>();
        for (int k = 0; k < Pairs.GetLength(0); k++) if (!m.ContainsKey(Pairs[k, 0])) m[Pairs[k, 0]] = Pairs[k, 1]; // first wins; the self-test flags clashes
        return m;
    }
    static readonly Dictionary<string, GraphicsPath> cache = new Dictionary<string, GraphicsPath>();

    public static bool Has(string glyph) { return glyph != null && ByGlyph.ContainsKey(glyph); }

    // Draws `glyph` where g.DrawString(glyph, font, brush, r, fmt) would have, at the font's size.
    public static void Draw(Graphics g, string glyph, Font font, Brush brush, RectangleF r, StringFormat fmt)
    {
        string name;
        GraphicsPath p;
        if (glyph == null || !ByGlyph.TryGetValue(glyph, out name) || (p = Path(name)) == null) { g.DrawString(glyph, font, brush, r, fmt); return; }
        float size = font.SizeInPoints / 72f * g.DpiY * 1.2f; // Material's 24 px box holds a ~20 px glyph: a touch larger matches Fluent's weight
        float x = fmt.Alignment == StringAlignment.Center ? r.X + (r.Width - size) / 2 : fmt.Alignment == StringAlignment.Far ? r.Right - size : r.X;
        float y = fmt.LineAlignment == StringAlignment.Center ? r.Y + (r.Height - size) / 2 : fmt.LineAlignment == StringAlignment.Far ? r.Bottom - size : r.Y;
        var st = g.Save();
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TranslateTransform(x, y);
        g.ScaleTransform(size / 960f, size / 960f);
        g.FillPath(brush, p);
        g.Restore(st);
    }

    static GraphicsPath Path(string name)
    {
        GraphicsPath p;
        if (cache.TryGetValue(name, out p)) return p;
        string d;
        p = Data.TryGetValue(name, out d) ? Parse(d) : null;
        cache[name] = p;
        return p;
    }

    // SVG path data with the commands Material Symbols use: M L H V Q T Z (and lower case), y shifted so the
    // viewBox "0 -960 960 960" starts at 0. Quadratic curves become cubic Béziers.
    public static GraphicsPath Parse(string d)
    {
        var p = new GraphicsPath(FillMode.Winding);
        int i = 0;
        char cmd = ' ';
        float cx = 0, cy = 0, sx = 0, sy = 0, qx = 0, qy = 0; // current point, subpath start, last quadratic control point
        bool lastQ = false;
        Func<float> num = () =>
        {
            while (i < d.Length && (d[i] == ' ' || d[i] == ',')) i++;
            int s = i;
            if (i < d.Length && (d[i] == '-' || d[i] == '+')) i++;
            bool dot = false;
            while (i < d.Length && (char.IsDigit(d[i]) || (d[i] == '.' && !dot))) { if (d[i] == '.') dot = true; i++; }
            if (i < d.Length && (d[i] == 'e' || d[i] == 'E')) { i++; if (d[i] == '-' || d[i] == '+') i++; while (i < d.Length && char.IsDigit(d[i])) i++; }
            return float.Parse(d.Substring(s, i - s), CultureInfo.InvariantCulture);
        };
        Action<float, float, float, float> quad = (x1, y1, x, y) =>
        {
            p.AddBezier(cx, cy + 960, cx + 2f / 3 * (x1 - cx), cy + 2f / 3 * (y1 - cy) + 960, x + 2f / 3 * (x1 - x), y + 2f / 3 * (y1 - y) + 960, x, y + 960);
            qx = x1; qy = y1; cx = x; cy = y; lastQ = true;
        };
        while (true)
        {
            while (i < d.Length && (d[i] == ' ' || d[i] == ',')) i++;
            if (i >= d.Length) break;
            if (char.IsLetter(d[i])) cmd = d[i++];
            bool rel = char.IsLower(cmd);
            float ox = rel ? cx : 0, oy = rel ? cy : 0;
            switch (char.ToUpperInvariant(cmd))
            {
                case 'M':
                    cx = ox + num(); cy = oy + num(); sx = cx; sy = cy;
                    p.StartFigure();
                    cmd = rel ? 'l' : 'L'; // further pairs are line-tos
                    lastQ = false;
                    break;
                case 'L': { float x = ox + num(), y = oy + num(); p.AddLine(cx, cy + 960, x, y + 960); cx = x; cy = y; lastQ = false; break; }
                case 'H': { float x = ox + num(); p.AddLine(cx, cy + 960, x, cy + 960); cx = x; lastQ = false; break; }
                case 'V': { float y = oy + num(); p.AddLine(cx, cy + 960, cx, y + 960); cy = y; lastQ = false; break; }
                case 'Q': { float x1 = ox + num(), y1 = oy + num(), x = ox + num(), y = oy + num(); quad(x1, y1, x, y); break; }
                case 'T':
                {
                    float x1 = lastQ ? 2 * cx - qx : cx, y1 = lastQ ? 2 * cy - qy : cy, x = ox + num(), y = oy + num();
                    quad(x1, y1, x, y);
                    break;
                }
                case 'Z': p.CloseFigure(); cx = sx; cy = sy; lastQ = false; break;
                default: throw new FormatException("Unsupported path command " + cmd);
            }
        }
        return p;
    }

    // Every icon parses and lands inside its 24 px box (self-test).
    public static bool AllValid()
    {
        foreach (var kv in Data)
        {
            try
            {
                var b = Parse(kv.Value).GetBounds();
                if (b.Width < 100 || b.Height < 100 || b.Left < -1 || b.Top < -1 || b.Right > 961 || b.Bottom > 961) return false;
            }
            catch (Exception) { return false; }
        }
        foreach (var n in ByGlyph.Values) if (!Data.ContainsKey(n)) return false;
        for (int k = 0; k < Pairs.GetLength(0); k++) if (ByGlyph[Pairs[k, 0]] != Pairs[k, 1] && Pairs[k, 0] != G.Wifi1 && Pairs[k, 0] != G.Wifi2 && Pairs[k, 0] != G.Wifi3) return false; // two meanings for one glyph
        return true;
    }
}
