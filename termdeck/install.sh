#!/bin/sh
# Installs the GhostRex helper (hook + termdeck.py) into ~/.claude/termdeck, where the plugin and the
# Claude Code hooks expect it. Keeps an existing config.json. Does not edit ~/.claude/settings.json:
# merge settings-hooks.json into its "hooks" yourself (once).
set -e
here=$(cd "$(dirname "$0")" && pwd)
dest="$HOME/.claude/termdeck"
mkdir -p "$dest"
chmod 700 "$dest"
install -m 755 "$here/hook.sh" "$here/termdeck.py" "$dest/"
[ -f "$dest/config.json" ] || install -m 644 "$here/config.json" "$dest/"
echo "Installed hook.sh and termdeck.py into $dest"
if grep -q 'termdeck/hook.sh' "$HOME/.claude/settings.json" 2>/dev/null; then
  echo "Hooks already registered in ~/.claude/settings.json"
else
  echo "Next: merge $here/settings-hooks.json into the \"hooks\" of ~/.claude/settings.json"
fi
