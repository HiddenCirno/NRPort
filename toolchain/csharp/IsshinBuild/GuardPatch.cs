using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Havok;
using Havok.Formats.Tagfile;
using hk2018 = Havok.hk2018;

static class GuardPatchTool
{
    static List<object> Load(string path, out hk2018.hkRootLevelContainer root,
        out hk2018.hkbBehaviorGraphStringData sd, out hk2018.hkbBehaviorGraphData data)
    {
        var bytes = File.ReadAllBytes(path);
        var ser = new HavokTagfileSerializer(hk2018.ClassSet.For(HavokProfile.NR), TagfileDialect.Hk2018);
        var objs = ser.ReadAllObjects(bytes).ToList();
        root = objs.OfType<hk2018.hkRootLevelContainer>().First();
        sd = objs.OfType<hk2018.hkbBehaviorGraphStringData>().First();
        data = objs.OfType<hk2018.hkbBehaviorGraphData>().First();
        return objs;
    }

    public static void Inspect(string[] args)
    {
        if (args.Length < 3)
        {
            Console.WriteLine("usage: guardinspect <hkx> <smName>");
            return;
        }
        var objs = Load(args[1], out _, out var sd, out var data);
        string smName = args[2];
        var sm = objs.OfType<hk2018.hkbStateMachine>().FirstOrDefault(x => x.m_name == smName);
        if (sm == null) { Console.WriteLine("SM not found " + smName); return; }
        string Ev(int id) => id >= 0 && id < sd.m_eventNames.Count ? $"{id}:{sd.m_eventNames[id]}" : $"{id}:?";
        Console.WriteLine($"objects={objs.Count} events={sd.m_eventNames.Count} eventInfos={data.m_eventInfos.Count} vars={sd.m_variableNames.Count} anims={sd.m_animationNames.Count}");
        Console.WriteLine($"SM {smName} start={sm.m_startStateId} selfMode={sm.m_selfTransitionMode} maxSim={sm.m_maxSimultaneousTransitions}");
        Console.WriteLine("STATES:");
        foreach (var st in sm.m_states.Where(x => x != null).OrderBy(x => x!.m_stateId))
        {
            var enter = st!.m_enterNotifyEvents?.m_events ?? new List<hk2018.hkbEventProperty>();
            var exit = st.m_exitNotifyEvents?.m_events ?? new List<hk2018.hkbEventProperty>();
            string enterS = string.Join(",", enter.Select(e => Ev(e.m_id)));
            string exitS = string.Join(",", exit.Select(e => Ev(e.m_id)));
            var trans = st.m_transitions?.m_transitions ?? new List<hk2018.hkbStateMachine.TransitionInfo>();
            string transS = string.Join(";", trans.Where(t => t != null).Select(t => $"{Ev(t.m_eventId)}->{t.m_toStateId} flags={t.m_flags} tr={(t.m_transition == null ? "null" : t.m_transition.GetType().Name)}({((t.m_transition as hk2018.hkbGenerator)?.m_name) ?? ""})"));
            var gen = st.m_generator;
            Console.WriteLine($"  state {st.m_stateId} '{st.m_name}' gen={gen?.GetType().Name}({(gen as hk2018.hkbGenerator)?.m_name}) prob={st.m_probability} enable={st.m_enable} enter=[{enterS}] exit=[{exitS}] trans=[{transS}]");
            DumpGen(st.m_generator, 4);
        }
        Console.WriteLine("WILDCARD:");
        if (sm.m_wildcardTransitions?.m_transitions != null)
            foreach (var t in sm.m_wildcardTransitions.m_transitions)
                if (t != null)
                    Console.WriteLine($"  {Ev(t.m_eventId)} -> state {t.m_toStateId} flags={t.m_flags} tr={(t.m_transition == null ? "null" : t.m_transition.GetType().Name)}({((t.m_transition as hk2018.hkbGenerator)?.m_name) ?? ""})");
        Console.WriteLine("GUARD EVENTS:");
        for (int i = 0; i < sd.m_eventNames.Count; i++)
        {
            string n = sd.m_eventNames[i] ?? "";
            if (n.Contains("Guard", StringComparison.OrdinalIgnoreCase) || n.Contains("Parry", StringComparison.OrdinalIgnoreCase) || n.Contains("JustGuard", StringComparison.OrdinalIgnoreCase) || n.Contains("Bound", StringComparison.OrdinalIgnoreCase))
                Console.WriteLine($"  ev {i}: {n} infoFlags={(i < data.m_eventInfos.Count ? data.m_eventInfos[i]?.m_flags.ToString() : "?")}");
        }
    }

