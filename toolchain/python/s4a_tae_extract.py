#!/usr/bin/env python3
"""S4-A: extract source TAE params for attacks 3000-3038 and propose NR mapping.

Reads:
  work/analysis/tae/tae_actions.json
  work/analysis/actions.csv
  work/tmp/gate14/assets/c6390.tae (current Gate14 TAE, read-only via TaeBuild audit)
Writes to work/tmp/s4a/:
  source_events_3000_3038.csv
  turn_windows.csv
  jump_tables.csv
  speffects.csv
  speffect_catalog.csv
  movement_rotation.csv
  attack_timeline.csv
  current_attack_match.csv
  nr_event_mapping.csv
"""
import collections
import csv
import json
import re
import subprocess
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
OUT = ROOT / "work/tmp/s4a"
TAEBUILD = ROOT / "scripts/TaeBuild/bin/Release/net10.0/TaeBuild.exe"
GATE14_TAE = ROOT / "work/tmp/gate14/assets/c6390.tae"
SRC_TAE_JSON = ROOT / "work/analysis/tae/tae_actions.json"
SRC_ACTIONS = ROOT / "work/analysis/actions.csv"

ATTACK_IDS = list(range(3000, 3039))


def fnum(x, default=0.0):
    try:
        return float(x)
    except Exception:
        return default


def merge_intervals(intervals):
    """Merge overlapping/adjacent intervals (start,end[,value]) keeping max value on overlap."""
    if not intervals:
        return []
    intervals = sorted(intervals)
    out = [list(intervals[0])]
    for s, e, v in intervals[1:]:
        ps, pe, pv = out[-1]
        if s <= pe + 1e-6:
            out[-1][1] = max(pe, e)
            out[-1][2] = max(pv, v)
        else:
            out.append([s, e, v])
    return out


def complement(positive, total):
    """Complement of positive intervals within [0,total]."""
    out = []
    cur = 0.0
    for s, e in positive:
        s = max(0.0, min(total, s))
        e = max(0.0, min(total, e))
        if e <= s:
            continue
        if s > cur + 1e-4:
            out.append((cur, s))
        cur = max(cur, e)
    if cur < total - 1e-4:
        out.append((cur, total))
    return out


def parse_current_audit(aid):
    """Parse current TAE attack/sound events for one animation via TaeBuild audit."""
    try:
        r = subprocess.run(
            [str(TAEBUILD), "audit", str(GATE14_TAE), str(aid), "all"],
            capture_output=True, text=True, encoding="utf-8", errors="replace", timeout=10
        )
    except Exception as e:
        return {"error": repr(e)}
    out = r.stdout
    ab = []
    sounds = []
    for line in out.splitlines():
        m = re.search(r"EV#\d+\s+t=1\s+([\d.]+)-([\d.]+).*?judge=(\d+)", line)
        if m:
            ab.append((round(float(m.group(1)), 4), round(float(m.group(2)), 4), int(m.group(3))))
        m = re.search(r"EV#\d+\s+t=129\s+([\d.]+)-([\d.]+)", line)
        if m:
            sounds.append((round(float(m.group(1)), 4), round(float(m.group(2)), 4)))
    return {"attack_behaviors": sorted(ab), "sounds": len(sounds), "stdout": out}


