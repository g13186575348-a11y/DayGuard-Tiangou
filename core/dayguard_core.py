"""DayGuard·天狗 core logic layer (百版推进, rounds 1-100).

Pure, testable mirror of ChaiGuard.cs decisions (probe classification,
repair planning, paths, watch/tray, CLI JSON, log analysis, safety gates)
for VM-side checks and preflight. ChaiGuard.cs (v1.1.1) is untouched;
deployment still needs jy + csc on Windows.
"""
import hashlib, json, re

VERSION = "2.0.0"
CATALOG = []
def _r(n):
    def deco(fn): CATALOG.append((n, fn.__name__)); return fn
    return deco
def _clamp(v, lo, hi): return max(lo, min(hi, v))

COMPONENTS = {"agent": {"port": 28765, "task": "ChaiAgent", "exe": "ChaiAgent.ps1", "dir": "ChaiAgent"},
              "winclient": {"port": 28766, "task": "MuseWinClient", "exe": "MuseWinClient.exe", "dir": "MuseWinClient"}}

# --- 1-10 probe ---
@_r(1)
def classify_probe(status, body=""):
    if status == 200 and '"ok":true' in body.replace(" ", ""): return "ok"
    if status == 200: return "bad-body"
    if status in (401, 403): return "unauth"
    if status == 0: return "unreachable"
    return "http-error"
@_r(2)
def probe_timeout_ok(seconds): return seconds >= 25  # AGENTS: 探活超时须≥25s
@_r(3)
def component_port(name): return COMPONENTS[name]["port"]
@_r(4)
def installed(files, name): return COMPONENTS[name]["exe"] in files
@_r(5)
def parse_task_state(text):
    m = re.search(r"Status:\s*(\w+)", text or "")
    return m.group(1).lower() if m else "unknown"
@_r(6)
def component_health(inst, probe):
    if not inst: return "not-installed"
    return "ok" if probe == "ok" else "down"
@_r(7)
def consecutive_fails(results):
    n = 0
    for r in reversed(results):
        if r == "ok": break
        n += 1
    return n
@_r(8)
def repair_due(health, fails, threshold=2):
    return health == "down" and fails >= threshold
@_r(9)
def repair_cooldown_ok(last_ms, now_ms, cooldown=60000): return now_ms - last_ms >= cooldown
@_r(10)
def probe_backoff(fails, base=10, cap=120): return min(cap, base * 2 ** max(0, fails - 1))

# --- 11-20 repair plan ---
@_r(11)
def schtasks_cmd(action, task):
    return {"end": f'schtasks /end /tn "{task}"', "run": f'schtasks /run /tn "{task}"',
            "query": f'schtasks /query /tn "{task}" /fo LIST'}[action]
@_r(12)
def reregister_needed(task_exists, inst): return inst and not task_exists
@_r(13)
def repair_order(healths):
    return [n for n in ("agent", "winclient") if healths.get(n) == "down"]
@_r(14)
def repair_plan(name, task_exists=True):
    task = COMPONENTS[name]["task"]
    steps = []
    if not task_exists: steps.append(f"register-task {task} (via SSH session)")
    steps += [schtasks_cmd("end", task), schtasks_cmd("run", task), "wait 20s", f"reprobe :{component_port(name)}"]
    return steps
@_r(15)
def verify_wait_seconds(): return 20
@_r(16)
def max_repair_attempts(): return 3
@_r(17)
def escalation_level(attempts):
    return "none" if attempts == 0 else "retry" if attempts < 3 else "alert-user"
@_r(18)
def bubble_decision(health, already_bubbled):
    return health == "down" and not already_bubbled
@_r(19)
def log_line(ts, msg): return f"{ts} {msg}"
@_r(20)
def repair_result(before, after):
    return "recovered" if before == "down" and after == "ok" else \
           "still-down" if after == "down" else "no-op"

# --- 21-30 paths / install ---
@_r(21)
def home_paths(profile):
    p = profile.rstrip("\\/")
    return {k: f"{p}\\{v['dir']}" for k, v in COMPONENTS.items()} | {"guard": f"{p}\\ChaiGuard"}