    // guarddirpatch <in.hkx> <out.hkx>
    // Adds source-direction guard/parry reaction states + events to Guard_SM while
    // keeping all NR generic GuardDamageSmall/Middle/Large states as fallback.
    public static void Run(string[] args)
    {
        if (args.Length < 3)
        {
            Console.WriteLine("usage: guarddirpatch <in.hkx> <out.hkx>");
            return;
        }
        string inPath = args[1], outPath = args[2];
        var bytes = File.ReadAllBytes(inPath);
        var ser = new HavokTagfileSerializer(hk2018.ClassSet.For(HavokProfile.NR), TagfileDialect.Hk2018);
        var objs = ser.ReadAllObjects(bytes).ToList();
        var root = objs.OfType<hk2018.hkRootLevelContainer>().First();
        var sd = objs.OfType<hk2018.hkbBehaviorGraphStringData>().First();
        var data = objs.OfType<hk2018.hkbBehaviorGraphData>().First();
        var guardSm = objs.OfType<hk2018.hkbStateMachine>().FirstOrDefault(x => x.m_name == "Guard_SM")
            ?? throw new Exception("Guard_SM not found");
        var guardIdle = guardSm.m_states.FirstOrDefault(s => s != null && s.m_name == "GuardIdle")
            ?? throw new Exception("GuardIdle not found");
        var templateState = guardSm.m_states.FirstOrDefault(s => s != null && s.m_name == "GuardDamageLarge")
            ?? throw new Exception("template GuardDamageLarge not found");
        var wildcardTemplate = guardSm.m_wildcardTransitions?.m_transitions
            .FirstOrDefault(t => t != null && sd.m_eventNames[t.m_eventId] == "W_GuardDamageLarge")
            ?? throw new Exception("template wildcard W_GuardDamageLarge not found");
        int idleStateId = guardIdle.m_stateId;
        int nextStateId = guardSm.m_states.Where(s => s != null).Max(s => s!.m_stateId) + 1;
        if (nextStateId <= 119) nextStateId = 120;

        int AddEvent(string name)
        {
            for (int i = 0; i < sd.m_eventNames.Count; i++)
                if (string.Equals(sd.m_eventNames[i], name, StringComparison.Ordinal)) return i;
            sd.m_eventNames.Add(name);
            data.m_eventInfos.Add(new hk2018.hkbEventInfo { m_flags = 0 });
            int idx = sd.m_eventNames.Count - 1;
            Console.WriteLine($"  + event[{idx}] = {name}");
            return idx;
        }

        int EnsureAnimPath(string animName)
        {
            for (int i = 0; i < sd.m_animationNames.Count; i++)
            {
                var n = (sd.m_animationNames[i] ?? "").Replace('\\', '/');
                if (n.EndsWith("/" + animName + ".hkx", StringComparison.OrdinalIgnoreCase)) return i;
            }
            string path = @"..\..\..\..\..\Model\chr\c6390\hkx\" + animName + ".hkx";
            sd.m_animationNames.Add(path);
            int idx = sd.m_animationNames.Count - 1;
            Console.WriteLine($"  + animString[{idx}] = {path}");
            return idx;
        }

        // Source-state -> source clip/TAE id and wildcard event name.
        var specs = new (string state, int animId, string anim, string ev)[]
        {
            ("GuardDamageSmall_RighttoLeft", 8500, "a000_008500", "W_GuardDamageSmall_RighttoLeft"),
            ("GuardDamageSmall_LefttoRight", 8501, "a000_008501", "W_GuardDamageSmall_LefttoRight"),
            ("GuardDamageLarge_RighttoLeft", 8510, "a000_008510", "W_GuardDamageLarge_RighttoLeft"),
            ("GuardDamageLarge_LefttoRight", 8511, "a000_008511", "W_GuardDamageLarge_LefttoRight"),
            ("JustGuardDamage_RighttoLeft", 8400, "a000_008400", "W_JustGuardDamage_RighttoLeft"),
            ("JustGuardDamage_LefttoRight", 8401, "a000_008401", "W_JustGuardDamage_LefttoRight"),
            ("GuardBreakRight", 8550, "a000_008550", "W_GuardBreakRight"),
            ("GuardBreakLeft", 8551, "a000_008551", "W_GuardBreakLeft"),
        };

        if (!guardSm.m_wildcardTransitions!.m_transitions.Any()) throw new Exception("Guard_SM wildcard transitions empty");
        foreach (var spec in specs)
        {
            var cloner = new Cloner();
            if (guardSm.m_states.Any(s => s != null && s.m_name == spec.state))
            {
                Console.WriteLine($"  SKIP existing state {spec.state}");
                continue;
            }
            int stateId = nextStateId++;
            var state = (hk2018.hkbStateMachine.StateInfo)cloner.Clone(templateState)!;
            state.m_stateId = stateId;
            state.m_name = spec.state;
            int animIdx = EnsureAnimPath(spec.anim);
            var cmsg = state.m_generator as hk2018.CustomManualSelectorGenerator;
            if (cmsg == null)
            {
                var wrapper = state.m_generator as hk2018.hkbManualSelectorGenerator;
                if (wrapper?.m_generators != null && wrapper.m_generators.Count > 0)
                    cmsg = wrapper.m_generators[0] as hk2018.CustomManualSelectorGenerator;
            }
            if (cmsg == null) throw new Exception($"no CMSG in cloned state for {spec.state}");
            cmsg.m_name = spec.state + "_CMSG";
            cmsg.m_animId = spec.animId;
            cmsg.m_animeEndEventType = hk2018.CustomManualSelectorGenerator.AnimeEndEventType.FireNextStateEvent;
            cmsg.m_enableScript = true;
            cmsg.m_enableTae = true;
            cmsg.m_changeTypeOfSelectedIndexAfterActivate = hk2018.CustomManualSelectorGenerator.ChangeTypeOfSelectedIndexAfterActivate.SELF_TRANSITION;
            cmsg.m_isBasePoseAnim = true;
            int patchedClips = 0;
            foreach (var g in cmsg.m_generators)
            {
                if (g is hk2018.hkbClipGenerator clip)
                {
                    clip.m_animationName = spec.anim;
                    clip.m_animationInternalId = (short)animIdx;
                    clip.m_mode = hk2018.hkbClipGenerator.PlaybackMode.MODE_SINGLE_PLAY;
                    clip.m_startTime = 0f;
                    clip.m_playbackSpeed = 1f;
                    clip.m_name = spec.anim + "_hkx_AutoSet_00";
                    patchedClips++;
                }
            }
            if (patchedClips == 0) throw new Exception($"no clip generator in cloned state for {spec.state}");
            // end-of-clip transition -> GuardIdle
            var endEvName = spec.state + "_to_GuardIdle";
            int endEv = AddEvent(endEvName);
            if (state.m_transitions != null && state.m_transitions.m_transitions.Count > 0)
            {
                var tr = state.m_transitions.m_transitions[0]!;
                tr.m_eventId = endEv;
                tr.m_toStateId = idleStateId;
            }
            else
            {
                var tr = (hk2018.hkbStateMachine.TransitionInfo)new Cloner().Clone(templateState.m_transitions!.m_transitions[0]!)!;
                tr.m_eventId = endEv;
                tr.m_toStateId = idleStateId;
                state.m_transitions = new hk2018.hkbStateMachine.TransitionInfoArray();
                state.m_transitions.m_transitions.Add(tr);
            }
            guardSm.m_states.Add(state);
            // wildcard trigger from anywhere in Guard_SM
            int wildEv = AddEvent(spec.ev);
            var wt = (hk2018.hkbStateMachine.TransitionInfo)new Cloner().Clone(wildcardTemplate)!;
            wt.m_eventId = wildEv;
            wt.m_toStateId = stateId;
            guardSm.m_wildcardTransitions.m_transitions.Add(wt);
            Console.WriteLine($"  + state {stateId} '{spec.state}' animId={spec.animId} clip={spec.anim} wild={spec.ev}({wildEv}) end={endEvName}({endEv})");
        }

        var outSer = new HavokTagfileSerializer(hk2018.ClassSet.For(HavokProfile.NR), TagfileDialect.Hk2018);
        var outBytes = outSer.Write(root);
        File.WriteAllBytes(outPath, outBytes);
        Console.WriteLine($"wrote {outPath} bytes={outBytes.Length}");

        // readback verification
        var backObjs = new HavokTagfileSerializer(hk2018.ClassSet.For(HavokProfile.NR), TagfileDialect.Hk2018).ReadAllObjects(outBytes).ToList();
        var backSd = backObjs.OfType<hk2018.hkbBehaviorGraphStringData>().First();
        var backData = backObjs.OfType<hk2018.hkbBehaviorGraphData>().First();
        var backGuard = backObjs.OfType<hk2018.hkbStateMachine>().First(x => x.m_name == "Guard_SM");
        Console.WriteLine($"readback events={backSd.m_eventNames.Count} eventInfos={backData.m_eventInfos.Count} guardStates={backGuard.m_states.Count} wildcards={backGuard.m_wildcardTransitions?.m_transitions.Count}");
        foreach (var spec in specs)
        {
            var st = backGuard.m_states.FirstOrDefault(s => s != null && s.m_name == spec.state);
            if (st == null) throw new Exception("readback missing state " + spec.state);
            var cmsg = st.m_generator as hk2018.CustomManualSelectorGenerator;
            if (cmsg == null) throw new Exception("readback CMSG missing " + spec.state);
            var clip = cmsg.m_generators.OfType<hk2018.hkbClipGenerator>().FirstOrDefault();
            if (clip == null || clip.m_animationName != spec.anim || cmsg.m_animId != spec.animId)
                throw new Exception($"readback clip mismatch {spec.state}: {clip?.m_animationName} animId={cmsg.m_animId}");
            if (!backGuard.m_wildcardTransitions!.m_transitions.Any(t => t != null && backSd.m_eventNames[t.m_eventId] == spec.ev && t.m_toStateId == st.m_stateId))
                throw new Exception("readback wildcard missing " + spec.ev);
            Console.WriteLine($"  readback OK {st.m_stateId} {spec.state} anim={clip.m_animationName} animId={cmsg.m_animId} internal={clip.m_animationInternalId}");
        }
    }

