namespace Loupedeck.ClaudeTermDeckPlugin
{
    using System;

    // Draws the session keys and the keys on a session's page.
    internal static class Tiles
    {
        private static readonly BitmapColor Red = new BitmapColor(214, 58, 58);
        private static readonly BitmapColor Amber = new BitmapColor(236, 168, 52);
        private static readonly BitmapColor Blue = new BitmapColor(40, 104, 214);
        private static readonly BitmapColor Purple = new BitmapColor(140, 60, 200);
        private static readonly BitmapColor Working = new BitmapColor(44, 44, 48);
        private static readonly BitmapColor Empty = new BitmapColor(12, 12, 12);
        private static readonly BitmapColor KeyGrey = new BitmapColor(52, 54, 60);
        private static readonly BitmapColor Green = new BitmapColor(38, 150, 70);
        private static readonly BitmapColor Teal = new BitmapColor(16, 112, 124);
        private static readonly BitmapColor Navy = new BitmapColor(34, 52, 110);
        private static readonly BitmapColor White = BitmapColor.White;
        private static readonly BitmapColor Black = BitmapColor.Black;
        private static readonly BitmapColor Dim = new BitmapColor(140, 140, 148);

        public static (BitmapColor Bg, BitmapColor Fg, String Word) StateStyle(String state) => state switch
        {
            "permission" => (Red, White, "APPROVE?"),
            "question" => (Amber, Black, "QUESTION"),
            "error" => (Purple, White, "ERROR"),
            "idle" => (Blue, White, "YOUR TURN"),
            "working" => (Working, Dim, "working"),
            _ => (Working, Dim, state ?? ""),
        };

        private static readonly BitmapColor TileBg = new BitmapColor(10, 10, 12);
        private static readonly BitmapColor FrameRed = new BitmapColor(225, 45, 45);
        private static readonly BitmapColor FramePurple = new BitmapColor(150, 80, 230);
        private static readonly BitmapColor FrameOrange = new BitmapColor(245, 140, 25);
        private static readonly BitmapColor FrameDim = new BitmapColor(70, 70, 78);
        private static readonly BitmapColor FrameTeal = new BitmapColor(40, 184, 196);
        private static readonly BitmapColor FrameSlate = new BitmapColor(96, 106, 124);

        // Claude: red = needs permission, purple = your turn (finished, asked, or failed), orange = working.
        // Other Rex tabs: teal = something is running, slate = an idle shell.
        public static BitmapColor FrameColor(String state) => state switch
        {
            "permission" => FrameRed,
            "idle" or "question" or "error" => FramePurple,
            "working" => FrameOrange,
            "running" => FrameTeal,
            "shell" => FrameSlate,
            _ => FrameDim,
        };

        public static BitmapImage Session(SessionInfo s, Int32 slot, PluginImageSize size, Int32 pulse = 0)
        {
            using var b = new BitmapBuilder(size);
            DrawSession(b, s, slot, pulse);
            return b.ToImage();
        }

        public const String NameFont = "JetBrains Mono";

        // Draws an SVG over the whole key. False (and nothing drawn) if it can't be rendered.
        public static Boolean DrawSvg(BitmapBuilder b, String svg)
        {
            try
            {
                if (BitmapImage.TryCreateFromSvg(svg, out var img) && img != null)
                {
                    b.DrawImage((BitmapImageBase)img, 0, 0, b.Width, b.Height);
                    return true;
                }
            }
            catch (Exception ex)
            {
                PluginLog.Warning(ex, "svg render failed");
            }
            return false;
        }

        private static String Hex(BitmapColor c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}";

