#!/usr/bin/env python3
"""Offline S4-B AI-layer audit for Isshin c5400.

Inputs (read-only extracts already produced):
  work/tmp/s4b_ai/decompiled/*.lua      Sekiro 540xxx battle/logic scripts
  work/analysis/tae/tae_actions.json    source TAE events/SpEffects
  work/analysis/actions.csv             source action table
  work/tmp/s4b_ai/gateS4A3_tae_info.txt TaeBuild info of current candidate TAE
  work/tmp/gateS4A3/assets/             current packaged a000_*.hkx set

Outputs: work/tmp/s4b_ai/ai_*.csv and summary.json.
No package/asset is modified.
"""
import collections
import csv
import json
import re
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
BASE = ROOT / "work/tmp/s4b_ai"
DEC = BASE / "decompiled"
OUT = BASE
TAE_ACTIONS = ROOT / "work/analysis/tae/tae_actions.json"
ACTIONS_CSV = ROOT / "work/analysis/actions.csv"
TAE_INFO = BASE / "gateS4A3_tae_info.txt"
ASSETS = ROOT / "work/tmp/gateS4A3/assets"

ATTACK_GOALS = {
    "GOAL_COMMON_AttackTunableSpin",
    "GOAL_COMMON_ComboAttackTunableSpin",
    "GOAL_COMMON_ComboRepeat",
    "GOAL_COMMON_ComboFinal",
    "GOAL_COMMON_EndureAttack",
    "GOAL_COMMON_SpinStep",
}


def split_goal_funcs(text):
    parts = re.split(r"^Goal\.([A-Za-z0-9_]+)\s*=\s*function", text, flags=re.M)
    funcs = {}
    for i in range(1, len(parts), 2):
        funcs[parts[i]] = parts[i + 1]
    return funcs


def extract_subgoal_calls(text):
    calls = []
    for m in re.finditer(r"AddSubGoal\(\s*(GOAL_COMMON_[A-Za-z0-9_]+)\s*,\s*([^,]+),\s*([^,\)]+)([^\)]*)", text):
        goal, priority, anim_arg, rest = m.groups()
        calls.append((goal, priority.strip(), anim_arg.strip(), rest))
    return calls


def extract_anim_ids(text):
    ids = set()
    for goal, priority, anim_arg, rest in extract_subgoal_calls(text):
        if goal in ATTACK_GOALS and anim_arg.isdigit():
            ids.add(int(anim_arg))
    return ids


