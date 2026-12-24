using System.Collections;
using System.Collections.ObjectModel;
using System.Reflection;
using System.Text;
using Havok;
using Havok.Formats.Tagfile;

class Program
{
    static object[] Objects = Array.Empty<object>();
    static Dictionary<object, object> Parents = new(ReferenceEqualityComparer.Instance);

    static void Main(string[] args)
    {
        if (args.Length < 1) { Console.WriteLine("usage: BehDump <hkx> [out_dir] [nr|sdt]"); return; }
        var path = args[0];
        var outDir = args.Length > 1 ? args[1] : Path.GetDirectoryName(Path.GetFullPath(path))!;
        Directory.CreateDirectory(outDir);

        var bytes = File.ReadAllBytes(path);
        var info = HavokFileInfo.Read(bytes);
        Console.WriteLine($"file={Path.GetFileName(path)} info={info} usesCompendium={info.UsesCompendium}");
        HavokTagfileSerializer serializer;
        if (info.Sdk == HavokSdk.Hk2018)
        {
            var profile = Environment.GetEnvironmentVariable("BEH_PROFILE") == "ER" ? HavokProfile.ER : HavokProfile.NR;
            serializer = new HavokTagfileSerializer(Havok.hk2018.ClassSet.For(profile), TagfileDialect.Hk2018);
        }
        else
            serializer = new HavokTagfileSerializer(Havok.hk2016.ClassSet.For(HavokProfile.SDT), TagfileDialect.Hk2016);

        Objects = serializer.ReadAllObjects(bytes).ToArray();
        Console.WriteLine($"objects={Objects.Length}");
        var allTypes = Objects.GroupBy(o => o.GetType().FullName).OrderByDescending(g => g.Count()).ToList();
        var typeCounts = Environment.GetEnvironmentVariable("BEH_ALLTYPES") == "1" ? allTypes : allTypes.Take(25).ToList();
        Console.WriteLine($"distinctTypes={allTypes.Count}");
        foreach (var g in typeCounts) Console.WriteLine($"  {g.Count(),5} {g.Key}");
        BuildParents();

        var sd = Objects.FirstOrDefault(o => o.GetType().Name == "hkbBehaviorGraphStringData");
        if (sd != null)
        {
            var ev = GetList(sd, "m_eventNames");
            var varn = GetList(sd, "m_variableNames");
            var an = GetList(sd, "m_animationNames");
            Console.WriteLine($"strings: vars={varn.Count} events={ev.Count} anims={an.Count}");
            File.WriteAllLines(Path.Combine(outDir, "behavior_events.txt"), ev.Select((x, i) => $"{i}\t{x}"));
            File.WriteAllLines(Path.Combine(outDir, "behavior_vars.txt"), varn.Select((x, i) => $"{i}\t{x}"));
            File.WriteAllLines(Path.Combine(outDir, "behavior_anims.txt"), an.Select((x, i) => $"{i}\t{x}"));
        }

        if (Environment.GetEnvironmentVariable("BEH_EVINFO") == "1")
        {
            var gd = Objects.FirstOrDefault(o => o.GetType().Name == "hkbBehaviorGraphData");
            var evs = sd != null ? GetList(sd, "m_eventNames") : new List<string>();
            var infos = gd != null ? GetObj(gd, "m_eventInfos") as System.Collections.IList : null;
            Console.WriteLine($"eventInfos={(infos?.Count ?? -1)}");
            for (int i = 0; i < evs.Count; i++)
            {
                string en = evs[i] ?? "";
                if (en == "W_Attack" || en == "W_Attack3000" || en == "W_Attack3039" || en == "W_Attack3041" || en == "W_Attack3046" || en == "W_GuardDamageMiddle" || en == "W_Attack5201")
                {
                    string fl = "?";
                    if (infos != null && i < infos.Count && infos[i] != null)
                    {
                        var f = infos[i]!.GetType().GetField("m_flags");
                        fl = f?.GetValue(infos[i])?.ToString() ?? "null";
                    }
                    Console.WriteLine($"EVINFO {i} {en} flags={fl}");
                }
            }
        }
        if (Environment.GetEnvironmentVariable("BEH_UNUSED_EVENTS") == "1" && sd != null)
        {
            var evs = GetList(sd, "m_eventNames");
            var used = new HashSet<int>();
            void AddTransList(object? trObj)
            {
                var tlist = trObj != null ? GetObj(trObj, "m_transitions") as System.Collections.IList : null;
                if (tlist == null) return;
                foreach (var t in tlist)
                {
                    if (t == null) continue;
                    int eid = Convert.ToInt32(GetObj(t, "m_eventId"));
                    if (eid >= 0) used.Add(eid);
                }
            }
            foreach (var sm in Objects.Where(o => o.GetType().Name == "hkbStateMachine"))
            {
                AddTransList(GetObj(sm, "m_wildcardTransitions"));
                if (GetObj(sm, "m_states") is System.Collections.IList sts)
                    foreach (var st in sts)
                    {
                        if (st == null) continue;
                        AddTransList(GetObj(st, "m_transitions"));
                        var en = GetObj(st, "m_enterNotifyEvents");
                        var ex = GetObj(st, "m_exitNotifyEvents");
                        foreach (var ea in new[] { en, ex })
                            if (ea != null && GetObj(ea, "m_events") is System.Collections.IList el)
                                foreach (var ep in el)
                                    if (ep != null)
                                    {
                                        int eid = Convert.ToInt32(GetObj(ep, "m_id"));
                                        if (eid >= 0) used.Add(eid);
                                    }
                    }
            }
            var unused = new List<string>();
            for (int i = 0; i < evs.Count; i++)
                if (!used.Contains(i)) unused.Add($"{i}	{evs[i]}");
            File.WriteAllLines(Path.Combine(outDir, "unused_events.txt"), unused);
            Console.WriteLine($"UNUSED_EVENTS total={evs.Count} used={used.Count} unused={unused.Count}");
        }

        var clips = Objects.Where(o => o.GetType().Name == "hkbClipGenerator").OrderBy(c => GetStr(c, "m_animationName")).ToList();
        var lines = new List<string>();
        lines.Add("clip_name\tanim_name\tmode\tanim_internal\tselector_name\tselector_anim_id\toffset_type\tparent_chain");
        foreach (var c in clips)
        {
            string selName = "", selAnim = "", selOffset = "";
            var chain = new List<string>();
            object? cur = c;
            int n = 0;
            while (cur != null && n++ < 30)
            {
                var nm = GetStr(cur, "m_name");
                if (cur.GetType().Name == "CustomManualSelectorGenerator" && selName == "")
                {
                    selName = nm;
                    selAnim = GetObj(cur, "m_animId")?.ToString() ?? "";
                    selOffset = GetObj(cur, "m_offsetType")?.ToString() ?? "";
                }
                var extra = cur.GetType().Name.EndsWith("StateInfo") ? $"[state {GetObj(cur, "m_stateId")}]" : "";
                chain.Add($"{cur.GetType().Name}({nm}){extra}");
                if (!Parents.TryGetValue(cur, out var p)) break;
                cur = p;
            }
            lines.Add(string.Join("\t", GetStr(c, "m_name"), GetStr(c, "m_animationName"), GetObj(c, "m_mode"), GetObj(c, "m_animationInternalId"), selName, selAnim, selOffset, string.Join(" <- ", chain)));
        }
        File.WriteAllLines(Path.Combine(outDir, "clips.tsv"), lines, new UTF8Encoding(false));
        var stateList = Objects.Where(o => o.GetType().Name.EndsWith("StateInfo")).ToList();
        var selectorList = Objects.Where(o => o.GetType().Name == "CustomManualSelectorGenerator").ToList();
        Console.WriteLine($"clips={clips.Count} selectors={selectorList.Count} states={stateList.Count}");
        if (Environment.GetEnvironmentVariable("BEH_EVENTS") is string evFilter && evFilter.Length > 0)
        {
            var toks = evFilter.Split(',', StringSplitOptions.RemoveEmptyEntries);
            var evNames = Objects.FirstOrDefault(o => o.GetType().Name == "hkbBehaviorGraphStringData") is { } evsd ? GetList(evsd, "m_eventNames") : new List<string>();
            foreach (var smx in Objects.Where(o => o.GetType().Name == "hkbStateMachine"))
            {
                var nm = GetStr(smx, "m_name");
                var wt = GetObj(smx, "m_wildcardTransitions");
                var wtl = wt != null ? GetObj(wt, "m_transitions") as System.Collections.IList : null;
                if (wtl != null)
                    foreach (var t in wtl)
                    {
                        if (t == null) continue;
                        int eid = Convert.ToInt32(GetObj(t, "m_eventId"));
                        string en = eid >= 0 && eid < evNames.Count ? evNames[eid] : "?";
                        if (toks.Any(k => en.Contains(k, StringComparison.OrdinalIgnoreCase)))
                            Console.WriteLine($"ALLEV {nm} WILDCARD ev={eid}({en}) to={GetObj(t, "m_toStateId")} flags={GetObj(t, "m_flags")}");
                    }
                if (GetObj(smx, "m_states") is System.Collections.IList sts)
                    foreach (var st in sts)
                    {
                        if (st == null) continue;
                        var trObj = GetObj(st, "m_transitions");
                        var tlist = trObj != null ? GetObj(trObj, "m_transitions") as System.Collections.IList : null;
                        if (tlist == null) continue;
                        foreach (var t in tlist)
                        {
                            if (t == null) continue;
                            int eid = Convert.ToInt32(GetObj(t, "m_eventId"));
                            string en = eid >= 0 && eid < evNames.Count ? evNames[eid] : "?";
                            if (toks.Any(k => en.Contains(k, StringComparison.OrdinalIgnoreCase)))
                                Console.WriteLine($"ALLEV {nm} state {GetObj(st, "m_stateId")}:{GetStr(st, "m_name")} ev={eid}({en}) to={GetObj(t, "m_toStateId")} flags={GetObj(t, "m_flags")}");
                        }
                    }
            }
        }
        if (Environment.GetEnvironmentVariable("BEH_FIELDS") == "1")
        {
            foreach (var smf in Objects.Where(o => o.GetType().Name == "hkbStateMachine" && (GetStr(o, "m_name") == "Master_SM" || GetStr(o, "m_name") == "Guard_SM" || GetStr(o, "m_name") == "GuardBlend_SM" || GetStr(o, "m_name") == "Parry_SM")))
            {
                Console.WriteLine("FIELDS " + GetStr(smf, "m_name") + ":");
                foreach (var f in smf.GetType().GetFields(BindingFlags.Public | BindingFlags.Instance))
                {
                    var v = f.GetValue(smf);
                    string desc = v == null ? "null" : (v is System.Collections.ICollection c ? $"list({c.Count})" : v.GetType().Name + "=" + v);
                    Console.WriteLine($"  {f.Name}: {desc}");
                }
                if (GetObj(smf, "m_states") is System.Collections.IList sl)
                {
                    foreach (var st in sl)
                    {
                        if (st == null) continue;
                        int sid = Convert.ToInt32(GetObj(st, "m_stateId"));
                        if (sid != 24 && sid != 26 && sid != 2 && sid != 35) continue;
                        Console.WriteLine($"FIELDS Master_SM State {sid} {GetStr(st, "m_name")}:");
                        foreach (var f in st.GetType().GetFields(BindingFlags.Public | BindingFlags.Instance))
                        {
                            var v = f.GetValue(st);
                            string desc = v == null ? "null" : (v is System.Collections.ICollection c ? $"list({c.Count})" : (v.GetType().Name.Contains("StateMachine") ? v.GetType().Name + "(" + GetStr(v, "m_name") + ")" : v.GetType().Name + "=" + v));
                            Console.WriteLine($"  {f.Name}: {desc}");
                        }
                        var tr = GetObj(st, "m_transitions");
                        if (tr != null)
                        {
                            Console.WriteLine("  TRFIELD:");
                            foreach (var f in tr.GetType().GetFields(BindingFlags.Public | BindingFlags.Instance))
                            {
                                var v = f.GetValue(tr);
                                Console.WriteLine($"    {f.Name}: {(v == null ? "null" : v is System.Collections.ICollection c ? "list(" + c.Count + ")" : v.ToString())}");
                            }
                        }
                    }
                }
            }
        }
        if (Environment.GetEnvironmentVariable("BEH_VERBOSE") == "1")
        {
            foreach (var sg in Objects.Where(o => o.GetType().Name == "hkbScriptGenerator"))
            {
                var child = GetObj(sg, "m_child");
                Console.WriteLine($"SCRIPT name='{GetStr(sg, "m_name")}' child={child?.GetType().Name}({GetStr(child, "m_name")}) act='{GetStr(sg, "m_onActivateScript")}' pre='{GetStr(sg, "m_onPreUpdateScript")}' gen='{GetStr(sg, "m_onGenerateScript")}' evt='{GetStr(sg, "m_onHandleEventScript")}' deact='{GetStr(sg, "m_onDeactivateScript")}'");
            }
            foreach (var sm in Objects.Where(o => o.GetType().Name == "hkbStateMachine"))
            {
                var nm = GetStr(sm, "m_name");
                if (!nm.Contains("Damage") && !nm.Contains("Master") && !nm.Contains("SABlend") && !nm.Contains("PartBlend") && nm != "Attack_SM") continue;
                var states = GetObj(sm, "m_states") as System.Collections.IList;
                var names = new List<string>();
                if (states != null)
                    foreach (var st in states)
                    {
                        var gen = GetObj(st, "m_generator");
                        names.Add($"{GetObj(st, "m_stateId")}:{GetStr(st, "m_name")}->{gen?.GetType().Name}({GetStr(gen, "m_name")})");
                    }
                Console.WriteLine($"SM name='{nm}' start={GetObj(sm, "m_startStateId")} states=[{string.Join(" | ", names)}]");
            }
            void DumpGen(object? g, int depth, HashSet<object> seen)
            {
                if (g == null || depth > 6 || !seen.Add(g)) return;
                var pad = new string(' ', depth * 2);
                var tn = g.GetType().Name;
                var extra = "";
                if (tn == "hkbClipGenerator") extra = " anim=" + GetStr(g, "m_animationName") + " mode=" + GetObj(g, "m_mode") + " flags=" + GetObj(g, "m_flags") + " start=" + GetObj(g, "m_startTime") + " speed=" + GetObj(g, "m_playbackSpeed") + " enforced=" + GetObj(g, "m_enforcedDuration") + " internalId=" + GetObj(g, "m_animationInternalId") + " cropStart=" + GetObj(g, "m_cropStartAmountLocalTime") + " cropEnd=" + GetObj(g, "m_cropEndAmountLocalTime") + " userPartition=" + GetObj(g, "m_userPartitionMask") + " triggers=" + (GetObj(g, "m_triggers") != null);
                else if (tn == "hkbScriptGenerator") extra = " pre=" + GetStr(g, "m_onPreUpdateScript") + " act=" + GetStr(g, "m_onActivateScript");
                else if (tn == "CustomManualSelectorGenerator") extra = " animId=" + GetObj(g, "m_animId") + " offset=" + GetObj(g, "m_offsetType") + " endEvent=" + GetObj(g, "m_animeEndEventType") + " enableScript=" + GetObj(g, "m_enableScript") + " enableTae=" + GetObj(g, "m_enableTae") + " changeType=" + GetObj(g, "m_changeTypeOfSelectedIndexAfterActivate") + " isBasePose=" + GetObj(g, "m_isBasePoseAnim") + " additiveType=" + GetObj(g, "m_additiveType") + " checkSlot=" + GetObj(g, "m_checkAnimEndSlotNo");
                Console.WriteLine($"GEN {pad}{tn}({GetStr(g, "m_name")}){extra}");
                if (g is Havok.hk2018.hkbStateMachine sm && sm.m_states != null)
                    foreach (var st in sm.m_states) if (st != null) { Console.WriteLine($"GEN {pad} state {st.m_stateId}:{st.m_name}"); DumpGen(st.m_generator, depth + 2, seen); }
                if (g is Havok.hk2018.hkbBlenderGenerator bg2 && bg2.m_children != null)
                    foreach (var c in bg2.m_children) if (c != null) DumpGen(c.m_generator, depth + 1, seen);
                if (g is Havok.hk2018.hkbScriptGenerator sg && sg.m_child != null) DumpGen(sg.m_child, depth + 1, seen);
                if (g is Havok.hk2018.hkbModifierGenerator mg && mg.m_generator != null) DumpGen(mg.m_generator, depth + 1, seen);
                if (g is Havok.hk2018.hkbLayerGenerator lg && lg.m_layers != null)
                    foreach (var l in lg.m_layers) if (l != null) DumpGen(l.m_generator, depth + 1, seen);
                if (g is Havok.hk2018.hkbManualSelectorGenerator msg && msg.m_generators != null)
                    foreach (var c in msg.m_generators) DumpGen(c, depth + 1, seen);
                if (g is Havok.hk2018.CustomManualSelectorGenerator cmsg && cmsg.m_generators != null)
                    foreach (var c in cmsg.m_generators) DumpGen(c, depth + 1, seen);
            }
            var eventNames = Objects.FirstOrDefault(o => o.GetType().Name == "hkbBehaviorGraphStringData");
            var evList = eventNames != null ? GetList(eventNames, "m_eventNames") : new List<string>();
            string EvName(int id) => id >= 0 && id < evList.Count ? evList[id] : "?";
            void DumpTransitions(object smObj)
            {
                var name = GetStr(smObj, "m_name");
                var wtr = GetObj(smObj, "m_wildcardTransitions");
                var wtlist = wtr != null ? GetObj(wtr, "m_transitions") as System.Collections.IList : null;
                if (wtlist != null && wtlist.Count > 0)
                {
                    Console.WriteLine($"SMTRANS {name} WILDCARD fromAny:");
                    foreach (var t in wtlist)
                        if (t != null) Console.WriteLine($"  WTRANS ev={GetObj(t, "m_eventId")}({EvName(Convert.ToInt32(GetObj(t, "m_eventId")))}) to={GetObj(t, "m_toStateId")} flags={GetObj(t, "m_flags")}");
                }
                if (GetObj(smObj, "m_states") is System.Collections.IList sts)
                    foreach (var st in sts)
                    {
                        if (st == null) continue;
                        var trObj = GetObj(st, "m_transitions");
                        if (trObj == null) continue;
                        var tlist = GetObj(trObj, "m_transitions") as System.Collections.IList;
                        if (tlist == null) continue;
                        Console.WriteLine($"SMTRANS {name} state {GetObj(st, "m_stateId")}:{GetStr(st, "m_name")} transitions={tlist.Count}");
                        foreach (var t in tlist)
                            if (t != null) Console.WriteLine($"  TRANS ev={GetObj(t, "m_eventId")}({EvName(Convert.ToInt32(GetObj(t, "m_eventId")))} ) to={GetObj(t, "m_toStateId")} flags={GetObj(t, "m_flags")}");
                    }
            }
            foreach (var smx in Objects.Where(o => o.GetType().Name == "hkbStateMachine"))
            {
                var nm = GetStr(smx, "m_name");
                if (nm == "Damage_SM" || nm == "Master_SM") { DumpTransitions(smx); continue; }
                if (smx is Havok.hk2018.hkbStateMachine smq)
                {
                    void CheckTrans(string where, System.Collections.Generic.IEnumerable<Havok.hk2018.hkbStateMachine.TransitionInfo> tsi)
                    {
                        foreach (var t in tsi)
                        {
                            var en = EvName(t.m_eventId);
                            if (en.Contains("Damage") || en.Contains("Blend") || t.m_eventId >= 640 && t.m_eventId <= 760)
                                Console.WriteLine($"OTHERTRANS {nm} {where}: ev={t.m_eventId}({en}) to={t.m_toStateId} flags={t.m_flags}");
                        }
                    }
                    if (smq.m_wildcardTransitions != null) CheckTrans("WILDCARD", smq.m_wildcardTransitions.m_transitions);
                    if (smq.m_states != null)
                        foreach (var st in smq.m_states)
                            if (st?.m_transitions != null) CheckTrans($"state {st.m_stateId}:{st.m_name}", st.m_transitions.m_transitions);
                }
            }
            var focus = Environment.GetEnvironmentVariable("BEH_FOCUS");
            if (!string.IsNullOrEmpty(focus))
            {
                var toks = focus.Split(',', StringSplitOptions.RemoveEmptyEntries);
                foreach (var smf in Objects.Where(o => o.GetType().Name == "hkbStateMachine"))
                {
                    var nm = GetStr(smf, "m_name");
                    if (!toks.Any(t => nm.Contains(t, StringComparison.OrdinalIgnoreCase))) continue;
                    Console.WriteLine($"######## FOCUS SM {nm}");
                    DumpTransitions(smf);
                    if (GetObj(smf, "m_states") is System.Collections.IList fsts)
                        foreach (var st in fsts)
                        {
                            if (st == null) continue;
                            Console.WriteLine($"===FOCUSSTATE {nm}::{GetObj(st, "m_stateId")}:{GetStr(st, "m_name")}");
                            DumpGen(GetObj(st, "m_generator"), 1, new HashSet<object>(ReferenceEqualityComparer.Instance));
                        }
                }
            }
            foreach (var sm2 in Objects.Where(o => o.GetType().Name == "hkbStateMachine" && GetStr(o, "m_name") == "Damage_SM"))
            {
                var states = GetObj(sm2, "m_states") as System.Collections.IList;
                if (states != null)
                    foreach (var st in states)
                    {
                        Console.WriteLine($"===STATE {GetObj(st, "m_name")} id={GetObj(st, "m_stateId")}");
                        DumpGen(GetObj(st, "m_generator"), 1, new HashSet<object>(ReferenceEqualityComparer.Instance));
                    }
            }
            foreach (var lg in Objects.Where(o => o.GetType().Name == "hkbLayerGenerator"))
            {
                Console.WriteLine($"LAYERGEN name='{GetStr(lg, "m_name")}' layers={((lg as Havok.hk2018.hkbLayerGenerator)?.m_layers?.Count ?? -1)}");
                if (lg is Havok.hk2018.hkbLayerGenerator lgg && lgg.m_layers != null)
                    foreach (var l in lgg.m_layers) Console.WriteLine($"  LAYER gen={l?.m_generator?.GetType().Name}({GetStr(l?.m_generator, "m_name")}) useMotion={l?.m_useMotion}");
            }
            var varnames = new List<string>();
            var sd2 = Objects.FirstOrDefault(o => o.GetType().Name == "hkbBehaviorGraphStringData");
            if (sd2 != null) varnames = GetList(sd2, "m_variableNames");
            foreach (var bg in Objects.Where(o => o.GetType().Name == "hkbBlenderGenerator"))
            {
                var nm = GetStr(bg, "m_name");
                if (!nm.Contains("Damage") && !nm.Contains("ThrowCounter") && !nm.Contains("Master") && !nm.Contains("Blend")) continue;
                var ch = GetObj(bg, "m_children") as System.Collections.IList;
                var cs = new List<string>();
                if (ch != null)
                    foreach (var c in ch)
                    {
                        var gen = GetObj(c, "m_generator");
                        var vb = GetObj(c, "m_variableBindingSet");
                        var vbdesc = "";
                        if (vb != null)
                        {
                            var parts = new List<string>();
                            var bl = GetObj(vb, "m_bindings") as System.Collections.IList;
                            if (bl != null)
                                foreach (var b in bl)
                                {
                                    var mp = GetObj(b, "m_memberPath");
                                    var vi = Convert.ToInt32(GetObj(b, "m_variableIndex"));
                                    var bi = GetObj(b, "m_bitIndex");
                                    parts.Add($"{mp}=var[{vi}]{(vi >= 0 && vi < varnames.Count ? "(" + varnames[vi] + ")" : "")} bit={bi}");
                                }
                            vbdesc = "{" + string.Join(";", parts) + "}";
                        }
                        cs.Add($"{gen?.GetType().Name}({GetStr(gen, "m_name")})[{GetStr(gen, "m_animationName")}] w={GetObj(c, "m_weight")} bind={vbdesc}");
                    }
                Console.WriteLine($"BLEND name='{nm}' flags={GetObj(bg, "m_flags")} subtractLast={GetObj(bg, "m_subtractLastChild")} blendVar={GetObj(bg, "m_blendParameter")} children=[{string.Join(" | ", cs)}]");
            }
        }
        foreach (var l in lines.Skip(1).Take(8)) Console.WriteLine(l);
    }

