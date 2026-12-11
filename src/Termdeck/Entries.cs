namespace Loupedeck.ClaudeTermDeckPlugin
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Linq;
    using System.Text.Json.Nodes;
    using System.Text.RegularExpressions;
    using System.Threading.Tasks;

    // Builds the list the keys show: every Rex tab plus every other terminal Claude session, in Rex's
    // sidebar order (key 1 = the top tab), with one waiting tab moved onto the last main-page tab key.
    //   kind "claude": a Claude Code session (hook state, or Rex's own status until the hook hears from it)
    //   kind "tab":    any other Rex tab (a shell, a dev server, btop...), one per tab
    internal static class Entries
    {
        private const Double LayoutTtl = 3;      // seconds the Rex layout (sessions, tabs, panes) is reused
        private const Double DetailTtl = 15;     // seconds a pane's program/title/status is reused
        private const Int32 DefaultTabKeys = 6;

        private static readonly HashSet<String> Shells = new HashSet<String>
            { "zsh", "bash", "fish", "sh", "nu", "nushell", "login", "dash", "ksh", "tcsh" };

        private static readonly Regex AutoTab = new Regex(@"^Window [0-9a-f]{6,}$");
        private static readonly Regex TrailingVersion = new Regex(@"[\d.]+$");

        private static readonly String GlyphCatalog =
            "/Applications/Rex.app/Contents/Resources/SuperBlockIcons_SuperBlockIcons.bundle/Contents/Resources/Assets.car";

        private static readonly String ConfigFile = Path.Combine(Shell.BaseDir, "config.json");
        private static readonly String DumpFile = Path.Combine(Shell.BaseDir, "entries.json");

        private sealed class Pane
        {
            public String Block, RexSessionId, RexSession, WindowId, Tab;
            public Boolean Focused;
            public Int32[] Pos;
            public Detail D = new Detail();
        }

        private sealed class Detail
        {
            public String Argv0 = "", Cwd = "", Title, App, RexState;
            public Double At;
        }

        private static readonly Object CacheLock = new Object();
        private static List<Pane> _panes = new List<Pane>();
        private static Double _panesAt;
        private static Dictionary<String, Detail> _details = new Dictionary<String, Detail>();
        private static HashSet<String> _glyphs;
        private static Double _glyphsAt;
        private static String _lastDump;

        // Forget the Rex layout so the next build reads it again (after opening a tab, window or session).
        public static void InvalidateLayout()
        {
            lock (CacheLock)
            {
                _panesAt = 0;
            }
        }

        public static List<SessionInfo> Build()
        {
            var sessions = HookSessions.Load();
            var server = sessions.Select(s => Shell.Str(s, "rex_server")).FirstOrDefault(v => !String.IsNullOrEmpty(v));
            var panes = RexPanes(server);
            var byBlock = new Dictionary<String, JsonObject>();
            foreach (var s in sessions)
            {
                var b = Shell.Str(s, "rex_block");
                if (!String.IsNullOrEmpty(b))
                {
                    byBlock[b] = s;
                }
            }
            Boolean IsClaude(Pane p) => byBlock.ContainsKey(p.Block) || (p.D.App ?? "").StartsWith("claude");

            var claudeTabs = new HashSet<String>(panes.Where(IsClaude).Select(p => p.WindowId ?? ""));
            var output = new List<SessionInfo>();
            var seen = new HashSet<String>();
            foreach (var p in panes)
            {
                var cwdName = HookSessions.Basename(p.D.Cwd);
                if (byBlock.TryGetValue(p.Block, out var hs))
                {
                    var e = FromHook(hs);
                    e.Kind = "claude";
                    e.Glyph = "claude";
                    e.App = Or(p.D.App, "claude-code");
                    e.Tab = p.Tab;
                    e.Title = p.D.Title;
                    e.RexSession = p.RexSession;
                    e.Name = Or(p.Tab, p.D.Title, p.RexSession, e.Project);
                    output.Add(e);
                    seen.Add(e.Id);
                }
                else if (IsClaude(p))
                {
                    output.Add(new SessionInfo
                    {
                        Id = "rex:" + p.Block, Kind = "claude", Terminal = "rex", RexBlock = p.Block, RexServer = server,
                        State = RexState(p.D.RexState), Name = Or(p.Tab, p.D.Title, p.RexSession, "claude"),
                        Project = cwdName ?? "?", App = Or(p.D.App, "claude-code"), Glyph = "claude",
                        Tab = p.Tab, Title = p.D.Title, RexSession = p.RexSession, Cwd = p.D.Cwd,
                    });
                }
                else if (!claudeTabs.Contains(p.WindowId ?? "") && p.Focused)
                {
                    var first = p.D.Argv0.Split((Char[])null, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "";
                    var prog = (HookSessions.Basename(first) ?? "").TrimStart('-');
                    var shell = prog.Length == 0 || Shells.Contains(prog);
                    var glyph = PickGlyph(p.D.Argv0, p.D.App);
                    var tool = glyph is "terminal" or "node" or "zsh" or "bash" ? prog : glyph;   // "npm exec vite" -> vite
                    output.Add(new SessionInfo
                    {
                        Id = "tab:" + p.Block, Kind = "tab", Terminal = "rex", RexBlock = p.Block, RexServer = server,
                        State = shell ? "shell" : "running",
                        Name = Or(p.Tab, shell ? cwdName : null, p.D.Title, tool, "shell"),
                        Project = cwdName ?? "?", App = Or(p.D.App, prog), Program = p.D.Argv0, Glyph = glyph,
                        Tab = p.Tab, Title = p.D.Title, RexSession = p.RexSession, Cwd = p.D.Cwd,
                    });
                }
            }
            // Ghostty and other terminals, after the Rex tabs, oldest first.
            foreach (var s in sessions.Where(s => !seen.Contains(Shell.Str(s, "session_id"))).OrderBy(s => Shell.Num(s, "started")))
            {
                var e = FromHook(s);
                e.Kind = "claude";
                e.Glyph = e.Terminal == "rex" ? "claude" : null;
                e.Name = e.Project;
                output.Add(e);
            }

            var counts = output.GroupBy(e => e.Name ?? "").ToDictionary(g => g.Key, g => g.Count());
            foreach (var e in output)
            {
                if (counts[e.Name ?? ""] > 1 && !String.IsNullOrEmpty(e.Title))
                {
                    e.Name = e.Title;
                }
            }

            var arranged = Arrange(output, TabKeys());
            Dump(arranged);
            return arranged;
        }

        public static SessionInfo FromHook(JsonObject s) => new SessionInfo
        {
            Id = Shell.Str(s, "session_id"),
            Project = Shell.Str(s, "project") ?? "?",
            Terminal = Shell.Str(s, "terminal"),
            State = Shell.Str(s, "state"),
            Tool = Shell.Str(s, "tool"),
            Detail = Shell.Str(s, "detail"),
            Message = Shell.Str(s, "message"),
            Model = Shell.Str(s, "model"),
            Effort = Shell.Str(s, "effort"),
            CanAlways = Shell.Bool(s, "can_always"),
            Updated = Shell.Num(s, "updated"),
            Started = Shell.Num(s, "started"),
            RexBlock = Shell.Str(s, "rex_block"),
            RexServer = Shell.Str(s, "rex_server"),
            Tty = Shell.Str(s, "tty"),
            Transcript = Shell.Str(s, "transcript"),
            RequestId = Shell.Str(s, "request_id"),
            Cwd = Shell.Str(s, "cwd"),
            Kind = "claude",
        };

        private static String Or(params String[] values) => values.FirstOrDefault(v => !String.IsNullOrEmpty(v));

        // ---- the last tab key ---------------------------------------------------------------------

        private static Int32 TabKeys()
        {
            try
            {
                var n = JsonNode.Parse(File.ReadAllText(ConfigFile))?["tab_keys"];
                return n == null ? DefaultTabKeys : Math.Max(0, n.GetValue<Int32>());
            }
            catch
            {
                return DefaultTabKeys;
            }
        }

        // Lower is more urgent: permission, question, error, idle (your turn); everything else last.
        private static Int32 Urgency(SessionInfo e) =>
            HookSessions.Waiting.Contains(e.State) && HookSessions.Order.TryGetValue(e.State, out var o) ? o : 99;

        // Keep the sidebar order, but if a tab past the last tab key is waiting for you and is more urgent
        // than the tab on that key, it takes that key; the tab it replaces moves to the next key.
        public static List<SessionInfo> Arrange(List<SessionInfo> entries, Int32 keys)
        {
            if (keys <= 0 || entries.Count <= keys)
            {
                return entries;
            }
            var (cand, i) = entries.Select((e, idx) => (e, idx)).Skip(keys)
                .OrderBy(p => Urgency(p.e)).ThenByDescending(p => p.e.Updated).ThenBy(p => p.idx).First();
            if (Urgency(cand) >= Urgency(entries[keys - 1]))
            {
                return entries;
            }
            cand.Promoted = i + 1;
            var result = entries.Take(keys - 1).ToList();
            result.Add(cand);
            result.AddRange(entries.Skip(keys - 1).Take(i - (keys - 1)));
            result.AddRange(entries.Skip(i + 1));
            return result;
        }

        // ---- Rex ----------------------------------------------------------------------------------

        // Rex's own status for a Claude pane, for sessions the hook has not heard from yet.
        private static String RexState(String state)
        {
            var st = (state ?? "").ToLowerInvariant();
            if (st is "working" or "running" or "busy" or "thinking")
            {
                return "working";
            }
            return new[] { "permission", "approval", "attention", "input", "wait", "blocked" }.Any(st.Contains) ? "permission" : "idle";
        }

        // Every terminal pane with its details. Layout and details are cached; stale ones are read again,
        // all at once. A failed read keeps the last good details, so a Claude pane never turns into a
        // plain tab (whose keys send Ctrl+C) because of one slow query.
        private static List<Pane> RexPanes(String server)
        {
            var now = Shell.Now;
            List<Pane> panes;
            Dictionary<String, Detail> details;
            lock (CacheLock)
            {
                if (now - _panesAt > LayoutTtl || _panes.Count == 0)
                {
                    var fresh = RexLayout(server, _panes.Count > 0);
                    if (fresh != null && (fresh.Count > 0 || _panes.Count == 0))
                    {
                        _panes = fresh;
                        _panesAt = now;
                    }
                }
                panes = _panes;
                details = _details;
            }

            var stale = panes.Where(p => !details.TryGetValue(p.Block, out var d) || now - d.At > DetailTtl).ToList();
            var got = new Detail[stale.Count];
            Parallel.For(0, stale.Count, new ParallelOptions { MaxDegreeOfParallelism = 8 }, i => got[i] = PaneDetails(server, stale[i].Block));

            var next = new Dictionary<String, Detail>();
            foreach (var p in panes)
            {
                details.TryGetValue(p.Block, out var d);
                var idx = stale.IndexOf(p);
                if (idx >= 0)
                {
                    if (got[idx] != null)
                    {
                        d = got[idx];
                    }
                    else if (d != null)
                    {
                        d.At = now - DetailTtl + 3;     // keep it, try again in a few seconds
                    }
                    else
                    {
                        d = new Detail { At = now - DetailTtl + 3 };
                    }
                }
                next[p.Block] = d;
                p.D = d;
            }
            lock (CacheLock)
            {
                _details = next;
            }
            return panes;
        }

        // Every terminal pane of every tab, in the order Rex's sidebar shows them; null if Rex did not
        // answer (or, when there is an earlier layout to keep, if any session did not answer).
        private static List<Pane> RexLayout(String server, Boolean havePrevious)
        {
            var ls = Shell.RexJson(server, 2000, "ls", "--json");
            if (ls == null)
            {
                return null;
            }
            var sessions = Shell.Items(ls, "sessions").ToList();
            var infos = new JsonNode[sessions.Count];
            Parallel.For(0, sessions.Count, new ParallelOptions { MaxDegreeOfParallelism = 8 },
                i => infos[i] = Shell.RexJson(server, 2000, "session", "inspect", Shell.Str(sessions[i], "session_id") ?? "", "--json"));
            if (havePrevious && infos.Any(i => i == null))
            {
                return null;            // a slow answer must not drop that session's tabs off the keys
            }

            var panes = new List<Pane>();
            for (var si = 0; si < sessions.Count; si++)
            {
                var sess = sessions[si];
                var info = infos[si];
                var sid = Shell.Str(sess, "session_id");
                var wi = 0;
                foreach (var w in Shell.Items(info, "windows"))
                {
                    var label = (Shell.Str(w, "label") ?? "").Trim();
                    var blocks = Shell.Items(w, "layers").SelectMany(layer => Shell.Items(layer, "blocks")).ToList();
                    for (var pi = 0; pi < blocks.Count; pi++)
                    {
                        var b = blocks[pi];
                        if (!(Shell.Str(b, "flavor") ?? "").StartsWith("com.superlogical.terminal"))
                        {
                            continue;
                        }
                        panes.Add(new Pane
                        {
                            Block = Shell.Str(b, "block_id"),
                            RexSessionId = sid,
                            RexSession = Or((Shell.Str(sess, "label") ?? "").Trim(), (Shell.Str(info, "label") ?? "").Trim()),
                            WindowId = Shell.Str(w, "window_id"),
                            Tab = label.Length > 0 && !AutoTab.IsMatch(label) ? label : null,
                            Focused = Shell.Str(w, "focused_block_id") == Shell.Str(b, "block_id"),
                            Pos = new[] { si, wi, pi },
                        });
                    }
                    wi++;
                }
            }
            return panes.Where(p => p.Block != null).ToList();
        }

        // What runs in a pane: program, folder, title, and Rex's status for Claude. Null if Rex did not answer.
        private static Detail PaneDetails(String server, String block)
        {
            String[] Call(String method) => new[] { "block", "call", "-s", block, "-b", block, method };
            JsonNode proc = null, title = null;
            Parallel.Invoke(
                () => proc = Shell.RexJson(server, 2000, Call("process")),
                () => title = Shell.RexJson(server, 2000, Call("title")));
            if (proc == null)
            {
                return null;
            }
            var fg = proc["foreground"];
            var d = new Detail
            {
                Argv0 = Or(Shell.Str(fg, "argv0"), Shell.Str(fg, "name")) ?? "",
                Cwd = Shell.Str(fg, "cwd") ?? "",
                Title = Or(CleanTitle(Shell.Str(title, "title"))),
                At = Shell.Now,
            };
            var first = d.Argv0.Split((Char[])null, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "";
            if (HookSessions.Basename(first) == "claude" || (Shell.Str(fg, "path") ?? "").Contains("/claude/"))
            {
                var rec = Shell.Items(Shell.RexJson(server, 2000, Call("program_status")), "records").FirstOrDefault();
                if (rec != null)
                {
                    d.App = Or(Shell.Str(rec, "effective_app"), Shell.Str(rec, "app"));
                    d.RexState = Shell.Str(rec, "state");
                }
                d.App ??= "claude-code";
            }
            return d;
        }

        // Claude Code prefixes its terminal title with a spinner or status glyph; drop it.
        private static String CleanTitle(String t)
        {
            t = (t ?? "").Trim();
            while (t.Length > 0 && !Char.IsLetterOrDigit(t[0]))
            {
                t = t[1..].TrimStart();
            }
            return t;
        }

        // The names of Rex's own tab icons (block-glyph-<name>), read from Rex's asset catalog.
        private static HashSet<String> GlyphNames()
        {
            if (_glyphs != null && (_glyphs.Count > 0 || Shell.Now - _glyphsAt < 60))
            {
                return _glyphs;
            }
            var names = new HashSet<String>();
            var (code, stdout, _) = Shell.Run("/usr/bin/assetutil", new[] { "--info", GlyphCatalog }, 10000);
            if (code == 0)
            {
                try
                {
                    foreach (var a in JsonNode.Parse(stdout) as JsonArray ?? new JsonArray())
                    {
                        var n = Shell.Str(a, "Name") ?? "";
                        if (n.StartsWith("block-glyph-"))
                        {
                            names.Add(n["block-glyph-".Length..]);
                        }
                    }
                }
                catch
                {
                }
            }
            _glyphs = names;
            _glyphsAt = Shell.Now;
            return names;
        }

        // Choose the Rex icon for a pane the way Rex's tabs do: the recognised app, else the program.
        private static String PickGlyph(String argv0, String app)
        {
            if (app != null && app.StartsWith("claude"))
            {
                return "claude";
            }
            var names = GlyphNames();
            if (!String.IsNullOrEmpty(app) && names.Contains(app))
            {
                return app;
            }
            var tokens = (argv0 ?? "").Split((Char[])null, StringSplitOptions.RemoveEmptyEntries).Take(5).Select(t =>
            {
                t = (HookSessions.Basename(t) ?? "").TrimStart('-').ToLowerInvariant();
                var v = TrailingVersion.Replace(t, "");        // python3.12 -> python
                return v.Length > 0 ? v : t;
            }).ToList();
            foreach (var t in tokens.Skip(1))                   // "npm exec vite" -> vite
            {
                if (names.Contains(t) && t is not ("exec" or "run" or "x"))
                {
                    return t;
                }
            }
            var alias = new Dictionary<String, String> { ["npm"] = "node", ["npx"] = "node", ["nvim"] = "neovim", ["vi"] = "vim", ["login"] = "terminal" };
            foreach (var t0 in tokens)
            {
                var t = alias.TryGetValue(t0, out var a) ? a : t0;
                if (names.Contains(t))
                {
                    return t;
                }
            }
            return "terminal";
        }

        // ---- debugging ----------------------------------------------------------------------------

        // ~/.claude/termdeck/entries.json: what the keys show right now, in key order.
        private static void Dump(List<SessionInfo> entries)
        {
            var arr = new JsonArray();
            foreach (var e in entries)
            {
                arr.Add(new JsonObject
                {
                    ["session_id"] = e.Id, ["kind"] = e.Kind, ["project"] = e.Project, ["name"] = e.Name,
                    ["rex_session"] = e.RexSession, ["tab"] = e.Tab, ["title"] = e.Title, ["app"] = e.App,
                    ["glyph"] = e.Glyph, ["program"] = e.Program, ["terminal"] = e.Terminal, ["state"] = e.State,
                    ["tool"] = e.Tool, ["detail"] = e.Detail, ["message"] = e.Message, ["model"] = e.Model,
                    ["effort"] = e.Effort, ["can_always"] = e.CanAlways, ["cwd"] = e.Cwd, ["tty"] = e.Tty,
                    ["rex_block"] = e.RexBlock, ["updated"] = e.Updated, ["promoted"] = e.Promoted > 0 ? e.Promoted : null,
                });
            }
            var text = arr.ToJsonString(new System.Text.Json.JsonSerializerOptions { WriteIndented = true });
            if (text == _lastDump)
            {
                return;
            }
            try
            {
                File.WriteAllText(DumpFile + ".tmp", text);
                File.Move(DumpFile + ".tmp", DumpFile, true);
                _lastDump = text;
            }
            catch
            {
            }
        }
    }
}