@_r(22)
def component_exe(name): return COMPONENTS[name]["exe"]
@_r(23)
def alias_names(): return {"DayGuard": "ChaiGuard", "DayRelay": "快桥"}
@_r(24)
def parse_version(text):
    m = re.search(r"v?(\d+\.\d+\.\d+)", text or ""); return m.group(1) if m else None
@_r(25)
def hash_equal(a, b): return bool(a) and a.lower() == (b or "").lower()
@_r(26)
def size_plausible(size, lo=10000, hi=10_000_000): return lo <= size <= hi
@_r(27)
def backup_name(name, date): return f"{name}.bak-{date}"
@_r(28)
def swap_plan():
    return ["stop DayGuard process", "stop ChaiGuardWatch task", "copy new exe",
            "verify size+sha256", "start DayGuard --tray", "status --json"]
@_r(29)
def rollback_decision(new_ok, backup_exists):
    return "keep" if new_ok else "rollback" if backup_exists else "alert-no-backup"
@_r(30)
def valid_profile_path(p):
    return bool(re.match(r"^[A-Za-z]:\\Users\\[^\\]+$", p or ""))

# --- 31-40 watch / tray ---
@_r(31)
def watch_interval_seconds(): return 10
@_r(32)
def guard_watch_due(last_ms, now_ms): return now_ms - last_ms >= 60000
@_r(33)
def restart_count_reliable(): return False  # external kill does not trigger it
@_r(34)
def tray_color(healths, checking=False):
    if checking: return "yellow"
    return "green" if all(h in ("ok", "not-installed") for h in healths.values()) else "red"
@_r(35)
def theme_from_registry(apps_use_light):
    return "light" if apps_use_light == 1 else "dark"
@_r(36)
def log_tail(lines, n=200): return lines[-n:]
@_r(37)
def log_rotate_due(size, limit=1_000_000): return size > limit
@_r(38)
def autoscroll(at_bottom): return bool(at_bottom)
@_r(39)
def selection_allowed(control): return control in ("input", "textarea", "contenteditable")
@_r(40)
def first_bubble_only(shown_count): return shown_count == 0

# --- 41-50 CLI / JSON ---
@_r(41)
def status_dict(profile, healths, tasks=None):
    tasks = tasks or {}
    out = {"ok": all(h != "down" for h in healths.values()), "app": "DayGuard",
           "version": VERSION, "home": home_paths(profile)["guard"], "guard_task": tasks.get("guard", "unknown")}
    for name in COMPONENTS:
        out[name] = {"installed": healths.get(name) != "not-installed",
                     "ok": healths.get(name) == "ok", "task": tasks.get(name, "unknown"),
                     "port": component_port(name)}
    return out
@_r(42)
def repair_dict(results):
    return {"ok": all(v in ("recovered", "no-op") for v in results.values()), "results": results}
@_r(43)
def help_text():
    return ("DayGuard·天狗 core v" + VERSION + "\n"
            "  status --json | repair --json | doctor | catalog --json | --tray\n")
@_r(44)
def exit_code(ok): return 0 if ok else 1
@_r(45)
def parse_args(argv):
    cmd = argv[0] if argv else "tray"
    return {"cmd": cmd, "json": "--json" in argv, "tray": "--tray" in argv or cmd == "tray"}
@_r(46)
def valid_status_json(obj):
    return isinstance(obj, dict) and all(k in obj for k in
        ("ok", "app", "version", "home", "agent", "winclient", "guard_task"))
@_r(47)
def status_fields(): return ["ok", "app", "version", "home", "agent", "winclient", "guard_task"]
@_r(48)
def version_string(): return "DayGuard·天狗 v" + VERSION
@_r(49)
def tray_flag(argv): return "--tray" in argv
@_r(50)
def known_command(cmd): return cmd in ("status", "repair", "doctor", "catalog", "--help", "--tray", "tray")