    static object? GetObj(object o, string field)
    {
        var f = o.GetType().GetField(field, BindingFlags.Public | BindingFlags.Instance);
        return f?.GetValue(o);
    }

    static string GetStr(object o, string field) => GetObj(o, field) as string ?? "";

    static List<string> GetList(object o, string field)
    {
        var result = new List<string>();
        if (GetObj(o, field) is IEnumerable e)
            foreach (var it in e) result.Add(it?.ToString() ?? "");
        return result;
    }

    static void BuildParents()
    {
        foreach (var o in Objects)
            foreach (var child in Children(o))
            {
                if (child == null || ReferenceEquals(child, o)) continue;
                if (!Parents.ContainsKey(child)) Parents[child] = o;
            }
    }

    static IEnumerable<object> Children(object o)
    {
        if (o == null) yield break;
        foreach (var f in o.GetType().GetFields(BindingFlags.Public | BindingFlags.Instance))
        {
            object? v;
            try { v = f.GetValue(o); } catch { continue; }
            if (v == null || v is string || v.GetType().IsPrimitive || v.GetType().IsEnum) continue;
            if (v is IHavokObject ho) { yield return ho; continue; }
            if (v is IEnumerable e)
                foreach (var it in e) if (it is IHavokObject ho2) yield return ho2;
        }
    }
}
