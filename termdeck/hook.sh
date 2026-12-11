#!/bin/sh
# Claude TermDeck hook: records each terminal Claude Code session's state for the Logi keypad plugin.
#
# Usage (from ~/.claude/settings.json): /bin/sh ~/.claude/termdeck/hook.sh <EventName>
# Claude Code pipes the hook JSON on stdin. The script writes ~/.claude/termdeck/sessions/<session_id>.json
# and always exits 0.
#
# It prints nothing and never waits: permission prompts are answered in the terminal (the keypad
# sends plain arrow, Enter and Esc keystrokes there).

ev="$1"
base="$HOME/.claude/termdeck"
dir="$base/sessions"
mkdir -p "$dir" 2>/dev/null || exit 0
chmod 700 "$base" 2>/dev/null
tmp=$(mktemp "$dir/.in.XXXXXX" 2>/dev/null) || exit 0
trap 'rm -f "$tmp" "$tmp.out"' EXIT
cat > "$tmp"

sid=$(/usr/bin/jq -r '.session_id // empty' "$tmp" 2>/dev/null)
case "$sid" in '' | */* | .*) exit 0 ;; esac
f="$dir/$sid.json"

if [ "$ev" = SessionEnd ]; then
  rm -f "$f"
  exit 0
fi

# The claude process that owns this session, and its terminal.
cpid="${CLAUDE_PID:-}"
if [ -z "$cpid" ]; then
  p=$PPID; i=0
  while [ $i -lt 8 ] && [ "${p:-1}" -gt 1 ]; do
    case "$(ps -o comm= -p "$p" 2>/dev/null)" in *claude*) cpid=$p; break ;; esac
    p=$(ps -o ppid= -p "$p" 2>/dev/null | tr -d ' ')
    i=$((i + 1))
  done
fi
tty=""
[ -n "$cpid" ] && tty=$(ps -o tty= -p "$cpid" 2>/dev/null | tr -d ' ')

prev=/dev/null
[ -s "$f" ] && prev="$f"
rid=""
[ "$ev" = PermissionRequest ] && rid="$$.$(date +%s)"

/usr/bin/jq -c \
  --arg ev "$ev" --arg cpid "$cpid" --arg tty "$tty" --arg rid "$rid" \
  --arg rex "${REX_BLOCK:-}" --arg rexsrv "${REX_SERVER:-}" \
  --arg term "${TERM_PROGRAM:-}" --arg ghostty "${GHOSTTY_RESOURCES_DIR:+1}" \
  --arg entry "${CLAUDE_CODE_ENTRYPOINT:-}" --arg pdir "${CLAUDE_PROJECT_DIR:-}" \
  --slurpfile prev "$prev" '
  def clip(n): if type == "string" then (if length > n then .[0:n] + "…" else . end) else . end;
  ($prev[0] // {}) as $p
  | . as $in
  | ($in.notification_type // "") as $nt
  # A tool event from a different agent (e.g. a subagent working in parallel) does not clear a
  # permission prompt that is still on screen.
  | if ($p.state == "permission") and (($ev | test("^(PreToolUse|PostToolUse|PostToolUseFailure)$")))
       and (($in.agent_id // "") != ($p.perm_agent // "")) then ($prev[0] | .updated = now) else
    ((if   $ev == "SessionStart" or $ev == "Stop" or $ev == "Interrupt" then "idle"
     elif $ev == "UserPromptSubmit" or $ev == "PostToolUse" or $ev == "PostToolUseFailure" then "working"
     elif $ev == "PreToolUse" then (if $in.tool_name == "AskUserQuestion" then "question" else "working" end)
     elif $ev == "PermissionRequest" then "permission"
     elif $ev == "StopFailure" then "error"
     elif $ev == "Notification" then
       (if   $nt == "permission_prompt" then "permission"
        elif $nt == "idle_prompt" then "idle"
        elif ($nt == "elicitation_dialog" or $nt == "agent_needs_input") then "question"
        else ($p.state // "idle") end)
     else ($p.state // "working") end) as $state
  | (if ($ev == "PermissionRequest" or ($ev == "PreToolUse" and $in.tool_name == "AskUserQuestion"))
     then {tool: $in.tool_name,
           detail: (($in.tool_input.command // $in.tool_input.file_path // $in.tool_input.url
                     // $in.tool_input.description // $in.tool_input.questions[0].question // "") | clip(200))}
     elif $state == "permission" or $state == "question" then {tool: $p.tool, detail: $p.detail}
     else {tool: null, detail: null} end) as $ask
  | {
      session_id: $in.session_id,
      state: $state,
      event: $ev,
      updated: now,
      started: ($p.started // now),
      cwd: ($in.cwd // $p.cwd),
      project_dir: (if $pdir != "" then $pdir else ($p.project_dir // $in.cwd) end),
      transcript: ($in.transcript_path // $p.transcript),
      permission_mode: ($in.permission_mode // $p.permission_mode),
      model: ((if ($in.model | type) == "string" then $in.model else null end) // $p.model),
      effort: ($in.effort.level // $p.effort),
      perm_agent: (if $ev == "PermissionRequest" then ($in.agent_id // "") elif $state == "permission" then $p.perm_agent else null end),
      tool: $ask.tool,
      detail: $ask.detail,
      request_id: (if $ev == "PermissionRequest" then $rid elif $state == "permission" then $p.request_id else null end),
      can_always: (if $ev == "PermissionRequest" then (($in.permission_suggestions // []) | length > 0)
                   elif $state == "permission" then ($p.can_always // false) else false end),
      message: (if $ev == "Stop" then ($in.last_assistant_message | clip(300))
                elif $ev == "Notification" then ($in.message | clip(200))
                elif $state == "working" then null
                else $p.message end),
      pid: (($cpid | tonumber?) // $p.pid),
      tty: (if $tty != "" then $tty else $p.tty end),
      term: (if $term != "" then $term else $p.term end),
      ghostty: ($ghostty == "1" or ($p.ghostty // false)),
      rex_block: (if $rex != "" then $rex else $p.rex_block end),
      rex_server: (if $rexsrv != "" then $rexsrv else $p.rex_server end),
      entrypoint: (if $entry != "" then $entry else $p.entrypoint end)
    }) end' "$tmp" > "$tmp.out" 2>/dev/null && [ -s "$tmp.out" ] && mv -f "$tmp.out" "$f"

exit 0
