namespace Loupedeck.ClaudeTermDeckPlugin
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Linq;
    using System.Text;
    using System.Text.Json;
    using System.Threading;

    internal sealed class SessionInfo
    {
        public String Id;
        public String Project;
        public String Name;
        public String App;
        public String Kind;          // "claude" or "tab" (any other Rex tab)
        public String Glyph;         // Rex's tab icon name, e.g. claude, vite, zsh
        public String Terminal;
        public String State;
        public String Tool;
        public String Detail;
        public String Message;
        public String Model;
        public String Effort;
        public Boolean CanAlways;
        public Double Updated;
        public Int32 Promoted;       // >0: a waiting tab moved onto the last tab key from this sidebar position

        public Boolean NeedsPermission => this.State == "permission";

        public Boolean IsTab => this.Kind == "tab";

        // What decides how the tiles look: if none of this changed, nothing is repainted.
        public String Signature => $"{this.Id}|{this.Kind}|{this.Glyph}|{this.Name}|{this.Terminal}|{this.App}|{this.State}|{this.Tool}|{this.Detail}|{this.Model}|{this.Effort}|{this.CanAlways}|{this.Promoted}";

        public String DisplayName => String.IsNullOrWhiteSpace(this.Name) ? this.Project : this.Name;
    }

    // Polls the helper for terminal Claude Code sessions and lays them out on the keys in the order
    // Rex's sidebar shows them (key 1 = the top tab): Claude sessions and every other Rex tab. The helper
    // may move one waiting tab from past the last tab key onto that key (config.json "tab_keys").
    internal sealed class SessionStore : IDisposable
    {
        public const Int32 SlotCount = 27;     // three keypad pages

        public static SessionStore Instance { get; } = new SessionStore();

        private readonly Object _lock = new Object();
        private readonly String[] _slots = new String[SlotCount];
        private Dictionary<String, SessionInfo> _sessions = new Dictionary<String, SessionInfo>();
        private Timer _timer;
        private Int32 _polling;
        private String _dirSignature = "";
        private DateTime _lastFullPoll = DateTime.MinValue;
        private DateTime _lastHeartbeat = DateTime.MinValue;
        private String _lastSnapshot = "";

        public event Action Changed;

        // Ticks while any key shows a permission prompt, so those keys can breathe.
        public event Action Pulse;

        public Int32 PulsePhase { get; private set; }

        private Timer _pulseTimer;

        public void Start()
        {
            Helper.Heartbeat();
            this._timer = new Timer(_ => this.Tick(), null, 0, 700);
            this._pulseTimer = new Timer(_ => this.PulseTick(), null, 450, 450);
        }

        public void Dispose()
        {
            this._timer?.Dispose();
            this._timer = null;
            this._pulseTimer?.Dispose();
            this._pulseTimer = null;
            Helper.Goodbye();
        }

        private void PulseTick()
        {
            Boolean any;
            lock (this._lock)
            {
                any = this._slots.Any(id => id != null && this._sessions.TryGetValue(id, out var s) && s.NeedsPermission);
            }
            if (!any)
            {
                return;
            }
            this.PulsePhase = (this.PulsePhase + 1) % 4;
            try
            {
                this.Pulse?.Invoke();
            }
            catch (Exception ex)
            {
                PluginLog.Verbose(ex, "pulse");
            }
        }

        public SessionInfo GetSlot(Int32 slot)
        {
            lock (this._lock)
            {
                var id = slot >= 0 && slot < SlotCount ? this._slots[slot] : null;
                return id != null && this._sessions.TryGetValue(id, out var s) ? s : null;
            }
        }

        public SessionInfo Get(String id)
        {
            if (id == null)
            {
                return null;
            }
            lock (this._lock)
            {
                return this._sessions.TryGetValue(id, out var s) ? s : null;
            }
        }

        // Ask for a refresh soon (after an action), without waiting for the next file change.
        public void Poke() => this._lastFullPoll = DateTime.MinValue;

        private void Tick()
        {
            if (Interlocked.Exchange(ref this._polling, 1) == 1)
            {
                return;
            }
            try
            {
                var now = DateTime.UtcNow;
                if (now - this._lastHeartbeat > TimeSpan.FromSeconds(4))
                {
                    Helper.Heartbeat();
                    this._lastHeartbeat = now;
                }

                // Run the helper when a session file changed, and every few seconds regardless (it also
                // prunes ended sessions and notices interrupts, which change no session file).
                var sig = DirSignature();
                if (sig == this._dirSignature && now - this._lastFullPoll < TimeSpan.FromSeconds(3))
                {
                    return;
                }
                this._dirSignature = sig;
                this._lastFullPoll = now;
                this.Poll();
            }
            catch (Exception ex)
            {
                PluginLog.Warning(ex, "session poll failed");
            }
            finally
            {
                Interlocked.Exchange(ref this._polling, 0);
            }
        }

        private static String DirSignature()
        {
            try
            {
                var sb = new StringBuilder();
                foreach (var f in Directory.EnumerateFiles(Helper.SessionsDir, "*.json").OrderBy(f => f))
                {
                    sb.Append(f).Append(File.GetLastWriteTimeUtc(f).Ticks).Append(';');
                }
                return sb.ToString();
            }
            catch
            {
                return "";
            }
        }

        private void Poll()
        {
            var (code, stdout, stderr) = Helper.Run(8000, "list", "--json");
            if (code != 0)
            {
                PluginLog.Warning($"termdeck list failed: {stderr}");
                return;
            }

            var list = new List<SessionInfo>();
            using (var doc = JsonDocument.Parse(stdout))
            {
                foreach (var e in doc.RootElement.EnumerateArray())
                {
                    list.Add(new SessionInfo
                    {
                        Id = Str(e, "session_id"),
                        Project = Str(e, "project"),
                        Name = Str(e, "name"),
                        App = Str(e, "app"),
                        Kind = Str(e, "kind") ?? "claude",
                        Glyph = Str(e, "glyph"),
                        Terminal = Str(e, "terminal"),
                        State = Str(e, "state"),
                        Tool = Str(e, "tool"),
                        Detail = Str(e, "detail"),
                        Message = Str(e, "message"),
                        Model = Str(e, "model"),
                        Effort = Str(e, "effort"),
                        CanAlways = e.TryGetProperty("can_always", out var ca) && ca.ValueKind == JsonValueKind.True,
                        Updated = e.TryGetProperty("updated", out var u) && u.ValueKind == JsonValueKind.Number ? u.GetDouble() : 0,
                        Promoted = e.TryGetProperty("promoted", out var pr) && pr.ValueKind == JsonValueKind.Number ? pr.GetInt32() : 0,
                    });
                }
            }

            String snapshot;
            lock (this._lock)
            {
                // Keys follow the helper's order, which is Rex's sidebar order: key 1 = the top tab.
                this._sessions = list.Where(s => s.Id != null).ToDictionary(s => s.Id);
                for (var i = 0; i < SlotCount; i++)
                {
                    this._slots[i] = i < list.Count ? list[i].Id : null;
                }
                snapshot = String.Join("\n", this._slots.Select(id => id != null && this._sessions.TryGetValue(id, out var s) ? s.Signature : "-"));
            }

            if (snapshot != this._lastSnapshot)
            {
                this._lastSnapshot = snapshot;
                this.Changed?.Invoke();
            }
        }

        private static String Str(JsonElement e, String name) =>
            e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
    }
}