        // Soft neon frame + background bloom in the state colour, and a halo behind the logo.
        private static String SessionSvg(Int32 w, Int32 h, String state, String glyphColor, Int32 pulse)
        {
            var c = Hex(FrameColor(state));
            // Working keys sit back a little; a permission key breathes so it catches the eye.
            Double[] breath = { 1.0, 0.82, 0.62, 0.82 };
            var k = state == "permission" ? breath[pulse % breath.Length] : state == "working" ? 0.72 : state == "shell" ? 0.6 : state == "running" ? 0.8 : 1.0;
            String F(Double v) => v.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture);
            return
                $"<svg xmlns='http://www.w3.org/2000/svg' width='{w}' height='{h}' viewBox='0 0 100 100'><defs>" +
                "<radialGradient id='bg' cx='50%' cy='40%' r='78%'><stop offset='0' stop-color='#17171C'/><stop offset='0.6' stop-color='#09090B'/><stop offset='1' stop-color='#020203'/></radialGradient>" +
                $"<radialGradient id='bloom' cx='50%' cy='108%' r='85%'><stop offset='0' stop-color='{c}' stop-opacity='{F(0.34 * k)}'/><stop offset='1' stop-color='{c}' stop-opacity='0'/></radialGradient>" +
                $"<radialGradient id='halo' cx='50%' cy='50%' r='50%'><stop offset='0' stop-color='{glyphColor}' stop-opacity='0.30'/><stop offset='1' stop-color='{glyphColor}' stop-opacity='0'/></radialGradient>" +
                "<filter id='wide' x='-30%' y='-30%' width='160%' height='160%'><feGaussianBlur stdDeviation='4.5'/></filter>" +
                "<filter id='soft' x='-30%' y='-30%' width='160%' height='160%'><feGaussianBlur stdDeviation='1.8'/></filter>" +
                "</defs>" +
                "<rect width='100' height='100' fill='#000000'/>" +     // second solid colour: see KeyArt.Frame
                "<rect width='100' height='100' fill='url(#bg)'/>" +
                "<rect width='100' height='100' fill='url(#bloom)'/>" +
                $"<rect x='5' y='5' width='90' height='90' rx='9' fill='none' stroke='{c}' stroke-width='6' filter='url(#wide)' opacity='{F(0.85 * k)}'/>" +
                $"<rect x='5' y='5' width='90' height='90' rx='9' fill='none' stroke='{c}' stroke-width='2.6' filter='url(#soft)' opacity='{F(0.95 * k)}'/>" +
                $"<rect x='5' y='5' width='90' height='90' rx='9' fill='none' stroke='{c}' stroke-width='1.1' opacity='{F(Math.Min(1, 0.55 + 0.45 * k))}'/>" +
                "<circle cx='50' cy='37' r='27' fill='url(#halo)'/>" +
                "</svg>";
        }

        // The session key: the terminal's logo and the session's name on black, with the state shown
        // only as a thin colored frame around the very edge. The top of the key is left clear because
        // the device draws its folder marker there.
        public static void DrawSession(BitmapBuilder b, SessionInfo s, Int32 slot, Int32 pulse = 0)
        {
            var w = b.Width;
            var h = b.Height;
            if (s == null)
            {
                b.Clear(Empty);
                b.DrawText($"{slot + 1}", 0, 0, w, h, new BitmapColor(52, 52, 58), Px(h, 0.18), -1, -1, NameFont);
                return;
            }

            // Rex panes show the icon Rex gives the tab (the orange Claude mark, vite, zsh, btop...);
            // other terminals show their app logo.
            BitmapImage logo = null;
            if (s.Terminal == "rex")
            {
                logo = Icons.RexGlyph(s.Glyph ?? "claude") ?? Icons.RexGlyph("terminal");
            }
            logo ??= Icons.For(s.Terminal);
            var glyphColor = (s.Glyph ?? (s.Terminal == "rex" ? "claude" : "")) == "claude" ? "#D97757" : "#A9BCD0";

            b.Clear(BitmapColor.Black);
            if (!DrawSvg(b, SessionSvg(w, h, s.State, glyphColor, pulse)))
            {
                b.Clear(TileBg);
            }

            var logoSize = Px(w, 0.34);
            var logoY = Px(h, 0.20);
            if (logo != null)
            {
                b.DrawImage(logo, (w - logoSize) / 2, logoY, logoSize, logoSize);
            }
            else
            {
                b.DrawText(TerminalLabel(s.Terminal), 0, logoY, w, logoSize, Dim, Px(h, 0.11), -1, -1, NameFont);
            }

            var font = Px(h, 0.105);
            var pad = Px(w, 0.12);
            var textW = w - 2 * pad;
            var maxChars = Math.Max(6, (Int32)(textW / (font * 0.60)));     // monospace: ~0.6 em per char
            var top = Px(h, 0.60);
            b.DrawText(Wrap(s.DisplayName, maxChars, 2), pad, top, textW, Px(h, 0.88) - top,
                       new BitmapColor(236, 236, 242), font, (Int32)Math.Round(font * 1.25), -1, NameFont);

            // A waiting tab moved here from further down the sidebar: show where it really sits.
            if (s.Promoted > 0)
            {
                var c = FrameColor(s.State);
                b.DrawText($"\u2191{s.Promoted}", Px(w, 0.62), Px(h, 0.08), Px(w, 0.28), Px(h, 0.13),
                           c, Px(h, 0.10), -1, -1, NameFont);
            }
        }

