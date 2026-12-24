"""Build the Isshin S1 action catalogue from TAE dump, HKX metadata and behavior graph dump.

Inputs (all under bosses/isshin/work/analysis):
  tae/tae_actions.json
  hkx/hkx_meta.csv
  behavior/c9997/clips.tsv

Outputs:
  actions.csv, actions.json, actions_summary.txt
"""
from __future__ import annotations

import csv
import json
import re
from collections import Counter, defaultdict
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
ANALYSIS = ROOT / "work" / "analysis"
TAE_JSON = ANALYSIS / "tae" / "tae_actions.json"
HKX_CSV = ANALYSIS / "hkx" / "hkx_meta.csv"
CLIPS_TSV = ANALYSIS / "behavior" / "c9997" / "clips.tsv"
OUT_DIR = ANALYSIS

COMMON_JT = {"122", "23", "73", "78", "79", "86"}


def load_tae():
    return {r["id"]: r for r in json.loads(TAE_JSON.read_text(encoding="utf-8"))}


def load_hkx():
    out = {}
    for row in csv.DictReader(HKX_CSV.open(encoding="utf-8")):
        m = re.match(r"a(000|100)_(\d+)\.hkx$", row["file"])
        if not m:
            continue
        base = int(m.group(2))
        aid = base + (100_000_000 if m.group(1) == "100" else 0)
        out[aid] = row
    return out


def load_behavior():
    anim_to_sel = {}
    selector_info = {}
    for row in csv.DictReader(CLIPS_TSV.open(encoding="utf-8"), delimiter="\t"):
        states = re.findall(r"StateInfo\(([^)]+)\)\[state", row["parent_chain"])
        full_states = re.findall(r"StateInfo\(([^)]+)\)(?:\[state \d+\])?", row["parent_chain"])
        info = {
            "selector": row["selector_name"],
            "selector_anim_id": row["selector_anim_id"],
            "offset_type": row["offset_type"],
            "clip_name": row["clip_name"],
            "anim_name": row["anim_name"],
            "state": states[0] if states else "",
            "state_path": " <- ".join(states),
            "parent_chain": row["parent_chain"],
        }
        anim_to_sel[row["anim_name"]] = info
        selector_info.setdefault(row["selector_name"], info)
    return anim_to_sel, selector_info


def resolve_meta(aid, tae, hkx, seen=None):
    """Resolve HKX metadata through ImportHKXSourceAnimID / ImportOtherAnim chains."""
    if seen is None:
        seen = set()
    if aid in seen:
        return None, []
    seen.add(aid)
    r = tae.get(aid)
    if r is not None and r.get("imports_hkx") and int(r.get("import_from", -1)) != -1:
        src = int(r["import_from"])
        if src in tae:
            meta, chain = resolve_meta(src, tae, hkx, seen)
            if meta is not None:
                return meta, [aid] + chain
    if aid in hkx:
        return hkx[aid], [aid]
    return None, [aid]


def anim_name(aid):
    if aid >= 100_000_000:
        return f"a100_{aid - 100_000_000:06d}"
    return f"a000_{aid:06d}"


def fnum(row, key, default=""):
    if not row or key not in row:
        return default
    v = row[key]
    if v in ("", None):
        return default
    return v


def classify(sel):
    name = sel.get("selector", "")
    states = sel.get("state_path", "")
    if not name:
        return "other", ""
    if re.match(r"Attack\d+", name):
        return "attack", name
    if name.startswith("ThrowAtk"):
        return "throw", name
    if name.startswith("ThrowDef"):
        return "throw", name
    if name in ("IdleDefault_CMSG", "IdleBattle_CMSG", "Init_CMSG"):
        return "idle", name
    if any(k in name for k in ("Walk", "Run", "Step520", "TurnDefault", "TurnBattle", "TurnGuard")):
        return "locomotion", name
    if any(k in name for k in ("GuardWalk", "GuardRun", "GuardStart", "GuardIdle", "GuardEnd")):
        return "guard", name
    if any(k in name for k in ("GuardDamage", "JustGuard", "GuardBreak")):
        return "damage_reaction", name
    if "Death" in states or "Death" in name:
        return "death", name
    if "Fall" in states or "Land" in states or "Fall" in name or "Land" in name:
        return "fall_land", name
    if any(k in name for k in ("AttackJustGuardBound", "AttackGuardBound", "LipSync", "AddBlend", "SABlend", "PartBlend", "NoAdd")):
        return "additive", name
    if any(k in name for k in ("Damage", "TrunkCollapse", "FireReaction", "AttackBound", "AttackNoBound")):
        return "damage_reaction", name
    if "Event" in states or "Assassination" in name or "Event" in name:
        return "event", name
    return "other", name


