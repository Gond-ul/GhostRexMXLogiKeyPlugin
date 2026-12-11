#!/usr/bin/python3
"""Claude TermDeck helper: lists terminal Claude Code sessions and acts on them.

The Logi keypad plugin calls this; it also works by hand:

  termdeck.py list [--json]          every Rex tab in sidebar order; past the last tab key (config.json
                                     "tab_keys", default 6) the most urgent waiting tab takes that key
  termdeck.py approve SESSION        answer a permission prompt: Yes
  termdeck.py always SESSION         answer a permission prompt: Yes, and don't ask again
  termdeck.py deny SESSION           answer a permission prompt: No (Claude stops and waits for you)
  termdeck.py send SESSION TEXT      type TEXT into the session and press Enter (e.g. /model)
  termdeck.py key SESSION KEY        press one key: escape enter up down left right tab shift+tab ctrl+c 1-9 s
  termdeck.py model SESSION          open the model picker (Option+P; leaves any draft in the prompt alone)
  termdeck.py talk SESSION           hold Space (push-to-talk) until stdin closes
  termdeck.py focus SESSION          bring the session's terminal to the front
  termdeck.py new tab|window|session open a new Rex tab, app window or session
  termdeck.py heartbeat              mark the plugin alive (the hook waits for keypad answers only then)

SESSION is a session id or any unique prefix of one. State comes from ~/.claude/termdeck/sessions,
written by hook.sh. approve/always/deny press the matching option of the permission prompt on screen
(the keypad itself just sends arrows, Enter and Esc, like a keyboard).
"""

import glob
import json
import os
import re
import shutil
import subprocess
import sys
import time

BASE = os.path.expanduser("~/.claude/termdeck")
SESSIONS = os.path.join(BASE, "sessions")
PENDING = os.path.join(BASE, "pending")
DECISIONS = os.path.join(BASE, "decisions")
ALIVE = os.path.join(BASE, "plugin.alive")

REX_FALLBACK = os.path.expanduser(
    "~/Library/Application Support/com.superlogical.rex/RexServer/Versions/Current/Rex Server.app/Contents/MacOS/rex")

WAITING = ("permission", "question", "error", "idle")   # states where the session is waiting for you
ORDER = {"permission": 0, "question": 1, "error": 2, "idle": 3, "working": 4}

KEYS = {"escape", "enter", "up", "down", "left", "right", "tab", "shift+tab", "ctrl+c", "ctrl+l", "q", "space", "s",
        "shift+up", "shift+down", "1", "2", "3", "4", "5", "6", "7", "8", "9", "y", "n", "backspace"}

SEND_STATES = ("idle", "error")     # typing a command is only safe at an empty, waiting prompt
TALK_MAX_SECONDS = 120


class Fail(Exception):
    pass


# ---------------------------------------------------------------------------------------------------
# State
# ---------------------------------------------------------------------------------------------------

def pid_alive(pid):
    if not pid:
        return True          # unknown: keep it
    try:
        os.kill(int(pid), 0)
        return True
    except ProcessLookupError:
        return False
    except PermissionError:
        return True
    except (ValueError, OSError):
        return True


def load_sessions(prune=True):
    out = []
    for path in glob.glob(os.path.join(SESSIONS, "*.json")):
        try:
            with open(path) as f:
                s = json.load(f)
        except (OSError, ValueError):
            continue
        if not pid_alive(s.get("pid")):
            if prune:
                try:
                    os.remove(path)
                except OSError:
                    pass
            continue
        if s.get("entrypoint") not in (None, "", "cli"):
            continue         # Claude Desktop / IDE sessions belong to other tools
        fix_stale(s, path)
        s["project"] = os.path.basename((s.get("project_dir") or s.get("cwd") or "").rstrip("/")) or "?"
        s["terminal"] = terminal_kind(s)
        s["age"] = max(0, int(time.time() - float(s.get("updated") or 0)))
        s["waiting"] = s.get("state") in WAITING
        s["waiter"] = has_waiter(s)
        out.append(s)
    out.sort(key=lambda s: (ORDER.get(s.get("state"), 5), -float(s.get("updated") or 0)))
    return out


def last_transcript_line(path, size=16384):
    try:
        with open(path, "rb") as f:
            f.seek(0, os.SEEK_END)
            end = f.tell()
            f.seek(max(0, end - size))
            lines = f.read().decode("utf-8", "replace").strip().splitlines()
            return lines[-1] if lines else ""
    except OSError:
        return ""


