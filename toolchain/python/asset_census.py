#!/usr/bin/env python3
"""Offline asset census for the Isshin c6390 port.

Compares the Sekiro c5400 source data (actions.csv, TAE dump, behavior graph dump)
against the current Gate14 c6390 build (TAE, anibnd clips, behbnd behavior graph)
and writes CSV tables into work/tmp/census/ plus prints a summary.

Read-only analysis; never touches game files, saves or the live mod folder.
"""
import collections
import csv
import json
import os
import re
import subprocess
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
OUT = ROOT / "work/tmp/census"
TAEBUILD = ROOT / "scripts/TaeBuild/bin/Release/net10.0/TaeBuild.exe"

SRC_ACTIONS = ROOT / "work/analysis/actions.csv"
SRC_TAE_DUMP = ROOT / "work/tmp/c5400_sdt_full_taedump.txt"
SRC_BEH_DUMP = ROOT / "work/tmp/sdt_c5400_dump"
SRC_ANIBND_HKX_DIR = ROOT / "work/extract/source/c5400-anibnd-dcx-wanibnd/Target/INTERROOT_win64/chr/c5400/hkx_compendium"

GATE14_TAE = ROOT / "work/tmp/gate14/assets/c6390.tae"
GATE14_ANIBND = ROOT / "work/tmp/gate14/package/mod/chr/c6390.anibnd.dcx"
CUR_TAE_INFO = OUT / "gate14_tae_info.txt"
CUR_ANIBND_HASH = OUT / "gate14_anibnd_hash.txt"
CUR_BEH_DUMP = OUT / "gate14_beh_dump"

CUR_BEH_HKX = ROOT / "work/tmp/census/gate14_beh/c9997.hkx"

SRC_HKS_DEC = ROOT / "work/analysis/behavior/sdt/c9997.dec.lua"
NR_HKS_SRC = Path(r"<NR_MOD_ROOT>/action/script/c9997.hks")

# Source TAE event type -> label / routing decision.
# Types are Sekiro c5400 TAE types read via TAE.Template.SDT.xml.
def load_type_labels():
    """Read Sekiro event-id -> name map from the SDT TAE template."""
    labels = {}
    tpl = Path(r"<EXTERNAL_TAE_TEMPLATE_SDT>")
    if tpl.exists():
        txt = tpl.read_text(encoding="utf-8", errors="ignore")
        for m in re.finditer(r'<event id="(\d+)" name="([^"]+)"', txt):
            labels.setdefault(int(m.group(1)), m.group(2))
    return labels


TYPE_LABEL = load_type_labels()


def classify_type(t):
    name = TYPE_LABEL.get(t, "").lower()
    if t == 1:
        return "migrated_partial (AttackBehavior; Gate9 copied 3000-3038 subset, 44/137 events)"
    if t in (128, 129, 131, 132):
        return "migrated_subset (sound -> NR 129; Gate11 copied 47 anims subset)"
    if t == 2:
        return "deferred_projectile (InvokeBulletBehavior)"
    if t in (66, 67, 401):
        return "needs_mapping (AddSpEffect; source SpEffect ids -> NR rows)"
    if t == 0:
        return "needs_remap (JumpTable; source jump targets vs NR jump tables)"
    if t == 16:
        return "partial_template (Blend; 4 current template anims only)"
    if t == 224:
        return "partial_template (SetTurnSpeed; 4 current template anims only)"
    if t == 760:
        return "needs_mapping (Sekiro SetMovementMultiplier; not NR root-motion-to-target)"
    if t in (96, 99, 100, 101, 108, 109, 110, 112, 114, 115, 116, 117, 118, 119, 120, 121, 122, 123, 95) or "ffx" in name:
        return "deferred_fx (FFX event)"
    if t in (703, 704, 705, 706, 707):
        return "needs_mapping (rotation/facing control; S4 heading)"
    if t in (601, 602, 607):
        return "needs_mapping (additive/anim state)"
    if t in (603, 800, 604, 192, 196):
        return "debug_or_review (debug event)"
    if t in (700,):
        return "review_twist (EnableTwistModifier)"
    if t in (144, 147, 145, 146):
        return "deferred_cosmetic (camera rumble)"
    if t in (138, 137, 139):
        return "deferred_cosmetic (decal)"
    if t in (790, 791, 793, 794, 795, 796, 797, 798, 799):
        return "deferred_cosmetic (weapon trail/cult flags)"
    if t in (225, 226, 230, 231, 233, 234, 236, 237, 238):
        return "needs_review (generic engine flag/setting)"
    return "unmapped_review"