def summarize_events(events):
    attacks, bullets, jt, sp, sounds, ffx = [], [], set(), set(), set(), set()
    attack_indices = []
    bullet_indices = []
    for e in events:
        t = e.get("type_name") or ""
        p = e.get("params") or {}
        if t == "InvokeAttackBehavior":
            attacks.append(f"{p.get('BehaviorJudgeID')}/{p.get('AttackType')}/{p.get('Unk04')}")
            attack_indices.append(
                {
                    "time": e.get("start"),
                    "judge": p.get("BehaviorJudgeID"),
                    "attack_type": p.get("AttackType"),
                    "unk04": p.get("Unk04"),
                }
            )
        elif t == "InvokeBulletBehavior":
            bullets.append(f"{p.get('BehaviorJudgeID')}/{p.get('AttachmentType')}/{p.get('Offset')}")
            bullet_indices.append(
                {
                    "time": e.get("start"),
                    "judge": p.get("BehaviorJudgeID"),
                    "attachment_type": p.get("AttachmentType"),
                    "offset": p.get("Offset"),
                }
            )
        elif t == "JumpTable":
            jt.add(str(p.get("JumpTableID")))
        elif t in ("AddSpEffect", "AddSpEffect_Multiplayer"):
            sp.add(str(p.get("SpEffectID")))
        elif t and t.startswith("PlaySound"):
            if p.get("SoundID") is not None:
                sounds.add(str(p.get("SoundID")))
        elif t and "FFX" in t:
            if p.get("FFXID") not in (None, "0"):
                ffx.add(str(p.get("FFXID")))
        elif t == "SpawnFFX_Blade":
            if p.get("FFXID") is not None:
                ffx.add(str(p.get("FFXID")))
    return {
        "attacks": attacks,
        "bullets": bullets,
        "attack_events": attack_indices,
        "bullet_events": bullet_indices,
        "jump_tables": sorted(jt, key=lambda x: int(x) if x.isdigit() else 999999),
        "sp_effects": sorted(sp, key=lambda x: int(x) if x.isdigit() else 999999),
        "sounds": sorted(sounds, key=lambda x: int(x) if x.isdigit() else 999999),
        "ffx": sorted(ffx, key=lambda x: int(x) if x.isdigit() else 999999),
    }


