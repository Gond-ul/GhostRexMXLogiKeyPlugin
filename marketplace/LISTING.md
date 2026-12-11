# Logi Marketplace submission: GhostRex

Everything the submission form at https://marketplace.logi.com/contribute should need, checked against
the [Plugin Approval Guidelines](https://logitech.github.io/actions-sdk-docs/plugin-approval-guidelines.md).

## Package

- File: `GhostRex_1_0_0.lplug4`, built with `marketplace/build-package.sh` (Release build, then
  `logiplugintool pack` and `logiplugintool verify`).
- Plugin ID (`name`, permanent): `GhostRex`. Display name: `GhostRex`. Version: `1.0.0`.
- Platform: macOS only (the package has no Windows folder). Device: MX Creative Keypad.
- Icon: `src/package/metadata/Icon256x256.png`, 256x256 PNG, transparent outside the centred 192x192
  area, original artwork (`assets/ghostrex-icon.svg`).
- License: MIT (`LICENSE`). Developer EULA: `EULA.md`.
- Support: https://github.com/Gond-ul/GhostRexMXLogiKeyPlugin/issues
- Home page: https://github.com/Gond-ul/GhostRexMXLogiKeyPlugin

## Short description (100 of 120 characters)

Every Rex terminal tab on your keypad, with Claude Code sessions glowing by what they need from you.

## Long description (488 of 500 characters)

GhostRex puts every Rex terminal tab on your MX Creative Keypad, in sidebar order. Claude Code sessions glow red when a permission prompt waits, purple when it is your turn and orange while working. Press a key to jump to that tab and open its controls: hold to dictate, Enter, Esc, arrows, model picker and effort. More keys open a new Rex tab, window or session. Requires macOS, the Rex terminal app and Claude Code. Live Claude states need the free GhostRex hook from the project page.

## Prerequisites and FAQ

**What do I need?** A Mac, an MX Creative Keypad with Logi Options+, the Rex terminal app, and Claude
Code for the Claude features. Plain Rex tabs (shells, dev servers) work without Claude Code.

**How do I set it up?** Install GhostRex, then in Logi Options+ drag "Rex tab 1" to "Rex tab 9" onto a
keypad page (more pages for more tabs) and, if you like, the New Rex tab / window / session keys.

**How do I get live Claude Code states?** Install the GhostRex hook once: download the project from the
home page and run `termdeck/install.sh`, then add the hook entries from `termdeck/settings-hooks.json`
to the `hooks` section of `~/.claude/settings.json`. Without the hook, Claude tabs use Rex's own status.

**Why does a tab on the last key have a small arrow and number?** You keep, say, six tab keys on a page
(`tab_keys` in `~/.claude/termdeck/config.json`); when a tab further down needs you, it takes the last
key until you have dealt with it. The number is its real position in Rex's sidebar.

**Does it collect data?** No. Nothing leaves your Mac; see the EULA.

## Screenshots to take (real device, current version)

1. The keypad's main page with several Rex tabs, one red (permission) and one purple (your turn).
2. A tab's page: Back, Hold to talk, Enter, model, Effort, arrows, Esc.
3. The New Rex tab / window / session keys.
4. Logi Options+ with the GhostRex actions listed, to show setup.

## Declarations

- Third-party names (Rex, Claude Code) are used only to say what the plugin works with; no permission
  from those brands is claimed. Logitech product names are used as their official names.
- No obfuscated code; the full source is public under MIT.
- No personal or usage data is collected.
- Built with AI assistance (allowed by the guidelines); the developer is responsible for the submission.