def ensure_current_dumps():
    OUT.mkdir(parents=True, exist_ok=True)
    if not CUR_TAE_INFO.exists():
        with open(CUR_TAE_INFO, "w", encoding="utf-8") as f:
            subprocess.run([str(TAEBUILD), "info", str(GATE14_TAE)], stdout=f, check=True)
    if not CUR_ANIBND_HASH.exists():
        with open(CUR_ANIBND_HASH, "w", encoding="utf-8") as f:
            subprocess.run([str(TAEBUILD), "bndhash", str(GATE14_ANIBND)], stdout=f, check=True)


def parse_source_tae():
    blocks = collections.defaultdict(list)
    cur = None
    for line in open(SRC_TAE_DUMP, encoding="utf-8", errors="replace"):
        m = re.match(r"ANIM (\d+) events=(\d+)", line)
        if m:
            cur = int(m.group(1))
            blocks.setdefault(cur, [])
            continue
        m = re.match(r"\s+type=(\d+) name=(.*?) start=([\d.]+) end=([\d.]+)(.*)", line)
        if m and cur is not None:
            blocks[cur].append({
                "type": int(m.group(1)), "name": m.group(2),
                "start": float(m.group(3)), "end": float(m.group(4)),
                "extra": m.group(5).strip(),
            })
    return blocks


def parse_current_tae():
    anims = {}
    cur = None
    for line in open(CUR_TAE_INFO, encoding="utf-8", errors="replace"):
        m = re.match(r"ANIM (\d+) ", line)
        if m:
            cur = int(m.group(1))
            anims[cur] = {"types": collections.Counter(), "total": 0}
            m2 = re.search(r"events=(\d+)", line)
            if m2:
                anims[cur]["total"] = int(m2.group(1))
            continue
        m = re.match(r"\s+ev type=(\d+) name='(.*?)' count=(\d+)", line)
        if m and cur is not None:
            anims[cur]["types"][int(m.group(1))] += int(m.group(3))
    return anims


def parse_current_anibnd_clips():
    clips = set()
    bs = chr(92)
    for line in open(CUR_ANIBND_HASH, encoding="utf-8", errors="replace"):
        line = line.strip().replace(bs, "/")
        if "hkx_compendium/" not in line:
            continue
        base = line.split("/")[-1]
        if base.startswith("a") and base.endswith(".hkx") and "_" in base:
            clips.add(base[:-4])
    return clips


def read_behavior_list(path):
    out = []
    for line in open(path, encoding="utf-8", errors="replace"):
        parts = line.rstrip("\n").split("\t")
        if len(parts) >= 2:
            out.append(parts[1])
    return set(out)


def anim_base_from_path(p):
    m = re.search(r"(a\d+_\d+)\.hkx", p)
    return m.group(1) if m else p


def parse_graph_clips(path):
    rows = list(csv.DictReader(open(path, encoding="utf-8"), delimiter="\t"))
    sms, states, cmsgs, clips = set(), set(), set(), set()
    for r in rows:
        p = r["parent_chain"]
        for m in re.finditer(r"hkbStateMachine\(([^)]+)\)", p):
            sms.add(m.group(1))
        for m in re.finditer(r"StateInfo\(([^)]+)\)", p):
            states.add(m.group(1))
        for m in re.finditer(r"CustomManualSelectorGenerator\(([^)]+)\)", p):
            cmsgs.add(m.group(1))
        clips.add(r["anim_name"])
    return {
        "rows": len(rows), "state_machines": sms, "states": states,
        "cmsgs": cmsgs, "clip_anims": clips,
    }