    static void DumpGen(hk2018.hkbGenerator? g, int indent)
    {
        if (g == null) return;
        string pad = new string(' ', indent);
        string extra = "";
        if (g is hk2018.hkbClipGenerator c)
            extra = $" anim={c.m_animationName} internal={c.m_animationInternalId} mode={c.m_mode} start={c.m_startTime} speed={c.m_playbackSpeed} flags={c.m_flags}";
        else if (g is hk2018.CustomManualSelectorGenerator cmsg)
            extra = $" animId={cmsg.m_animId} offset={cmsg.m_offsetType} endEvent={cmsg.m_animeEndEventType} enableScript={cmsg.m_enableScript} enableTae={cmsg.m_enableTae} change={cmsg.m_changeTypeOfSelectedIndexAfterActivate} gens={cmsg.m_generators.Count}";
        else if (g is hk2018.hkbManualSelectorGenerator msg)
            extra = $" selected={msg.m_selectedGeneratorIndex} gens={msg.m_generators.Count} endOfClipEventId={msg.m_endOfClipEventId} sentOnClipEnd={msg.m_sentOnClipEnd?.m_id}";
        else if (g is hk2018.hkbStateMachine sm)
            extra = $" states={sm.m_states.Count}";
        else if (g is hk2018.hkbBlenderGenerator bg)
            extra = $" children={bg.m_children.Count}";
        else if (g is hk2018.hkbModifierGenerator mg)
            extra = $" gen={mg.m_generator?.GetType().Name}({(mg.m_generator as hk2018.hkbGenerator)?.m_name})";
        Console.WriteLine($"{pad}{g.GetType().Name}({g.m_name}){extra}");
        if (g is hk2018.CustomManualSelectorGenerator c2)
            foreach (var x in c2.m_generators) DumpGen(x, indent + 2);
        else if (g is hk2018.hkbManualSelectorGenerator m2)
            foreach (var x in m2.m_generators) DumpGen(x, indent + 2);
        else if (g is hk2018.hkbModifierGenerator mg2)
            DumpGen(mg2.m_generator, indent + 2);
        else if (g is hk2018.hkbBlenderGenerator bg2)
            foreach (var ch in bg2.m_children) DumpGen(ch?.m_generator, indent + 2);
        else if (g is hk2018.hkbStateMachine sm2)
            foreach (var st in sm2.m_states) if (st != null) DumpGen(st.m_generator, indent + 2);
    }