# --- 51-60 log analysis ---
@_r(51)
def parse_log_line(line):
    m = re.match(r"(\S+ \S+)\s+(.*)", line or "")
    return {"ts": m.group(1), "msg": m.group(2)} if m else {"ts": None, "msg": line}
@_r(52)
def count_repairs(lines): return sum(1 for l in lines if "repair" in l or "修复" in l)
@_r(53)
def last_ok_age_seconds(last_ok, now): return None if last_ok is None else now - last_ok
@_r(54)
def flap_detect(events, window=5):
    return sum(1 for a, b in zip(events, events[1:]) if a != b) >= window
@_r(55)
def uptime_ratio(ok_count, total): return round(ok_count / total, 4) if total else 0.0
@_r(56)
def error_classify(msg):
    msg = (msg or "").lower()
    if "timeout" in msg: return "timeout"
    if "refused" in msg: return "refused"
    if "0x80070005" in msg: return "access-denied"
    return "other"
@_r(57)
def alert_level(healths):
    down = sum(1 for h in healths.values() if h == "down")
    return "ok" if down == 0 else "warn" if down == 1 else "critical"
@_r(58)
def log_summary(lines):
    return {"lines": len(lines), "repairs": count_repairs(lines),
            "errors": sum(1 for l in lines if "error" in l.lower() or "失败" in l)}
@_r(59)
def retention_keep(lines, keep=200): return lines[-keep:]
@_r(60)
def stale_log(last_ms, now_ms, limit=120000): return now_ms - last_ms > limit

# --- 61-70 config ---
@_r(61)
def default_config():
    return {"interval": 10, "threshold": 2, "verify_wait": 20, "bubble_once": True,
            "log_max_bytes": 1_000_000, "probe_timeout": 25}
@_r(62)
def validate_config(cfg):
    errs = []
    if cfg.get("interval", 10) < 5: errs.append("interval-too-fast")
    if not probe_timeout_ok(cfg.get("probe_timeout", 25)): errs.append("probe-timeout<25s")
    if cfg.get("threshold", 2) < 1: errs.append("threshold")
    return errs
@_r(63)
def clamp_interval(v): return _clamp(v, 5, 300)
@_r(64)
def merge_config(base, override):
    out = dict(base); out.update({k: v for k, v in override.items() if v is not None}); return out
@_r(65)
def config_ports(): return {k: v["port"] for k, v in COMPONENTS.items()}
@_r(66)
def guard_home(profile): return home_paths(profile)["guard"]
@_r(67)
def bubble_once(cfg): return bool(cfg.get("bubble_once", True))
@_r(68)
def theme_setting(cfg, registry_value):
    return cfg.get("theme") or theme_from_registry(registry_value)
@_r(69)
def log_max_bytes(cfg): return cfg.get("log_max_bytes", 1_000_000)
@_r(70)
def config_digest(cfg):
    return hashlib.sha256(json.dumps(cfg, sort_keys=True).encode()).hexdigest()[:12]

# --- 71-80 safety ---
@_r(71)
def destructive_scan(cmd):
    return bool(re.search(r"Remove-Item.*-Recurse|rm\s+-rf|format\s+[a-z]:", cmd or "", re.I))
@_r(72)
def secret_leak_scan(text):
    return bool(re.search(r"(token|password|secret)\s*[:=]\s*\S{8,}", text or "", re.I))
@_r(73)
def stop_guard_before_swap(plan): return plan[:2] == swap_plan()[:2]
@_r(74)
def mutex_name(): return "DayGuard.SingleInstance"
@_r(75)
def foreground_guard(idle_seconds): return idle_seconds >= 30
@_r(76)
def confirm_required(action): return action in ("swap-exe", "register-task", "kill-process")
@_r(77)
def dry_run_plan(name): return {"dry_run": True, "steps": repair_plan(name)}
@_r(78)
def audit_line(action, result): return f"audit action={action} result={result}"
@_r(79)
def redact(text):
    return re.sub(r"((?:token|password|secret)\s*[:=]\s*)\S+", r"\1***", text or "", flags=re.I)
@_r(80)
def safe_to_repair(health, idle_seconds, cooldown_ok=True):
    return health == "down" and cooldown_ok  # repair itself needs no idle; GUI swap does