def main():
    OUT.mkdir(parents=True, exist_ok=True)
    scripts = sorted(DEC.glob("*.lua"))

    # current TAE / assets
    cur_tae = set()
    for line in TAE_INFO.read_text(encoding="utf-8", errors="ignore").splitlines():
        m = re.match(r"ANIM (\d+) ", line)
        if m:
            cur_tae.add(int(m.group(1)))
    cur_assets = set()
    for p in ASSETS.glob("a000_*.hkx"):
        m = re.match(r"a000_(\d+)\.hkx$", p.name)
        if m:
            cur_assets.add(int(m.group(1)))

    # source action map
    actions = list(csv.DictReader(open(ACTIONS_CSV, encoding="utf-8")))
    actions_by = {}
    for r in actions:
        actions_by[(r["set"], int(r["base_id"]))] = r

    # source TAE effects by anim id
    tae_data = json.load(open(TAE_ACTIONS, encoding="utf-8"))
    tae_by_id = {a["id"]: a for a in tae_data}
    sp_usage = collections.defaultdict(list)
    for a in tae_data:
        for ev in a.get("events", []):
            if ev["type"] in (66, 67, 401):
                try:
                    sid = int(ev["params"].get("SpEffectID", "0"))
                except Exception:
                    continue
                sp_usage[sid].append((int(a["id"]), round(float(ev["start"]), 3), round(float(ev["end"]), 3)))

    summary_rows = []
    script_infos = {}
    for p in scripts:
        text = p.read_text(encoding="utf-8", errors="ignore")
        goal = re.search(r'RegisterTableGoal\(([A-Za-z0-9_]+)', text)
        goal = goal.group(1) if goal else ""
        funcs = split_goal_funcs(text)
        act_funcs = [k for k in funcs if re.fullmatch(r"Act\d+", k)]
        kengeki = [k for k in funcs if re.fullmatch(r"Kengeki\d+", k)]
        ids = extract_anim_ids(text)
        missing_tae = sorted(ids - cur_tae)
        missing_assets = sorted(ids - cur_assets)
        observed = sorted(set(int(x) for x in re.findall(r"AddObserveSpecialEffectAttribute\([^,]+,\s*(\d+)\)", text)))
        has_checks = sorted(set(int(x) for x in re.findall(r"HasSpecialEffectId\([^,]+,\s*(\d+)\)", text)))
        cool_anims = sorted(set(int(x) for x in re.findall(r"SetCoolTime\([^,]+,[^,]+,\s*(\d+),", text)))
        calls = extract_subgoal_calls(text)
        goal_counts = collections.Counter(g for g, _, _, _ in calls)
        summary_rows.append({
            "script": p.name,
            "goal_register": goal,
            "lines": len(text.splitlines()),
            "functions": len(funcs),
            "act_functions": len(act_funcs),
            "kengeki_functions": len(kengeki),
            "subgoal_calls": len(calls),
            "anim_ids": ";".join(str(x) for x in sorted(ids)),
            "anim_count": len(ids),
            "missing_tae_ids": ";".join(str(x) for x in missing_tae),
            "missing_asset_ids": ";".join(str(x) for x in missing_assets),
            "observed_speffect_ids": ";".join(str(x) for x in observed),
            "has_speffect_ids": ";".join(str(x) for x in has_checks),
            "cooltime_anim_ids": ";".join(str(x) for x in cool_anims),
            "goal_common_counts": ";".join(f"{k}:{v}" for k, v in sorted(goal_counts.items())),
        })
        script_infos[p.name] = {
            "text": text, "funcs": funcs, "ids": ids,
            "missing_tae": missing_tae, "missing_assets": missing_assets,
        }
    with open(OUT / "ai_script_summary.csv", "w", encoding="utf-8", newline="") as f:
        w = csv.DictWriter(f, fieldnames=list(summary_rows[0].keys()))
        w.writeheader()
        w.writerows(summary_rows)

    # P1 script 540000 (both map copies identical)
    p1_name = "m11_01_00_00_540000_battle.lua"
    p1 = script_infos[p1_name]
    text = p1["text"]
    funcs = p1["funcs"]

    # act table
    act_rows = []
    anim_to_acts = collections.defaultdict(list)
    for name in sorted([k for k in funcs if re.fullmatch(r"Act\d+", k)], key=lambda x: int(x[3:])):
        body = funcs[name]
        ids = sorted(extract_anim_ids(body))
        for aid in ids:
            anim_to_acts[aid].append(name)
        calls = extract_subgoal_calls(body)
        goals = sorted(set(g for g, _, _, _ in calls))
        conds = []
        for line in body.splitlines():
            s = line.strip()
            if any(k in s for k in ("HasSpecialEffectId", "GetHpRate", "GetSpRate",
                                    "GetNinsatsu", "GetDist", "GetNumber", "GetTimer",
                                    "GetRandam", "IsInsideTarget", "SpaceCheck")):
                conds.append(s)
        act_rows.append({
            "act": name,
            "anim_ids": ";".join(str(x) for x in ids),
            "missing_current_ids": ";".join(str(x) for x in sorted(set(ids) - cur_tae)),
            "goal_common_types": ";".join(goals),
            "condition_lines": " | ".join(conds[:12]),
        })
    with open(OUT / "ai_540000_act_table.csv", "w", encoding="utf-8", newline="") as f:
        w = csv.DictWriter(f, fieldnames=list(act_rows[0].keys()))
        w.writeheader()
        w.writerows(act_rows)

    # kengeki functions anim usage
    kengeki_anims = collections.defaultdict(list)
    for name, body in funcs.items():
        if re.fullmatch(r"Kengeki\d+", name):
            for aid in extract_anim_ids(body):
                kengeki_anims[aid].append(name)

    # move coverage table for P1 540000
    p1_ids = set(p1["ids"])
    # add SpinStep 5200/5201 etc already captured in ids
    move_rows = []
    for aid in sorted(p1_ids):
        ar = actions_by.get(("a000", aid))
        missing_tae = aid not in cur_tae
        missing_asset = aid not in cur_assets
        move_rows.append({
            "anim_id": aid,
            "used_in_acts": ";".join(anim_to_acts.get(aid, [])),
            "used_in_kengeki": ";".join(sorted(kengeki_anims.get(aid, []))),
            "in_current_tae": not missing_tae,
            "in_current_assets": not missing_asset,
            "source_action_exists": ar is not None,
            "source_behavior_state": ar["behavior_state"] if ar else "",
            "source_category": ar["category"] if ar else "",
            "source_duration_s": ar["duration_s"] if ar else "",
            "source_attack_judges": ar["attack_judges"] if ar else "",
            "source_bullet_judges": ar["bullet_judges"] if ar else "",
            "source_sp_effects": ar["sp_effects"] if ar else "",
            "source_ffx": ar["ffx"] if ar else "",
            "source_event_types": ar["event_types"] if ar else "",
            "status": ("present" if (not missing_tae and not missing_asset) else
                       "missing_clip_and_tae" if (missing_tae and missing_asset) else
                       "missing_tae" if missing_tae else "missing_asset"),
        })
    with open(OUT / "ai_540000_move_coverage.csv", "w", encoding="utf-8", newline="") as f:
        w = csv.DictWriter(f, fieldnames=list(move_rows[0].keys()))
        w.writeheader()
        w.writerows(move_rows)

    # SpEffect signal table
    observed = sorted(set(int(x) for x in re.findall(r"AddObserveSpecialEffectAttribute\([^,]+,\s*(\d+)\)", text)))
    has_checks = sorted(set(int(x) for x in re.findall(r"HasSpecialEffectId\([^,]+,\s*(\d+)\)", text)))
    sp_rows = []
    for sid in sorted(set(observed) | set(has_checks)):
        # find Observe target kind and Has target kinds
        obs_targets = sorted(set(re.findall(r"AddObserveSpecialEffectAttribute\(([^,]+),\s*" + str(sid) + r"\)", text)))
        has_targets = sorted(set(re.findall(r"HasSpecialEffectId\(([^,]+),\s*" + str(sid) + r"\)", text)))
        used = sp_usage.get(sid, [])
        sp_rows.append({
            "sp_effect_id": sid,
            "observed_targets": ";".join(obs_targets),
            "has_check_targets": ";".join(has_targets),
            "source_tae_usage_count": len(used),
            "source_tae_animations": ";".join(f"{a}:{s}-{e}" for a, s, e in used[:30]),
            "source_tae_current_p1_anims": ";".join(f"{a}:{s}-{e}" for a, s, e in used if a in p1_ids),
        })
    with open(OUT / "ai_540000_speffect_usage.csv", "w", encoding="utf-8", newline="") as f:
        w = csv.DictWriter(f, fieldnames=list(sp_rows[0].keys()))
        w.writeheader()
        w.writerows(sp_rows)

    # Interrupt effect -> counter animation table
    interrupt_rows = []
    ibody = funcs.get("Interrupt", "")
    lines = ibody.splitlines()
    for i, line in enumerate(lines):
        m = re.search(r"f37_local0 == (\d+)", line)
        if not m:
            continue
        sid = int(m.group(1))
        window = "\n".join(lines[i:i + 14])
        ids = sorted(extract_anim_ids(window))
        interrupt_rows.append({
            "interrupt_speffect_id": sid,
            "counter_anim_ids": ";".join(str(x) for x in ids),
            "missing_current_ids": ";".join(str(x) for x in sorted(set(ids) - cur_tae)),
            "snippet": " | ".join(x.strip() for x in lines[i:i + 12] if "AddSubGoal" in x or "f37_local0" in x),
        })
    with open(OUT / "ai_540000_interrupts.csv", "w", encoding="utf-8", newline="") as f:
        w = csv.DictWriter(f, fieldnames=list(interrupt_rows[0].keys()))
        w.writeheader()
        w.writerows(interrupt_rows)

    # summary JSON
    missing_p1 = sorted(p1_ids - cur_tae)
    summary = {
        "scripts": len(scripts),
        "p1_script": p1_name,
        "p1_anim_ids": sorted(p1_ids),
        "p1_missing_current_tae_or_assets": missing_p1,
        "p1_missing_count": len(missing_p1),
        "p1_act_functions": len([k for k in funcs if re.fullmatch(r"Act\d+", k)]),
        "p1_kengeki_functions": len([k for k in funcs if re.fullmatch(r"Kengeki\d+", k)]),
        "p1_observed_speffects": observed,
        "p1_has_speffects": has_checks,
        "p1_interrupt_entries": len(interrupt_rows),
        "p1_current_move_count": len(p1_ids) - len(missing_p1),
    }
    with open(OUT / "summary.json", "w", encoding="utf-8") as f:
        json.dump(summary, f, ensure_ascii=False, indent=1)
    print(json.dumps(summary, ensure_ascii=False, indent=1))


if __name__ == "__main__":
    main()
