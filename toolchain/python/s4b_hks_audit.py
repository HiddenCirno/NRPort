#!/usr/bin/env python3
"""Offline S4-B audit: source Sekiro HKS / behavior-graph gap vs current c6390.

Read-only against source/regulations/tool extracts. Writes audit tables into
work/tmp/s4b_audit/ and prints a summary. Does not modify any package/asset.
"""
import collections
import csv
import json
import re
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
OUT = ROOT / "work/tmp/s4b_audit"
CENSUS = ROOT / "work/tmp/census"
SRC_HKS = ROOT / "work/analysis/behavior/sdt/c9997.dec.lua"
NR_HKS = Path(r"<NR_MOD_ROOT>/action/script/c9997.hks")
STUB_HKS = ROOT / "work/tmp/gatePlainHks/package/mod/action/script/c6390.hks"
SRC_ACTIONS = ROOT / "work/analysis/actions.csv"
ANIM_GAP = CENSUS / "anim_gap.csv"
SRC_CLIPS = ROOT / "work/tmp/sdt_c5400_dump/clips.tsv"
CUR_CLIPS = CENSUS / "gate14_beh_dump/clips.tsv"


def parse_hks(path):
    """Return list of dicts for each function and top-level constants."""
    text = path.read_text(encoding="utf-8-sig", errors="ignore")
    lines = text.splitlines()
    funcs = []
    starts = []
    for i, line in enumerate(lines):
        m = re.match(r"^\s*function\s+([A-Za-z0-9_]+)\s*\((.*?)\)\s*$", line)
        if m:
            starts.append((i, m.group(1)))
    for n, (i, name) in enumerate(starts):
        end = (starts[n + 1][0] - 1) if n + 1 < len(starts) else len(lines) - 1
        body = "\n".join(lines[i:end + 1])
        m = re.match(r"^(.+)_(onUpdate|onActivate|onDeactivate)$", name)
        fires = sorted(set(re.findall(r'Fire\("([^"]+)"\)', body)))
        env_ids = sorted(set(int(x) for x in re.findall(r"\benv\(\s*(\d+)", body)))
        funcs.append({
            "name": name,
            "kind": "state_handler" if m else "helper",
            "state": m.group(1) if m else "",
            "entrypoint": m.group(2) if m else "function",
            "start_line": i + 1,
            "end_line": end + 1,
            "line_count": end - i + 1,
            "fires": fires,
            "env_ids": env_ids,
        })
    consts = {}
    for line in lines:
        m = re.match(r"^([A-Za-z_]\w*)\s*=\s*(.+?)\s*$", line)
        if m and not line.startswith(" "):
            consts.setdefault(m.group(1), m.group(2))
    return funcs, consts, text


def is_state_func(name):
    return bool(re.match(r"^(.+)_(onUpdate|onActivate|onDeactivate)$", name))


def load_graph_events(path):
    names = []
    for line in path.read_text(encoding="utf-8", errors="replace").splitlines():
        parts = line.split("\t")
        if len(parts) >= 2:
            names.append(parts[1])
    return names


def load_clips_by_state(path):
    out = collections.defaultdict(set)
    rows = list(csv.DictReader(open(path, encoding="utf-8"), delimiter="\t"))
    for r in rows:
        chain = r.get("parent_chain", "")
        for st in re.findall(r"StateInfo\(([^)]+)\)", chain):
            out[st].add((r.get("anim_name", ""), r.get("selector_name", "")))
    return out, rows


def classify_event(ev):
    low = ev.lower()
    if any(k in low for k in ("guard", "parry", "justguard", "bound", "flick")):
        return "guard_parry"
    if "damage" in low or "reaction" in low:
        return "damage_reaction"
    if any(k in low for k in ("turn", "walk", "run", "move", "step", "land", "fall")):
        return "turn_locomotion"
    if ev.startswith("W_Attack"):
        return "attack"
    if ev.startswith("W_Event") or ev.startswith("W_"):
        return "event"
    return "other"


def is_p1_core_event(ev):
    low = ev.lower()
    if ev.startswith("W_Attack3"):
        return True
    if any(k in low for k in ("guard", "parry", "justguard", "bound")):
        return True
    if "damage" in low and not any(k in low for k in ("wire", "lightning", "assassination")):
        return True
    if ev.startswith("W_Event2") or ev in ("W_Idle", "W_GuardStart", "W_GuardEnd",
                                           "W_GuardIdle", "W_TurnGuard_Left90",
                                           "W_TurnGuard_Right90", "W_TurnGuard_Left180",
                                           "W_TurnGuard_Right180"):
        return True
    return False