        // Word-wraps to at most `lines` lines of `max` characters, ending in "…" if it was cut.
        public static String Wrap(String text, Int32 max, Int32 lines)
        {
            if (String.IsNullOrWhiteSpace(text))
            {
                return "?";
            }
            var all = new System.Collections.Generic.List<String>();
            var cur = "";
            foreach (var word in text.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                var wd = word.Length > max ? word.Substring(0, max - 1) + "…" : word;
                if (cur.Length == 0)
                {
                    cur = wd;
                }
                else if (cur.Length + 1 + wd.Length <= max)
                {
                    cur += " " + wd;
                }
                else
                {
                    all.Add(cur);
                    cur = wd;
                }
            }
            if (cur.Length > 0)
            {
                all.Add(cur);
            }
            if (all.Count > lines)
            {
                all = all.GetRange(0, lines);
                var last = all[^1];
                all[^1] = (last.Length >= max ? last.Substring(0, max - 1) : last) + "…";
            }
            return String.Join("\n", all);
        }

        // Writes every tile variant to PNGs, to check the drawing without the device.
        public static void RenderPreviews(String folder)
        {
            System.IO.Directory.CreateDirectory(folder);
            var samples = new[]
            {
                ("permission", "rex", "api-server"),
                ("question", "rex", "onboarding"),
                ("idle", "rex", "keypad plugin work"),
                ("error", "ghostty", "billing-service-migration"),
                ("working", "ghostty", "api"),
            };
            foreach (var size in new[] { PluginImageSize.Width90, PluginImageSize.Width116 })
            {
                foreach (var (state, term, name) in samples)
                {
                    var s = new SessionInfo { Id = "x", Name = name, Project = name, Terminal = term, App = "claude-code", State = state, Model = "claude-opus-5-5", Effort = "high" };
                    using var b = new BitmapBuilder(size);
                    DrawSession(b, s, 0);
                    System.IO.File.WriteAllBytes(System.IO.Path.Combine(folder, $"{size}-{state}-{term}.png"), b.ToArray(BitmapImageFormat.Png));
                }
                using (var e = new BitmapBuilder(size))
                {
                    DrawSession(e, null, 2);
                    System.IO.File.WriteAllBytes(System.IO.Path.Combine(folder, $"{size}-empty.png"), e.ToArray(BitmapImageFormat.Png));
                }
                foreach (var (state, glyph, name) in new[] { ("running", "vite", "vite"), ("shell", "zsh", "my-app"), ("running", "btop", "btop") })
                {
                    using var tb = new BitmapBuilder(size);
                    DrawSession(tb, new SessionInfo { Id = "t", Kind = "tab", Name = name, Terminal = "rex", Glyph = glyph, State = state }, 0);
                    System.IO.File.WriteAllBytes(System.IO.Path.Combine(folder, $"{size}-tab-{glyph}.png"), tb.ToArray(BitmapImageFormat.Png));
                }
                var tabSession = new SessionInfo { Id = "t", Kind = "tab", Name = "vite", Terminal = "rex", Glyph = "vite", State = "running" };
                foreach (var k in new[] { "talk", "model", "effort-down", "effort-up" })
                {
                    using var kb2 = new BitmapBuilder(size);
                    KeyArt.Draw(kb2, k, tabSession, false, 0, null);
                    System.IO.File.WriteAllBytes(System.IO.Path.Combine(folder, $"{size}-tabkey-{k}.png"), kb2.ToArray(BitmapImageFormat.Png));
                }
                foreach (var what in new[] { "tab", "window", "session" })
                {
                    using var nb = new BitmapBuilder(size);
                    KeyArt.DrawNew(nb, what);
                    System.IO.File.WriteAllBytes(System.IO.Path.Combine(folder, $"{size}-new-{what}.png"), nb.ToArray(BitmapImageFormat.Png));
                }
                foreach (var (state, n) in new[] { ("permission", 8), ("idle", 12) })
                {
                    using var mb = new BitmapBuilder(size);
                    DrawSession(mb, new SessionInfo { Id = "x", Name = "release notes", Terminal = "rex", Glyph = "claude", App = "claude-code", State = state, Promoted = n }, 5);
                    System.IO.File.WriteAllBytes(System.IO.Path.Combine(folder, $"{size}-promoted-{state}.png"), mb.ToArray(BitmapImageFormat.Png));
                }
                using (var pb = new BitmapBuilder(size))
                {
                    DrawSession(pb, new SessionInfo { Id = "x", Name = "api-server", Terminal = "rex", App = "claude-code", State = "permission" }, 0, 2);
                    System.IO.File.WriteAllBytes(System.IO.Path.Combine(folder, $"{size}-permission-rex-dim.png"), pb.ToArray(BitmapImageFormat.Png));
                }
                if (size == PluginImageSize.Width116)
                {
                    foreach (var (tag, fontName) in new[] { ("default", (String)null), ("jbmono", NameFont), ("jbmono-bold", "JetBrains Mono Bold"), ("jbmono-ps", "JetBrainsMono-Medium") })
                    {
                        using var fb = new BitmapBuilder(size);
                        fb.Clear(BitmapColor.Black);
                        fb.DrawText("Logi+ keypad\nWiggly 0Oo1lI", 0, 0, fb.Width, fb.Height, BitmapColor.White, 14, 18, -1, fontName);
                        System.IO.File.WriteAllBytes(System.IO.Path.Combine(folder, $"font-{tag}.png"), fb.ToArray(BitmapImageFormat.Png));
                    }
                }
                var labDir = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(folder), "lab");
                if (size == PluginImageSize.Width116 && System.IO.Directory.Exists(labDir))
                {
                    foreach (var f in System.IO.Directory.GetFiles(labDir, "*.svg"))
                    {
                        using var lb = new BitmapBuilder(size);
                        lb.Clear(BitmapColor.Black);
                        if (BitmapImage.TryCreateFromSvg(System.IO.File.ReadAllText(f), out var limg))
                        {
                            lb.DrawImage(limg, 0, 0, lb.Width, lb.Height);
                        }
                        System.IO.File.WriteAllBytes(System.IO.Path.ChangeExtension(f, ".png"), lb.ToArray(BitmapImageFormat.Png));
                    }
                }
                var idle = new SessionInfo { Id = "x", Name = "x", State = "idle", Model = "claude-opus-5-5", Effort = "high" };
                var asking = new SessionInfo { Id = "x", Name = "x", State = "permission", Model = "claude-opus-5-5", Effort = "high" };
                var variants = new (String File, String Key, SessionInfo S, Boolean Talking, Int32 Pulse, String Effort)[]
                {
                    ("talk", "talk", idle, false, 0, "high"),
                    ("talk-live", "talk", idle, true, 2, "high"),
                    ("enter", "enter", idle, false, 0, "high"),
                    ("enter-approve", "enter", asking, false, 0, "high"),
                    ("esc", "esc", idle, false, 0, "high"),
                    ("esc-deny", "esc", asking, false, 0, "high"),
                    ("model", "model", idle, false, 0, "high"),
                    ("effort-down", "effort-down", idle, false, 0, "medium"),
                    ("effort-up", "effort-up", idle, false, 0, "xhigh"),
                    ("up", "up", idle, false, 0, "high"),
                    ("down", "down", idle, false, 0, "high"),
                    ("ended", "talk", null, false, 0, null),
                };
                KeyArt.DebugDir = folder;
                foreach (var v in variants)
                {
                    using var kb = new BitmapBuilder(size);
                    KeyArt.Draw(kb, v.Key, v.S, v.Talking, v.Pulse, v.Effort);
                    System.IO.File.WriteAllBytes(System.IO.Path.Combine(folder, $"{size}-key-{v.File}.png"), kb.ToArray(BitmapImageFormat.Png));
                }
                KeyArt.DebugDir = null;
            }
        }

        public static BitmapImage Key(String key, SessionInfo s, Boolean talking, String effort, PluginImageSize size)
        {
            using var b = new BitmapBuilder(size);
            var w = b.Width;
            var h = b.Height;
            if (s == null)
            {
                b.Clear(Empty);
                b.DrawText(key == "talk" ? "session\nended" : "", 0, 0, w, h, Dim, Px(h, 0.14));
                return b.ToImage();
            }

            var perm = s.NeedsPermission;
            var (bg, fg, big, small) = key switch
            {
                "talk" => talking ? (Red, White, "● REC", "release to stop") : (Teal, White, "Hold", "to talk"),
                "enter" => perm ? (Green, White, "Approve", "Enter") : (KeyGrey, White, "Enter", ""),
                "esc" => perm ? (Red, White, "Deny", "Esc") : (KeyGrey, White, "Esc", ""),
                "model" => (Navy, White, "/model", ModelShort(s.Model)),
                "effort-down" => (KeyGrey, White, "Effort −", effort ?? ""),
                "effort-up" => (KeyGrey, White, "Effort +", effort ?? ""),
                "up" => (KeyGrey, White, "↑", ""),
                "down" => (KeyGrey, White, "↓", ""),
                _ => (KeyGrey, White, key, ""),
            };
            b.Clear(bg);
            if (String.IsNullOrEmpty(small))
            {
                var arrow = key == "up" || key == "down";
                b.DrawText(big, 0, 0, w, h, fg, Px(h, arrow ? 0.40 : 0.20));
            }
            else
            {
                b.DrawText(big, 0, Px(h, 0.20), w, Px(h, 0.36), fg, Px(h, 0.20));
                b.DrawText(small, 0, Px(h, 0.58), w, Px(h, 0.24), fg, Px(h, 0.13));
            }
            return b.ToImage();
        }

        public static String TerminalLabel(String terminal) => terminal switch
        {
            "rex" => "REX",
            "ghostty" => "GHOSTTY",
            "apple_terminal" => "TERMINAL",
            "iterm.app" => "ITERM",
            "vscode" => "VS CODE",
            null => "",
            _ => terminal.ToUpperInvariant(),
        };

        // "claude-opus-5-5" -> "opus 5.5"
        public static String ModelShort(String model)
        {
            if (String.IsNullOrEmpty(model))
            {
                return "";
            }
            var m = model.StartsWith("claude-", StringComparison.Ordinal) ? model.Substring(7) : model;
            var parts = m.Split('-');
            if (parts.Length >= 3 && Int32.TryParse(parts[^1], out _) && Int32.TryParse(parts[^2], out _))
            {
                return $"{String.Join('-', parts[..^2])} {parts[^2]}.{parts[^1]}";
            }
            return m.Replace('-', ' ');
        }

        public static String Shorten(String text, Int32 max)
        {
            if (String.IsNullOrEmpty(text))
            {
                return "?";
            }
            return text.Length <= max ? text : text.Substring(0, max - 1) + "…";
        }

        private static Int32 Px(Int32 total, Double fraction) => Math.Max(1, (Int32)Math.Round(total * fraction));
    }
}