def fix_stale(s, path):
    """Claude Code sends no hook event when you press Esc or answer 'No' in the terminal, so a session
    can look like it is still working or still asking. The transcript shows what happened."""
    state = s.get("state")
    if state not in ("permission", "question", "working"):
        return
    tr = s.get("transcript")
    try:
        mtime = os.stat(tr).st_mtime if tr else 0
    except OSError:
        return
    updated = float(s.get("updated") or 0)
    if mtime <= updated + 1:
        return
    last = last_transcript_line(tr)
    interrupted = "[Request interrupted by user" in last
    if state == "working" and not interrupted:
        return
    if not interrupted:
        if state != "permission":
            return
        try:
            if json.loads(last).get("type") != "user":       # a late write of Claude's own message
                return
        except ValueError:
            return
    s.update(state="idle", request_id=None, can_always=False, tool=None, detail=None,
             message="Interrupted. Waiting for you." if interrupted else "Answered in the terminal.",
             updated=mtime)
    try:
        with open(path) as f:
            on_disk = json.load(f)
        if float(on_disk.get("updated") or 0) == updated:      # nothing newer arrived meanwhile
            on_disk.update({k: s[k] for k in ("state", "request_id", "can_always", "tool", "detail",
                                               "message", "updated")})
            tmp = path + ".fix"
            with open(tmp, "w") as f:
                json.dump(on_disk, f)
            os.replace(tmp, path)
    except (OSError, ValueError):
        pass


def terminal_kind(s):
    if s.get("rex_block"):
        return "rex"
    if s.get("ghostty") or (s.get("term") or "").lower() == "ghostty":
        return "ghostty"
    return (s.get("term") or "terminal").lower()


def has_waiter(s):
    rid = s.get("request_id")
    if not rid or s.get("state") != "permission":
        return False
    try:
        with open(os.path.join(PENDING, s["session_id"])) as f:
            return f.read().strip() == rid
    except OSError:
        return False


def find(prefix):
    pool = load_sessions()
    if prefix.startswith(("rex:", "tab:")):
        try:
            with open(ENTRIES) as f:
                pool = json.load(f)
        except (OSError, ValueError):
            pool = []
        if not any(e["session_id"].startswith(prefix) for e in pool):
            pool = [e for e in build_entries() if e["session_id"].startswith(("rex:", "tab:"))]
    matches = [s for s in pool if s["session_id"].startswith(prefix)]
    if not matches:
        raise Fail("no live session matches %r" % prefix)
    if len(matches) > 1:
        raise Fail("%r matches %d sessions" % (prefix, len(matches)))
    return matches[0]


# ---------------------------------------------------------------------------------------------------
# Terminals
# ---------------------------------------------------------------------------------------------------

def rex_bin():
    return shutil.which("rex") or REX_FALLBACK


def rex(s, *args, capture=False):
    cmd = [rex_bin()]
    if s.get("rex_server"):
        cmd += ["-S", s["rex_server"]]
    args = list(args)
    if "-b" in args and "-s" not in args and s.get("rex_block"):
        args[1:1] = ["-s", s["rex_block"]]
    cmd += args
    r = subprocess.run(cmd, capture_output=True, text=True, timeout=15)
    if r.returncode != 0:
        raise Fail("rex %s failed: %s" % (args[0], (r.stderr or r.stdout).strip()[:300]))
    return r.stdout if capture else None


def rex_screen(s):
    out = rex(s, "capture", "-b", s["rex_block"], "--trim", capture=True)
    return "\n".join(out.splitlines()[-40:])


GHOSTTY_KEYS = {"escape": ("escape", ""), "enter": ("enter", ""), "up": ("up", ""), "down": ("down", ""),
                "left": ("left", ""), "right": ("right", ""), "tab": ("tab", ""),
                "shift+tab": ("tab", "shift"), "ctrl+c": ("c", "control"), "space": ("space", ""),
                "backspace": ("backspace", ""), "shift+up": ("up", "shift"), "shift+down": ("down", "shift")}


def osa(script, *argv):
    r = subprocess.run(["/usr/bin/osascript", "-e", script, *argv], capture_output=True, text=True, timeout=15)
    if r.returncode != 0:
        raise Fail("Ghostty scripting failed: %s" % r.stderr.strip()[:300])
    return r.stdout.strip()


