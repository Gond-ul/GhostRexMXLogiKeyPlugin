namespace Loupedeck.ClaudeTermDeckPlugin
{
    using System;

    // Keys that open a new Rex tab, Rex app window or Rex session, in the Rex app you are looking at.
    // Three separate actions (not one action with parameters) so Options+ lists each as its own key.
    public abstract class RexNewCommand : PluginDynamicCommand
    {
        private readonly String _what;

        protected RexNewCommand(String what, String displayName, String description)
            : base(displayName: displayName, description: description, groupName: "Rex") => this._what = what;

        protected override void RunCommand(String actionParameter)
        {
            PluginLog.Info($"new Rex {this._what}");
            Actions.Run(() => SessionStore.Instance.Poke(layout: true), "new", this._what);
        }

        protected override BitmapImage GetCommandImage(String actionParameter, PluginImageSize imageSize) =>
            KeyArt.RenderNew(this._what, imageSize);
    }

    public class NewRexTabCommand : RexNewCommand
    {
        public NewRexTabCommand() : base("tab", "New Rex tab", "Open a new tab in the Rex session you are viewing") { }
    }

    public class NewRexWindowCommand : RexNewCommand
    {
        public NewRexWindowCommand() : base("window", "New Rex window", "Open a new Rex app window") { }
    }

    public class NewRexSessionCommand : RexNewCommand
    {
        public NewRexSessionCommand() : base("session", "New Rex session", "Open a new Rex session") { }
    }
}
