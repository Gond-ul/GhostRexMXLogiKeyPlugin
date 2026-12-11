namespace Loupedeck.ClaudeTermDeckPlugin
{
    using System;
    using System.Collections.Concurrent;
    using System.Diagnostics;
    using System.IO;

    // Terminal app logos, taken from the installed apps (so they are the official, current icons) and
    // converted once to PNG in the plugin's data folder.
    internal static class Icons
    {
        private static readonly ConcurrentDictionary<String, BitmapImage> Cache = new();
        private static String _dir;

        private static readonly (String Kind, String[] Apps)[] Known =
        {
            ("rex", new[] { "/Applications/Rex.app" }),
            ("ghostty", new[] { "/Applications/Ghostty.app" }),
            ("apple_terminal", new[] { "/System/Applications/Utilities/Terminal.app", "/Applications/Utilities/Terminal.app" }),
            ("iterm.app", new[] { "/Applications/iTerm.app" }),
            ("vscode", new[] { "/Applications/Visual Studio Code.app" }),
        };

        public static void Init(String dataDirectory)
        {
            _dir = Path.Combine(dataDirectory, "icons");
            try
            {
                Directory.CreateDirectory(_dir);
            }
            catch (Exception ex)
            {
                PluginLog.Warning(ex, "icon folder");
            }
        }

        // Rex's own per-app tab icons live in this bundle, as grey "block-glyph-<name>" images that Rex
        // tints when it draws a tab.
        private const String RexGlyphBundle = "/Applications/Rex.app/Contents/Resources/SuperBlockIcons_SuperBlockIcons.bundle";

        // Renders one glyph from an asset bundle into a tinted PNG (JavaScript for Automation + AppKit;
        // no app is controlled, so no permission prompt).
        private const String GlyphScript = @"ObjC.import('AppKit');
function run(argv) {
  var bundle = $.NSBundle.bundleWithPath(argv[0]);
  if (!bundle || bundle.isNil()) return 'no bundle';
  var img = bundle.imageForResource(argv[1]);
  if (!img || img.isNil()) return 'missing';
  var size = parseInt(argv[3]);
  var rep = $.NSBitmapImageRep.alloc.initWithBitmapDataPlanesPixelsWidePixelsHighBitsPerSampleSamplesPerPixelHasAlphaIsPlanarColorSpaceNameBytesPerRowBitsPerPixel(
    null, size, size, 8, 4, true, false, $.NSDeviceRGBColorSpace, 0, 0);
  $.NSGraphicsContext.saveGraphicsState;
  $.NSGraphicsContext.setCurrentContext($.NSGraphicsContext.graphicsContextWithBitmapImageRep(rep));
  var r = $.NSMakeRect(0, 0, size, size);
  img.drawInRectFromRectOperationFraction(r, $.NSZeroRect, $.NSCompositingOperationSourceOver, 1.0);
  var hex = argv[4];
  $.NSColor.colorWithSRGBRedGreenBlueAlpha(parseInt(hex.substr(0,2),16)/255, parseInt(hex.substr(2,2),16)/255, parseInt(hex.substr(4,2),16)/255, 1.0).set;
  $.NSRectFillUsingOperation(r, $.NSCompositingOperationSourceAtop);
  $.NSGraphicsContext.restoreGraphicsState;
  rep.representationUsingTypeProperties($.NSBitmapImageFileTypePNG, $()).writeToFileAtomically(argv[2], true);
  return 'ok';
}";

        // The icon Rex shows on a tab, by Rex's glyph name (claude, vite, zsh, btop...): Claude in its
        // orange, everything else white. Null if Rex has no such icon (the caller falls back).
        public static BitmapImage RexGlyph(String glyph)
        {
            if (String.IsNullOrEmpty(glyph) || _dir == null)
            {
                return null;
            }
            var tint = glyph == "claude" ? "D97757" : "E8EBF2";
            return Cache.GetOrAdd($"glyph:{glyph}:{tint}", _ => LoadGlyph(glyph, tint));
        }

        private static BitmapImage LoadGlyph(String glyph, String tint)
        {
            try
            {
                var png = Path.Combine(_dir, $"glyph-{glyph}-{tint}.png");
                if (!File.Exists(png))
                {
                    var script = Path.Combine(_dir, "rex-glyph.js");
                    File.WriteAllText(script, GlyphScript);
                    var psi = new ProcessStartInfo("/usr/bin/osascript") { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
                    foreach (var a in new[] { "-l", "JavaScript", script, RexGlyphBundle, "block-glyph-" + glyph, png, "160", tint })
                    {
                        psi.ArgumentList.Add(a);
                    }
                    using var p = Process.Start(psi);
                    var result = p.StandardOutput.ReadToEnd().Trim();
                    p.WaitForExit(15000);
                    if (result != "ok")
                    {
                        PluginLog.Warning($"Rex glyph {glyph}: {result} {p.StandardError.ReadToEnd().Trim()}");
                    }
                }
                return File.Exists(png) && BitmapImage.TryCreateFromFile(png, out var img) ? img : null;
            }
            catch (Exception ex)
            {
                PluginLog.Warning(ex, $"Rex glyph {glyph}");
                return null;
            }
        }

        public static BitmapImage For(String kind)
        {
            if (String.IsNullOrEmpty(kind) || _dir == null)
            {
                return null;
            }
            return Cache.GetOrAdd(kind, Load);
        }

        private static BitmapImage Load(String kind)
        {
            try
            {
                var png = Path.Combine(_dir, kind + ".png");
                if (!File.Exists(png))
                {
                    var icns = FindIcns(kind);
                    if (icns == null)
                    {
                        return null;
                    }
                    var psi = new ProcessStartInfo("/usr/bin/sips") { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
                    foreach (var a in new[] { "-s", "format", "png", "-Z", "160", icns, "--out", png })
                    {
                        psi.ArgumentList.Add(a);
                    }
                    using var p = Process.Start(psi);
                    p.WaitForExit(10000);
                }
                return File.Exists(png) && BitmapImage.TryCreateFromFile(png, out var img) ? img : null;
            }
            catch (Exception ex)
            {
                PluginLog.Warning(ex, $"no icon for {kind}");
                return null;
            }
        }

        private static String FindIcns(String kind)
        {
            foreach (var (k, apps) in Known)
            {
                if (k != kind)
                {
                    continue;
                }
                foreach (var app in apps)
                {
                    var res = Path.Combine(app, "Contents", "Resources");
                    if (!Directory.Exists(res))
                    {
                        continue;
                    }
                    var name = ReadIconName(Path.Combine(app, "Contents", "Info.plist"));
                    if (name != null)
                    {
                        var f = Path.Combine(res, name.EndsWith(".icns", StringComparison.Ordinal) ? name : name + ".icns");
                        if (File.Exists(f))
                        {
                            return f;
                        }
                    }
                    foreach (var f in Directory.EnumerateFiles(res, "*.icns"))
                    {
                        return f;
                    }
                }
            }
            return null;
        }

        private static String ReadIconName(String plist)
        {
            try
            {
                var psi = new ProcessStartInfo("/usr/bin/plutil") { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
                foreach (var a in new[] { "-extract", "CFBundleIconFile", "raw", "-o", "-", plist })
                {
                    psi.ArgumentList.Add(a);
                }
                using var p = Process.Start(psi);
                var outp = p.StandardOutput.ReadToEnd().Trim();
                p.WaitForExit(5000);
                return p.ExitCode == 0 && outp.Length > 0 ? outp : null;
            }
            catch
            {
                return null;
            }
        }
    }
}