def ghostty_terminal_ref():
    # argv: item 1 = tty path. Finds the Ghostty terminal surface attached to the session's tty.
    return ('on run argv\n tell application "Ghostty"\n'
            '  set t to first terminal whose tty is (item 1 of argv)\n')


def tty_path(s):
    t = s.get("tty") or ""
    if not t or t in ("??", "-"):
        raise Fail("this session's terminal is unknown")
    return t if t.startswith("/dev/") else "/dev/" + t


def press(s, key):
    key = key.lower()
    if key not in KEYS:
        raise Fail("unsupported key %r" % key)
    kind = s["terminal"]
    if kind == "rex":
        rex(s, "send-key", "-b", s["rex_block"], key)
    elif kind == "ghostty":
        name, mods = GHOSTTY_KEYS.get(key, (key, ""))
        script = ghostty_terminal_ref() + (
            '  send key (item 2 of argv) modifiers (item 3 of argv) to t\n' if mods else
            '  send key (item 2 of argv) to t\n') + ' end tell\nend run'
        osa(script, tty_path(s), name, mods)
    else:
        raise Fail("typing into %s is not supported; use the terminal" % kind)


PROMPT_MARKS = re.compile(r"(?m)^\s*(❯\s*)?1\.\s+Yes\b|Do you want to |esc to cancel")


def settle_permission(s, key):
    """After Enter/Esc on a permission prompt, Claude Code sends no hook event until the tool finishes
    (or none at all for No/Esc), so the tab would stay red. If the prompt is gone from the screen,
    record what happened: Enter = the tool is running (fix_stale turns it to idle if that was "No"),
    Esc = back to you."""
    if s.get("terminal") != "rex":
        return
    t0 = time.time()
    time.sleep(0.5)
    tail = "\n".join([l for l in rex_screen(s).splitlines() if l.strip()][-15:])
    if PROMPT_MARKS.search(tail):
        return                      # still asking (moved within the prompt, or a second step)
    interrupted = "[Request interrupted by user" in last_transcript_line(s.get("transcript") or "")
    path = os.path.join(SESSIONS, s["session_id"] + ".json")
    try:
        with open(path) as f:
            cur = json.load(f)
        if cur.get("state") != "permission" or cur.get("request_id") != s.get("request_id"):
            return                  # a hook event already said what happened
        if key == "escape" or interrupted:
            cur.update(state="idle", tool=None, detail=None, message="Answered in the terminal.")
        else:
            cur.update(state="working", message=None)
        # A little before the key press, so fix_stale still sees an interrupt line written after it.
        cur.update(request_id=None, can_always=False, updated=t0 - 2)
        tmp = path + ".fix"
        with open(tmp, "w") as f:
            json.dump(cur, f)
        os.replace(tmp, path)
    except (OSError, ValueError):
        pass


def open_model_picker(s):
    """Option+P (chat:modelPicker) opens the model picker without touching what is in the prompt."""
    if s.get("state") in ("permission", "question"):
        raise Fail("%s is showing a %s; not opening the model picker" % (s["project"], s.get("state")))
    kind = s["terminal"]
    if kind == "rex":
        rex(s, "send-key", "-b", s["rex_block"], "alt+p")
    elif kind == "ghostty":
        # Option+P types "π" in Ghostty unless macos-option-as-alt is set, so send ESC p directly.
        osa(ghostty_terminal_ref() + '  perform action "text:\\\\x1bp" on t\n end tell\nend run', tty_path(s))
    else:
        raise Fail("typing into %s is not supported; use the terminal" % kind)


def type_submit(s, text):
    kind = s["terminal"]
    if kind == "rex":
        rex(s, "send", "--submit", "-b", s["rex_block"], text)
    elif kind == "ghostty":
        script = ghostty_terminal_ref() + ('  input text (item 2 of argv) to t\n  delay 0.15\n'
                                           '  send key "enter" to t\n end tell\nend run')
        osa(script, tty_path(s), text)
    else:
        raise Fail("typing into %s is not supported; use the terminal" % kind)


