#!/usr/bin/env python3
"""S4-A offline audit: SpEffect / 703/705/760 / JumpTable / missing type129.

Read-only against game data and regulations; writes audit outputs to
work/tmp/s4audit/ only. Does not edit TAE/anibnd/behbd/regulation.
"""
import collections
import csv
import json
import os
import re
import subprocess
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
OUT = ROOT / "work/tmp/s4audit"
PARAMTOOL = ROOT / "scripts/ParamTool/bin/Release/net10.0/ParamTool.exe"
SEKIRO_PARAM = Path(r"<SEKIRO_ROOT>/param/gameparam/gameparam.parambnd.dcx")
SEKIRO_SPEC = Path(r"<EXTERNAL_SEKIRO_SPEFFECT_XML>")
NR_REG = ROOT / "work/tmp/gate14/package/mod/regulation.bin"
NR_SPEC = Path(r"<NR_PARAM_DEF_DIR>/SpEffectParam.xml")

SP_IDS = [
    "3540020", "5034", "5353", "200220", "5028", "5352", "400200",
    "205032", "5350", "5036", "5029", "3540510", "3540090",
    "3540010", "300200", "205028", "200031",
]
SHARED_NR_IDS = ["5034", "5353", "5028", "5352", "5350", "5036", "5029"]

SP_KEY_FIELDS = [
    "effectEndurance", "motionInterval", "spCategory", "categoryPriority",
    "stateInfo", "behaviorId", "behaviorRefId", "animIdOffset", "defFlickPower",
    "cycleOccurrenceSpEffectId", "changeStaminaRate",
    "dmgLv_None", "dmgLv_S", "dmgLv_M", "dmgLv_L", "dmgLv_BlowM",
    "dmgLv_Push", "dmgLv_Strike", "dmgLv_BlowS", "dmgLv_Min",
    "dmgLv_Uppercut", "dmgLv_BlowLL", "dmgLv_Breath",
    "effectTargetSelf", "effectTargetFriend", "effectTargetEnemy",
    "effectTargetPlayer", "effectTargetAI", "effectTargetLive",
    "effectTargetGhost", "effectTargetOpposeTarget", "effectTargetFriendlyTarget",
    "effectTargetSelfTarget",
    "defSlashStaminaDmgRate", "defLightHitStaminaDmgRate",
    "defThrustStaminaDmgRate", "defNeutralStaminaDmgRate",
    "defNinsatuStaminaDmgRate", "defHeavyHitStaminaDmgRate",
    "defAntiGroundStaminaDmgRate", "defAntiAirStaminaDmgRate",
    "defLightShootStaminaDmgRate",
]

SP_CLASSIFICATION = {
    "3540020": ("skip_noop", "source row = blank baseline (identical to 5034/5028/5029/5036/3540010); no NR row; no gameplay fields"),
    "3540010": ("skip_noop", "source row = blank baseline; no NR row"),
    "3540510": ("skip_noop", "source row has target flags but no stat/behavior fields; no NR row"),
    "5034": ("nr_noop_ok", "source row = blank baseline; NR same-id row exists and is also empty"),
    "5028": ("nr_noop_ok", "source row = blank baseline; NR same-id row exists and is also empty"),
    "5036": ("nr_noop_ok", "source row = blank baseline; NR same-id row exists and is also empty"),
    "5029": ("nr_noop_ok", "source row = blank baseline; NR same-id row exists and is also empty"),
    "5353": ("reuse_nr_existing", "NR same-id row exists with same spCategory=1001/priority=190 and dmgLv remap; NR differs S/M/Push/Min 2->1"),
    "5352": ("reuse_nr_existing", "NR same-id row exists with same spCategory=1001/priority=190 and dmgLv remap; NR differs S/M/L/Push/Min 2->1"),
    "5350": ("reuse_nr_existing", "NR same-id row exists with same spCategory=1001/priority=190; used only in 3015 transition"),
    "200220": ("partial_behavior_specific", "stateInfo=158,defFlickPower=40,behaviorRefId=1000090(SP_EFFECT_REF_ENEMY_JUST_GUARD),endurance=0.1; NR lacks behaviorRefId"),
    "400200": ("unmappable_defer", "stateInfo=912,defAntiGroundStaminaDmgRate=8; NR lacks def*StaminaDmgRate fields"),
    "205032": ("periodic_marker_low", "motionInterval=0.3,cycleOccurrenceSpEffectId=5032(child blank); no stat fields"),
    "205028": ("periodic_marker_low", "motionInterval=0.3,cycleOccurrenceSpEffectId=5028(child blank); no stat fields; used in 3010 scrap"),
    "3540090": ("stamina_only_defer", "all def*StaminaDmgRate=0.3; NR lacks these fields; used only in 3015 transition"),
    "300200": ("scrap_only", "changeStaminaRate=30; used only in scrap 3033 (cut) via type401"),
    "200031": ("p1p2_switch_do_not_apply", "animIdOffset=100000000(a100 set),stateInfo=271,spCategory=100,priority=3,behaviorRefId=1000021; endurance=-1; used in 3015 P1->P2"),
}


