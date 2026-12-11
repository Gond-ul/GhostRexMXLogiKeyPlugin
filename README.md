<p align="center"><img src="assets/ghostrex-icon.png" width="160" alt="GhostRex plugin icon"></p>

# GhostRex Plugin (Logi MX Creative Keypad)

Shows every Rex tab and terminal Claude Code session (Rex, Ghostty, others) on the MX Creative Keypad,
colored by what it needs from you, and lets you drive it like a keyboard: hold to dictate, Enter, Esc,
arrows, `/model`, effort, plus keys for a new Rex tab, window or session.

The plugin icon is `assets/ghostrex-icon.svg` (source) / `assets/ghostrex-icon.png`, copied to
`src/package/metadata/Icon256x256.png`.

## Layout

Put **Rex tab 1–9** (Installed Plugins → GhostRex Plugin) on the 9 keys of a keypad page in Logi Options+,
and **Rex tab 10–18 / 19–27** on further pages if you have more tabs. Every Rex tab gets a key, in Rex's
sidebar order (key 1 = the top tab); Claude sessions in other terminals come after, oldest first.
Waiting tabs are never hidden past the main page: `~/.claude/termdeck/config.json` `"tab_keys"` (default
6) says how many Rex tab keys are on it. If a tab further down needs permission or is your turn and is
more urgent than the tab on the last of those keys, it takes that key with a small ↑N mark (its sidebar
position) until it isn't waiting any more; the tab it replaced moves to the next key.
Claude sessions the hook has not heard from yet use Rex's own status (done = your turn, working).
Other tabs (shells, dev servers, btop...) show Rex's icon for the program, with a teal frame while
something runs and slate for an idle shell; their page swaps the Claude keys for CTRL+C, QUIT (q),
CLEAR (Ctrl+L) and TAB.

Each key shows Rex's icon for the tab (Ghostty sessions: the Ghostty logo), its name (the tab's name in
Rex's sidebar once you rename it, otherwise the pane title; the project folder for other terminals) and
its state as a soft neon frame:

| Frame  | Meaning                                                  |
|--------|----------------------------------------------------------|
| red    | permission prompt waiting                                |
| purple | your turn (finished, asked a question, or the turn failed) |
| orange | working                                                  |
| teal   | plain tab with something running (dev server, btop...)   |
| slate  | plain tab sitting at a shell prompt                      |

Press a session to bring its terminal tab to the front and open its page (Back is top-left, added by
the device):

    [Back]    [Hold to talk] [Enter]
    [/model]  [Effort −]     [Effort +]
    [↑]       [↓]            [Esc]

On a permission prompt the keys stay plain keystrokes, as on a keyboard: pick an option with ↑/↓ and
press Enter (or Esc to cancel). Once the prompt is gone from the screen the key turns orange (running)
or purple (you said No / pressed Esc) right away instead of waiting for the tool to finish.

Three more keys live in the plugin's **Rex** group: **New Rex tab**, **New Rex window** and **New Rex
session**. They act on the Rex app you are looking at (`client.tab.new`, `client.window.new`,
`session.new`) and bring Rex to the front; from the shell: `termdeck.py new tab|window|session`.

## Pieces

- `termdeck/hook.sh` → `~/.claude/termdeck/hook.sh`: Claude Code hook (registered in
  `~/.claude/settings.json` for SessionStart, UserPromptSubmit, Pre/PostToolUse, PostToolUseFailure,
  PermissionRequest, Notification, Stop, StopFailure, SessionEnd; see `termdeck/settings-hooks.json`).
  Writes `~/.claude/termdeck/sessions/<id>.json`, prints nothing and never waits.
- `termdeck/termdeck.py` → `~/.claude/termdeck/termdeck.py`: helper with all the logic (`list`, `send`,
  `key`, `model`, `talk`, `focus`, `new`, `approve`/`always`/`deny`). Try `termdeck.py list` or
  `termdeck.py --help`.
- `termdeck/config.json` → `~/.claude/termdeck/config.json`: `tab_keys` (see Layout).
- `src/`: the C# plugin (UI only): polls `termdeck.py list --json`, draws keys, calls the helper.

The repo copies under `termdeck/` are the source: edit them, then run `termdeck/install.sh` to copy
them into `~/.claude/termdeck` (it keeps your `config.json` and never edits `settings.json`).

Typing goes through `rex send` / `rex send-key` for Rex panes, and through Ghostty's AppleScript
(`input text`, `send key`, matched by tty) for Ghostty. The first Ghostty action asks macOS for
Automation permission.

## Build / reload

    export PATH=$HOME/.dotnet:$HOME/.dotnet/tools:$PATH DOTNET_ROOT=$HOME/.dotnet
    cd ~/Developer/ClaudeTermDeckPlugin/src && dotnet build

The build writes `~/Library/Application Support/Logi/LogiPluginService/Plugins/ClaudeTermDeckPlugin.link`
and reloads the plugin. Log: `~/Library/Application Support/Logi/LogiPluginService/Logs/plugin_logs/ClaudeTermDeck.log`.

## Uninstall

1. Remove the `termdeck/hook.sh` entries from `~/.claude/settings.json` (a backup from before they were
   added is `~/.claude/settings.json.bak-termdeck-*`; it predates any later settings changes).
2. `dotnet clean` in `src/` (removes the `.link`), or delete the `.link` file, then restart Logi Plugin Service.
3. `rm -rf ~/.claude/termdeck` and, if unused elsewhere, `~/.dotnet` and `~/.dotnet/tools/logiplugintool`.

## License

MIT, see [LICENSE](LICENSE).