def talk(s):
    """Hold Space (Claude Code's push-to-talk) until stdin closes, then let go.

    Claude Code recognises a held key by its stream of auto-repeats, so this sends a press, then
    batches of repeats every 120 ms, then the release. The plugin starts this on key-down and closes
    stdin on key-up. A hard cap stops it if the release is ever lost."""
    import select
    import signal

    kind = s["terminal"]
    if kind not in ("rex", "ghostty"):
        raise Fail("hold-to-talk into %s is not supported" % kind)
    stop = {"now": False}
    signal.signal(signal.SIGTERM, lambda *_: stop.update(now=True))
    signal.signal(signal.SIGINT, lambda *_: stop.update(now=True))

    if kind == "rex":
        base = [rex_bin()] + (["-S", s["rex_server"]] if s.get("rex_server") else []) + ["send-key", "-s", s["rex_block"], "-b", s["rex_block"]]

        def send(action, n=1):
            subprocess.run(base + ["--action", action] + ["space"] * n, capture_output=True, timeout=5)
        send("press")
        started = time.time()
        while not stop["now"] and time.time() - started < TALK_MAX_SECONDS:
            ready, _, _ = select.select([sys.stdin], [], [], 0.12)
            if ready and not sys.stdin.buffer.read1(64):
                break                      # stdin closed: key released
            send("repeat", 6)
        send("release")
        return "released after %.1fs" % (time.time() - started)

    # Ghostty: one osascript holds the key until a stop file appears.
    stopfile = os.path.join(BASE, ".talk-stop-%d" % os.getpid())
    script = ('on run argv\n tell application "Ghostty"\n'
              '  set t to first terminal whose tty is (item 1 of argv)\n'
              '  set stopFile to POSIX file (item 2 of argv)\n'
              '  set started to current date\n'
              '  send key "space" action press to t\n'
              '  repeat\n'
              '   try\n    alias (item 2 of argv as POSIX file)\n    exit repeat\n   end try\n'
              '   if ((current date) - started) > %d then exit repeat\n'
              '   send key "space" action press to t\n'
              '   delay 0.04\n'
              '  end repeat\n'
              '  send key "space" action release to t\n'
              ' end tell\nend run' % TALK_MAX_SECONDS)
    proc = subprocess.Popen(["/usr/bin/osascript", "-e", script, tty_path(s), stopfile],
                            stdout=subprocess.DEVNULL, stderr=subprocess.PIPE, text=True)
    started = time.time()
    try:
        while not stop["now"] and proc.poll() is None:
            ready, _, _ = select.select([sys.stdin], [], [], 0.1)
            if ready and not sys.stdin.buffer.read1(64):
                break
        open(stopfile, "w").close()
        proc.wait(timeout=5)
    finally:
        try:
            os.remove(stopfile)
        except OSError:
            pass
    if proc.returncode not in (0, None):
        raise Fail("Ghostty scripting failed: %s" % (proc.stderr.read() or "").strip()[:300])
    return "released after %.1fs" % (time.time() - started)


REX_NEW_ACTIONS = {"tab": "client.tab.new", "window": "client.window.new", "session": "session.new"}


def rex_new(what):
    """Open a new Rex tab, app window or session, in the Rex app you are looking at."""
    action = REX_NEW_ACTIONS.get(what)
    if not action:
        raise Fail("new what? tab, window or session")
    base = [rex_bin()]
    clients = rex_json(base + ["client", "ls", "--json"], timeout=5) or {}
    apps = [c for c in clients.get("clients") or []
            if (c.get("info") or {}).get("kind") == "app" and c.get("connection_state") == "connected"]
    if not apps:
        raise Fail("the Rex app is not running")
    r = subprocess.run(base + ["-C", apps[0]["client_id"], "do", action], capture_output=True, text=True, timeout=10)
    if r.returncode != 0:
        raise Fail("rex %s failed: %s" % (action, (r.stderr or r.stdout).strip()[:300]))
    subprocess.run(["/usr/bin/open", "-a", "Rex"], capture_output=True, timeout=10)
    return "opened a new %s" % what


def focus(s):
    kind = s["terminal"]
    if kind == "rex":
        info = json.loads(rex(s, "session", "inspect", s["rex_block"], "--json", capture=True))
        sid = info.get("session_id")
        block = json.loads(rex(s, "block", "inspect", s["rex_block"], "--json", capture=True)).get("block", {})
        clients = json.loads(rex(s, "client", "ls", "--json", capture=True)).get("clients", [])
        for c in clients:
            if (c.get("info") or {}).get("kind") == "app" and c.get("connection_state") == "connected":
                args = ["-C", c["client_id"], "do", "session.select", "session_id=" + sid]
                if block.get("window_id"):
                    args.append("window_id=" + block["window_id"])
                try:
                    rex(s, *args)
                except Fail:
                    pass
        rex(s, "focus", "-s", sid, s["rex_block"])
        subprocess.run(["/usr/bin/open", "-a", "Rex"], capture_output=True, timeout=10)
    elif kind == "ghostty":
        osa(ghostty_terminal_ref() + '  focus t\n  activate\n end tell\nend run', tty_path(s))
    else:
        app = {"apple_terminal": "Terminal", "iterm.app": "iTerm", "vscode": "Visual Studio Code"}.get(kind)
        if not app:
            raise Fail("don't know how to focus %s" % kind)
        subprocess.run(["/usr/bin/open", "-a", app], capture_output=True, timeout=10)