# --- 81-90 health / report ---
@_r(81)
def health_score(healths):
    vals = {"ok": 50, "not-installed": 25, "down": 0}
    return sum(vals.get(h, 0) for h in healths.values())
@_r(82)
def health_grade(score):
    return "A" if score >= 90 else "B" if score >= 70 else "C" if score >= 40 else "D"
@_r(83)
def component_weight(name): return 50
@_r(84)
def trend(scores):
    if len(scores) < 2: return "flat"
    return "up" if scores[-1] > scores[0] else "down" if scores[-1] < scores[0] else "flat"
@_r(85)
def mttr_seconds(repair_durations):
    return round(sum(repair_durations) / len(repair_durations), 1) if repair_durations else None
@_r(86)
def repair_success_rate(recovered, attempts):
    return round(recovered / attempts, 4) if attempts else 0.0
@_r(87)
def availability(ok_seconds, total_seconds):
    return round(ok_seconds / total_seconds, 6) if total_seconds else 0.0
@_r(88)
def doctor_report(profile, healths):
    st = status_dict(profile, healths)
    return (f"{version_string()} home={st['home']} score={health_score(healths)}/100 "
            f"grade={health_grade(health_score(healths))} alert={alert_level(healths)}")
@_r(89)
def summary_card(healths):
    return f"DayGuard·天狗 {tray_color(healths)} score={health_score(healths)} {healths}"
@_r(90)
def stale_status(age_seconds, limit=60): return age_seconds > limit

# --- 91-100 catalog / gates ---
@_r(91)
def catalog():
    return [{"round": n, "version": version_of_round(n), "name": name}
            for n, name in sorted(CATALOG)]
@_r(92)
def version_of_round(n): return "2.0.0" if n >= 100 else f"1.{n // 10}.{n % 10}"
@_r(93)
def skill_doc_check(text):
    return all(s in text for s in ("DayGuard", "28765", "status --json"))
@_r(94)
def selftest_checks():
    return {"probe": classify_probe(200, '{"ok":true}') == "ok",
            "timeout25": probe_timeout_ok(25) and not probe_timeout_ok(5),
            "repair": repair_due("down", 2), "paths": "ChaiGuard" in guard_home(r"C:\Users\your-user"),
            "status": valid_status_json(status_dict(r"C:\Users\your-user", {"agent": "ok", "winclient": "ok"})),
            "swap": stop_guard_before_swap(swap_plan())}
@_r(95)
def deployment_checklist():
    return swap_plan() + ["tray icon color check", "bubble once check", "log tail check"]
@_r(96)
def preflight(profile, files):
    return {"profile_ok": valid_profile_path(profile),
            "agent_installed": installed(files, "agent"),
            "winclient_installed": installed(files, "winclient")}
@_r(97)
def postflight(status):
    return valid_status_json(status) and status.get("ok") is True
@_r(98)
def rollback_checklist():
    return ["stop DayGuard+Watch", "restore backup exe", "verify hash", "start --tray", "status --json"]
@_r(99)
def release_note_line():
    return f"DayGuard·天狗 core v{VERSION}: 100 rounds logic layer, ChaiGuard.cs untouched"
@_r(100)
def final_gate(checks): return all(checks.values()) and len(checks) >= 6

if __name__ == "__main__":
    import sys
    cmd = sys.argv[1] if len(sys.argv) > 1 else "--help"
    if cmd == "--help": print(help_text())
    elif cmd == "status":
        print(json.dumps(status_dict(r"C:\Users\your-user", {"agent": "down", "winclient": "down"}), ensure_ascii=False))
    elif cmd == "selftest":
        c = selftest_checks(); print(json.dumps({"ok": final_gate(c), "checks": c}))
    elif cmd == "catalog": print(json.dumps(catalog(), ensure_ascii=False))
    elif cmd == "doctor": print(doctor_report(r"C:\Users\your-user", {"agent": "down", "winclient": "down"}))
    else: print(help_text()); raise SystemExit(2)
