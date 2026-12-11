namespace Loupedeck.ClaudeTermDeckPlugin
{
    using System;
    using System.Collections.Concurrent;
    using System.Collections.Generic;
    using System.Diagnostics;
    using System.Linq;

    // One key per terminal Claude Code session. The key shows the session's state; pressing it opens the
    // session's page (Back is added top-left by the device):
    //
    //   [Back]    [Hold to talk] [Enter / Approve]
    //   [/model]  [Effort −]     [Effort +]
    //   [↑]       [↓]            [Esc / Deny]
    public abstract class SessionSlotFolder : PluginDynamicFolder
    {
        private static readonly String[] KeyNames = { "talk", "enter", "model", "effort-down", "effort-up", "up", "down", "esc" };
        private static readonly String[] EffortLevels = { "low", "medium", "high", "xhigh", "max" };

        // Effort changed from the keypad, per session, until a hook reports a newer value.
        private static readonly ConcurrentDictionary<String, (String Level, Double At)> EffortOverride = new();

        protected abstract Int32 Slot { get; }

        private String _sessionId;      // the session this page acts on while it is open
        private Boolean _open;
        private Process _talk;
        private Int32 _pulse;                 // animates the rings on the talk key while held
        private System.Threading.Timer _pulseTimer;
        private String _lastTileSignature;

        protected SessionSlotFolder()
        {
            this.DisplayName = $"Rex tab {this.Slot + 1}";
            this.GroupName = "Rex tabs";
            this.Description = "Shows the Nth Rex tab (Claude sessions colored by state); press to jump to it and open its controls.";
        }

        public override PluginDynamicFolderNavigation GetNavigationArea(DeviceType _) => PluginDynamicFolderNavigation.ButtonArea;

        public override Boolean Load()
        {
            SessionStore.Instance.Changed += this.OnSessionsChanged;
            SessionStore.Instance.Pulse += this.OnPulse;
            return true;
        }

        public override Boolean Unload()
        {
            SessionStore.Instance.Changed -= this.OnSessionsChanged;
            SessionStore.Instance.Pulse -= this.OnPulse;
            this.StopTalk();
            return true;
        }

        private void OnPulse()
        {
            if (SessionStore.Instance.GetSlot(this.Slot)?.NeedsPermission == true)
            {
                this.RepaintTile();
            }
        }

        private void RepaintTile()
        {
            this.Plugin?.OnActionImageChanged(this.Name, null, true);
            try
            {
                // Folder keys may also be addressed as the generic folder action + folder name.
                this.Plugin?.OnActionImageChanged("#DynamicFolder", this.Name, false);
            }
            catch (Exception ex)
            {
                PluginLog.Verbose(ex, "alternate repaint");
            }
        }

        public override Boolean Activate()
        {
            this._sessionId = SessionStore.Instance.GetSlot(this.Slot)?.Id;
            this._open = true;
            PluginLog.Info($"slot {this.Slot + 1} opened for {this._sessionId ?? "(no session)"}");
            if (this._sessionId != null)
            {
                Helper.RunAction(null, "focus", this._sessionId);    // bring its terminal tab to the front
            }
            return true;
        }

        public override Boolean Deactivate()
        {
            this._open = false;
            this.StopTalk();
            return true;
        }

        public override IEnumerable<String> GetButtonPressActionNames(DeviceType deviceType) =>
            KeyNames.Select(k => this.CreateCommandName(k));

        // ---- The session key itself ---------------------------------------------------------------

        public override BitmapImage GetButtonImage(PluginImageSize imageSize)
        {
            var s = SessionStore.Instance.GetSlot(this.Slot);
            PluginLog.Verbose($"slot {this.Slot + 1} tile drawn {imageSize}: {s?.Project ?? "-"} {s?.State}");
            return Tiles.Session(s, this.Slot, imageSize, SessionStore.Instance.PulsePhase);
        }

        // The key's artwork carries the name; this plain label is only for the Options+ action list.
        public override String GetButtonDisplayName(PluginImageSize imageSize) => $"Rex tab {this.Slot + 1}";

        // ---- Keys on the session's page -----------------------------------------------------------

        private SessionInfo Current => SessionStore.Instance.Get(this._sessionId);

        public override BitmapImage GetCommandImage(String actionParameter, PluginImageSize imageSize)
        {
            var s = this.Current;
            return KeyArt.Render(actionParameter, s, this._talk != null, this._pulse, s == null ? null : EffortFor(s), imageSize);
        }

        public override String GetCommandDisplayName(String actionParameter, PluginImageSize imageSize)
        {
            if (this.Current?.IsTab == true)
            {
                return actionParameter switch
                {
                    "talk" => "Ctrl+C",
                    "model" => "Quit (q)",
                    "effort-down" => "Clear",
                    "effort-up" => "Tab",
                    "enter" => "Enter",
                    "esc" => "Esc",
                    "up" => "Up",
                    "down" => "Down",
                    _ => actionParameter,
                };
            }
            return actionParameter switch
            {
                "talk" => "Hold to talk",
                "enter" => "Enter",
                "esc" => "Esc",
                "model" => "/model",
                "effort-down" => "Effort −",
                "effort-up" => "Effort +",
                "up" => "Up",
                "down" => "Down",
                _ => actionParameter,
            };
        }

        public override Boolean ProcessButtonEvent2(String actionParameter, DeviceButtonEvent2 buttonEvent)
        {
            if (buttonEvent.EventType == DeviceButtonEventType.Press || buttonEvent.EventType == DeviceButtonEventType.Release)
            {
                PluginLog.Info($"slot {this.Slot + 1} button '{actionParameter}' {buttonEvent.EventType}");
            }
            if (actionParameter != "talk" || this.Current?.IsTab == true)
            {
                return base.ProcessButtonEvent2(actionParameter, buttonEvent);     // a plain tab's key is Ctrl+C
            }
            switch (buttonEvent.EventType)
            {
                case DeviceButtonEventType.Press:
                    this.StartTalk();
                    break;
                case DeviceButtonEventType.Release:
                    this.StopTalk();
                    break;
            }
            return true;
        }

        public override void RunCommand(String actionParameter)
        {
            var s = this.Current;
            PluginLog.Info($"slot {this.Slot + 1} run '{actionParameter}' on {s?.Id ?? "(no session)"} ({s?.State})");
            if (s == null)
            {
                this.Close();
                return;
            }
            var id = s.Id;
            void Refresh() => SessionStore.Instance.Poke();

            if (s.IsTab)
            {
                var k = actionParameter switch
                {
                    "talk" => "ctrl+c",
                    "model" => "q",
                    "effort-down" => "ctrl+l",
                    "effort-up" => "tab",
                    "enter" => "enter",
                    "esc" => "escape",
                    "up" => "up",
                    "down" => "down",
                    _ => null,
                };
                if (k != null)
                {
                    Helper.RunAction(Refresh, "key", id, k);
                }
                return;
            }

            switch (actionParameter)
            {
                case "talk":
                    break;      // handled on press and release
                case "enter":       // plain keystrokes, permission prompt or not: pick with ↑/↓, confirm with Enter
                    Helper.RunAction(Refresh, "key", id, "enter");
                    break;
                case "esc":
                    Helper.RunAction(Refresh, "key", id, "escape");
                    break;
                case "model":
                    Helper.RunAction(Refresh, "model", id);     // Option+P: never types into the prompt
                    break;
                case "effort-down":
                case "effort-up":
                    this.StepEffort(s, actionParameter == "effort-up" ? +1 : -1);
                    break;
                case "up":
                    Helper.RunAction(null, "key", id, "up");
                    break;
                case "down":
                    Helper.RunAction(null, "key", id, "down");
                    break;
            }
        }

        // ---- Hold to talk -------------------------------------------------------------------------

        private void StartTalk()
        {
            var s = this.Current;
            if (s == null || this._talk != null)
            {
                return;
            }
            var p = Helper.StartTalk(s.Id);
            if (p == null)
            {
                return;
            }
            this._talk = p;
            // If the helper refuses (e.g. a permission prompt is open) or dies, stop showing REC.
            p.Exited += (_, _) =>
            {
                if (ReferenceEquals(this._talk, p))
                {
                    this._talk = null;
                    if (this._open)
                    {
                        this.CommandImageChanged("talk");
                    }
                }
            };
            if (p.HasExited && ReferenceEquals(this._talk, p))
            {
                this._talk = null;
            }
            this._pulse = 0;
            this._pulseTimer?.Dispose();
            this._pulseTimer = new System.Threading.Timer(_ =>
            {
                if (this._talk == null)
                {
                    this._pulseTimer?.Dispose();
                    this._pulseTimer = null;
                    return;
                }
                this._pulse = (this._pulse + 1) % 9;
                this.CommandImageChanged("talk");
            }, null, 300, 300);
            this.CommandImageChanged("talk");
        }

        private void StopTalk()
        {
            var p = this._talk;
            if (p == null)
            {
                return;
            }
            this._talk = null;
            this._pulseTimer?.Dispose();
            this._pulseTimer = null;
            Helper.StopTalk(p);
            if (this._open)
            {
                this.CommandImageChanged("talk");
            }
        }

        // ---- Effort -------------------------------------------------------------------------------

        private static String EffortFor(SessionInfo s)
        {
            if (EffortOverride.TryGetValue(s.Id, out var o) && o.At > s.Updated)
            {
                return o.Level;
            }
            return s.Effort;
        }

        private void StepEffort(SessionInfo s, Int32 step)
        {
            // Shift+Up / Shift+Down change this session's effort in Claude Code without opening a picker.
            Helper.RunAction(null, "key", s.Id, step > 0 ? "shift+up" : "shift+down");
            var i = Array.IndexOf(EffortLevels, EffortFor(s) ?? "");
            if (i >= 0)
            {
                var next = EffortLevels[Math.Clamp(i + step, 0, EffortLevels.Length - 1)];
                EffortOverride[s.Id] = (next, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() / 1000.0);
            }
            this.CommandImageChanged("effort-down");
            this.CommandImageChanged("effort-up");
        }

        // ---- Updates ------------------------------------------------------------------------------

        private void OnSessionsChanged()
        {
            try
            {
                var tile = SessionStore.Instance.GetSlot(this.Slot)?.Signature ?? "-";
                if (tile != this._lastTileSignature)
                {
                    this._lastTileSignature = tile;
                    PluginLog.Info($"slot {this.Slot + 1} now: {tile}");
                    this.RepaintTile();
                }
                if (this._open)
                {
                    if (this._sessionId != null && this.Current == null)
                    {
                        this.StopTalk();
                        this.Close();       // the session ended: back to the session keys
                        return;
                    }
                    foreach (var k in KeyNames)
                    {
                        this.CommandImageChanged(k);
                    }
                }
            }
            catch (Exception ex)
            {
                PluginLog.Warning(ex, "repaint failed");
            }
        }
    }

    public sealed class ClaudeSession1Folder : SessionSlotFolder { protected override Int32 Slot => 0; }

    public sealed class ClaudeSession2Folder : SessionSlotFolder { protected override Int32 Slot => 1; }

    public sealed class ClaudeSession3Folder : SessionSlotFolder { protected override Int32 Slot => 2; }

    public sealed class ClaudeSession4Folder : SessionSlotFolder { protected override Int32 Slot => 3; }

    public sealed class ClaudeSession5Folder : SessionSlotFolder { protected override Int32 Slot => 4; }

    public sealed class ClaudeSession6Folder : SessionSlotFolder { protected override Int32 Slot => 5; }

    public sealed class ClaudeSession7Folder : SessionSlotFolder { protected override Int32 Slot => 6; }

    public sealed class ClaudeSession8Folder : SessionSlotFolder { protected override Int32 Slot => 7; }

    public sealed class ClaudeSession9Folder : SessionSlotFolder { protected override Int32 Slot => 8; }

    public sealed class ClaudeSession10Folder : SessionSlotFolder { protected override Int32 Slot => 9; }

    public sealed class ClaudeSession11Folder : SessionSlotFolder { protected override Int32 Slot => 10; }

    public sealed class ClaudeSession12Folder : SessionSlotFolder { protected override Int32 Slot => 11; }

    public sealed class ClaudeSession13Folder : SessionSlotFolder { protected override Int32 Slot => 12; }

    public sealed class ClaudeSession14Folder : SessionSlotFolder { protected override Int32 Slot => 13; }

    public sealed class ClaudeSession15Folder : SessionSlotFolder { protected override Int32 Slot => 14; }

    public sealed class ClaudeSession16Folder : SessionSlotFolder { protected override Int32 Slot => 15; }

    public sealed class ClaudeSession17Folder : SessionSlotFolder { protected override Int32 Slot => 16; }

    public sealed class ClaudeSession18Folder : SessionSlotFolder { protected override Int32 Slot => 17; }

    public sealed class ClaudeSession19Folder : SessionSlotFolder { protected override Int32 Slot => 18; }

    public sealed class ClaudeSession20Folder : SessionSlotFolder { protected override Int32 Slot => 19; }

    public sealed class ClaudeSession21Folder : SessionSlotFolder { protected override Int32 Slot => 20; }

    public sealed class ClaudeSession22Folder : SessionSlotFolder { protected override Int32 Slot => 21; }

    public sealed class ClaudeSession23Folder : SessionSlotFolder { protected override Int32 Slot => 22; }

    public sealed class ClaudeSession24Folder : SessionSlotFolder { protected override Int32 Slot => 23; }

    public sealed class ClaudeSession25Folder : SessionSlotFolder { protected override Int32 Slot => 24; }

    public sealed class ClaudeSession26Folder : SessionSlotFolder { protected override Int32 Slot => 25; }

    public sealed class ClaudeSession27Folder : SessionSlotFolder { protected override Int32 Slot => 26; }
}