# ---------------------------------------------------------------------------------------------------
# Actions
# ---------------------------------------------------------------------------------------------------

def answer(s, decision):
    if s.get("state") != "permission":
        raise Fail("%s is not waiting for a permission answer (state: %s)" % (s["project"], s.get("state")))
    if decision == "always" and not s.get("can_always") and s.get("waiter"):
        raise Fail("this prompt offers no 'always allow' option")

    if s.get("waiter"):
        rid = s["request_id"]
        path = os.path.join(DECISIONS, "%s.%s.json" % (s["session_id"], rid))
        tmp = path + ".tmp"
        with open(tmp, "w") as f:
            json.dump({"decision": decision}, f)
        os.replace(tmp, path)
        pend = os.path.join(PENDING, s["session_id"])
        for _ in range(40):           # the hook picks it up within ~0.25 s
            time.sleep(0.1)
            if not os.path.exists(path):
                return "answered %s via hook" % decision
        try:
            os.remove(path)
        except OSError:
            pass
        if os.path.exists(pend):
            raise Fail("the hook did not pick up the answer")
        # fall through: the hook went away (answered in the terminal?) - check the state again
        s = find(s["session_id"])
        if s.get("state") != "permission":
            raise Fail("already answered in the terminal")

    # No waiting hook (session started before the hooks were installed, or the plugin was not running
    # when the prompt appeared): answer with keystrokes, but only on a screen we can verify.
    kind = s["terminal"]
    if kind == "rex":
        screen = rex_screen(s)
        if "Do you want" not in screen and "❯ 1. Yes" not in screen:
            raise Fail("no permission prompt on screen")
        if decision == "allow":
            press(s, "enter")
        elif decision == "deny":
            press(s, "escape")
        else:
            num = None
            for line in screen.splitlines():
                t = line.strip().lstrip("❯").strip()
                if len(t) > 3 and t[0].isdigit() and t[1] == "." and "Yes, and" in t and "auto mode" not in t:
                    num = t[0]
                    break
            if not num:
                raise Fail("no 'always allow' option on screen")
            press(s, num)
        return "answered %s via keys" % decision
    if kind == "ghostty":
        if decision == "always":
            raise Fail("'always allow' needs the hook; answer this one in the terminal")
        press(s, "enter" if decision == "allow" else "escape")
        return "answered %s via keys" % decision
    raise Fail("answer this one in the terminal (%s)" % kind)


NAMES = os.path.join(BASE, "names.json")          # older cache file, no longer written
REX_TABS = os.path.join(BASE, "rex-tabs.json")    # Rex layout + per-pane details
ENTRIES = os.path.join(BASE, "entries.json")      # last list, so actions can find tab entries
GLYPH_NAMES = os.path.join(BASE, "rex-glyphs.txt")
REX_GLYPH_CAR = "/Applications/Rex.app/Contents/Resources/SuperBlockIcons_SuperBlockIcons.bundle/Contents/Resources/Assets.car"
LAYOUT_TTL = 6       # seconds the Rex layout (sessions, tabs, panes) is reused
DETAIL_TTL = 15      # seconds a pane's program/title/status is reused
SHELLS = {"zsh", "bash", "fish", "sh", "nu", "nushell", "login", "dash", "ksh", "tcsh"}
AUTO_TAB = re.compile(r"^Window [0-9a-f]{6,}$")


def clean_title(t):
    """Claude Code prefixes its terminal title with a spinner or status glyph; drop it."""
    t = (t or "").strip()
    while t and not t[0].isalnum():
        t = t[1:].lstrip()
    return t


def rex_json(args, timeout=2):
    try:
        r = subprocess.run(args, capture_output=True, text=True, timeout=timeout)
        return json.loads(r.stdout) if r.returncode == 0 and r.stdout.strip() else None
    except (subprocess.TimeoutExpired, ValueError, OSError):
        return None


