namespace Loupedeck.ClaudeTermDeckPlugin
{
    using System;
    using System.Collections.Generic;
    using System.Diagnostics;
    using System.IO;
    using System.Linq;
    using System.Runtime.InteropServices;
    using System.Text.Json.Nodes;
    using System.Threading;

    // Paths, child processes and the rex CLI. The plugin process has no login shell, so PATH is set
    // explicitly; programs start through posix_spawn (see Spawn), falling back to Process.Start.
    internal static class Shell
    {
        public static readonly String Home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        public static readonly String BaseDir = Path.Combine(Home, ".claude", "termdeck");
        public static readonly String SessionsDir = Path.Combine(BaseDir, "sessions");

        private static readonly String[] SearchDirs =
        {
            "/usr/bin", "/bin", "/usr/sbin", "/sbin", "/opt/homebrew/bin", "/usr/local/bin",
            Path.Combine(Home, ".local", "bin"), Path.Combine(Home, "bin"),
        };

        private static readonly String SearchPath = String.Join(":", SearchDirs);

        private static readonly String RexFallback = Path.Combine(Home,
            "Library/Application Support/com.superlogical.rex/RexServer/Versions/Current/Rex Server.app/Contents/MacOS/rex");

        // Rex queries run in parallel, but not too many at once.
        private static readonly SemaphoreSlim Slots = new SemaphoreSlim(8);

        private static readonly Lazy<String> RexPath = new Lazy<String>(() =>
        {
            var found = SearchDirs.Select(d => Path.Combine(d, "rex")).FirstOrDefault(File.Exists) ?? RexFallback;
            PluginLog.Info($"rex CLI: {found}");
            return found;
        });

        public static String Rex => RexPath.Value;

        private static readonly Lazy<Dictionary<String, String>> Env = new Lazy<Dictionary<String, String>>(() => Spawn.Environment(Home, SearchPath));

        // Runs a program and waits for it (killed after timeoutMs). Never throws. Unless limited is false,
        // it waits for one of the 8 slots shared by all Rex queries.
        public static (Int32 Code, String Out, String Err) Run(String exe, IEnumerable<String> args, Int32 timeoutMs = 15000, Boolean limited = true)
        {
            if (limited)
            {
                Slots.Wait();
            }
            try
            {
                var list = args as IReadOnlyList<String> ?? args.ToList();
                var fast = Spawn.Run(exe, list, Env.Value, Home, timeoutMs);
                if (fast != null)
                {
                    return fast.Value;
                }
                var psi = new ProcessStartInfo(exe)
                {
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    WorkingDirectory = Home,
                };
                foreach (var a in list)
                {
                    psi.ArgumentList.Add(a);
                }
                psi.Environment["HOME"] = Home;
                psi.Environment["PATH"] = SearchPath;
                using var p = Process.Start(psi);
                var outTask = p.StandardOutput.ReadToEndAsync();
                var errTask = p.StandardError.ReadToEndAsync();
                if (!p.WaitForExit(timeoutMs))
                {
                    try { p.Kill(true); } catch { }
                    return (-1, "", "timed out");
                }
                p.WaitForExit();
                return (p.ExitCode, outTask.Result, errTask.Result);
            }
            catch (Exception ex)
            {
                return (-1, "", ex.Message);
            }
            finally
            {
                if (limited)
                {
                    Slots.Release();
                }
            }
        }

        public static Process Start(String exe, IEnumerable<String> args)
        {
            var psi = new ProcessStartInfo(exe)
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
                WorkingDirectory = Home,
            };
            foreach (var a in args)
            {
                psi.ArgumentList.Add(a);
            }
            psi.Environment["HOME"] = Home;
            psi.Environment["PATH"] = SearchPath;
            return Process.Start(psi);
        }

        private static List<String> RexArgs(String server, IEnumerable<String> args)
        {
            var all = new List<String>();
            if (!String.IsNullOrEmpty(server))
            {
                all.Add("-S");
                all.Add(server);
            }
            all.AddRange(args);
            return all;
        }

