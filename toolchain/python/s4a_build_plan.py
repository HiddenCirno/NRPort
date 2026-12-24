#!/usr/bin/env python3
"""S4-A.2: build the NR TAE patch plan for attacks 3000-3039 from source TAE.

Plan content per animation:
  - remove existing types 0/16/224 (idempotent rebuild on Gate14 base)
  - turn_speeds: source 224 segments with rate preserved; gaps filled with 0
  - jump_tables: JT7 heading hold over all non-positive-turn intervals;
                 JT23/JT86/JT78/JT79 AI windows at release point, end=100
  - blends: source Blend(16) start/end
SpEffect/760/703/705 are deliberately not written in this first pass.

Outputs:
  work/tmp/s4a/s4a_plan.json
  work/tmp/s4a/s4a_plan_summary.csv
"""
import collections
import csv
import json
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
TAE_JSON = ROOT / "work/analysis/tae/tae_actions.json"
ACTIONS = ROOT / "work/analysis/actions.csv"
OUT = ROOT / "work/tmp/s4a"

ATTACK_IDS = list(range(3000, 3039))
# Content that should finish before NR AI windows open (attacks, bullets, FX,
# movement/rotation control). Persistent SpEffect tails that go past the clip
# are not treated as visual content.
CONTENT_TYPES = {1, 2, 96, 112, 118, 760, 703, 705, 119, 120, 95, 100, 101, 108, 109, 110, 114, 115, 116, 117, 121, 122, 123}


def fnum(x, default=0.0):
    try:
        return float(x)
    except Exception:
        return default


def build_plan():
    tae = {r["id"]: r for r in json.load(open(TAE_JSON, encoding="utf-8"))}
    acts = {int(r["anim_id"]): r for r in csv.DictReader(open(ACTIONS, encoding="utf-8"))}
    attacks = []
    summary = []
    for aid in ATTACK_IDS:
        rec = tae.get(aid)
        if not rec:
            continue
        evs = rec["events"]
        dur = fnum(acts.get(aid, {}).get("duration_s", 0.0))
        # --- 224 timeline: preserve all source segments; fill gaps with 0 ---
        raw224 = sorted(
            (float(e["start"]), float(e["end"]), fnum(e["params"].get("TurnSpeed", 0.0)))
            for e in evs if e["type"] == 224
        )
        segs = []
        cur = 0.0
        for s, e, rate in raw224:
            if e <= s:
                continue
            if s > cur + 1e-4:
                segs.append((round(cur, 4), round(s, 4), 0.0))
            # clamp overlap start if any
            ss = max(s, cur) if s < cur else s
            if e > ss + 1e-4:
                segs.append((round(ss, 4), round(e, 4), rate))
                cur = max(cur, e)
        if cur < dur - 1e-4:
            segs.append((round(cur, 4), round(dur, 4), 0.0))
        # merge adjacent equal-rate segments
        merged = []
        for s, e, r in segs:
            if merged and abs(merged[-1][1] - s) < 1e-3 and abs(merged[-1][2] - r) < 1e-6:
                merged[-1] = (merged[-1][0], e, r)
            else:
                merged.append((s, e, r))
        turn_speeds = [{"start": round(s, 4), "end": round(e, 4), "rate": r} for s, e, r in merged]
        # JT7 hold ranges = rate 0 portions
        holds = [(s, e) for s, e, r in merged if r <= 0.0]
        # If there is no rate>0 segment at all, whole clip is hold
        if not any(r > 0.0 for _, _, r in merged) and dur > 0:
            # avoid duplicate if merged already covers [0,dur]
            holds = [(0.0, dur)]
        # --- AI window start: at max(core content end, clip - 0.3s floor) but <= clip-0.3 when possible ---
        core_ends = [float(e["end"]) for e in evs if e["type"] in CONTENT_TYPES]
        core_end = max(core_ends) if core_ends else 0.0
        clip_tail_guard = max(0.0, dur - 0.3) if dur > 0 else 0.0
        # release point: content end, but keep it at least 0.3s before clip end
        ai_start = min(core_end, clip_tail_guard) if dur > 0 else core_end
        ai_start = max(0.0, round(ai_start, 3))
        jump_tables = []
        # heading hold JT7
        for s, e in holds:
            jump_tables.append({"jt": 7, "start": round(s, 4), "end": round(e, 4)})
        # AI windows JT23/JT86/JT78/JT79 (end=100 open to clip/state end)
        for jt in (23, 86, 78, 79):
            jump_tables.append({"jt": jt, "start": ai_start, "end": 100.0})
        # --- Blend(16) ---
        blends = [{"start": round(float(e["start"]), 4), "end": round(float(e["end"]), 4)}
                  for e in sorted([x for x in evs if x["type"] == 16], key=lambda x: x["start"])]
        attacks.append({
            "id": aid,
            "clip_duration": dur,
            "remove_types": [0, 16, 224],
            "turn_speeds": turn_speeds,
            "jump_tables": jump_tables,
            "blends": blends,
            "core_content_end": round(core_end, 4),
            "ai_window_start": ai_start,
        })
        summary.append({
            "anim_id": aid, "clip_duration": dur, "core_content_end": round(core_end, 4),
            "ai_window_start": ai_start,
            "turn_segments": len(turn_speeds),
            "turn_positive_windows": sum(1 for t in turn_speeds if t["rate"] > 0),
            "jt7_holds": len(holds),
            "jt_ai_windows": 4,
            "blend_events": len(blends),
            "source_224_segments": len(raw224),
        })
    OUT.mkdir(parents=True, exist_ok=True)
    with open(OUT / "s4a_plan.json", "w", encoding="utf-8") as f:
        json.dump({"attacks": attacks}, f, indent=1)
    with open(OUT / "s4a_plan_summary.csv", "w", encoding="utf-8", newline="") as f:
        w = csv.DictWriter(f, fieldnames=list(summary[0].keys()))
        w.writeheader(); w.writerows(summary)
    print(f"wrote {len(attacks)} attack plans to {OUT/'s4a_plan.json'}")
    print("turn speeds", sum(len(a["turn_speeds"]) for a in attacks),
          "jump tables", sum(len(a["jump_tables"]) for a in attacks),
          "blends", sum(len(a["blends"]) for a in attacks))
    for r in summary[:6] + summary[-3:]:
        print(r)


if __name__ == "__main__":
    build_plan()