def main():
    OUT.mkdir(parents=True, exist_ok=True)
    tae = {r["id"]: r for r in json.load(open(SRC_TAE_JSON, encoding="utf-8"))}
    acts = {int(r["anim_id"]): r for r in csv.DictReader(open(SRC_ACTIONS, encoding="utf-8"))}

    flat_events = []
    turn_rows = []
    jump_rows = []
    sp_rows = []
    move_rows = []
    timeline_rows = []
    match_rows = []
    sp_catalog = collections.defaultdict(list)

    for aid in ATTACK_IDS:
        rec = tae.get(aid)
        if not rec:
            continue
        evs = rec["events"]
        dur = fnum(acts.get(aid, {}).get("duration_s", 0.0))
        for i, e in enumerate(evs):
            flat_events.append({
                "anim_id": aid, "event_index": i, "type": e["type"],
                "type_name": e.get("type_name") or "",
                "start": round(e["start"], 5), "end": round(e["end"], 5),
                "params_json": json.dumps(e.get("params") or {}, ensure_ascii=False, sort_keys=True),
            })

        # --- turn speed 224 ---
        turns = []
        for e in evs:
            if e["type"] == 224:
                rate = fnum(e["params"].get("TurnSpeed", 0.0))
                turns.append((float(e["start"]), float(e["end"]), rate, e["params"].get("IsLockOnCheck")))
        turns.sort(key=lambda x: x[0])
        pos_segments = [(s, e, r) for s, e, r, _ in turns if r > 0]
        pos_merged = merge_intervals([(s, e, r) for s, e, r in pos_segments])
        # split merged intervals by rate when different left/right (merge_intervals keeps max)
        # To preserve per-rate windows, merge only same-rate overlaps.
        per_rate = []
        by_rate = collections.defaultdict(list)
        for s, e, r in pos_segments:
            by_rate[r].append((s, e))
        for r, ivs in sorted(by_rate.items()):
            for s, e, _ in merge_intervals([(a, b, 0) for a, b in ivs]):
                per_rate.append((s, e, r))
        per_rate.sort()
        # complement of union of positive windows
        union_pos = []
        for s, e, _ in per_rate:
            if union_pos and s <= union_pos[-1][1] + 1e-5:
                union_pos[-1] = (union_pos[-1][0], max(union_pos[-1][1], e))
            else:
                union_pos.append((s, e))
        hold = complement(union_pos, dur) if dur > 0 else []
        # note any source event beyond clip duration (keep raw)
        overflow = [f"{s:.3f}-{e:.3f}:rate={r:g}" for s, e, r, _ in turns if e > dur + 1e-4]
        turn_rows.append({
            "anim_id": aid, "clip_duration_s": dur,
            "src_224_raw": ";".join(f"{t:.3f}-{e:.3f}:{r:g}" for t, e, r, _ in turns),
            "turn_windows_pos_rate": ";".join(f"{s:.3f}-{min(e,dur):.3f}:{r:g}" for s, e, r in per_rate),
            "hold_windows_224_0_jt7": ";".join(f"{s:.3f}-{e:.3f}" for s, e in hold),
            "proposed_nr_224_rows": ";".join(f"{s:.3f}-{min(e,dur):.3f}:rate={r:g}" for s, e, r in per_rate),
            "proposed_nr_jt7_rows": ";".join(f"{s:.3f}-{e:.3f}" for s, e in hold),
            "notes": ("source 224 ends beyond clip duration: " + ",".join(overflow)) if overflow else "",
        })

        # --- jump tables ---
        for e in sorted([x for x in evs if x["type"] == 0], key=lambda x: (int(x["params"].get("JumpTableID", 0)), x["start"])):
            p = e["params"]
            jump_rows.append({
                "anim_id": aid, "jump_id": p.get("JumpTableID", ""), "start": round(e["start"], 4),
                "end": round(e["end"], 4), "argA": p.get("ArgA", ""), "argB": p.get("ArgB", ""),
                "argC": p.get("ArgC", ""), "argD": p.get("ArgD", ""), "state_info": p.get("StateInfo", ""),
            })

        # --- SpEffect ---
        for e in sorted([x for x in evs if x["type"] in (66, 67, 401)], key=lambda x: x["start"]):
            sp = e["params"].get("SpEffectID", "")
            sp_rows.append({
                "anim_id": aid, "type": e["type"], "type_name": e.get("type_name") or "",
                "sp_effect_id": sp, "start": round(e["start"], 4), "end": round(e["end"], 4),
            })
            sp_catalog[str(sp)].append(aid)

        # --- movement / rotation / misc control ---
        for e in sorted([x for x in evs if x["type"] in (760, 703, 705, 225, 231, 233, 601, 603, 708, 590, 704, 706, 707)], key=lambda x: x["start"]):
            move_rows.append({
                "anim_id": aid, "type": e["type"], "type_name": e.get("type_name") or "",
                "start": round(e["start"], 4), "end": round(e["end"], 4),
                "params_json": json.dumps(e.get("params") or {}, ensure_ascii=False, sort_keys=True),
            })

        # --- timeline / content markers ---
        def max_end(types):
            xs = [float(x["end"]) for x in evs if x["type"] in types]
            return round(max(xs), 4) if xs else 0.0

        ab = sorted([(round(float(e["start"]), 4), round(float(e["end"]), 4), int(e["params"].get("BehaviorJudgeID", 0)))
                     for e in evs if e["type"] == 1])
        bullets = [e for e in evs if e["type"] == 2]
        jumps = collections.defaultdict(list)
        for e in evs:
            if e["type"] == 0:
                jumps[e["params"].get("JumpTableID")].append((round(float(e["start"]), 3), round(float(e["end"]), 3)))
        sp_types = (66, 67, 401)
        hit_types = (1, 2)
        gameplay_types = (1, 2, 66, 67, 401, 703, 705, 760)
        visual_types = (96, 112, 118, 119, 120, 95, 100, 101, 108, 109, 110, 114, 115, 116, 117, 121, 122, 123)
        sound_types = (128, 129, 131, 132)
        all_content_types = gameplay_types + visual_types + sound_types
        timeline_rows.append({
            "anim_id": aid, "clip_duration_s": dur,
            "source_events": len(evs),
            "attack_count": len(ab), "attack_events": ";".join(f"{s:.3f}-{e:.3f}:j{j}" for s, e, j in ab),
            "bullet_count": len(bullets), "bullet_judges": ";".join(str(e["params"].get("BehaviorJudgeID", "")) for e in bullets),
            "sp_count": sum(1 for e in evs if e["type"] in sp_types),
            "last_hit_end": max_end(hit_types),
            "last_sp_end": max_end(sp_types),
            "last_gameplay_end": max_end(gameplay_types),
            "last_visual_end": max_end(visual_types),
            "last_sound_end": max_end(sound_types),
            "last_content_all_end": max_end(all_content_types),
            "jump_ids": ";".join(sorted(jumps, key=lambda x: int(x) if str(x).isdigit() else 0)),
            "jump_23_86_78_79": ";".join(
                f"{jid}:" + ",".join(f"{s:.3f}-{e:.3f}" for s, e in jumps.get(jid, []))
                for jid in ("23", "86", "79", "78")
            ),
            "turn_windows": ";".join(f"{s:.3f}-{e:.3f}:{r:g}" for s, e, r in per_rate),
            "notes": "",
        })

        # --- compare current Gate14 AttackBehavior with source ---
        cur = parse_current_audit(aid)
        cur_ab = cur.get("attack_behaviors", [])
        src_judges = sorted(j for _, _, j in ab)
        cur_judges = sorted(j for _, _, j in cur_ab)
        src_times = [(round(s, 3), round(e, 3)) for s, e, _ in ab]
        cur_times = [(round(s, 3), round(e, 3)) for s, e, _ in cur_ab]
        sound_src = sum(1 for e in evs if e["type"] in (128, 129, 131, 132))
        sound_cur = cur.get("sounds", 0)
        notes = []
        if len(src_times) == len(cur_times) and any(a != b for a, b in zip(src_times, cur_times)):
            notes.append("AB times differ")
        if sound_src != sound_cur:
            notes.append(f"sound count difference source={sound_src} current={sound_cur} (type129 PlaySound_ByStateInfo likely not migrated)")
        match_rows.append({
            "anim_id": aid,
            "source_ab_count": len(ab), "current_ab_count": len(cur_ab),
            "source_ab": ";".join(f"{s:.3f}-{e:.3f}:j{j}" for s, e, j in ab),
            "current_ab": ";".join(f"{s:.3f}-{e:.3f}:j{j}" for s, e, j in cur_ab),
            "judges_match": src_judges == cur_judges,
            "times_match": src_times == cur_times,
            "current_sound_129_count": sound_cur,
            "source_sound_count": sound_src,
            "notes": "; ".join(notes),
        })

    def write_csv(name, rows):
        if not rows:
            return
        with open(OUT / name, "w", encoding="utf-8", newline="") as f:
            w = csv.DictWriter(f, fieldnames=list(rows[0].keys()))
            w.writeheader(); w.writerows(rows)

    write_csv("source_events_3000_3038.csv", flat_events)
    write_csv("turn_windows.csv", turn_rows)
    write_csv("jump_tables.csv", jump_rows)
    write_csv("speffects.csv", sp_rows)
    write_csv("movement_rotation.csv", move_rows)
    write_csv("attack_timeline.csv", timeline_rows)
    write_csv("current_attack_match.csv", match_rows)

    sp_cat_rows = []
    for sid, aids in sorted(sp_catalog.items(), key=lambda kv: (len(kv[1]), kv[0]), reverse=True):
        sp_cat_rows.append({
            "sp_effect_id": sid, "event_count": len(aids),
            "anim_count": len(set(aids)),
            "anims": ";".join(str(a) for a in sorted(set(aids))),
        })
    write_csv("speffect_catalog.csv", sp_cat_rows)

    # --- NR event mapping summary for 3000-3038 ---
    type_counts = collections.Counter()
    type_anims = collections.defaultdict(set)
    for aid in ATTACK_IDS:
        rec = tae.get(aid)
        if not rec:
            continue
        for e in rec["events"]:
            type_counts[e["type"]] += 1
            type_anims[e["type"]].add(aid)

    def name(t):
        for aid in ATTACK_IDS:
            for e in tae.get(aid, {}).get("events", []):
                if e["type"] == t:
                    return e.get("type_name") or "?"
        return "?"

    mapping_defs = {
        1: ("NR type 1 AttackBehavior (16-byte)", "keep / verify timings+judges against current_attack_match.csv", "migrated_verify"),
        16: ("NR type 16 Blend (event length = blend time)", "add per source start/end duration", "add"),
        224: ("NR type 224 SetTurnSpeed + NR JT7 heading hold", "apply S4 recipe: 224=0+JT7 in hold windows; 224=source rate inside positive windows; validate rate unit", "transform_review"),
        0: ("NR JumpTable / AI windows", "do not copy raw; map source JT IDs/times to NR JT23/86/78/79 & other JT per Skill; placement at full source move end", "remap_review"),
        67: ("NR type 67 AddSpEffect", "map source SpEffect IDs to new NR SpEffectParam rows (gameplay effects)", "map_speffect"),
        66: ("NR type 67 AddSpEffect (from multiplayer variant)", "map source SpEffect IDs to new NR rows or drop if multiplayer-only", "map_speffect_review"),
        401: ("NR type 67 AddSpEffect (source variant)", "map or drop after inspecting effect id 300200", "map_speffect_review"),
        2: ("NR type 2 BulletBehavior", "deferred (projectiles out of scope)", "deferred_projectile"),
        96: ("NR FFX event", "deferred", "deferred_fx"),
        112: ("NR FFX event", "deferred", "deferred_fx"),
        118: ("NR FFX event", "deferred", "deferred_fx"),
        128: ("NR type 129 sound", "already migrated Gate11 subset (verify counts)", "migrated_verify"),
        129: ("NR type 129 sound", "source PlaySound_ByStateInfo not copied by Gate11; inspect if needed", "review_sound"),
        131: ("NR type 129 sound", "already migrated Gate11 subset (verify counts)", "migrated_verify"),
        760: ("NR TAE movement/root-motion (semantic differs)", "inspect fields; cannot directly use NR 760 root-motion-to-target; decide mapping", "needs_semantic_mapping"),
        703: ("NR TAE facing/rotation control", "inspect/ map to NR heading/turn or pre-attack heading", "needs_semantic_mapping"),
        705: ("NR TAE facing-angle correction", "inspect/map or drop if cosmetic", "needs_semantic_mapping"),
        700: ("NR skeleton twist event", "review; likely skeleton-specific; may drop if skeleton twist disabled", "review"),
        960: ("unknown engine event", "review; do not copy until semantics known", "review"),
        144: ("NR camera rumble", "deferred/cosmetic", "deferred_cosmetic"),
        147: ("NR camera rumble", "deferred/cosmetic", "deferred_cosmetic"),
        790: ("NR weapon trail", "deferred/cosmetic", "deferred_cosmetic"),
        603: ("debug anim speed", "skip/ignore", "ignore_debug"),
        800: ("debug movement multiplier", "skip/ignore", "ignore_debug"),
    }
    mapping_rows = []
    for t in sorted(type_counts):
        nr_target, action, status = mapping_defs.get(t, ("?", "needs_review (no decision yet)", "unmapped_review"))
        mapping_rows.append({
            "source_type": t, "source_name": name(t),
            "event_count_3000_3038": type_counts[t],
            "anim_count": len(type_anims[t]),
            "nr_target_or_strategy": nr_target,
            "recommended_action": action,
            "status": status,
        })
    write_csv("nr_event_mapping.csv", mapping_rows)
    print(f"wrote S4-A extraction to {OUT}")
    print("source events", len(flat_events), "anim ids", len(timeline_rows))
    print("turn rows", len(turn_rows), "jump rows", len(jump_rows), "sp rows", len(sp_rows),
          "move rows", len(move_rows), "mapping types", len(mapping_rows))
    # quick summary
    print("source types in 3000-3038:", sorted(type_counts.items()))


if __name__ == "__main__":
    main()