def rex_glyph_names():
    """The names of Rex's own tab icons (block-glyph-<name>), read once from Rex's asset catalog."""
    try:
        if os.path.getmtime(GLYPH_NAMES) >= os.path.getmtime(REX_GLYPH_CAR):
            with open(GLYPH_NAMES) as f:
                return set(f.read().split())
    except OSError:
        pass
    names = set()
    info = rex_json(["/usr/bin/assetutil", "--info", REX_GLYPH_CAR], timeout=10) or []
    for a in info:
        n = a.get("Name") or ""
        if n.startswith("block-glyph-"):
            names.add(n[len("block-glyph-"):])
    if names:
        try:
            with open(GLYPH_NAMES, "w") as f:
                f.write("\n".join(sorted(names)))
        except OSError:
            pass
    return names


def pick_glyph(argv0, app):
    """Choose the Rex icon for a pane the way Rex's tabs do: the recognised app, else the program."""
    if app and app.startswith("claude"):
        return "claude"
    names = rex_glyph_names()
    if app and app in names:
        return app
    tokens = []
    for t in (argv0 or "").split()[:5]:
        t = os.path.basename(t).lstrip("-").lower()
        t = re.sub(r"[\d.]+$", "", t) or t            # python3.12 -> python
        tokens.append(t)
    for t in tokens[1:]:                               # "npm exec vite" -> vite
        if t in names and t not in ("exec", "run", "x"):
            return t
    alias = {"npm": "node", "npx": "node", "nvim": "neovim", "vi": "vim", "login": "terminal"}
    for t in tokens:
        t = alias.get(t, t)
        if t in names:
            return t
    return "terminal"


def rex_layout(server):
    """Every terminal pane of every tab, in the order Rex's sidebar shows them."""
    base = [rex_bin()] + (["-S", server] if server else [])
    ls = rex_json(base + ["ls", "--json"]) or {}
    panes = []
    for si, sess in enumerate(ls.get("sessions") or []):
        sid = sess.get("session_id")
        info = rex_json(base + ["session", "inspect", sid, "--json"]) or {}
        for wi, w in enumerate(info.get("windows") or []):
            label = (w.get("label") or "").strip()
            blocks = [b for layer in (w.get("layers") or []) for b in (layer.get("blocks") or [])]
            for pi, b in enumerate(blocks):
                if not (b.get("flavor") or "").startswith("com.superlogical.terminal"):
                    continue
                panes.append({
                    "block": b.get("block_id"), "rex_session_id": sid,
                    "rex_session": (sess.get("label") or info.get("label") or "").strip() or None,
                    "window_id": w.get("window_id"),
                    "tab": label if label and not AUTO_TAB.match(label) else None,
                    "focused": w.get("focused_block_id") == b.get("block_id"),
                    "pos": [si, wi, pi],
                })
    return panes


def pane_details(server, block):
    base = [rex_bin()] + (["-S", server] if server else []) + ["block", "call", "-s", block, "-b", block]
    proc = rex_json(base + ["process"]) or {}
    fg = proc.get("foreground") or {}
    d = {"argv0": fg.get("argv0") or fg.get("name") or "", "cwd": fg.get("cwd") or "",
         "title": clean_title((rex_json(base + ["title"]) or {}).get("title")) or None,
         "app": None, "rex_state": None}
    first = os.path.basename((d["argv0"].split() or [""])[0])
    if first == "claude" or (fg.get("path") or "").find("/claude/") >= 0:
        recs = (rex_json(base + ["program_status"]) or {}).get("records") or []
        if recs:
            d["app"] = recs[0].get("effective_app") or recs[0].get("app")
            d["rex_state"] = recs[0].get("state")
        d["app"] = d["app"] or "claude-code"
    return d


def rex_panes(server):
    """rex_layout + pane_details, cached so a poll every few seconds stays cheap. Never raises."""
    now = time.time()
    try:
        with open(REX_TABS) as f:
            cache = json.load(f)
    except (OSError, ValueError):
        cache = {}
    if now - cache.get("at", 0) > LAYOUT_TTL or not cache.get("panes"):
        panes = rex_layout(server)
        if panes or not cache.get("panes"):
            cache["panes"] = panes
            cache["at"] = now
    details = cache.get("details") or {}
    fresh = {}
    for p in cache.get("panes") or []:
        d = details.get(p["block"])
        if not d or now - d.get("at", 0) > DETAIL_TTL:
            d = dict(pane_details(server, p["block"]), at=now)
        fresh[p["block"]] = d
        p.update({k: v for k, v in d.items() if k != "at"})
    cache["details"] = fresh
    try:
        tmp = REX_TABS + ".tmp"
        with open(tmp, "w") as f:
            json.dump(cache, f)
        os.replace(tmp, REX_TABS)
    except OSError:
        pass
    return cache.get("panes") or []