def source_graph_maps():
    clips = parse_graph_clips(SRC_BEH_DUMP / "clips.tsv")
    events = read_behavior_list(SRC_BEH_DUMP / "behavior_events.txt")
    variables = read_behavior_list(SRC_BEH_DUMP / "behavior_vars.txt")
    anim_paths = {anim_base_from_path(p) for p in read_behavior_list(SRC_BEH_DUMP / "behavior_anims.txt")}
    return clips, events, variables, anim_paths


def current_hks_text():
    src = SRC_HKS_DEC.read_text(encoding="utf-8", errors="ignore") if SRC_HKS_DEC.exists() else ""
    nr = NR_HKS_SRC.read_text(encoding="utf-8", errors="ignore") if NR_HKS_SRC.exists() else ""
    return src, nr


def hks_has(text, event):
    if not text:
        return False
    if f'"{event}"' in text:
        return True
    handler = (event[2:] if event.startswith("W_") else event) + "_onUpdate"
    return f"function {handler}" in text


def main():
    ensure_current_dumps()
    src_tae = parse_source_tae()
    cur_tae = parse_current_tae()
    cur_clips = parse_current_anibnd_clips()
    src_anibnd = {p.stem for p in SRC_ANIBND_HKX_DIR.glob("*.hkx")}
    actions = list(csv.DictReader(open(SRC_ACTIONS, encoding="utf-8")))
    by_id = {int(r["anim_id"]): r for r in actions}
    src_clips, src_events, src_vars, src_anims = source_graph_maps()

    cur_events = read_behavior_list(CUR_BEH_DUMP / "behavior_events.txt")
    cur_vars = read_behavior_list(CUR_BEH_DUMP / "behavior_vars.txt")
    cur_anims = {anim_base_from_path(p) for p in read_behavior_list(CUR_BEH_DUMP / "behavior_anims.txt")}
    cur_graph = parse_graph_clips(CUR_BEH_DUMP / "clips.tsv")

    # ---------------- anim_gap.csv ----------------
    anim_rows = []
    current_src_a000_matches = 0
    for aid in sorted(by_id):
        r = by_id[aid]
        base_id = int(r["base_id"])
        set_name = r["set"]
        base_name = f"{set_name}_{base_id:06d}"
        src_evs = src_tae.get(aid, [])
        src_types = collections.Counter(e["type"] for e in src_evs)
        src_hkx = r["hkx_file"]
        in_src_anibnd = (src_hkx[:-4] in src_anibnd) if src_hkx else False
        cur_entry = aid in cur_tae and set_name == "a000"
        # current TAE ids are base anim ids for a000 only
        cur_entry = (base_id in cur_tae) if set_name == "a000" else False
        cur_clip = base_name in cur_clips
        cur_t = cur_tae.get(base_id, {}).get("types", collections.Counter()) if set_name == "a000" else collections.Counter()
        if cur_clip and set_name == "a000":
            current_src_a000_matches += 1
        if set_name == "a100":
            status = "a100_variant_not_converted" if src_hkx else "source_clip_missing"
        elif not src_hkx:
            status = "source_clip_missing"
        elif not cur_entry:
            status = "not_in_current_tae"
        elif not cur_clip:
            status = "tae_only_missing_packaged_clip"
        elif base_id in (3029, 3037, 3038):
            status = "packaged_placeholder"
        elif base_id == 3039:
            status = "packaged_placeholder"
        else:
            status = "packaged"
        notes = []
        if r["tae_imports_hkx"] == "True":
            notes.append(f"source TAE imports hkx from {r['tae_import_from']}")
        if base_id in (3029, 3037, 3038):
            notes.append("source clip absent/imported; current uses placeholder re-use")
        if base_id == 3039:
            notes.append("guard reaction placeholder; source TAE 3039 empty")
        if not in_src_anibnd and src_hkx:
            notes.append("source hkx file not present in c5400 anibnd extraction")
        anim_rows.append({
            "anim_id": aid, "set": set_name, "base_id": base_id, "base_name": base_name,
            "category": r["category"], "subtype": r["subtype"],
            "behavior_selector": r["behavior_selector"], "behavior_state": r["behavior_state"],
            "behavior_state_path": r["behavior_state_path"],
            "graph_referenced": base_name in src_clips["clip_anims"],
            "source_hkx_file": src_hkx, "source_tae_imports_hkx": r["tae_imports_hkx"],
            "source_tae_import_from": r["tae_import_from"],
            "source_duration_s": r["duration_s"], "source_frames": r["frames"],
            "source_root_dist": r["root_dist"], "source_root_yaw_deg": r["root_yaw_deg"],
            "source_events": len(src_evs),
            "source_event_types": ";".join(f"{t}:{c}" for t, c in sorted(src_types.items())),
            "source_attack_judges": r["attack_judges"], "source_bullet_judges": r["bullet_judges"],
            "source_sp_effects": r["sp_effects"], "source_sounds": r["sounds"], "source_ffx": r["ffx"],
            "current_tae_entry": cur_entry, "current_packaged_clip": cur_clip,
            "current_tae_events": cur_tae.get(base_id, {}).get("total", 0) if set_name == "a000" else 0,
            "current_tae_types": ";".join(f"{t}:{c}" for t, c in sorted(cur_t.items())),
            "current_tae_attack_count": cur_t.get(1, 0),
            "current_tae_sound_count": cur_t.get(129, 0),
            "status": status, "notes": "; ".join(notes),
        })
    # graph-only clip names lacking an action row
    action_names = {r["base_name"] for r in anim_rows}
    for n in sorted(src_clips["clip_anims"] - action_names):
        anim_rows.append({
            "anim_id": "", "set": n.split("_")[0], "base_id": n.split("_")[1],
            "base_name": n, "category": "graph_only", "subtype": "",
            "behavior_selector": "", "behavior_state": "", "behavior_state_path": "",
            "graph_referenced": True, "source_hkx_file": "", "source_tae_imports_hkx": "",
            "source_tae_import_from": "", "source_duration_s": "", "source_frames": "",
            "source_root_dist": "", "source_root_yaw_deg": "", "source_events": "",
            "source_event_types": "", "source_attack_judges": "", "source_bullet_judges": "",
            "source_sp_effects": "", "source_sounds": "", "source_ffx": "",
            "current_tae_entry": False, "current_packaged_clip": False,
            "current_tae_events": "", "current_tae_types": "",
            "current_tae_attack_count": "", "current_tae_sound_count": "",
            "status": "graph_only_no_source_clip",
            "notes": "source graph animation path has no action/TAE row",
        })
    with open(OUT / "anim_gap.csv", "w", encoding="utf-8", newline="") as f:
        w = csv.DictWriter(f, fieldnames=list(anim_rows[0].keys()))
        w.writeheader(); w.writerows(anim_rows)

    # ---------------- tae_event_matrix.csv ----------------
    matrix_rows = []
    for aid in sorted(by_id):
        r = by_id[aid]; base_id = int(r["base_id"]); set_name = r["set"]
        src_evs = src_tae.get(aid, [])
        src_types = collections.Counter(e["type"] for e in src_evs)
        cur_t = cur_tae.get(base_id, {}).get("types", collections.Counter()) if set_name == "a000" else collections.Counter()
        migrated = []
        missing = []
        if 1 in src_types:
            if cur_t.get(1, 0) >= src_types[1]: migrated.append(f"1:{src_types[1]}")
            else: missing.append(f"1:{src_types[1]}/{cur_t.get(1,0)}")
        src_sound = src_types.get(128, 0) + src_types.get(131, 0) + src_types.get(129, 0)
        if src_sound:
            if cur_t.get(129, 0) >= src_sound: migrated.append(f"sound:{src_sound}")
            else: missing.append(f"sound:{src_sound}/{cur_t.get(129,0)}")
        for t in (16, 224):
            if src_types.get(t):
                if cur_t.get(t, 0) >= src_types[t]: migrated.append(f"{t}:{src_types[t]}")
                else: missing.append(f"{t}:{src_types[t]}/{cur_t.get(t,0)}")
        deferred = [t for t in src_types if t in (2, 96)]
        other = [t for t in src_types if t not in (1, 16, 128, 129, 131, 224, 2, 96)]
        if other:
            missing.extend(f"{t}:{c}" for t, c in sorted(src_types.items()) if t in other)
        matrix_rows.append({
            "anim_id": aid, "set": set_name, "base_id": base_id, "category": r["category"],
            "source_events_total": len(src_evs),
            "source_types": ";".join(f"{t}:{c}" for t, c in sorted(src_types.items())),
            "src_AttackBehavior": src_types.get(1, 0), "src_BulletBehavior": src_types.get(2, 0),
            "src_AddSpEffect": src_types.get(67, 0) + src_types.get(66, 0),
            "src_ChrActionFlag": src_types.get(0, 0), "src_SetTurnSpeed": src_types.get(224, 0),
            "src_Sound": src_sound, "src_FFX": src_types.get(96, 0),
            "src_Blend": src_types.get(16, 0), "src_RootMotion": src_types.get(760, 0),
            "current_total": sum(cur_t.values()), "current_types": ";".join(f"{t}:{c}" for t, c in sorted(cur_t.items())),
            "current_AttackBehavior": cur_t.get(1, 0), "current_Sound": cur_t.get(129, 0),
            "current_Blend": cur_t.get(16, 0), "current_SetTurnSpeed": cur_t.get(224, 0),
            "migrated": ";".join(migrated), "missing_unmapped": ";".join(missing),
            "deferred_projectile_fx": ";".join(str(t) for t in deferred),
        })
    with open(OUT / "tae_event_matrix.csv", "w", encoding="utf-8", newline="") as f:
        w = csv.DictWriter(f, fieldnames=list(matrix_rows[0].keys()))
        w.writeheader(); w.writerows(matrix_rows)

    # ---------------- tae_type_summary.csv ----------------
    type_counts = collections.Counter()
    type_anims = collections.defaultdict(set)
    for aid, evs in src_tae.items():
        for e in evs:
            type_counts[e["type"]] += 1
            type_anims[e["type"]].add(aid)
    cur_type_counts = collections.Counter()
    cur_type_anims = collections.defaultdict(set)
    for aid, d in cur_tae.items():
        for t, c in d["types"].items():
            cur_type_counts[t] += c
            cur_type_anims[t].add(aid)
    summary_rows = []
    for t in sorted(type_counts):
        mapping = {1: "1", 16: "16", 224: "224", 2: "2", 67: "67", 66: "66", 96: "96", 760: "760", 700: "700"}
        ceq = mapping.get(t, "129" if t in (128, 131) else "")
        summary_rows.append({
            "source_type": t, "source_name": TYPE_LABEL.get(t, "?"),
            "source_events": type_counts[t], "source_anims": len(type_anims[t]),
            "current_equiv_type": ceq,
            "current_events": cur_type_counts.get(int(ceq), 0) if ceq else "",
            "current_anims": len(cur_type_anims.get(int(ceq), set())) if ceq else "",
            "classification": classify_type(t),
        })
    with open(OUT / "tae_type_summary.csv", "w", encoding="utf-8", newline="") as f:
        w = csv.DictWriter(f, fieldnames=list(summary_rows[0].keys()))
        w.writeheader(); w.writerows(summary_rows)

    # ---------------- graph_event_gap.csv ----------------
    src_hks_text, nr_hks_text = current_hks_text()
    event_rows = []
    for ev in sorted(src_events):
        event_rows.append({
            "event_name": ev,
            "in_source_graph": True,
            "in_current_graph": ev in cur_events,
            "in_source_hks": hks_has(src_hks_text, ev),
            "in_nr_hks": hks_has(nr_hks_text, ev),
        })
    with open(OUT / "graph_event_gap.csv", "w", encoding="utf-8", newline="") as f:
        w = csv.DictWriter(f, fieldnames=["event_name", "in_source_graph", "in_current_graph", "in_source_hks", "in_nr_hks"])
        w.writeheader(); w.writerows(event_rows)

    # ---------------- graph_state_gap.csv ----------------
    state_rows = []
    for st in sorted(src_clips["states"] | cur_graph["states"]):
        state_rows.append({
            "state_name": st,
            "in_source": st in src_clips["states"],
            "in_current": st in cur_graph["states"],
        })
    with open(OUT / "graph_state_gap.csv", "w", encoding="utf-8", newline="") as f:
        w = csv.DictWriter(f, fieldnames=["state_name", "in_source", "in_current"])
        w.writeheader(); w.writerows(state_rows)

    # ---------------- attack_gap.csv (3000-3039) ----------------
    attack_rows = []
    for base_id in range(3000, 3040):
        r = by_id.get(base_id)
        src_evs = src_tae.get(base_id, [])
        src_types = collections.Counter(e["type"] for e in src_evs)
        cur_t = cur_tae.get(base_id, {}).get("types", collections.Counter())
        cur_entry = base_id in cur_tae
        cur_clip = f"a000_{base_id:06d}" in cur_clips
        # current attack judges from TaeBuild audit
        judges = ""
        if cur_entry:
            try:
                out = subprocess.run(
                    [str(TAEBUILD), "audit", str(GATE14_TAE), str(base_id), "all"],
                    capture_output=True, text=True, encoding="utf-8", errors="replace", timeout=10
                ).stdout
                js = re.findall(r"judge=(\d+)", out)
                judges = ";".join(js)
            except Exception:
                pass
        status = []
        if not r:
            status.append("no_source_action_row")
        if src_types.get(1):
            status.append("src_atk")
        else:
            status.append("src_no_AttackBehavior")
        if src_types.get(2):
            status.append("src_BulletBehavior")
        if not cur_entry:
            status.append("cur_no_TAE_entry")
        elif cur_t.get(1):
            status.append("cur_has_AttackBehavior")
        else:
            status.append("cur_no_AttackBehavior")
        if not cur_clip:
            status.append("cur_no_packaged_clip")
        else:
            status.append("cur_clip")
        notes = []
        if base_id in (3029, 3037, 3038):
            notes.append("placeholder clip (source missing/imported)")
        if base_id == 3039:
            notes.append("guard placeholder; source TAE 3039 empty, no events")
        attack_rows.append({
            "base_id": base_id,
            "category": r["category"] if r else "",
            "source_hkx_file": r["hkx_file"] if r else "",
            "source_tae_imports_hkx": r["tae_imports_hkx"] if r else "",
            "source_tae_import_from": r["tae_import_from"] if r else "",
            "source_events": len(src_evs),
            "source_types": ";".join(f"{t}:{c}" for t, c in sorted(src_types.items())),
            "src_AttackBehavior": src_types.get(1, 0), "src_BulletBehavior": src_types.get(2, 0),
            "src_AddSpEffect": src_types.get(67, 0) + src_types.get(66, 0),
            "src_ChrActionFlag": src_types.get(0, 0), "src_SetTurnSpeed": src_types.get(224, 0),
            "src_Sound": src_types.get(128, 0) + src_types.get(131, 0), "src_FFX": src_types.get(96, 0),
            "src_attack_judges": r["attack_judges"] if r else "",
            "src_sp_effects": r["sp_effects"] if r else "",
            "current_tae_entry": cur_entry, "current_packaged_clip": cur_clip,
            "current_types": ";".join(f"{t}:{c}" for t, c in sorted(cur_t.items())),
            "current_AttackBehavior": cur_t.get(1, 0), "current_Sound": cur_t.get(129, 0),
            "current_attack_judges": judges,
            "status": "; ".join(status), "notes": "; ".join(notes),
        })
    with open(OUT / "attack_gap.csv", "w", encoding="utf-8", newline="") as f:
        w = csv.DictWriter(f, fieldnames=list(attack_rows[0].keys()))
        w.writeheader(); w.writerows(attack_rows)

    # ---------------- summary.json ----------------
    # Recompute event/var/anims sets using basenames properly
    src_anim_bases = src_anims
    cur_anim_bases = cur_anims
    cur_events_for_graph = cur_events
    src_graph_anim_clips = src_clips["clip_anims"]
    cur_graph_anim_clips = cur_graph["clip_anims"]
    summary = {
        "source": {
            "actions_rows": len(actions),
            "actions_a000": sum(1 for r in actions if r["set"] == "a000"),
            "actions_a100": sum(1 for r in actions if r["set"] == "a100"),
            "tae_anims": len(src_tae),
            "tae_events": sum(len(v) for v in src_tae.values()),
            "graph_clip_anims": len(src_clips["clip_anims"]),
            "graph_anim_strings": len(src_anims),
            "graph_events": len(src_events), "graph_vars": len(src_vars),
            "graph_state_machines": len(src_clips["state_machines"]),
            "graph_states": len(src_clips["states"]),
            "graph_cmsgs": len(src_clips["cmsgs"]),
            "anibnd_hkx": len(src_anibnd),
        },
        "current_gate14": {
            "tae_anims": len(cur_tae),
            "tae_events": sum(d["total"] for d in cur_tae.values()),
            "packaged_clips": len(cur_clips),
            "packaged_clip_prefixes": dict(collections.Counter(x.split("_")[0] for x in cur_clips)),
            "graph_clip_anims": len(cur_graph["clip_anims"]),
            "graph_anim_strings": len(cur_anims),
            "graph_events": len(cur_events), "graph_vars": len(cur_vars),
            "graph_state_machines": len(cur_graph["state_machines"]),
            "graph_states": len(cur_graph["states"]),
            "graph_cmsgs": len(cur_graph["cmsgs"]),
            "graph_a000_clips_missing_from_package": sorted(
                {n for n in cur_graph["clip_anims"] if n.startswith("a000_")} - cur_clips),
            "packaged_clips_not_in_graph": sorted(cur_clips - cur_graph["clip_anims"]),
        },
        "comparisons": {
            "graph_events_common": len(src_events & cur_events),
            "graph_events_source_only": len(src_events - cur_events),
            "graph_events_current_only": len(cur_events - src_events),
            "graph_vars_common": len(src_vars & cur_vars),
            "graph_vars_source_only": len(src_vars - cur_vars),
            "graph_vars_current_only": len(cur_vars - src_vars),
            "graph_anim_basenames_common": len(src_anim_bases & cur_anim_bases),
            "graph_anim_basenames_source_only": len(src_anim_bases - cur_anim_bases),
            "graph_anim_basenames_current_only": len(cur_anim_bases - src_anim_bases),
            "graph_state_machines_common": len(src_clips["state_machines"] & cur_graph["state_machines"]),
            "graph_state_machines_source_only": len(src_clips["state_machines"] - cur_graph["state_machines"]),
            "graph_states_common": len(src_clips["states"] & cur_graph["states"]),
            "graph_states_source_only": len(src_clips["states"] - cur_graph["states"]),
            "graph_cmsgs_common": len(src_clips["cmsgs"] & cur_graph["cmsgs"]),
            "source_a000_names_current_packaged": len(
                {f"a000_{int(r['base_id']):06d}" for r in actions if r["set"] == "a000"} & cur_clips),
            "source_a100_names_current_packaged": len(
                {f"a100_{int(r['base_id']):06d}" for r in actions if r["set"] == "a100"} & cur_clips),
            "source_graph_events_in_current_graph": sum(1 for e in src_events if e in cur_events),
            "source_graph_events_in_nr_hks": sum(1 for e in src_events if hks_has(nr_hks_text, e)),
            "source_graph_events_in_source_hks": sum(1 for e in src_events if hks_has(src_hks_text, e)),
        },
        "status_counts": dict(collections.Counter(r["status"] for r in anim_rows)),
        "graph_only_anim_names": sorted(src_clips["clip_anims"] - action_names),
    }
    with open(OUT / "summary.json", "w", encoding="utf-8") as f:
        json.dump(summary, f, indent=2, ensure_ascii=False)
    print(json.dumps(summary, indent=2, ensure_ascii=False))


if __name__ == "__main__":
    main()