def parse_param_dump(stdout):
    vals = {}
    name = None
    for line in stdout.splitlines():
        if line.startswith("ROW "):
            m = re.search(r"name='(.*)'", line)
            if m:
                name = m.group(1)
        elif " = " in line:
            k, v = line.split(" = ", 1)
            vals[k.strip()] = v.strip()
    return name, vals


def dump_sekiro_sp(sid):
    r = subprocess.run(
        [str(PARAMTOOL), "dumpbnd", str(SEKIRO_PARAM), "SpEffectParam", str(SEKIRO_SPEC), sid],
        capture_output=True, text=True, encoding="utf-8", errors="replace",
    )
    return parse_param_dump(r.stdout)


def dump_nr_sp(sid):
    r = subprocess.run(
        [str(PARAMTOOL), "dump", str(NR_REG), "SpEffectParam", "SpEffectParam", sid],
        capture_output=True, text=True, encoding="utf-8", errors="replace",
    )
    return parse_param_dump(r.stdout)


def build_speffect_audit():
    OUT.mkdir(parents=True, exist_ok=True)
    sp_rows = list(csv.DictReader(open(ROOT / "work/tmp/s4a/speffects.csv", encoding="utf-8")))
    usage = collections.defaultdict(list)
    for r in sp_rows:
        usage[str(r["sp_effect_id"])].append(int(r["anim_id"]))

    src_full = {}
    nr_full = {}
    audit_rows = []
    baseline = None
    for sid in SP_IDS:
        src_name, src_vals = dump_sekiro_sp(sid)
        nr_name, nr_vals = dump_nr_sp(sid)
        src_full[sid] = src_vals
        nr_full[sid] = nr_vals
        if sid == "3540020":
            baseline = src_vals
    for sid in SP_IDS:
        vals = src_full[sid]
        diff = {}
        if baseline:
            for k in SP_KEY_FIELDS:
                v = vals.get(k)
                b = baseline.get(k)
                if v is not None and v != b:
                    diff[k] = v
        cls, note = SP_CLASSIFICATION.get(sid, ("unclassified", ""))
        anims = sorted(set(usage.get(sid, [])))
        audit_rows.append({
            "sp_effect_id": sid,
            "event_count": len(usage.get(sid, [])),
            "anim_count": len(anims),
            "anims": ";".join(str(x) for x in anims),
            "source_diff_from_blank": json.dumps(diff, ensure_ascii=False, sort_keys=True),
            "nr_row_exists": "True" if nr_full[sid] else "False",
            "classification": cls,
            "recommendation": note,
        })

    with open(OUT / "speffect_source_full.json", "w", encoding="utf-8") as f:
        json.dump(src_full, f, ensure_ascii=False, indent=1)
    with open(OUT / "speffect_nr_full.json", "w", encoding="utf-8") as f:
        json.dump(nr_full, f, ensure_ascii=False, indent=1)
    with open(OUT / "speffect_audit.csv", "w", encoding="utf-8", newline="") as f:
        w = csv.DictWriter(f, fieldnames=list(audit_rows[0].keys()))
        w.writeheader()
        w.writerows(audit_rows)

    # shared NR row diffs (common field names only)
    diff_rows = []
    for sid in SHARED_NR_IDS:
        a, b = src_full[sid], nr_full[sid]
        for k in SP_KEY_FIELDS:
            if k in a and k in b and a[k] != b[k]:
                diff_rows.append({
                    "sp_effect_id": sid, "field": k,
                    "source_value": a[k], "nr_value": b[k],
                })
    with open(OUT / "speffect_shared_nr_diff.csv", "w", encoding="utf-8", newline="") as f:
        w = csv.DictWriter(f, fieldnames=["sp_effect_id", "field", "source_value", "nr_value"])
        w.writeheader()
        w.writerows(diff_rows)
    return audit_rows, diff_rows


