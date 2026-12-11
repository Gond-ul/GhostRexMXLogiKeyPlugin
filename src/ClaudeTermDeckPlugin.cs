namespace Loupedeck.ClaudeTermDeckPlugin
{
    using System;

    // Claude Terminals: shows terminal Claude Code sessions (Rex, Ghostty, ...) on the keypad and lets
    // you answer and drive them. State comes from ~/.claude/termdeck (hook.sh writes it, termdeck.py
    // reads it and performs the actions).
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
            if (!Helper.IsInstalled)
            {
                PluginLog.Error($"termdeck.py not found in {Helper.BaseDir}");
                this.OnPluginStatusChanged(Loupedeck.PluginStatus.Error, "The termdeck helper is missing from ~/.claude/termdeck.");
                return;
            }
            Icons.Init(this.GetPluginDataDirectory());
            var flag = System.IO.Path.Combine(Helper.BaseDir, "render-previews");
            if (System.IO.File.Exists(flag))
            {
                try
                {
                    Tiles.RenderPreviews(System.IO.Path.Combine(Helper.BaseDir, "previews"));
                    PluginLog.Info("tile previews written");
                }
                catch (Exception ex)
                {
                    PluginLog.Warning(ex, "tile previews failed");
                }
            }
            SessionStore.Instance.Start();
            PluginLog.Info("Claude Terminals started");
        }

        public override void Unload()
        {
            SessionStore.Instance.Dispose();
            PluginLog.Info("Claude Terminals stopped");
        }
    }
}
