namespace Loupedeck.ClaudeTermDeckPlugin
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Linq;
    using System.Text;
    using System.Threading;
    using System.Threading.Tasks;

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

        // Where it runs, for the actions.
        public String RexBlock;
        public String RexServer;
        public String RexSession;
        public String Tab;
        public String Title;
        public String Cwd;
        public String Program;
        public String Tty;
        public String Transcript;
        public String RequestId;
        public Double Started;

        public Boolean NeedsPermission => this.State == "permission";

        public Boolean IsTab => this.Kind == "tab";

        // What decides how the tiles look: if none of this changed, nothing is repainted.
        public String Signature => $"{this.Id}|{this.Kind}|{this.Glyph}|{this.Name}|{this.Terminal}|{this.App}|{this.State}|{this.Tool}|{this.Detail}|{this.Model}|{this.Effort}|{this.CanAlways}|{this.Promoted}";

        public String DisplayName => String.IsNullOrWhiteSpace(this.Name) ? this.Project : this.Name;
    }

    // Keeps the list of Rex tabs and terminal Claude sessions (see Entries) and lays it out on the keys:
    // key 1 = the top tab in Rex's sidebar. Rebuilt the moment the hook writes a session file, and every
    // few seconds regardless (Rex tabs opened, closed or renamed; ended sessions; interrupts).
    internal sealed class SessionStore : IDisposable
    {
        public const Int32 SlotCount = 27;     // three keypad pages

        public static SessionStore Instance { get; } = new SessionStore();

        private readonly Object _lock = new Object();
        private readonly String[] _slots = new String[SlotCount];
        private Dictionary<String, SessionInfo> _sessions = new Dictionary<String, SessionInfo>();
        private Timer _timer;
        private Timer _debounce;
        private Timer _pulseTimer;
        private FileSystemWatcher _watcher;
        private Int32 _polling;
        private Int32 _again;
        private String _dirSignature = "";
        private DateTime _lastPoll = DateTime.MinValue;
        private String _lastSnapshot = "";

        public event Action Changed;

        // Ticks while any key shows a permission prompt, so those keys can breathe.
        public event Action Pulse;

        public Int32 PulsePhase { get; private set; }

        public void Start()
        {
            try
            {
                Directory.CreateDirectory(Shell.SessionsDir);
                this._watcher = new FileSystemWatcher(Shell.SessionsDir)
                {
                    NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.Size,
                    IncludeSubdirectories = false,
                };
                this._watcher.Changed += this.OnFileEvent;
                this._watcher.Created += this.OnFileEvent;
                this._watcher.Deleted += this.OnFileEvent;
                this._watcher.Renamed += this.OnFileEvent;
                this._watcher.EnableRaisingEvents = true;
            }
            catch (Exception ex)
            {
                PluginLog.Warning(ex, "session folder watcher failed; checking every 0.7 s instead");
            }
            this._debounce = new Timer(_ => this.RequestPoll(), null, Timeout.Infinite, Timeout.Infinite);
            this._timer = new Timer(_ => this.Tick(), null, 0, 700);
            this._pulseTimer = new Timer(_ => this.PulseTick(), null, 450, 450);
        }

        public void Dispose()
        {
            this._watcher?.Dispose();
            this._watcher = null;
            this._timer?.Dispose();
            this._timer = null;
            this._debounce?.Dispose();
            this._debounce = null;
            this._pulseTimer?.Dispose();
            this._pulseTimer = null;
            Talk.StopAll();
        }

        // The hook writes <session>.json via a temp file and a rename; anything else in the folder is noise.
        private void OnFileEvent(Object sender, FileSystemEventArgs e)
        {
            var json = e.FullPath.EndsWith(".json", StringComparison.Ordinal)
                || (e is RenamedEventArgs r && r.OldFullPath.EndsWith(".json", StringComparison.Ordinal));
            if (json)
            {
                this._debounce?.Change(40, Timeout.Infinite);
            }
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

        // Refresh now (after an action); with layout, also re-read Rex's tabs (after opening one).
        public void Poke(Boolean layout = false)
        {
            if (layout)
            {
                Entries.InvalidateLayout();
            }
            this.RequestPoll();
        }

        // Fallback for missed file events, and the periodic refresh for Rex tab changes.
        private void Tick()
        {
            var sig = DirSignature();
            if (sig != this._dirSignature || DateTime.UtcNow - this._lastPoll > TimeSpan.FromSeconds(3))
            {
                this._dirSignature = sig;
                this.RequestPoll();
            }
        }

        // One poll at a time; a request that arrives during a poll runs another one right after it.
        private void RequestPoll()
        {
            Interlocked.Exchange(ref this._again, 1);
            if (Volatile.Read(ref this._polling) == 1)
            {
                return;
            }
            Task.Run(this.PollLoop);
        }

        private void PollLoop()
        {
            if (Interlocked.CompareExchange(ref this._polling, 1, 0) != 0)
            {
                return;
            }
            try
            {
                while (Interlocked.Exchange(ref this._again, 0) == 1)
                {
                    this._lastPoll = DateTime.UtcNow;
                    try
                    {
                        this.Poll();
                    }
                    catch (Exception ex)
                    {
                        PluginLog.Warning(ex, "session poll failed");
                    }
                }
            }
            finally
            {
                Interlocked.Exchange(ref this._polling, 0);
            }
            if (Volatile.Read(ref this._again) == 1)
            {
                this.PollLoop();        // a request slipped in as we finished
            }
        }

        private static String DirSignature()
        {
            try
            {
                var sb = new StringBuilder();
                foreach (var f in Directory.EnumerateFiles(Shell.SessionsDir, "*.json").OrderBy(f => f))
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
            var clock = System.Diagnostics.Stopwatch.StartNew();
            var list = Entries.Build();
            PluginLog.Verbose($"list built in {clock.ElapsedMilliseconds} ms ({list.Count} entries)");
            String snapshot;
            lock (this._lock)
            {
                this._sessions = list.Where(s => s.Id != null).GroupBy(s => s.Id).ToDictionary(g => g.Key, g => g.First());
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
    }
}