        // A rex command for a key press (never waits behind background queries): throws Fail with rex's
        // message if it does not work. Returns stdout.
        public static String RexRun(String server, params String[] args)
        {
            var (code, stdout, stderr) = Run(Rex, RexArgs(server, args), limited: false);
            if (code != 0)
            {
                var msg = (String.IsNullOrWhiteSpace(stderr) ? stdout : stderr).Trim();
                throw new Fail($"rex {args[0]} failed: {(msg.Length > 300 ? msg[..300] : msg)}");
            }
            return stdout;
        }

        // A rex query: its JSON output, or null if it failed or timed out. Background queries share the
        // slots; a key press passes limited: false through RexAct.
        public static JsonNode RexJson(String server, Int32 timeoutMs, params String[] args) => RexQuery(server, timeoutMs, true, args);

        public static JsonNode RexAct(String server, Int32 timeoutMs, params String[] args) => RexQuery(server, timeoutMs, false, args);

        private static JsonNode RexQuery(String server, Int32 timeoutMs, Boolean limited, String[] args)
        {
            var (code, stdout, _) = Run(Rex, RexArgs(server, args), timeoutMs, limited);
            if (code != 0 || String.IsNullOrWhiteSpace(stdout))
            {
                return null;
            }
            try
            {
                return JsonNode.Parse(stdout);
            }
            catch
            {
                return null;
            }
        }

        public static void Open(String app) => Run("/usr/bin/open", new[] { "-a", app }, 10000, limited: false);

        // AppleScript for Ghostty; argv items follow the script.
        public static String Osa(String script, params String[] argv)
        {
            var (code, stdout, stderr) = Run("/usr/bin/osascript", new[] { "-e", script }.Concat(argv), 15000, limited: false);
            if (code != 0)
            {
                var msg = stderr.Trim();
                throw new Fail($"Ghostty scripting failed: {(msg.Length > 300 ? msg[..300] : msg)}");
            }
            return stdout.Trim();
        }

        // ---- small JSON helpers -------------------------------------------------------------------

        public static String Str(JsonNode n, String key)
        {
            try
            {
                var v = n?[key];
                return v is JsonValue jv && jv.TryGetValue<String>(out var s) ? s : null;
            }
            catch
            {
                return null;
            }
        }

        public static Double Num(JsonNode n, String key)
        {
            try
            {
                var v = n?[key];
                if (v is JsonValue jv)
                {
                    if (jv.TryGetValue<Double>(out var d))
                    {
                        return d;
                    }
                    if (jv.TryGetValue<String>(out var s) && Double.TryParse(s, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out d))
                    {
                        return d;
                    }
                }
            }
            catch
            {
            }
            return 0;
        }

        public static Boolean Bool(JsonNode n, String key)
        {
            try
            {
                return n?[key] is JsonValue jv && jv.TryGetValue<Boolean>(out var b) && b;
            }
            catch
            {
                return false;
            }
        }

        public static IEnumerable<JsonNode> Items(JsonNode n, String key) =>
            n?[key] is JsonArray a ? a.Where(x => x != null) : Enumerable.Empty<JsonNode>();

        // ---- processes ----------------------------------------------------------------------------

        [DllImport("libc", SetLastError = true)]
        private static extern Int32 kill(Int32 pid, Int32 sig);

        private const Int32 ESRCH = 3;

        // False only when the process is certainly gone; unknown or not ours counts as alive.
        public static Boolean PidAlive(Double pid)
        {
            if (pid <= 0)
            {
                return true;
            }
            try
            {
                if (kill((Int32)pid, 0) == 0)
                {
                    return true;
                }
                return Marshal.GetLastPInvokeError() != ESRCH;
            }
            catch
            {
                return true;
            }
        }

        public static Double Now => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() / 1000.0;
    }

    // An action that cannot be done (shown in the log, never thrown at the device).
    internal sealed class Fail : Exception
    {
        public Fail(String message) : base(message) { }
    }
}