    // Cloner copied from GuardMerge (kept local so this tool is self-contained).
    class Cloner
    {
        public readonly Dictionary<object, object> Map = new(ReferenceEqualityComparer.Instance);

        public object? Clone(object? src)
        {
            if (src == null) return null;
            var t = src.GetType();
            if (t.IsPrimitive || t.IsEnum || t == typeof(string) || t.IsValueType) return src;
            if (!(t.FullName ?? "").StartsWith("Havok.hk2018.")) return src;
            if (Map.TryGetValue(src, out var ex)) return ex;
            var dst = Activator.CreateInstance(t);
            if (dst == null) return src;
            Map[src] = dst;
            foreach (var f in t.GetFields(BindingFlags.Public | BindingFlags.Instance))
            {
                if (f.IsInitOnly) continue;
                object? val;
                try { val = f.GetValue(src); } catch { continue; }
                f.SetValue(dst, CloneValue(val, f.FieldType));
            }
            return dst;
        }

        object? CloneValue(object? val, Type fieldType)
        {
            if (val == null) return null;
            if (val is string || val.GetType().IsValueType) return val;
            if (val is IList list)
            {
                var rt = val.GetType();
                if (rt.IsGenericType)
                {
                    var elemT = rt.GetGenericArguments()[0];
                    var newList = (IList)Activator.CreateInstance(rt)!;
                    foreach (var item in list)
                        newList.Add(CloneValue(item, elemT));
                    return newList;
                }
                return list;
            }
            if (val is Array arr)
            {
                var elemT = arr.GetType().GetElementType() ?? typeof(object);
                var dst = Array.CreateInstance(elemT, arr.Length);
                for (int i = 0; i < arr.Length; i++) dst.SetValue(CloneValue(arr.GetValue(i), elemT), i);
                return dst;
            }
            return Clone(val);
        }
    }
}