def main():
    tae = load_tae()
    hkx = load_hkx()
    beh, _ = load_behavior()

    rows = []
    for aid in sorted(tae):
        r = tae[aid]
        name = anim_name(aid)
        sel = beh.get(name, {})
        meta, chain = resolve_meta(aid, tae, hkx)
        if meta is None:
            meta = {}
        category, subtype = classify(sel)
        ev = summarize_events(r["events"])

        anim_set = "a100" if aid >= 100_000_000 else "a000"
        base_id = aid - 100_000_000 if aid >= 100_000_000 else aid
        root_dist = fnum(meta, "root_end_dist")
        rows.append(
            {
                "anim_id": aid,
                "set": anim_set,
                "base_id": base_id,
                "behavior_selector": sel.get("selector", ""),
                "behavior_state": sel.get("state", ""),
                "behavior_state_path": sel.get("state_path", ""),
                "category": category,
                "subtype": subtype,
                "duration_s": fnum(meta, "duration"),
                "frames": fnum(meta, "frames"),
                "fps": (
                    ""
                    if not fnum(meta, "frame_duration")
                    else round(1.0 / float(meta["frame_duration"]), 3)
                ),
                "root_dx": fnum(meta, "root_end_dx"),
                "root_dy": fnum(meta, "root_end_dy"),
                "root_dz": fnum(meta, "root_end_dz"),
                "root_yaw_deg": fnum(meta, "root_end_yaw_deg"),
                "root_dist": root_dist,
                "root_samples": fnum(meta, "ref_samples"),
                "hkx_file": meta.get("file", ""),
                "hkx_bytes": meta.get("size", ""),
                "tae_imports_hkx": r.get("imports_hkx"),
                "tae_import_from": r.get("import_from"),
                "import_chain": " <- ".join(str(x) for x in chain),
                "tae_mini_header": r.get("mini_header", ""),
                "tae_events": len(r.get("events", [])),
                "attack_judges": ";".join(ev["attacks"]),
                "bullet_judges": ";".join(ev["bullets"]),
                "jump_tables": ";".join(ev["jump_tables"]),
                "jump_tables_extra": ";".join(x for x in ev["jump_tables"] if x not in COMMON_JT),
                "sp_effects": ";".join(ev["sp_effects"]),
                "sounds": ";".join(ev["sounds"]),
                "ffx": ";".join(ev["ffx"]),
                "event_types": ";".join(sorted({(e.get("type_name") or str(e.get("type"))) for e in r["events"]})),
            }
        )

    csv_fields = list(rows[0].keys())
    with (OUT_DIR / "actions.csv").open("w", encoding="utf-8", newline="") as f:
        w = csv.DictWriter(f, fieldnames=csv_fields)
        w.writeheader()
        w.writerows(rows)

    # JSON with event details included, useful for later stages.
    json_rows = []
    for row in rows:
        aid = row["anim_id"]
        r = tae[aid]
        ev = summarize_events(r["events"])
        json_rows.append({**row, "events": r["events"], **{k: v for k, v in ev.items() if k not in ("attacks", "bullets", "jump_tables", "sp_effects", "sounds", "ffx")}})
    (OUT_DIR / "actions.json").write_text(
        json.dumps(json_rows, ensure_ascii=False, indent=1), encoding="utf-8"
    )

    # Summary
    lines = []
    lines.append(f"TAE entries: {len(rows)}")
    cat = Counter(r["category"] for r in rows)
    lines.append("Categories:")
    for k, v in cat.most_common():
        lines.append(f"  {k:18} {v}")
    lines.append("")
    lines.append("By set:")
    for k, v in Counter(r["set"] for r in rows).items():
        lines.append(f"  {k}: {v}")
    lines.append("")
    lines.append("Attack selectors:")
    atk = [r for r in rows if r["category"] == "attack"]
    groups = defaultdict(list)
    for r in atk:
        groups[r["behavior_selector"]].append(r)
    lines.append(f"  selectors: {len(groups)}; entries: {len(atk)}")
    both = sum(1 for g in groups.values() if {r["set"] for r in g} == {"a000", "a100"})
    only_a000 = sum(1 for g in groups.values() if {r["set"] for r in g} == {"a000"})
    only_a100 = sum(1 for g in groups.values() if {r["set"] for r in g} == {"a100"})
    lines.append(f"  both a000+a100: {both}; only a000: {only_a000}; only a100: {only_a100}")
    lines.append("")
    lines.append("Non-attack selectors:")
    non = [r for r in rows if r["category"] != "attack"]
    for r in non:
        extra = ""
        if r["attack_judges"]:
            extra += f" atk={r['attack_judges']}"
        if r["bullet_judges"]:
            extra += f" bul={r['bullet_judges']}"
        lines.append(
            f"  {r['anim_id']:>10} {r['set']:4} {r['category']:16} {r['behavior_selector']:36} "
            f"dur={r['duration_s']} root=({r['root_dx']},{r['root_dz']}) yaw={r['root_yaw_deg']}{extra}"
        )
    (OUT_DIR / "actions_summary.txt").write_text("\n".join(lines) + "\n", encoding="utf-8")
    print("\n".join(lines[:40]))
    print(f"Wrote {OUT_DIR / 'actions.csv'} ({len(rows)} rows), actions.json, actions_summary.txt")


if __name__ == "__main__":
    main()
