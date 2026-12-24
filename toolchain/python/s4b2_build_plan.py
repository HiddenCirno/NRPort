#!/usr/bin/env python3
"""S4-B.2: build NR TAE patch plan for the 17 missing P1 animations.
Same rules as scripts/s4a_build_plan.py (turn 224, JT7 hold, JT23/86/78/79 AI windows, blend 16).
"""
import csv, json
from pathlib import Path
ROOT = Path(__file__).resolve().parent.parent
TAE_JSON = ROOT / "work/analysis/tae/tae_actions.json"
ACTIONS = ROOT / "work/analysis/actions.csv"
OUT = ROOT / "work/tmp/gateS4B2_1"
ATTACK_IDS = [3041,3044,3045,3046,3048,3049,3050,3060,3070,3071,3072,3075,3076,3077,3083,5200,5201]
CONTENT_TYPES = {1, 2, 96, 112, 118, 760, 703, 705, 119, 120, 95, 100, 101, 108, 109, 110, 114, 115, 116, 117, 121, 122, 123}
def fnum(x, default=0.0):
    try: return float(x)
    except Exception: return default
def build_plan():
    tae = {int(r["id"]): r for r in json.load(open(TAE_JSON, encoding="utf-8"))}
    acts = {int(r["anim_id"]): r for r in csv.DictReader(open(ACTIONS, encoding="utf-8"))}
    attacks=[]; summary=[]
    for aid in ATTACK_IDS:
        rec = tae.get(aid)
        if not rec: print("missing tae json", aid); continue
        evs = rec["events"]
        dur = fnum(acts.get(aid, {}).get("duration_s", 0.0))
        raw224 = sorted((float(e["start"]), float(e["end"]), fnum(e["params"].get("TurnSpeed", 0.0))) for e in evs if e["type"] == 224)
        segs=[]; cur=0.0
        for s,e,rate in raw224:
            if e<=s: continue
            if s>cur+1e-4: segs.append((round(cur,4),round(s,4),0.0))
            ss=max(s,cur) if s<cur else s
            if e>ss+1e-4:
                segs.append((round(ss,4),round(e,4),rate)); cur=max(cur,e)
        if cur < dur-1e-4: segs.append((round(cur,4),round(dur,4),0.0))
        merged=[]
        for s,e,r in segs:
            if merged and abs(merged[-1][1]-s)<1e-3 and abs(merged[-1][2]-r)<1e-6:
                merged[-1]=(merged[-1][0],e,r)
            else: merged.append((s,e,r))
        turn_speeds=[{"start":round(s,4),"end":round(e,4),"rate":r} for s,e,r in merged]
        holds=[(s,e) for s,e,r in merged if r<=0.0]
        if not any(r>0.0 for _,_,r in merged) and dur>0: holds=[(0.0,dur)]
        core_ends=[float(e["end"]) for e in evs if e["type"] in CONTENT_TYPES]
        core_end=max(core_ends) if core_ends else 0.0
        ai_start=max(0.0, round(min(core_end, max(0.0,dur-0.3)) if dur>0 else core_end,3))
        jump_tables=[{"jt":7,"start":round(s,4),"end":round(e,4)} for s,e in holds]
        for jt in (23,86,78,79): jump_tables.append({"jt":jt,"start":ai_start,"end":100.0})
        blends=[{"start":round(float(e["start"]),4),"end":round(float(e["end"]),4)} for e in sorted([x for x in evs if x["type"]==16], key=lambda x:x["start"])]
        attacks.append({"id":aid,"clip_duration":dur,"remove_types":[0,16,224],"turn_speeds":turn_speeds,"jump_tables":jump_tables,"blends":blends,"core_content_end":round(core_end,4),"ai_window_start":ai_start})
        summary.append({"anim_id":aid,"duration":dur,"core_end":round(core_end,4),"ai_start":ai_start,"turn_segs":len(turn_speeds),"jt":len(jump_tables),"blends":len(blends)})
    OUT.mkdir(parents=True, exist_ok=True)
    with open(OUT/"s4b2_plan.json","w",encoding="utf-8") as f: json.dump({"attacks":attacks},f,indent=1)
    print("wrote", len(attacks), "plans")
    for r in summary: print(r)
if __name__=="__main__": build_plan()