def rex_state(state):
    """Rex's own status for a Claude pane, for sessions the hook has not heard from yet."""
    st = (state or "").lower()
    if st in ("working", "running", "busy", "thinking"):
        return "working"
    if any(w in st for w in ("permission", "approval", "attention", "input", "wait", "blocked")):
        return "permission"
    return "idle"


def build_entries():
    """Every Rex tab plus every other terminal Claude session, in Rex's sidebar order.

    kind "claude": a Claude Code session (from the hook's state, or from Rex until the hook hears from it).
    kind "tab":    any other Rex tab (a shell, a dev server, btop...), one per tab."""
    sessions = load_sessions()
    server = next((s.get("rex_server") for s in sessions if s.get("rex_server")), None)
    panes = rex_panes(server)
    by_block = {s["rex_block"]: s for s in sessions if s.get("rex_block")}

    def is_claude(p):
        return p["block"] in by_block or (p.get("app") or "").startswith("claude")

    claude_tabs = {p["window_id"] for p in panes if is_claude(p)}
    out, seen = [], set()
    for p in panes:
        cwd_name = os.path.basename((p.get("cwd") or "").rstrip("/")) or None
        s = by_block.get(p["block"])
        if s:
            s.update(kind="claude", glyph="claude", app=p.get("app") or "claude-code", tab=p.get("tab"),
                     title=p.get("title"), rex_session=p.get("rex_session"), pos=p["pos"])
            s["name"] = p.get("tab") or p.get("title") or p.get("rex_session") or s["project"]
            out.append(s)
            seen.add(s["session_id"])
        elif is_claude(p):
            out.append({"session_id": "rex:" + p["block"], "kind": "claude", "terminal": "rex",
                        "rex_block": p["block"], "rex_server": server, "state": rex_state(p.get("rex_state")),
                        "name": p.get("tab") or p.get("title") or p.get("rex_session") or "claude",
                        "project": cwd_name or "?", "app": p.get("app") or "claude-code", "glyph": "claude",
                        "tab": p.get("tab"), "title": p.get("title"), "rex_session": p.get("rex_session"),
                        "cwd": p.get("cwd"), "updated": 0, "pos": p["pos"]})
        elif p["window_id"] not in claude_tabs and p.get("focused"):
            prog = os.path.basename((p.get("argv0") or "").split()[0] if p.get("argv0") else "").lstrip("-")
            shell = prog in SHELLS or not prog
            glyph = pick_glyph(p.get("argv0"), p.get("app"))
            tool = glyph if glyph not in ("terminal", "node", "zsh", "bash") else prog   # "npm exec vite" -> vite
            out.append({"session_id": "tab:" + p["block"], "kind": "tab", "terminal": "rex",
                        "rex_block": p["block"], "rex_server": server, "state": "shell" if shell else "running",
                        "name": p.get("tab") or (cwd_name if shell else None) or p.get("title") or tool or "shell",
                        "project": cwd_name or "?", "app": p.get("app") or prog, "program": p.get("argv0"),
                        "glyph": glyph, "tab": p.get("tab"),
                        "title": p.get("title"), "rex_session": p.get("rex_session"), "cwd": p.get("cwd"),
                        "updated": 0, "pos": p["pos"]})
    rest = [s for s in sessions if s["session_id"] not in seen]
    rest.sort(key=lambda s: float(s.get("started") or 0))
    for s in rest:                     # Ghostty and other terminals, after the Rex tabs
        s.setdefault("kind", "claude")
        s.setdefault("glyph", "claude" if s["terminal"] == "rex" else None)
        s.setdefault("name", s["project"])
        out.append(s)

    counts = {}
    for e in out:
        counts[e["name"]] = counts.get(e["name"], 0) + 1
    for e in out:
        if counts[e["name"]] > 1 and e.get("title"):
            e["name"] = e["title"]
    try:
        tmp = ENTRIES + ".tmp"
        with open(tmp, "w") as f:
            json.dump([e for e in out if e["session_id"].startswith(("rex:", "tab:"))], f)
        os.replace(tmp, ENTRIES)
    except OSError:
        pass
    return out