def build_movement_audit():
    rows = list(csv.DictReader(open(ROOT / "work/tmp/s4a/movement_rotation.csv", encoding="utf-8")))
    out = []
    for r in rows:
        if r["type"] not in ("703", "705", "760"):
            continue
        p = json.loads(r["params_json"])
        if r["type"] == "760":
            mapped = {
                "IsEnable": p.get("IsEnable"),
                "ReferenceDist(+4/0x1BC)": p.get("0x1BC"),
                "EnableRangeMin(+8/0x1C0)": p.get("0x1C0"),
                "EnableRangeMax(+12/0x1C4)": p.get("0x1C4"),
                "ArriveAngleFromTarget(+16/0x1C8)": p.get("0x1C8"),
                "ArriveDistFromTarget(+20/0x1CC)": p.get("0x1CC"),
            }
            note = "same 32-byte layout as NR BoostRootMotionToReachTarget; group 760"
        elif r["type"] == "703":
            mapped = {"IsEnable": p.get("IsEnable")}
            note = "same 16-byte layout (IsEnable + zeros); group 700"
        else:
            mapped = {"CorrectionRate": p.get("CorrectionRate"), "Unk08": p.get("Unk08")}
            note = "same 16-byte layout as NR (f32 + zeros); group 700"
        out.append({
            "anim_id": r["anim_id"], "type": r["type"], "type_name": r["type_name"],
            "start": r["start"], "end": r["end"],
            "mapped_fields": json.dumps(mapped, ensure_ascii=False, sort_keys=True),
            "note": note,
        })
    with open(OUT / "movement_rotation_audit.csv", "w", encoding="utf-8", newline="") as f:
        w = csv.DictWriter(f, fieldnames=list(out[0].keys()))
        w.writeheader()
        w.writerows(out)
    return out


JT_DEFS = {
    "3": ("InvokeShieldBlock(ArgB)", "Set Guard Type|ArgB:Guard BehaviorJudgeID", "direct candidate: NR FlagType=3 argB=900 argC=6; group 0"),
    "5": ("InvokeParriedState(ArgC)", "Get-Parried Window|ArgC:Unknown", "direct candidate: NR FlagType=5 (parry window); group 0"),
    "23": ("End If AI ComboAttack Queued", "Cancel - AI ComboAttack", "S4-A already re-authored AI window (JT23)"),
    "63": ("SetBool32_0x7C_3_RequestAiState", "AI Parry Signal", "direct candidate: NR FlagType=63 tiny pre-hit pulse; group 0"),
    "73": ("SetBool32_0x7C_10", "Parry Possible State", "direct candidate: NR FlagType=73 parry state; group 0"),
    "78": ("End If AI Move Queued", "Cancel - AI Move", "S4-A already re-authored AI window (JT78)"),
    "79": ("End If AI Step Queued", "Cancel - AI Step", "S4-A already re-authored AI window (JT79)"),
    "86": ("End If AI Attack Queued", "Cancel - AI Attack Queued", "S4-A already re-authored AI window (JT86)"),
    "122": ("SetBool32_0x1E0", "SetBool32_0x1E0", "direct candidate: NR FlagType=122 same semantic name; group 0"),
}


