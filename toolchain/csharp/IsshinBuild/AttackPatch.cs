using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Havok;
using Havok.Formats.Tagfile;
using hk2018 = Havok.hk2018;

static class AttackPatchTool
{
    // attackpatch <in.hkx> <out.hkx>
    // Adds Attack3041.. etc to Attack_SM cloned from Attack3000 + W_Attack#### wildcards.
    public static void Run(string[] args)
    {
        if (args.Length < 3) { Console.WriteLine("usage: attackpatch <in.hkx> <out.hkx>"); return; }
        string inPath = args[1], outPath = args[2];
        var ids = new int[] { 3041, 3044, 3045, 3046, 3048, 3049, 3050, 3060, 3070, 3071, 3072, 3075, 3076, 3077, 3083, 5200, 5201, 5202, 5203 };
        var bytes = File.ReadAllBytes(inPath);
        var ser = new HavokTagfileSerializer(hk2018.ClassSet.For(HavokProfile.NR), TagfileDialect.Hk2018);
        var objs = ser.ReadAllObjects(bytes).ToList();
        var root = objs.OfType<hk2018.hkRootLevelContainer>().First();
        var sd = objs.OfType<hk2018.hkbBehaviorGraphStringData>().First();
        var data = objs.OfType<hk2018.hkbBehaviorGraphData>().First();
        var attackSm = objs.OfType<hk2018.hkbStateMachine>().FirstOrDefault(x => x.m_name == "Attack_SM")
            ?? throw new Exception("Attack_SM not found");
        var templateState = attackSm.m_states.FirstOrDefault(s => s != null && s.m_name == "Attack3000")
            ?? throw new Exception("template Attack3000 not found");
        var wildcardTemplate = attackSm.m_wildcardTransitions?.m_transitions
            .FirstOrDefault(t => t != null && sd.m_eventNames[t.m_eventId] == "W_Attack3000")
            ?? throw new Exception("template W_Attack3000 wildcard not found");
        int nextStateId = attackSm.m_states.Where(s => s != null).Max(s => s!.m_stateId) + 1;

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

        foreach (var id in ids)
        {
            string animName = "a000_" + id.ToString("D6");
            string stateName = "Attack" + id;
            if (attackSm.m_states.Any(s => s != null && s.m_name == stateName))
            {
                Console.WriteLine($"  SKIP existing state {stateName}");
                continue;
            }
            var cloner = new AttackCloner();
            int stateId = nextStateId++;
            var state = (hk2018.hkbStateMachine.StateInfo)cloner.Clone(templateState)!;
            state.m_stateId = stateId;
            state.m_name = stateName;
            int animIdx = EnsureAnimPath(animName);
            var cmsg = state.m_generator as hk2018.CustomManualSelectorGenerator;
            if (cmsg == null) throw new Exception("no CMSG in template state");
            cmsg.m_name = stateName + "_CMSG";
            cmsg.m_animId = id;
            cmsg.m_animeEndEventType = hk2018.CustomManualSelectorGenerator.AnimeEndEventType.FireIdleEvent;
            cmsg.m_enableScript = true;
            cmsg.m_enableTae = true;
            cmsg.m_changeTypeOfSelectedIndexAfterActivate = hk2018.CustomManualSelectorGenerator.ChangeTypeOfSelectedIndexAfterActivate.SELF_TRANSITION;
            cmsg.m_isBasePoseAnim = true;
            int patchedClips = 0;
            foreach (var g in cmsg.m_generators)
            {
                if (g is hk2018.hkbClipGenerator clip)
                {
                    clip.m_animationName = animName;
                    clip.m_animationInternalId = (short)animIdx;
                    clip.m_mode = hk2018.hkbClipGenerator.PlaybackMode.MODE_SINGLE_PLAY;
                    clip.m_startTime = 0f;
                    clip.m_playbackSpeed = 1f;
                    clip.m_name = animName + "_hkx_AutoSet_00";
                    patchedClips++;
                }
            }
            if (patchedClips == 0) throw new Exception($"no clip generator for {stateName}");
            attackSm.m_states.Add(state);
            string evName = "W_Attack" + id;
            int ev = AddEvent(evName);
            var wt = (hk2018.hkbStateMachine.TransitionInfo)new AttackCloner().Clone(wildcardTemplate)!;
            wt.m_eventId = ev;
            wt.m_toStateId = stateId;
            attackSm.m_wildcardTransitions!.m_transitions.Add(wt);
            Console.WriteLine($"  + state {stateId} '{stateName}' anim={animName} wild={evName}({ev})");
        }

        bool probeA = Environment.GetEnvironmentVariable("ISSHIN_PROBE_A") == "1";
        bool probeB = Environment.GetEnvironmentVariable("ISSHIN_PROBE_B") == "1";
        if (probeA)
        {
            var st43 = attackSm.m_states.FirstOrDefault(s => s != null && s.m_name == "Attack3039") ?? throw new Exception("Attack3039 not found");
            var wt = attackSm.m_wildcardTransitions!.m_transitions.FirstOrDefault(t => t != null && sd.m_eventNames[t.m_eventId] == "W_Attack3041") ?? throw new Exception("W_Attack3041 wildcard missing");
            wt.m_toStateId = st43.m_stateId;
            Console.WriteLine($"PROBE_A: W_Attack3041 -> Attack3039 state {st43.m_stateId}");
        }
        if (probeB)
        {
            var st57 = attackSm.m_states.FirstOrDefault(s => s != null && s.m_name == "Attack3041") ?? throw new Exception("Attack3041 state missing");
            var wt39 = attackSm.m_wildcardTransitions!.m_transitions.FirstOrDefault(t => t != null && sd.m_eventNames[t.m_eventId] == "W_Attack3039") ?? throw new Exception("W_Attack3039 wildcard missing");
            wt39.m_toStateId = st57.m_stateId;
            int removed = attackSm.m_wildcardTransitions.m_transitions.RemoveAll(t => t != null && sd.m_eventNames[t.m_eventId] == "W_Attack3041");
            Console.WriteLine($"PROBE_B: W_Attack3039 -> Attack3041 state {st57.m_stateId}; removed W_Attack3041 wildcards={removed}");
        }

        if (Environment.GetEnvironmentVariable("ISSHIN_DIAG_3039") == "1")
        {
            var st39 = attackSm.m_states.FirstOrDefault(s => s != null && s.m_name == "Attack3039") ?? throw new Exception("Attack3039 not found");
            var c39 = st39.m_generator as hk2018.CustomManualSelectorGenerator ?? throw new Exception("Attack3039 CMSG missing");
            int idx3041 = EnsureAnimPath("a000_003041");
            c39.m_animId = 3041;
            foreach (var g in c39.m_generators)
                if (g is hk2018.hkbClipGenerator c)
                {
                    c.m_animationName = "a000_003041";
                    c.m_animationInternalId = (short)idx3041;
                    c.m_mode = hk2018.hkbClipGenerator.PlaybackMode.MODE_SINGLE_PLAY;
                    c.m_name = "a000_003041_hkx_AutoSet_diag";
                }
            Console.WriteLine($"DIAG: Attack3039 now plays a000_003041 idx={idx3041}");
        }

        var outSer = new HavokTagfileSerializer(hk2018.ClassSet.For(HavokProfile.NR), TagfileDialect.Hk2018);
        var outBytes = outSer.Write(root);
        File.WriteAllBytes(outPath, outBytes);
        Console.WriteLine($"wrote {outPath} bytes={outBytes.Length}");

        var backObjs = new HavokTagfileSerializer(hk2018.ClassSet.For(HavokProfile.NR), TagfileDialect.Hk2018).ReadAllObjects(outBytes).ToList();
        var backSd = backObjs.OfType<hk2018.hkbBehaviorGraphStringData>().First();
        var backData = backObjs.OfType<hk2018.hkbBehaviorGraphData>().First();
        var backSm = backObjs.OfType<hk2018.hkbStateMachine>().First(x => x.m_name == "Attack_SM");
        Console.WriteLine($"readback events={backSd.m_eventNames.Count} eventInfos={backData.m_eventInfos.Count} attackStates={backSm.m_states.Count} wildcards={backSm.m_wildcardTransitions?.m_transitions.Count}");
        foreach (var id in ids)
        {
            var st = backSm.m_states.FirstOrDefault(s => s != null && s.m_name == "Attack" + id);
            if (st == null) throw new Exception("readback missing Attack" + id);
            var cmsg = st.m_generator as hk2018.CustomManualSelectorGenerator;
            var clip = cmsg?.m_generators.OfType<hk2018.hkbClipGenerator>().FirstOrDefault();
            if (cmsg == null || cmsg.m_animId != id || clip == null || clip.m_animationName != "a000_" + id.ToString("D6"))
                throw new Exception($"readback mismatch Attack{id}");
            if (!probeA && !probeB && !backSm.m_wildcardTransitions!.m_transitions.Any(t => t != null && backSd.m_eventNames[t.m_eventId] == "W_Attack" + id && t.m_toStateId == st.m_stateId))
                throw new Exception($"readback wildcard missing W_Attack{id}");
            Console.WriteLine($"  readback OK state {st.m_stateId} Attack{id} clip={clip.m_animationName} animId={cmsg.m_animId} internal={clip.m_animationInternalId}");
        }
    }

    class AttackCloner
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
            foreach (var f in t.GetFields(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance))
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
            if (val is System.Collections.IList list)
            {
                var rt = val.GetType();
                if (rt.IsGenericType)
                {
                    var elemT = rt.GetGenericArguments()[0];
                    var newList = (System.Collections.IList)Activator.CreateInstance(rt)!;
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
