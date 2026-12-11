namespace Loupedeck.ClaudeTermDeckPlugin
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Linq;
    using System.Text;
    using System.Text.Json.Nodes;

    // The session files hook.sh writes (~/.claude/termdeck/sessions/<id>.json), one per terminal
    // Claude Code session. Read as raw JSON so writing one back never drops a field the hook keeps.
    internal static class HookSessions
    {
        public static readonly String[] Waiting = { "permission", "question", "error", "idle" };

        public static readonly Dictionary<String, Int32> Order = new Dictionary<String, Int32>
        {
            ["permission"] = 0, ["question"] = 1, ["error"] = 2, ["idle"] = 3, ["working"] = 4,
        };

        // Every live terminal session: dead ones are pruned (their claude process is gone), Claude
        // Desktop / IDE sessions skipped. Adds "project" and "terminal".
        public static List<JsonObject> Load(Boolean prune = true)
        {
            var list = new List<JsonObject>();
            IEnumerable<String> files;
            try
            {
                files = Directory.EnumerateFiles(Shell.SessionsDir, "*.json").ToList();
            }
            catch
            {
                return list;
            }
            foreach (var path in files)
            {
                JsonObject s;
                try
                {
                    s = JsonNode.Parse(File.ReadAllText(path)) as JsonObject;
                }
                catch
                {
                    continue;
                }
                if (s == null || Shell.Str(s, "session_id") == null)
                {
                    continue;
                }
                if (!Shell.PidAlive(Shell.Num(s, "pid")))
                {
                    if (prune)
                    {
                        try { File.Delete(path); } catch { }
                    }
                    continue;
                }
                var entry = Shell.Str(s, "entrypoint");
                if (!String.IsNullOrEmpty(entry) && entry != "cli")
                {
                    continue;           // Claude Desktop / IDE sessions belong to other tools
                }
                FixStale(s, path);
                s["project"] = Basename(Shell.Str(s, "project_dir") ?? Shell.Str(s, "cwd") ?? "") ?? "?";
                s["terminal"] = TerminalKind(s);
                list.Add(s);
            }
            return list
                .OrderBy(s => Order.TryGetValue(Shell.Str(s, "state") ?? "", out var o) ? o : 5)
                .ThenByDescending(s => Shell.Num(s, "updated"))
                .ToList();
        }

        public static String Basename(String path)
        {
            var p = (path ?? "").TrimEnd('/');
            var name = p[(p.LastIndexOf('/') + 1)..];
            return name.Length > 0 ? name : null;
        }

        private static String TerminalKind(JsonObject s)
        {
            if (!String.IsNullOrEmpty(Shell.Str(s, "rex_block")))
            {
                return "rex";
            }
            var term = Shell.Str(s, "term") ?? "";
            if (Shell.Bool(s, "ghostty") || term.Equals("ghostty", StringComparison.OrdinalIgnoreCase))
            {
                return "ghostty";
            }
            return (term.Length > 0 ? term : "terminal").ToLowerInvariant();
        }

        public static String LastTranscriptLine(String path, Int32 size = 16384)
        {
            try
            {
                using var f = File.OpenRead(path);
                var start = Math.Max(0, f.Length - size);
                f.Seek(start, SeekOrigin.Begin);
                var buf = new Byte[f.Length - start];
                var n = f.Read(buf, 0, buf.Length);
                var lines = Encoding.UTF8.GetString(buf, 0, n).Trim().Split('\n');
                return lines.Length > 0 ? lines[^1].TrimEnd('\r') : "";
            }
            catch
            {
                return "";
            }
        }

        private static Double MTime(String path) =>
            new DateTimeOffset(File.GetLastWriteTimeUtc(path)).ToUnixTimeMilliseconds() / 1000.0;

        // Claude Code sends no hook event when you press Esc or answer "No" in the terminal, so a session
        // can look like it is still working or still asking. The transcript shows what happened.
        private static void FixStale(JsonObject s, String path)
        {
            var state = Shell.Str(s, "state");
            if (state != "permission" && state != "question" && state != "working")
            {
                return;
            }
            var tr = Shell.Str(s, "transcript");
            Double mtime;
            try
            {
                if (!String.IsNullOrEmpty(tr) && !File.Exists(tr))
                {
                    return;
                }
                mtime = String.IsNullOrEmpty(tr) ? 0 : MTime(tr);
            }
            catch
            {
                return;
            }
            var updated = Shell.Num(s, "updated");
            if (mtime <= updated + 1)
            {
                return;
            }
            var last = LastTranscriptLine(tr);
            var interrupted = last.Contains("[Request interrupted by user");
            if (state == "working" && !interrupted)
            {
                return;
            }
            if (!interrupted)
            {
                if (state != "permission")
                {
                    return;
                }
                try
                {
                    if (Shell.Str(JsonNode.Parse(last), "type") != "user")
                    {
                        return;                 // a late write of Claude's own message
                    }
                }
                catch
                {
                    return;
                }
            }
            var fix = new JsonObject
            {
                ["state"] = "idle", ["request_id"] = null, ["can_always"] = false, ["tool"] = null, ["detail"] = null,
                ["message"] = interrupted ? "Interrupted. Waiting for you." : "Answered in the terminal.",
                ["updated"] = mtime,
            };
            foreach (var kv in fix)
            {
                s[kv.Key] = kv.Value?.DeepClone();
            }
            Update(path, cur => Shell.Num(cur, "updated") == updated, fix);
        }

        // Rewrites a session file with some fields changed, if `when` still holds for what is on disk.
        public static Boolean Update(String path, Func<JsonObject, Boolean> when, JsonObject changes)
        {
            try
            {
                if (!(JsonNode.Parse(File.ReadAllText(path)) is JsonObject cur) || !when(cur))
                {
                    return false;           // nothing there, or something newer arrived meanwhile
                }
                foreach (var kv in changes)
                {
                    cur[kv.Key] = kv.Value?.DeepClone();
                }
                var tmp = path + ".fix";
                File.WriteAllText(tmp, cur.ToJsonString());
                File.Move(tmp, path, true);
                return true;
            }
            catch
            {
                return false;
            }
        }
    }
}
