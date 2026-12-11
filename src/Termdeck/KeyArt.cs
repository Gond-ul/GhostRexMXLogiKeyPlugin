namespace Loupedeck.ClaudeTermDeckPlugin
{
    using System;
    using System.Globalization;
    using System.Text;

    // The keys on a session's page: vector icons with a glow on a dark key, each with its accent color.
    // Drawn as SVG in a 100x100 box (so it scales to every key size), with labels drawn on top.
    internal static class KeyArt
    {
        private const String Steel = "#D4DAE3";
        private const String Cyan = "#22D3EE";
        private const String Live = "#FF3048";
        private const String Stop = "#FF4058";
        private const String Volt = "#5B8CFF";
        private const String Amber = "#FFB020";

        private static readonly String[] EffortLevels = { "low", "medium", "high", "xhigh", "max" };

        // When set (only while rendering previews), each generated SVG is saved here for inspection.
        public static String DebugDir;

        public static BitmapImage Render(String key, SessionInfo s, Boolean talking, Int32 pulse, String effort, PluginImageSize size)
        {
            using var b = new BitmapBuilder(size);
            Draw(b, key, s, talking, pulse, effort);
            return b.ToImage();
        }

        public static void Draw(BitmapBuilder b, String key, SessionInfo s, Boolean talking, Int32 pulse, String effort)
        {
            var w = b.Width;
            var h = b.Height;
            if (s == null)
            {
                b.Clear(new BitmapColor(8, 8, 9));
                if (key == "talk")
                {
                    b.DrawText("SESSION\nENDED", 0, 0, w, h, new BitmapColor(90, 90, 98), Px(h, 0.10), Px(h, 0.14), -1, Tiles.NameFont);
                }
                return;
            }

            var perm = s.NeedsPermission;
            String accent, icon, label, sub = null;
            var hot = false;            // a key that wants your attention gets a tinted background
            var labelColor = new BitmapColor(200, 205, 214);
            // A plain Rex tab (shell, dev server, btop...) swaps the Claude-only keys for terminal ones;
            // Enter, the arrows and Esc stay where they are.
            if (s.IsTab)
            {
                key = key switch
                {
                    "talk" => "tab-stop",
                    "model" => "tab-quit",
                    "effort-down" => "tab-clear",
                    "effort-up" => "tab-tab",
                    _ => key,
                };
            }
            switch (key)
            {
                case "tab-stop":
                    accent = Stop;
                    icon = StopSquare(Stop);
                    label = "CTRL+C";
                    sub = "stop";
                    break;
                case "tab-quit":
                    accent = Volt;
                    icon = Quit(Volt);
                    label = "QUIT";
                    sub = "q";
                    break;
                case "tab-clear":
                    accent = Amber;
                    icon = Clear(Amber);
                    label = "CLEAR";
                    break;
                case "tab-tab":
                    accent = Steel;
                    icon = TabKey(Steel);
                    label = "TAB";
                    break;
                case "talk":
                    if (talking)
                    {
                        accent = Live;
                        icon = Mic(Live) + Rings(Live, pulse);
                        label = "LIVE";
                        sub = "release to send";
                        hot = true;
                    }
                    else
                    {
                        accent = Cyan;
                        icon = Mic(Cyan);
                        label = "TALK";
                        sub = "hold";
                    }
                    break;
                case "enter":
                    accent = Steel;
                    icon = Return(Steel);
                    label = "ENTER";
                    break;
                case "esc":
                    accent = Steel;
                    icon = Escape(Steel);
                    label = "ESC";
                    break;
                case "model":
                    accent = Volt;
                    icon = Chip(Volt);
                    label = (Tiles.ModelShort(s.Model) ?? "").ToUpperInvariant();
                    if (label.Length == 0)
                    {
                        label = "MODEL";
                    }
                    else
                    {
                        sub = "model";
                    }
                    break;
                case "effort-down":
                case "effort-up":
                    accent = Amber;
                    var level = Array.IndexOf(EffortLevels, effort ?? "");
                    icon = Gauge(Amber, level, key == "effort-up");
                    label = level >= 0 ? EffortLevels[level].ToUpperInvariant() : "EFFORT";
                    sub = key == "effort-up" ? "effort +" : "effort −";
                    break;
                case "up":
                    accent = Steel;
                    icon = Chevron(Steel, up: true);
                    label = null;
                    break;
                case "down":
                    accent = Steel;
                    icon = Chevron(Steel, up: false);
                    label = null;
                    break;
                default:
                    accent = Steel;
                    icon = "";
                    label = key.ToUpperInvariant();
                    break;
            }

            var svg = Frame(w, h, accent, hot, icon, centered: label == null);
            if (DebugDir != null)
            {
                System.IO.File.WriteAllText(System.IO.Path.Combine(DebugDir, $"{w}-{key}-{(talking ? "live" : perm ? "perm" : "idle")}.svg"), svg);
            }
            b.Clear(BitmapColor.Black);
            if (!Tiles.DrawSvg(b, svg))
            {
                b.Clear(new BitmapColor(20, 20, 24));        // SVG failed: still show the label
                label ??= key.ToUpperInvariant();
            }

            if (h < 100)
            {
                sub = null;     // too small to read on the keypad; the icon already says it
            }
            if (label != null)
            {
                var big = Px(h, label.Length > 7 ? 0.105 : label.Length > 5 ? 0.12 : 0.14);
                var y = sub == null ? Px(h, 0.69) : Px(h, 0.64);
                b.DrawText(label, 0, y, w, Px(h, 0.18), hot ? BitmapColor.White : labelColor, big, -1, -1, Tiles.NameFont);
                if (sub != null)
                {
                    b.DrawText(sub, 0, Px(h, 0.80), w, Px(h, 0.13), new BitmapColor(120, 126, 138), Px(h, 0.095), -1, -1, Tiles.NameFont);
                }
            }
        }

        // ---- "New in Rex" keys -------------------------------------------------------------------------

        private const String Violet = "#B583FF";

        public static BitmapImage RenderNew(String what, PluginImageSize size)
        {
            using var b = new BitmapBuilder(size);
            DrawNew(b, what);
            return b.ToImage();
        }

        public static void DrawNew(BitmapBuilder b, String what)
        {
            var w = b.Width;
            var h = b.Height;
            var (accent, icon, label) = what switch
            {
                "tab" => (Cyan, NewTab(Cyan), "TAB"),
                "window" => (Volt, NewWindow(Volt), "WINDOW"),
                "session" => (Violet, NewSession(Violet), "SESSION"),
                _ => (Steel, "", (what ?? "").ToUpperInvariant()),
            };
            b.Clear(BitmapColor.Black);
            Tiles.DrawSvg(b, Frame(w, h, accent, false, icon, centered: false));
            var big = Px(h, label.Length > 6 ? 0.115 : 0.14);
            b.DrawText(label, 0, Px(h, 0.69), w, Px(h, 0.18), new BitmapColor(200, 205, 214), big, -1, -1, Tiles.NameFont);
        }

        private static String Plus(String c, Double cx, Double cy, Double r) =>
            Inv($"<circle cx='{cx}' cy='{cy}' r='{r}' fill='{c}'/>") +
            Inv($"<path d='M{cx - r * 0.5} {cy} H{cx + r * 0.5} M{cx} {cy - r * 0.5} V{cy + r * 0.5}' fill='none' stroke='#0A0A0C' stroke-width='{r * 0.32}' stroke-linecap='round'/>");

        private static String NewTab(String c) =>
            $"<path d='M24 58 V30 a4 4 0 0 1 4 -4 H42 a4 4 0 0 1 3.5 2 L48 32 H72 a4 4 0 0 1 4 4 V58 a4 4 0 0 1 -4 4 H28 a4 4 0 0 1 -4 -4 Z' {Stroke(c, 4.5)}/>" +
            Plus(c, 64, 26, 11);

        private static String NewWindow(String c) =>
            $"<rect x='22' y='22' width='52' height='40' rx='6' {Stroke(c, 4.5)}/>" +
            $"<path d='M22 32 H74' {Stroke(c, 3.5)}/>" +
            Inv($"<circle cx='29' cy='27' r='1.8' fill='{c}'/><circle cx='35' cy='27' r='1.8' fill='{c}'/><circle cx='41' cy='27' r='1.8' fill='{c}'/>") +
            Plus(c, 70, 58, 11);

        private static String NewSession(String c) =>
            $"<rect x='32' y='18' width='40' height='30' rx='5' {Stroke(c, 3.5)} opacity='0.45'/>" +
            $"<rect x='27' y='24' width='40' height='30' rx='5' {Stroke(c, 3.5)} opacity='0.7'/>" +
            Inv($"<rect x='22' y='30' width='40' height='30' rx='5' fill='#0A0A0C' stroke='{c}' stroke-width='4.5'/>") +
            Plus(c, 68, 58, 11);

        // ---- Key body --------------------------------------------------------------------------------

        private static String Frame(Int32 w, Int32 h, String accent, Boolean hot, String icon, Boolean centered)
        {
            // Icons are authored around (50, 40); without a label they move to the middle.
            var shift = centered ? "translate(0,10)" : "translate(0,0)";
            var core = hot ? accent : "#1C1D22";
            var coreOpacity = hot ? "0.38" : "1";
            var sb = new StringBuilder();
            sb.Append(Inv($"<svg xmlns='http://www.w3.org/2000/svg' width='{w}' height='{h}' viewBox='0 0 100 100'>"));
            sb.Append("<defs>");
            sb.Append(Inv($"<radialGradient id='bg' cx='50%' cy='36%' r='78%'><stop offset='0' stop-color='{core}' stop-opacity='{coreOpacity}'/><stop offset='0.55' stop-color='#0C0C0F'/><stop offset='1' stop-color='#030304'/></radialGradient>"));
            sb.Append(Inv($"<linearGradient id='edge' x1='0' y1='0' x2='0' y2='1'><stop offset='0' stop-color='{accent}' stop-opacity='0.25'/><stop offset='1' stop-color='{accent}' stop-opacity='0.95'/></linearGradient>"));
            sb.Append("<linearGradient id='sheen' x1='0' y1='0' x2='0' y2='1'><stop offset='0' stop-color='#FFFFFF' stop-opacity='0.10'/><stop offset='0.5' stop-color='#FFFFFF' stop-opacity='0'/></linearGradient>");
            sb.Append("<filter id='glow' x='-60%' y='-60%' width='220%' height='220%'><feGaussianBlur stdDeviation='3.2'/></filter>");
            sb.Append("</defs>");
            // The solid black base matters: an SVG whose only solid colour is the accent is taken by the
            // Logi renderer for a one-colour icon and repainted white. A second solid colour prevents that.
            sb.Append("<rect width='100' height='100' fill='#000000'/>");
            sb.Append("<rect width='100' height='100' fill='url(#bg)'/>");
            sb.Append("<rect width='100' height='50' fill='url(#sheen)'/>");
            sb.Append("<rect x='1.6' y='1.6' width='96.8' height='96.8' fill='none' stroke='url(#edge)' stroke-width='3.2'/>");
            sb.Append(Inv($"<rect x='18' y='95.2' width='64' height='3.2' fill='{accent}' opacity='0.9'/>"));
            sb.Append(Inv($"<g transform='{shift}'><g filter='url(#glow)' opacity='0.85'>{icon}</g>{icon}</g>"));
            sb.Append("</svg>");
            return sb.ToString();
        }

        // ---- Icons (100x100 space, centred on 50,40) ---------------------------------------------------

        private static String Stroke(String c, Double width) =>
            Inv($"fill='none' stroke='{c}' stroke-width='{width}' stroke-linecap='round' stroke-linejoin='round'");

        private static String Mic(String c) =>
            Inv($"<rect x='41' y='13' width='18' height='30' rx='9' fill='{c}'/>") +
            $"<path d='M31 34 a19 19 0 0 0 38 0' {Stroke(c, 4.5)}/>" +
            $"<path d='M50 53 V60 M41 61 H59' {Stroke(c, 4.5)}/>";

        private static String Rings(String c, Int32 pulse)
        {
            // Three rings that step outwards while you hold the key.
            var sb = new StringBuilder();
            for (var i = 0; i < 3; i++)
            {
                var r = 27 + ((i * 6 + pulse * 2) % 18);
                var op = 0.75 - (r - 27) / 24.0;
                sb.Append(Inv($"<circle cx='50' cy='37' r='{r}' {Stroke(c, 2.2)} opacity='{Math.Max(0.08, op):0.00}'/>"));
            }
            return sb.ToString();
        }

        private static String Return(String c) =>
            $"<path d='M68 18 V36 a8 8 0 0 1 -8 8 H32' {Stroke(c, 6)}/>" +
            $"<path d='M43 33 L32 44 L43 55' {Stroke(c, 6)}/>";

        private static String Escape(String c) =>
            $"<path d='M47 21 A20 20 0 1 1 30 37' {Stroke(c, 5.5)}/>" +
            $"<path d='M30 21 L45 36' {Stroke(c, 5.5)}/>" +
            $"<path d='M30 32 V21 H41' {Stroke(c, 5.5)}/>";

        private static String Chip(String c)
        {
            var sb = new StringBuilder();
            sb.Append($"<rect x='33' y='23' width='34' height='34' rx='6' {Stroke(c, 4.5)}/>");
            sb.Append(Inv($"<rect x='43' y='33' width='14' height='14' rx='2.5' fill='{c}'/>"));
            foreach (var p in new[] { 41, 50, 59 })
            {
                sb.Append($"<path d='M{p} 23 V15 M{p} 57 V65 M33 {p - 10} H25 M67 {p - 10} H75' {Stroke(c, 3.5)}/>");
            }
            return sb.ToString();
        }

        private static String Gauge(String c, Int32 level, Boolean plus)
        {
            // Five arc segments from lower-left round to lower-right, lit up to the current level.
            var sb = new StringBuilder();
            const Double cx = 50, cy = 44, r = 25;
            const Double start = 215, sweep = 250, gap = 7;
            var seg = (sweep - gap * 4) / 5;
            for (var i = 0; i < 5; i++)
            {
                var a0 = start - i * (seg + gap);
                var a1 = a0 - seg;
                var (x0, y0) = Polar(cx, cy, r, a0);
                var (x1, y1) = Polar(cx, cy, r, a1);
                var lit = i <= level;
                sb.Append(Inv($"<path d='M{x0:0.0} {y0:0.0} A{r} {r} 0 0 1 {x1:0.0} {y1:0.0}' fill='none' stroke='{(lit ? c : "#3A3B42")}' stroke-width='7'/>"));
            }
            // + or − in the middle.
            sb.Append(plus
                ? $"<path d='M50 34 V54 M40 44 H60' {Stroke(c, 5.5)}/>"
                : $"<path d='M40 44 H60' {Stroke(c, 5.5)}/>");
            return sb.ToString();
        }

        private static String StopSquare(String c) =>
            Inv($"<rect x='33' y='21' width='34' height='34' rx='7' fill='{c}'/>");

        private static String Quit(String c) =>
            $"<path d='M47 20 H35 a5 5 0 0 0 -5 5 V55 a5 5 0 0 0 5 5 H47' {Stroke(c, 5)}/>" +
            $"<path d='M44 40 H71 M61 30 L71 40 L61 50' {Stroke(c, 5)}/>";

        private static String Clear(String c) =>
            $"<rect x='27' y='21' width='46' height='36' rx='6' {Stroke(c, 4.5)}/>" +
            $"<path d='M37 33 H63' {Stroke(c, 4)}/>" +
            $"<path d='M37 41 H56' {Stroke(c, 4)} opacity='0.6'/>" +
            $"<path d='M37 49 H48' {Stroke(c, 4)} opacity='0.3'/>";

        private static String TabKey(String c) =>
            $"<path d='M25 40 H63 M53 30 L63 40 L53 50' {Stroke(c, 6)}/>" +
            $"<path d='M73 27 V53' {Stroke(c, 6)}/>";

        private static String Chevron(String c, Boolean up) =>
            up ? $"<path d='M27 50 L50 27 L73 50' {Stroke(c, 9)}/>"
               : $"<path d='M27 30 L50 53 L73 30' {Stroke(c, 9)}/>";

        // ---- Helpers ---------------------------------------------------------------------------------

        private static (Double X, Double Y) Polar(Double cx, Double cy, Double r, Double degrees)
        {
            var rad = degrees * Math.PI / 180;
            return (cx + r * Math.Cos(rad), cy - r * Math.Sin(rad));
        }

        private static String Inv(FormattableString s) => s.ToString(CultureInfo.InvariantCulture);

        private static Int32 Px(Int32 total, Double fraction) => Math.Max(1, (Int32)Math.Round(total * fraction));
    }
}
