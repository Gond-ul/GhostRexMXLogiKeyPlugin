namespace Loupedeck.ClaudeTermDeckPlugin
{
    using System;
    using System.Collections.Concurrent;
    using System.Collections.Generic;
    using System.IO;
    using System.Linq;
    using System.Text.Json.Nodes;
    using System.Text.RegularExpressions;
    using System.Threading;
    using System.Threading.Tasks;

    // What the keys do to a terminal: keystrokes, the model picker, bringing a tab to the front, opening
    // Rex tabs/windows/sessions. Rex panes go through the rex CLI, Ghostty through its AppleScript.
    internal static class Actions
    {
        private static readonly HashSet<String> Keys = new HashSet<String>
        {
            "escape", "enter", "up", "down", "left", "right", "tab", "shift+tab", "ctrl+c", "ctrl+l", "q", "space", "s",
            "shift+up", "shift+down", "1", "2", "3", "4", "5", "6", "7", "8", "9", "y", "n", "backspace",
        };

        private static readonly Dictionary<String, (String Name, String Mods)> GhosttyKeys = new Dictionary<String, (String, String)>
        {
            ["escape"] = ("escape", ""), ["enter"] = ("enter", ""), ["up"] = ("up", ""), ["down"] = ("down", ""),
            ["left"] = ("left", ""), ["right"] = ("right", ""), ["tab"] = ("tab", ""), ["shift+tab"] = ("tab", "shift"),
            ["ctrl+c"] = ("c", "control"), ["space"] = ("space", ""), ["backspace"] = ("backspace", ""),
            ["shift+up"] = ("up", "shift"), ["shift+down"] = ("down", "shift"),
        };

        private static readonly Dictionary<String, String> RexNew = new Dictionary<String, String>
        {
            ["tab"] = "client.tab.new", ["window"] = "client.window.new", ["session"] = "session.new",
        };

        private static readonly Regex PromptMarks = new Regex(@"(?m)^\s*(❯\s*)?1\.\s+Yes\b|Do you want to |esc to cancel");

        // Runs an action in the background, logs the outcome, then calls done (e.g. to refresh).
        public static void Run(Action done, params String[] args)
        {
            Task.Run(() =>
            {
                var what = String.Join(' ', args);
                var clock = System.Diagnostics.Stopwatch.StartNew();
                try
                {
                    var result = args[0] switch
                    {
                        "key" => Key(Find(args[1]), args[2]),
                        "model" => Model(Find(args[1])),
                        "focus" => Focus(Find(args[1])),
                        "new" => New(args[1]),
                        _ => throw new Fail($"unknown action {args[0]}"),
                    };
                    PluginLog.Info($"{what}: {result} ({clock.ElapsedMilliseconds} ms)");
                }
                catch (Fail f)
                {
                    PluginLog.Warning($"{what}: {f.Message}");
                }
                catch (Exception ex)
                {
                    PluginLog.Warning(ex, what);
                }
                try
                {
                    done?.Invoke();
                }
                catch (Exception ex)
                {
                    PluginLog.Verbose(ex, "after action");
                }
            });
        }

        // The session as it is right now: a Claude session from its hook file (read at press time),
        // a Rex-only tab from the current list.
        public static SessionInfo Find(String id)
        {
            if (!id.StartsWith("rex:") && !id.StartsWith("tab:"))
            {
                var s = HookSessions.Load(prune: false).FirstOrDefault(x => Shell.Str(x, "session_id") == id);
                if (s != null)
                {
                    return Entries.FromHook(s);
                }
            }
            return SessionStore.Instance.Get(id) ?? throw new Fail($"no live session {id}");
        }

        internal static String TtyPath(SessionInfo s)
        {
            var t = s.Tty ?? "";
            if (t.Length == 0 || t == "??" || t == "-")
            {
                throw new Fail("this session's terminal is unknown");
            }
            return t.StartsWith("/dev/") ? t : "/dev/" + t;
        }

        // argv: item 1 = tty path. Finds the Ghostty terminal surface attached to the session's tty.
        private const String GhosttyRef = "on run argv\n tell application \"Ghostty\"\n  set t to first terminal whose tty is (item 1 of argv)\n";

        public static void Press(SessionInfo s, String key)
        {
            key = key.ToLowerInvariant();
            if (!Keys.Contains(key))
            {
                throw new Fail($"unsupported key {key}");
            }
            switch (s.Terminal)
            {
                case "rex":
                    Shell.RexRun(s.RexServer, "send-key", "-s", s.RexBlock, "-b", s.RexBlock, key);
                    break;
                case "ghostty":
                    var (name, mods) = GhosttyKeys.TryGetValue(key, out var g) ? g : (key, "");
                    Shell.Osa(GhosttyRef + (mods.Length > 0
                        ? "  send key (item 2 of argv) modifiers (item 3 of argv) to t\n"
                        : "  send key (item 2 of argv) to t\n") + " end tell\nend run", TtyPath(s), name, mods);
                    break;
                default:
                    throw new Fail($"typing into {s.Terminal} is not supported; use the terminal");
            }
        }

        private static String Key(SessionInfo s, String key)
        {
            Press(s, key);
            key = key.ToLowerInvariant();
            if (s.NeedsPermission && (key == "enter" || key == "escape"))
            {
                SettlePermission(s, key);
            }
            return $"pressed {key}";
        }

        // After Enter/Esc on a permission prompt, Claude Code sends no hook event until the tool finishes
        // (or none at all for No/Esc), so the tab would stay red. If the prompt is gone from the screen,
        // record what happened: Enter = the tool is running (the stale-state check turns it to idle if
        // that was "No"), Esc = back to you.
        private static void SettlePermission(SessionInfo s, String key)
        {
            if (s.Terminal != "rex")
            {
                return;
            }
            var t0 = Shell.Now;
            Thread.Sleep(500);
            var lines = Shell.RexRun(s.RexServer, "capture", "-s", s.RexBlock, "-b", s.RexBlock, "--trim").Split('\n');
            var tail = String.Join("\n", lines.TakeLast(40).Where(l => l.Trim().Length > 0).TakeLast(15));
            if (PromptMarks.IsMatch(tail))
            {
                return;                     // still asking (moved within the prompt, or a second step)
            }
            var interrupted = HookSessions.LastTranscriptLine(s.Transcript ?? "").Contains("[Request interrupted by user");
            var change = key == "escape" || interrupted
                ? new JsonObject { ["state"] = "idle", ["tool"] = null, ["detail"] = null, ["message"] = "Answered in the terminal." }
                : new JsonObject { ["state"] = "working", ["message"] = null };
            change["request_id"] = null;
            change["can_always"] = false;
            change["updated"] = t0 - 2;     // a little before the key press, so an interrupt written after it still counts
            HookSessions.Update(Path.Combine(Shell.SessionsDir, s.Id + ".json"),
                cur => Shell.Str(cur, "state") == "permission" && Shell.Str(cur, "request_id") == s.RequestId, change);
        }

        // Option+P (chat:modelPicker) opens the model picker without touching what is in the prompt.
        private static String Model(SessionInfo s)
        {
            if (s.State == "permission" || s.State == "question")
            {
                throw new Fail($"{s.Project} is showing a {s.State}; not opening the model picker");
            }
            switch (s.Terminal)
            {
                case "rex":
                    Shell.RexRun(s.RexServer, "send-key", "-s", s.RexBlock, "-b", s.RexBlock, "alt+p");
                    break;
                case "ghostty":
                    // Option+P types "π" in Ghostty unless macos-option-as-alt is set, so send ESC p directly.
                    Shell.Osa(GhosttyRef + "  perform action \"text:\\\\x1bp\" on t\n end tell\nend run", TtyPath(s));
                    break;
                default:
                    throw new Fail($"typing into {s.Terminal} is not supported; use the terminal");
            }
            return "model picker";
        }

        private static IEnumerable<String> AppClients(JsonNode clients) => Shell.Items(clients, "clients")
            .Where(c => Shell.Str(c?["info"], "kind") == "app" && Shell.Str(c, "connection_state") == "connected")
            .Select(c => Shell.Str(c, "client_id"))
            .Where(id => id != null);

        // Brings the session's terminal tab to the front.
        private static String Focus(SessionInfo s)
        {
            switch (s.Terminal)
            {
                case "rex":
                    JsonNode sess = null, block = null, clients = null;
                    Parallel.Invoke(
                        () => sess = Shell.RexAct(s.RexServer, 15000, "session", "inspect", s.RexBlock, "--json"),
                        () => block = Shell.RexAct(s.RexServer, 15000, "block", "inspect", s.RexBlock, "--json"),
                        () => clients = Shell.RexAct(s.RexServer, 15000, "client", "ls", "--json"));
                    var sid = Shell.Str(sess, "session_id") ?? throw new Fail("Rex does not know this pane any more");
                    var window = Shell.Str(block?["block"], "window_id");
                    foreach (var client in AppClients(clients))
                    {
                        var args = new List<String> { "-C", client, "do", "session.select", "session_id=" + sid };
                        if (window != null)
                        {
                            args.Add("window_id=" + window);
                        }
                        try
                        {
                            Shell.RexRun(s.RexServer, args.ToArray());
                        }
                        catch (Fail)
                        {
                        }
                    }
                    Shell.RexRun(s.RexServer, "focus", "-s", sid, s.RexBlock);
                    Shell.Open("Rex");
                    break;
                case "ghostty":
                    Shell.Osa(GhosttyRef + "  focus t\n  activate\n end tell\nend run", TtyPath(s));
                    break;
                default:
                    var app = s.Terminal switch
                    {
                        "apple_terminal" => "Terminal",
                        "iterm.app" => "iTerm",
                        "vscode" => "Visual Studio Code",
                        _ => throw new Fail($"don't know how to focus {s.Terminal}"),
                    };
                    Shell.Open(app);
                    break;
            }
            return "focused";
        }

        // Opens a new Rex tab, app window or session, in the Rex app you are looking at.
        private static String New(String what)
        {
            if (!RexNew.TryGetValue(what, out var action))
            {
                throw new Fail("new what? tab, window or session");
            }
            var client = AppClients(Shell.RexAct(null, 5000, "client", "ls", "--json")).FirstOrDefault()
                ?? throw new Fail("the Rex app is not running");
            Shell.RexRun(null, "-C", client, "do", action);
            Shell.Open("Rex");
            return $"opened a new {what}";
        }
    }

    // Hold to talk: holds Space (Claude Code's push-to-talk) until Stop. Claude Code recognises a held key
    // by its stream of auto-repeats, so this sends a press, batches of repeats every 120 ms, then the
    // release (always, even on errors). A hard cap stops it if the key-up is ever lost.
    internal sealed class Talk
    {
        private const Int32 MaxSeconds = 120;
        private static readonly ConcurrentDictionary<Talk, Byte> Live = new ConcurrentDictionary<Talk, Byte>();

        private readonly CancellationTokenSource _stop = new CancellationTokenSource();

        public event Action Exited;

        public Boolean HasExited { get; private set; }

        public static Talk Start(String sessionId)
        {
            var t = new Talk();
            Live[t] = 0;
            Task.Run(() =>
            {
                try
                {
                    PluginLog.Info($"talk {sessionId}: {t.Hold(sessionId)}");
                }
                catch (Fail f)
                {
                    PluginLog.Warning($"talk {sessionId}: {f.Message}");
                }
                catch (Exception ex)
                {
                    PluginLog.Warning(ex, $"talk {sessionId}");
                }
                finally
                {
                    t.HasExited = true;
                    Live.TryRemove(t, out _);
                    try { t.Exited?.Invoke(); } catch { }
                }
            });
            return t;
        }

        public void Stop()
        {
            try { this._stop.Cancel(); } catch { }
        }

        public static void StopAll()
        {
            foreach (var t in Live.Keys)
            {
                t.Stop();
            }
        }

        private String Hold(String sessionId)
        {
            var s = Actions.Find(sessionId);
            // Space selects options in permission prompts and questions, so never hold it there.
            if (s.State != "idle" && s.State != "error" && s.State != "working")
            {
                throw new Fail($"{s.Project} is {s.State}; not dictating into it");
            }
            var started = DateTime.UtcNow;
            Boolean Over() => this._stop.IsCancellationRequested || (DateTime.UtcNow - started).TotalSeconds > MaxSeconds;

            if (s.Terminal == "rex")
            {
                void Send(String action, Int32 n)
                {
                    var args = new List<String>();
                    if (!String.IsNullOrEmpty(s.RexServer))
                    {
                        args.Add("-S");
                        args.Add(s.RexServer);
                    }
                    args.AddRange(new[] { "send-key", "-s", s.RexBlock, "-b", s.RexBlock, "--action", action });
                    args.AddRange(Enumerable.Repeat("space", n));
                    Shell.Run(Shell.Rex, args, 5000, limited: false);   // never queue behind a refresh
                }
                Send("press", 1);
                try
                {
                    while (!Over())
                    {
                        if (this._stop.Token.WaitHandle.WaitOne(120))
                        {
                            break;
                        }
                        Send("repeat", 6);
                    }
                }
                finally
                {
                    Send("release", 1);
                }
                return $"released after {(DateTime.UtcNow - started).TotalSeconds:0.0}s";
            }

            if (s.Terminal == "ghostty")
            {
                // One osascript holds the key until a stop file appears.
                var stopFile = Path.Combine(Shell.BaseDir, $".talk-stop-{Guid.NewGuid():N}");
                var script = "on run argv\n tell application \"Ghostty\"\n" +
                             "  set t to first terminal whose tty is (item 1 of argv)\n" +
                             "  set started to current date\n" +
                             "  send key \"space\" action press to t\n" +
                             "  repeat\n" +
                             "   try\n    alias (item 2 of argv as POSIX file)\n    exit repeat\n   end try\n" +
                             $"   if ((current date) - started) > {MaxSeconds} then exit repeat\n" +
                             "   send key \"space\" action press to t\n" +
                             "   delay 0.04\n" +
                             "  end repeat\n" +
                             "  send key \"space\" action release to t\n" +
                             " end tell\nend run";
                using var p = Shell.Start("/usr/bin/osascript", new[] { "-e", script, Actions.TtyPath(s), stopFile });
                var errTask = p.StandardError.ReadToEndAsync();
                try
                {
                    while (!Over() && !p.HasExited)
                    {
                        this._stop.Token.WaitHandle.WaitOne(100);
                    }
                    File.WriteAllText(stopFile, "");
                    if (!p.WaitForExit(5000))
                    {
                        try { p.Kill(true); } catch { }
                    }
                }
                finally
                {
                    try { File.Delete(stopFile); } catch { }
                }
                if (p.HasExited && p.ExitCode != 0)
                {
                    throw new Fail($"Ghostty scripting failed: {errTask.Result.Trim()}");
                }
                return $"released after {(DateTime.UtcNow - started).TotalSeconds:0.0}s";
            }

            throw new Fail($"hold-to-talk into {s.Terminal} is not supported");
        }
    }
}