def main():
    OUT.mkdir(parents=True, exist_ok=True)

    src_funcs, src_consts, _ = parse_hks(SRC_HKS)
    nr_funcs, nr_consts, _ = parse_hks(NR_HKS)
    stub_funcs, _, _ = parse_hks(STUB_HKS)

    # ---------------- function inventory ----------------
    inv_rows = []
    for label, funcs in (("source_c9997", src_funcs), ("nr_shared_c9997", nr_funcs),
                         ("current_c6390_stub", stub_funcs)):
        for f in funcs:
            inv_rows.append({
                "file": label,
                "function": f["name"],
                "kind": f["kind"],
                "state": f["state"],
                "entrypoint": f["entrypoint"],
                "start_line": f["start_line"],
                "end_line": f["end_line"],
                "line_count": f["line_count"],
                "fires": ";".join(f["fires"]),
                "env_ids": ";".join(str(x) for x in f["env_ids"]),
            })
    with open(OUT / "hks_function_inventory.csv", "w", encoding="utf-8", newline="") as f:
        w = csv.DictWriter(f, fieldnames=list(inv_rows[0].keys()))
        w.writeheader()
        w.writerows(inv_rows)

    # sets
    src_by_name = {f["name"]: f for f in src_funcs}
    nr_by_name = {f["name"]: f for f in nr_funcs}
    stub_by_name = {f["name"]: f for f in stub_funcs}

    src_helpers = {f["name"]: f for f in src_funcs if f["kind"] == "helper"}
    nr_helpers = {f["name"]: f for f in nr_funcs if f["kind"] == "helper"}
    stub_helpers = {f["name"]: f for f in stub_funcs if f["kind"] == "helper"}

    # ---------------- helper comparison ----------------
    comp_rows = []
    for name in sorted(set(src_helpers) | set(nr_helpers) | set(stub_helpers)):
        a, b, c = src_helpers.get(name), nr_helpers.get(name), stub_helpers.get(name)
        comp_rows.append({
            "helper": name,
            "in_source": bool(a), "in_nr_shared": bool(b), "in_current_stub": bool(c),
            "source_lines": a["line_count"] if a else "",
            "nr_lines": b["line_count"] if b else "",
            "source_only": bool(a) and not b,
            "nr_only": bool(b) and not a,
            "source_fires": ";".join(a["fires"]) if a else "",
        })
    with open(OUT / "hks_helper_comparison.csv", "w", encoding="utf-8", newline="") as f:
        w = csv.DictWriter(f, fieldnames=list(comp_rows[0].keys()))
        w.writeheader()
        w.writerows(comp_rows)

    # ---------------- constant conflicts ----------------
    const_rows = []
    for name in sorted(set(src_consts) | set(nr_consts)):
        a, b = src_consts.get(name), nr_consts.get(name)
        if a is None:
            status = "nr_only"
        elif b is None:
            status = "source_only"
        elif a != b:
            status = "conflict"
        else:
            status = "common_same"
        if name.startswith("ANIME_ID"):
            cat = "anime_id"
        elif name.endswith("_table") or (a or b or "{").strip().startswith("{"):
            cat = "table"
        else:
            cat = "constant"
        const_rows.append({
            "constant": name, "source_value": a or "", "nr_value": b or "",
            "status": status, "category": cat,
        })
    with open(OUT / "hks_constant_conflicts.csv", "w", encoding="utf-8", newline="") as f:
        w = csv.DictWriter(f, fieldnames=list(const_rows[0].keys()))
        w.writeheader()
        w.writerows(const_rows)

    # ---------------- state coverage ----------------
    state_rows = list(csv.DictReader(open(CENSUS / "graph_state_gap.csv", encoding="utf-8")))
    src_states = {r["state_name"] for r in state_rows if r["in_source"] == "True"}
    cur_states = {r["state_name"] for r in state_rows if r["in_current"] == "True"}
    src_state_handlers = collections.defaultdict(set)
    nr_state_handlers = collections.defaultdict(set)
    stub_state_handlers = collections.defaultdict(set)
    for f in src_funcs:
        if f["kind"] == "state_handler":
            src_state_handlers[f["state"]].add(f["entrypoint"])
    for f in nr_funcs:
        if f["kind"] == "state_handler":
            nr_state_handlers[f["state"]].add(f["entrypoint"])
    for f in stub_funcs:
        if f["kind"] == "state_handler":
            stub_state_handlers[f["state"]].add(f["entrypoint"])

    all_states = sorted(set(src_states) | set(cur_states) |
                        set(src_state_handlers) | set(nr_state_handlers) |
                        set(stub_state_handlers))
    state_cov = []
    for st in all_states:
        state_cov.append({
            "state": st,
            "in_source_graph": st in src_states,
            "in_current_graph": st in cur_states,
            "source_hks": ";".join(sorted(src_state_handlers.get(st, set()))),
            "nr_hks": ";".join(sorted(nr_state_handlers.get(st, set()))),
            "stub_hks": ";".join(sorted(stub_state_handlers.get(st, set()))),
            "source_graph_only": (st in src_states) and (st not in cur_states),
            "current_graph_only": (st in cur_states) and (st not in src_states),
        })
    with open(OUT / "hks_state_coverage.csv", "w", encoding="utf-8", newline="") as f:
        w = csv.DictWriter(f, fieldnames=list(state_cov[0].keys()))
        w.writeheader()
        w.writerows(state_cov)

    # ---------------- event coverage ----------------
    src_events = set(load_graph_events(ROOT / "work/tmp/sdt_c5400_dump/behavior_events.txt"))
    cur_events = set(load_graph_events(CENSUS / "gate14_beh_dump/behavior_events.txt"))
    src_fires = set()
    nr_fires = set()
    stub_fires = set()
    for f in src_funcs:
        src_fires.update(f["fires"])
    for f in nr_funcs:
        nr_fires.update(f["fires"])
    for f in stub_funcs:
        stub_fires.update(f["fires"])
    src_handler_events = set()
    nr_handler_events = set()
    stub_handler_events = set()
    for f in src_funcs:
        if f["kind"] == "state_handler":
            src_handler_events.add(f["state"])
            src_handler_events.add("W_" + f["state"])
    for f in nr_funcs:
        if f["kind"] == "state_handler":
            nr_handler_events.add(f["state"])
            nr_handler_events.add("W_" + f["state"])
    for f in stub_funcs:
        if f["kind"] == "state_handler":
            stub_handler_events.add(f["state"])
            stub_handler_events.add("W_" + f["state"])

    all_events = sorted(src_events | cur_events | src_fires | nr_fires | stub_fires)
    event_rows = []
    for ev in all_events:
        event_rows.append({
            "event_name": ev,
            "category": classify_event(ev),
            "p1_core": is_p1_core_event(ev),
            "in_source_graph": ev in src_events,
            "in_current_graph": ev in cur_events,
            "source_hks_fire": ev in src_fires,
            "nr_hks_fire": ev in nr_fires,
            "stub_hks_fire": ev in stub_fires,
            "source_hks_handler": ev in src_handler_events,
            "nr_hks_handler": ev in nr_handler_events,
            "stub_hks_handler": ev in stub_handler_events,
            "source_only": (ev in src_events) and (ev not in cur_events),
            "current_only": (ev in cur_events) and (ev not in src_events),
        })
    with open(OUT / "hks_event_coverage.csv", "w", encoding="utf-8", newline="") as f:
        w = csv.DictWriter(f, fieldnames=list(event_rows[0].keys()))
        w.writeheader()
        w.writerows(event_rows)

    # ---------------- current graph state -> clips ----------------
    cur_clip_map, cur_clip_rows = load_clips_by_state(CUR_CLIPS)
    src_clip_map, _ = load_clips_by_state(SRC_CLIPS)
    clip_rows = []
    for st in sorted(set(cur_clip_map) | set(src_clip_map)):
        if not any(k in st.lower() for k in ("guard", "parry", "damage", "turn", "run",
                                             "walk", "event", "idle", "step", "land", "throw")) \
                and not st.startswith("Attack3"):
            continue
        if any(k in st for k in ("Ridden", "Ride_", "Ride", "Burn", "Sleep")):
            continue
        clip_rows.append({
            "state": st,
            "current_clips": ";".join(f"{a}|{s}" for a, s in sorted(cur_clip_map.get(st, set()))),
            "source_clips": ";".join(f"{a}|{s}" for a, s in sorted(src_clip_map.get(st, set()))),
            "in_source_graph": st in src_states,
            "in_current_graph": st in cur_states,
            "source_hks": ";".join(sorted(src_state_handlers.get(st, set()))),
            "nr_hks": ";".join(sorted(nr_state_handlers.get(st, set()))),
        })
    with open(OUT / "graph_state_clips.csv", "w", encoding="utf-8", newline="") as f:
        w = csv.DictWriter(f, fieldnames=list(clip_rows[0].keys()))
        w.writeheader()
        w.writerows(clip_rows)

    # ---------------- reaction / guard source action packaging status ----------------
    anim_rows = list(csv.DictReader(open(ANIM_GAP, encoding="utf-8")))
    anim_by_key = {(r["anim_id"], r["set"]): r for r in anim_rows}
    action_rows = list(csv.DictReader(open(SRC_ACTIONS, encoding="utf-8")))
    cand_rows = []
    for r in action_rows:
        if r["set"] != "a000":
            continue
        cat = r["category"]
        base = int(r["base_id"])
        if cat not in ("guard", "damage_reaction", "locomotion") and not (
                base in (5400, 5401, 5402, 5403, 405400, 405401, 405402, 405403,
                         401050, 501040, 500000, 505000, 505001, 505002, 505003)):
            continue
        if not (base < 10000 or 400000 <= base <= 510000):
            continue
        ar = anim_by_key.get((r["anim_id"], r["set"]), {})
        cand_rows.append({
            "anim_id": r["anim_id"],
            "base_id": base,
            "category": cat,
            "behavior_state": r["behavior_state"],
            "behavior_state_path": r["behavior_state_path"],
            "hkx_file": r["hkx_file"],
            "imports_hkx": r["tae_imports_hkx"],
            "import_from": r["tae_import_from"],
            "duration_s": r["duration_s"],
            "source_events": r["tae_events"],
            "current_packaged": ar.get("current_packaged_clip", ""),
            "current_status": ar.get("status", ""),
        })
    with open(OUT / "reaction_clip_candidates.csv", "w", encoding="utf-8", newline="") as f:
        w = csv.DictWriter(f, fieldnames=list(cand_rows[0].keys()))
        w.writeheader()
        w.writerows(cand_rows)

    # ---------------- JT mapping table ----------------
    jt_rows = [
        {"jt_id": 3, "nr_name": "Set Guard Type|ArgB:Guard BehaviorJudgeID", "sdt_name": "InvokeShieldBlock(ArgB)",
         "evidence": "engine flag; source HKS consumes result in ExecGuardBlock / guard SM; no direct Event* handler",
         "source_events_related": "W_GuardStart/W_GuardEnd/W_GuardIdle; guard reaction events W_GuardDamage*/W_JustGuardDamage*"} ,
        {"jt_id": 5, "nr_name": "Get-Parried Window|ArgC:Unknown", "sdt_name": "InvokeParriedState(ArgC)",
         "evidence": "engine flag; relates to source AttackJustGuardBound/AttackGuardBound states (source events missing in current graph)",
         "source_events_related": "W_AttackJustGuardBound_*/W_AttackGuardBound_*; AttackJustGuardBound_*_to_*"} ,
        {"jt_id": 7, "nr_name": "Disable Turning", "sdt_name": "Disable Turning",
         "evidence": "engine turning lock; used by S4-A hold windows; no HKS hook",
         "source_events_related": "none direct (movement/turn engine)"},
        {"jt_id": 23, "nr_name": "Cancel - AI ComboAttack", "sdt_name": "End If AI ComboAttack Queued",
         "evidence": "AI cancel window consumed by AI battle script/engine; S4-A placed at end of move",
         "source_events_related": "AI Lua (not in c9997.hks)"},
        {"jt_id": 24, "nr_name": "Super Armor", "sdt_name": "Super Armor",
         "evidence": "engine armor flag; source HKS damage transition may query SP/effect state; no direct Event* hook",
         "source_events_related": "Damage/SABlend events"},
        {"jt_id": 63, "nr_name": "AI Parry Signal", "sdt_name": "SetBool32_0x7C_3_RequestAiState",
         "evidence": "engine AI signal flag; no direct HKS state handler",
         "source_events_related": "AI Lua / graph vars"},
        {"jt_id": 73, "nr_name": "Parry Possible State", "sdt_name": "SetBool32_0x7C_10",
         "evidence": "engine parry state flag; no direct HKS state handler",
         "source_events_related": "guard/parry engine state; AI Lua"},
        {"jt_id": 78, "nr_name": "Cancel - AI Move", "sdt_name": "End If AI Move Queued",
         "evidence": "AI cancel window; consumed by AI battle script/engine",
         "source_events_related": "AI Lua (not in c9997.hks)"},
        {"jt_id": 79, "nr_name": "Cancel - AI Step", "sdt_name": "End If AI Step Queued",
         "evidence": "AI cancel window; consumed by AI battle script/engine",
         "source_events_related": "AI Lua (not in c9997.hks)"},
        {"jt_id": 86, "nr_name": "Cancel - AI Attack Queued", "sdt_name": "End If AI Attack Queued",
         "evidence": "AI cancel window; consumed by AI battle script/engine",
         "source_events_related": "AI Lua (not in c9997.hks)"},
        {"jt_id": 122, "nr_name": "SetBool32_0x1E0", "sdt_name": "SetBool32_0x1E0",
         "evidence": "engine flag (same name); source JT122 vs JT73 differ on 9 anims per S4 audit; no direct HKS hook",
         "source_events_related": "guard/parry engine state; AI Lua"},
    ]
    with open(OUT / "jt_event_semantics.csv", "w", encoding="utf-8", newline="") as f:
        w = csv.DictWriter(f, fieldnames=list(jt_rows[0].keys()))
        w.writeheader()
        w.writerows(jt_rows)

    # ---------------- summary JSON ----------------
    def split_state_cat(st):
        if re.match(r"^Attack3\d+$", st) and st not in {f"Attack3{i}" for i in range(40)}:
            return "unused_attack_3040plus"
        if st.startswith("Throw"):
            return "throw"
        if any(k in st for k in ("Trunk", "Fall", "Land", "Assassination", "Accept")):
            return "fall/trunk/assassination"
        if any(k in st.lower() for k in ("guard", "parry", "justguard", "bound")):
            return "guard_parry"
        if "damage" in st.lower() or st in ("Reaction", "FireReaction", "DamageWeak"):
            return "damage_reaction"
        if any(k in st for k in ("Turn", "Run", "Walk", "Move", "Step")):
            return "turn_locomotion"
        if st.startswith("Event"):
            return "event"
        if st.startswith("PartBlend") or st.startswith("SABlend"):
            return "blend"
        return "other"

    src_only_states = sorted(src_states - cur_states)
    cur_only_states = sorted(cur_states - src_states)
    src_only_events = src_events - cur_events
    summary = {
        "functions": {
            "source": len(src_funcs), "nr_shared": len(nr_funcs), "current_stub": len(stub_funcs),
            "source_helpers": len(src_helpers), "nr_helpers": len(nr_helpers),
            "helpers_common": len(set(src_helpers) & set(nr_helpers)),
        },
        "constants": {
            "source": len(src_consts), "nr_shared": len(nr_consts),
            "common": len(set(src_consts) & set(nr_consts)),
            "conflict": sum(1 for r in const_rows if r["status"] == "conflict"),
            "source_only": sum(1 for r in const_rows if r["status"] == "source_only"),
        },
        "states": {
            "source_graph": len(src_states), "current_graph": len(cur_states),
            "common": len(src_states & cur_states),
            "source_only": len(src_only_states), "current_only": len(cur_only_states),
            "source_only_by_category": dict(collections.Counter(split_state_cat(s) for s in src_only_states)),
            "source_hks_states": len(src_state_handlers),
            "source_hks_states_in_source_graph": len(set(src_state_handlers) & src_states),
        },
        "events": {
            "source_graph": len(src_events), "current_graph": len(cur_events),
            "common": len(src_events & cur_events),
            "source_only": len(src_only_events),
            "source_hks_fire_unique": len(src_fires),
            "nr_hks_fire_unique": len(nr_fires),
            "src_only_guard_parry": sum(1 for r in event_rows if r["source_only"] and r["category"] == "guard_parry"),
            "src_only_p1_core": sum(1 for r in event_rows if r["source_only"] and r["p1_core"]),
        },
        "clips": {
            "current_packaged_reaction_candidates": sum(1 for r in cand_rows if r["current_packaged"] == "True"),
            "total_reaction_candidates": len(cand_rows),
        },
    }
    with open(OUT / "summary.json", "w", encoding="utf-8") as f:
        json.dump(summary, f, ensure_ascii=False, indent=1)
    print(json.dumps(summary, ensure_ascii=False, indent=1))


if __name__ == "__main__":
    main()