CONFIG = os.path.join(BASE, "config.json")
DEFAULT_TAB_KEYS = 6


def tab_keys():
    """How many "Rex tab" keys are on the keypad's main page (Rex tab 1..N), from config.json."""
    try:
        with open(CONFIG) as f:
            n = json.load(f).get("tab_keys", DEFAULT_TAB_KEYS)
        return max(0, int(n))
    except (OSError, ValueError, TypeError, AttributeError):
        return DEFAULT_TAB_KEYS


def urgency(e):
    """Lower is more urgent: permission, question, error, idle (your turn); everything else last."""
    return ORDER.get(e.get("state"), 99) if e.get("state") in WAITING else 99


def arrange(entries, keys):
    """Keep Rex's sidebar order, but if a tab past the last tab key is waiting for you and is more
    urgent than the tab on that key, it takes that key. The tab it replaces moves to the next key,
    so every tab stays on some key. The promoted entry gets "promoted" = its sidebar position."""
    if keys <= 0 or len(entries) <= keys:
        return entries
    overflow = list(enumerate(entries))[keys:]
    i, cand = min(overflow, key=lambda p: (urgency(p[1]), -float(p[1].get("updated") or 0), p[0]))
    if urgency(cand) >= urgency(entries[keys - 1]):
        return entries
    cand = dict(cand, promoted=i + 1)
    return entries[:keys - 1] + [cand] + entries[keys - 1:i] + entries[i + 1:]


def cmd_list(as_json):
    entries = arrange(build_entries(), tab_keys())
    if as_json:
        keep = ("session_id", "kind", "project", "name", "rex_session", "tab", "title", "app", "glyph", "program",
                "terminal", "state", "age", "tool", "detail", "message", "model", "effort", "permission_mode",
                "can_always", "waiter", "waiting", "cwd", "tty", "rex_block", "updated", "promoted")
        print(json.dumps([{k: e.get(k) for k in keep} for e in entries]))
        return
    if not entries:
        print("no terminal sessions")
    for e in entries:
        what = e.get("detail") or e.get("message") or e.get("program") or ""
        moved = "^%d" % e["promoted"] if e.get("promoted") else ""
        print("%-10s %-6s %-9s %-24s %-4s %s" % (e["state"], e.get("kind", ""), e["session_id"][:12],
                                                (e.get("name") or "")[:24], moved, what.replace("\n", " ")[:60]))


def main(argv):
    if not argv or argv[0] in ("-h", "--help"):
        print(__doc__)
        return 0
    cmd, rest = argv[0], argv[1:]
    try:
        if cmd == "list":
            cmd_list("--json" in rest)
        elif cmd == "heartbeat":
            os.makedirs(BASE, exist_ok=True)
            with open(ALIVE, "a"):
                os.utime(ALIVE, None)
        elif cmd in ("approve", "allow", "always", "deny"):
            s = find(rest[0])
            print(answer(s, {"approve": "allow"}.get(cmd, cmd)))
        elif cmd == "send":
            s = find(rest[0])
            text = " ".join(a for a in rest[1:] if a != "--force")
            if not text:
                raise Fail("nothing to send")
            if s.get("state") not in SEND_STATES and "--force" not in rest:
                raise Fail("%s is %s; not typing into it" % (s["project"], s.get("state")))
            type_submit(s, text)
        elif cmd == "key":
            s = find(rest[0])
            press(s, rest[1])
            if s.get("state") == "permission" and rest[1].lower() in ("enter", "escape"):
                settle_permission(s, rest[1].lower())
        elif cmd == "model":
            open_model_picker(find(rest[0]))
        elif cmd == "talk":
            s = find(rest[0])
            # Space selects options in permission prompts and questions, so never hold it there.
            if s.get("state") not in SEND_STATES + ("working",) and "--force" not in rest:
                raise Fail("%s is %s; not dictating into it" % (s["project"], s.get("state")))
            print(talk(s))
        elif cmd == "focus":
            focus(find(rest[0]))
        elif cmd == "new":
            print(rex_new(rest[0]))
        else:
            raise Fail("unknown command %r" % cmd)
    except Fail as e:
        print("termdeck: %s" % e, file=sys.stderr)
        return 1
    except (IndexError, KeyError):
        print(__doc__, file=sys.stderr)
        return 2
    except subprocess.TimeoutExpired:
        print("termdeck: the terminal did not respond", file=sys.stderr)
        return 1
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
