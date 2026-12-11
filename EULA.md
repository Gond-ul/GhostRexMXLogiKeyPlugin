# GhostRex End User License Agreement

Last updated: December 11, 2026

This agreement is between you and Gondul, the developer of GhostRex ("the plugin"), a plugin for the
Logi Plugin Service and the Logitech MX Creative Keypad. By installing or using the plugin you agree to
it. If you do not agree, do not install or use the plugin.

## 1. License

The plugin is free. Its source code is published under the MIT License (see `LICENSE`), which lets you
use, copy, modify and distribute it under that license's terms. This agreement does not limit the
rights the MIT License gives you.

## 2. What the plugin does on your computer

- It shows your Rex terminal tabs on the keypad and, when you press a key, sends keystrokes (such as
  Enter, Esc, the arrow keys, Space for dictation, Option+P) to the terminal tab you chose, brings that
  tab to the front, or asks the Rex app to open a new tab, window or session. It does this by running
  the `rex` command-line tool that comes with Rex, and on macOS `open` and AppleScript.
- It reads the files the optional GhostRex hook writes for Claude Code (`~/.claude/termdeck`), and the
  last line of a Claude Code session's local transcript, to tell whether a session is working, waiting
  for you or asking for permission. It writes a small status file there for troubleshooting.
- Keystrokes reach whatever is running in the chosen tab. You are responsible for what you send; for
  example, Enter on a Claude Code permission prompt approves the highlighted option.

## 3. Privacy

The plugin collects no personal or usage data and sends nothing over the network. Everything it reads
and writes stays on your computer.

## 4. Third-party products and trademarks

GhostRex is an independent project. It is not made, sponsored or endorsed by Logitech, Superlogical
(Rex), Anthropic (Claude, Claude Code) or the Ghostty project. Logitech, Logi and MX are trademarks of
Logitech; Rex is a product of Superlogical; Claude and Claude Code are trademarks of Anthropic; Ghostty
belongs to its authors. Names are used only to say what the plugin works with. Those products have
their own terms, which apply to your use of them.

## 5. No warranty

The plugin is provided "as is", without warranty of any kind, express or implied, including the
warranties of merchantability, fitness for a particular purpose and non-infringement.

## 6. Limitation of liability

To the extent permitted by law, the developer is not liable for any claim, damages or other liability
arising from the plugin or its use, including keystrokes sent to the wrong window, actions approved
through it, lost data or interrupted work.

## 7. Updates and termination

The plugin may be updated or withdrawn at any time. You may stop using it at any time by uninstalling
it. This agreement ends if you do not comply with it.

## 8. Contact

Questions and support: https://github.com/Gond-ul/GhostRexMXLogiKeyPlugin/issues