def build_jumptable_audit():
    rows = list(csv.DictReader(open(ROOT / "work/tmp/s4a/jump_tables.csv", encoding="utf-8")))
    by_id = collections.defaultdict(list)
    for r in rows:
        by_id[str(r["jump_id"])].append(r)
    summary = []
    for jid in sorted(by_id, key=lambda x: int(x)):
        rs = by_id[jid]
        anims = sorted(set(int(r["anim_id"]) for r in rs))
        src_name, nr_name, rec = JT_DEFS.get(jid, ("?", "?", "not audited / no mapping decision"))
        summary.append({
            "jump_id": jid,
            "source_template_name": src_name,
            "nr_flagtype_name": nr_name,
            "event_count": len(rs),
            "anim_count": len(anims),
            "anims": ";".join(str(x) for x in anims),
            "recommendation": rec,
        })
    with open(OUT / "jump_table_audit.csv", "w", encoding="utf-8", newline="") as f:
        w = csv.DictWriter(f, fieldnames=list(summary[0].keys()))
        w.writeheader()
        w.writerows(summary)

    # non-AI source JT event listing
    non_ai = []
    for r in rows:
        if str(r["jump_id"]) in ("3", "5", "63", "73", "122"):
            non_ai.append(r)
    with open(OUT / "jump_table_nonai_events.csv", "w", encoding="utf-8", newline="") as f:
        w = csv.DictWriter(f, fieldnames=list(non_ai[0].keys()))
        w.writeheader()
        w.writerows(non_ai)

    # 73 vs 122 differences per animation
    def ivs(jid):
        d = collections.defaultdict(list)
        for r in by_id.get(jid, []):
            d[int(r["anim_id"])].append((round(float(r["start"]), 3), round(float(r["end"]), 3)))
        return d
    d73, d122 = ivs("73"), ivs("122")
    diff = []
    for aid in sorted(set(d73) | set(d122)):
        if d73.get(aid) != d122.get(aid):
            diff.append({
                "anim_id": aid,
                "jt73": ";".join(f"{a:.3f}-{b:.3f}" for a, b in d73.get(aid, [])),
                "jt122": ";".join(f"{a:.3f}-{b:.3f}" for a, b in d122.get(aid, [])),
            })
    with open(OUT / "jt73_vs_jt122_diff.csv", "w", encoding="utf-8", newline="") as f:
        w = csv.DictWriter(f, fieldnames=["anim_id", "jt73", "jt122"])
        w.writeheader()
        w.writerows(diff)
    return summary, diff


def build_sound_audit():
    # source type129 events 3006/3007/3032/3033
    bank_report_path = ROOT / "work/tmp/gate11/sound_bank_report.json"
    bank_text = bank_report_path.read_text(encoding="utf-8") if bank_report_path.exists() else ""
    bank_has = lambda sid: f'"{sid}"' in bank_text
    rows = []
    for r in csv.DictReader(open(ROOT / "work/tmp/s4a/source_events_3000_3038.csv", encoding="utf-8")):
        if r["type"] != "129":
            continue
        p = json.loads(r["params_json"])
        sid = str(p.get("SoundID"))
        aid = int(r["anim_id"])
        in_pool = aid not in (3010, 3015, 3018, 3019, 3033, 3034, 3039)
        rows.append({
            "anim_id": aid,
            "start": r["start"], "end": r["end"],
            "sound_type": p.get("SoundType"), "sound_id": sid,
            "dummy_poly": p.get("DummyPolyID"), "slot_id": p.get("SlotID"),
            "params_json": r["params_json"],
            "gate11_bank_has_sound": bank_has(sid),
            "anim_in_p1_ai_pool": in_pool,
            "recommendation": (
                "add as NR 129 (group 128, SoundType=1, dummy=7, slot=-1), bank already has sound" if bank_has(sid)
                else "add as NR 129 after rebuilding cs_c6390.bnk with this SoundID"
            ) if in_pool else "scrap/excluded anim; optional only for manual panel",
        })
    with open(OUT / "sound_type129_gap.csv", "w", encoding="utf-8", newline="") as f:
        w = csv.DictWriter(f, fieldnames=list(rows[0].keys()))
        w.writeheader()
        w.writerows(rows)
    return rows


def main():
    OUT.mkdir(parents=True, exist_ok=True)
    sp_audit, sp_diff = build_speffect_audit()
    mv = build_movement_audit()
    jt, jt_diff = build_jumptable_audit()
    snd = build_sound_audit()
    summary = {
        "speffect_rows": len(sp_audit),
        "speffect_shared_nr_diff_rows": len(sp_diff),
        "movement_events": collections.Counter(r["type"] for r in mv),
        "jt73_vs_jt122_diff_anims": len(jt_diff),
        "sound_type129_rows": len(snd),
    }
    with open(OUT / "summary.json", "w", encoding="utf-8") as f:
        json.dump(summary, f, ensure_ascii=False, indent=1)
    print(json.dumps(summary, ensure_ascii=False, indent=1))


if __name__ == "__main__":
    main()
