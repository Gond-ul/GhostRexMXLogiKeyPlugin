namespace Loupedeck.ClaudeTermDeckPlugin
{
    using System;

    // GhostRex: shows every Rex tab and terminal Claude Code session (Rex, Ghostty, ...) on the keypad and
    // lets you drive them. Claude session state comes from ~/.claude/termdeck/sessions, written by hook.sh.
    public class ClaudeTermDeckPlugin : Plugin
    {
        public override Boolean UsesApplicationApiOnly => true;

        public override Boolean HasNoApplication => true;

        public ClaudeTermDeckPlugin()
        {
            PluginLog.Init(this.Log);
            PluginResources.Init(this.Assembly);
        }

        public override void Load()
        {
            if (!System.IO.File.Exists(System.IO.Path.Combine(Shell.BaseDir, "hook.sh")))
            {
                // Rex tabs still show; Claude sessions only get live states once the hook is installed.
                PluginLog.Warning($"hook.sh not found in {Shell.BaseDir}");
                this.OnPluginStatusChanged(Loupedeck.PluginStatus.Warning, "Install the Claude Code hook (termdeck/install.sh) to see Claude session states.");
            }
            Icons.Init(this.GetPluginDataDirectory());
            var flag = System.IO.Path.Combine(Shell.BaseDir, "render-previews");
            if (System.IO.File.Exists(flag))
            {
                try
                {
                    Tiles.RenderPreviews(System.IO.Path.Combine(Shell.BaseDir, "previews"));
                    PluginLog.Info("tile previews written");
                }
                catch (Exception ex)
                {
                    PluginLog.Warning(ex, "tile previews failed");
                }
            }
            SessionStore.Instance.Start();
            PluginLog.Info("GhostRex started");
        }

        public override void Unload()
        {
            SessionStore.Instance.Dispose();
            PluginLog.Info("GhostRex stopped");
        }
    }
}
