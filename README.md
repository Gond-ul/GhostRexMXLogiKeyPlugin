<p align="center"><img src="assets/ghostrex-icon.png" width="160" alt="GhostRex plugin icon"></p>

# GhostRex (Logi MX Creative Keypad plugin)

Shows every Rex terminal tab on the MX Creative Keypad, with Claude Code sessions colored by what they
need from you, and lets you drive them like a keyboard: hold to dictate, Enter, Esc, arrows, model
picker, effort, plus keys for a new Rex tab, window or session.

Requirements: macOS, an MX Creative Keypad with Logi Options+, the [Rex](https://superlogical.com)
terminal app, and Claude Code for the Claude features. See [Platforms](#platforms) for Windows and Linux.

## Install

1. Install the plugin: from the Logi Marketplace once it is listed, or build it yourself (see
   [Build](#build)).
2. For live Claude Code states, install the hook once: run `termdeck/install.sh`, then add the entries
   from `termdeck/settings-hooks.json` to the `hooks` section of `~/.claude/settings.json`. Without
   the hook, Claude tabs use Rex's own status (done = your turn, working).
3. In Logi Options+, open Installed Plugins → GhostRex and drag the keys onto your keypad (below).

## Layout

Put **Rex tab 1–9** on the 9 keys of a keypad page, and **Rex tab 10–18 / 19–27** on further pages if
you have more tabs. Every Rex tab gets a key, in Rex's sidebar order (key 1 = the top tab); Claude
sessions in other terminals come after, oldest first.

Waiting tabs are never hidden past the main page: `~/.claude/termdeck/config.json` `"tab_keys"` (default
6) says how many Rex tab keys are on it. If a tab further down needs permission or is your turn and is
more urgent than the tab on the last of those keys, it takes that key with a small ↑N mark (its sidebar
position) until it isn't waiting any more; the tab it replaced moves to the next key.

Other tabs (shells, dev servers, btop...) show Rex's icon for the program, with a teal frame while
something runs and slate for an idle shell; their page swaps the Claude keys for CTRL+C, QUIT (q),
CLEAR (Ctrl+L) and TAB.

Each key shows Rex's icon for the tab, its name (the tab's name in Rex's sidebar once you rename it,
otherwise the pane title) and its state as a soft neon frame:

| Frame  | Meaning                                                    |
|--------|------------------------------------------------------------|
| red    | permission prompt waiting                                  |
| purple | your turn (finished, asked a question, or the turn failed) |
| orange | working                                                    |
| teal   | plain tab with something running (dev server, btop...)     |
| slate  | plain tab sitting at a shell prompt                        |

Press a tab's key to bring it to the front and open its page (Back is top-left, added by the device):

    [Back]    [Hold to talk] [Enter]
    [/model]  [Effort −]     [Effort +]
    [↑]       [↓]            [Esc]

On a permission prompt the keys stay plain keystrokes, as on a keyboard: pick an option with ↑/↓ and
press Enter (or Esc to cancel). Once the prompt is gone from the screen the key turns orange (running)
or purple (you said No / pressed Esc) right away instead of waiting for the tool to finish.

Three more keys live in the plugin's **Rex** group: **New Rex tab**, **New Rex window** and **New Rex
session**. They act on the Rex app you are looking at and bring Rex to the front.

## How it works

- `termdeck/hook.sh` → `~/.claude/termdeck/hook.sh`: Claude Code hook (SessionStart, UserPromptSubmit,
  Pre/PostToolUse, PostToolUseFailure, PermissionRequest, Notification, Stop, StopFailure, SessionEnd;
  see `termdeck/settings-hooks.json`). Writes `~/.claude/termdeck/sessions/<id>.json`, prints nothing
  and never waits. Needs `jq` (part of macOS 15 and later).
- `termdeck/config.json` → `~/.claude/termdeck/config.json`: `tab_keys` (see Layout).
- `src/`: the C# plugin, which does everything else in-process: reads the session files, asks Rex for
  its tabs, draws the keys and sends the keystrokes.
  - `Termdeck/Entries.cs`: the list of tabs in sidebar order (Rex layout and pane details, cached and
    queried in parallel), and the last-tab-key promotion.
  - `Termdeck/HookSessions.cs`: the hook's session files, and the stale-state check (Esc / "No" in the
    terminal send no hook event; the transcript shows what happened).
  - `Termdeck/Actions.cs`: keys, model picker, focus, new tab/window/session, hold to talk.
  - `Termdeck/Spawn.cs`: starts `rex` with `posix_spawn` (2–3 ms per program inside the Logi service,
    against 30–40 ms for .NET's `Process.Start`).
  - `Termdeck/SessionStore.cs`: rebuilds the list the moment the hook writes a session file (a file
    watcher), and every 3 s for Rex tab changes.
  - What the keys show right now is written to `~/.claude/termdeck/entries.json`, for debugging.

Measured on one Mac with 10 Rex tabs: a key's colour follows Claude's state about 45 ms after the hook
writes it; a key press costs about 65 ms, almost all of it `rex send-key` itself; a full refresh of
every tab's details takes about 250 ms in the background, a hook-only refresh 2–10 ms.

Typing goes through `rex send-key` for Rex panes. There is also code for Claude Code sessions in Ghostty
(through Ghostty's AppleScript, matched by tty), not yet tested.

## Platforms

- **macOS**: supported.
- **Windows**: not yet. Logi Options+ runs there, but Rex's Windows app is still in early testing, and
  the plugin relies on macOS tools (`posix_spawn`, AppleScript, `open`, the asset catalog for Rex's tab
  icons) and the hook on `/bin/sh` and `jq`. A Windows build makes sense once Rex ships for Windows and
  can be tested on a Windows PC with the keypad.
- **Linux**: not possible. Logitech supports the MX Creative Console and Logi Options+ (and so the Logi
  Plugin Service that runs plugins) only on Windows and macOS.

## Build

Needs the .NET 10 SDK and LogiPluginTool (`dotnet tool install -g LogiPluginTool`).

    export PATH=$HOME/.dotnet:$HOME/.dotnet/tools:$PATH DOTNET_ROOT=$HOME/.dotnet
    cd src && dotnet build

A Debug build writes `~/Library/Application Support/Logi/LogiPluginService/Plugins/GhostRexPlugin.link`
and reloads the plugin. Log: `~/Library/Application Support/Logi/LogiPluginService/Logs/plugin_logs/GhostRex.log`.

`marketplace/build-package.sh` builds the Marketplace package `dist/GhostRex_<version>.lplug4` (Release
build, `logiplugintool pack` and `verify`) without touching a Debug link. The submission text and
checklist are in `marketplace/LISTING.md`. The icon is `assets/ghostrex-icon.svg`, rendered to
`assets/ghostrex-icon.png` and `src/package/metadata/Icon256x256.png`.

## Uninstall

1. Remove the `termdeck/hook.sh` entries from `~/.claude/settings.json`.
2. Uninstall GhostRex in Logi Options+ (or, for a Debug build, run `dotnet clean` in `src/`, which
   removes the `.link`, then restart Logi Plugin Service).
3. `rm -rf ~/.claude/termdeck`.

## License

MIT, see [LICENSE](LICENSE). End user license agreement: [EULA.md](EULA.md).
