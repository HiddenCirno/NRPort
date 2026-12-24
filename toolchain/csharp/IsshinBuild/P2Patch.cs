using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Havok;
using Havok.Formats.Tagfile;
using hk2018 = Havok.hk2018;

static class P2PatchTool
{
    public static void Run(string[] args)
    {
        if (args.Length < 3) { Console.WriteLine("usage: p2patch <in.hkx> <out.hkx>"); return; }
        string inPath = args[1], outPath = args[2];
        var bytes = File.ReadAllBytes(inPath);
        var ser = new HavokTagfileSerializer(hk2018.ClassSet.For(HavokProfile.NR), TagfileDialect.Hk2018);
        var objs = ser.ReadAllObjects(bytes).ToList();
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

        int EnsureAnimPath(string animName)
        {
            for (int i = 0; i < sd.m_animationNames.Count; i++)
            {
                var n = (sd.m_animationNames[i] ?? "").Replace('/', '\\');
                if (n.EndsWith("\\" + animName + ".hkx", StringComparison.OrdinalIgnoreCase)) return i;
            }
            string path = @"..\..\..\..\..\Model\chr\c6390\hkx\" + animName + ".hkx";
            sd.m_animationNames.Add(path);
            int idx = sd.m_animationNames.Count - 1;
            Console.WriteLine($"  + animString[{idx}] = {path}");
            return idx;
        }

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

        hk2018.hkbClipGenerator MakeA100Clip(hk2018.hkbClipGenerator srcClip, int baseId, int animIdx)
        {
            var cloner = new Cloner();
            var clip = (hk2018.hkbClipGenerator)cloner.Clone(srcClip)!;
            string animName = "a100_" + baseId.ToString("D6");
            clip.m_name = animName + "_hkx_AutoSet_00";
            clip.m_animationName = animName;
            clip.m_animationInternalId = (short)animIdx;
            // S4-B3.42: preserve the CMSG template clip playback mode (looping for
            // idle/walk/run/guard-idle states; single-play for attacks/turns/hits).
            clip.m_mode = srcClip.m_mode;
            clip.m_startTime = 0f;
            clip.m_playbackSpeed = 1f;
            return clip;
        }

        // Normalize a CMSG generator list to the source c5400 layout:
        // [a000, a100] (or [a100]) when an a100 variant exists; [a000] if not.
        // c6390 CMSGs inherited c2130 a001/a002 slots that c6390.anibnd does
        // not ship; with animIdOffset=100000000 the engine picks slot 1.
        int existingIds = 0, addedClips = 0;
        void NormalizeCmsg(hk2018.CustomManualSelectorGenerator cmsg, int id, bool addA100)
        {
            if (cmsg.m_generators == null) cmsg.m_generators = new List<hk2018.hkbGenerator?>();
            var oldGens = cmsg.m_generators.OfType<hk2018.hkbClipGenerator>().ToList();
            var tplClip = oldGens.FirstOrDefault(c => (c.m_animationName ?? "").StartsWith("a000_", StringComparison.OrdinalIgnoreCase))
                ?? oldGens.FirstOrDefault();
            if (tplClip == null && addA100)
                throw new Exception("no clip template in " + cmsg.m_name);
            var kept = new List<hk2018.hkbGenerator?>();
            if (tplClip != null) kept.Add(tplClip);
            string animName = "a100_" + id.ToString("D6");
            if (addA100)
            {
                int animIdx = EnsureAnimPath(animName);
                kept.Add(MakeA100Clip(tplClip ?? oldGens.FirstOrDefault()!, id, animIdx));
                addedClips++;
            }
            int removedGens = cmsg.m_generators.Count - kept.Count;
            cmsg.m_generators = kept;
            existingIds++;
            Console.WriteLine($"  + {cmsg.m_name} normalized gens [{tplClip?.m_animationName ?? "none"}{(addA100 ? ", " + animName : "")}] removed={removedGens}");
        }

        // Existing Attack/GuardAttack CMSGs (all duplicates included).
        foreach (int id in new[] { 3000,3001,3002,3003,3004,3005,3006,3007,3008,3009,
                     3010,3011,3012,3013,3014,3015,3016,3017,3018,3019,3020,3021,
                     3022,3023,3024,3025,3026,3027,3028,3029,3030,3031,3032,3060,
                     5201,5202,5203,3100,3102 })
        {
            string cmsgName = (id == 3100 || id == 3102) ? $"GuardAttack{id}_CMSG" : $"Attack{id}_CMSG";
            var matches = objs.OfType<hk2018.CustomManualSelectorGenerator>().Where(c => c.m_name == cmsgName).ToList();
            if (matches.Count == 0) { Console.WriteLine($"  WARN CMSG missing: {cmsgName}"); continue; }
            foreach (var cmsg in matches) NormalizeCmsg(cmsg, id, true);
        }

        // S4-B3.38: P2 idle / movement / guard / guard-hit states. Their source
        // c5400 a100 motion clips are mapped to c6390 animation IDs below.
        var extraStates = new (string Name, int Id, bool AddA100)[]
        {
            ("IdleDefault_CMSG", 0, true), ("Init_CMSG", 20, true), ("IdleBattle_CMSG", 20, true),
            ("WalkFrontBattle_CMSG", 2000, true), ("WalkBackBattle_CMSG", 2001, true),
            ("WalkLeftBattle_CMSG", 2002, true), ("WalkRightBattle_CMSG", 2003, true),
            ("ParallelMoveFront_CMSG", 2000, true), ("ParallelMoveBack_CMSG", 2001, true),
            ("ParallelMoveLeft_CMSG", 2002, true), ("ParallelMoveRight_CMSG", 2003, true),
            ("RunBattle_CMSG", 2100, true),
            ("TurnBattle_Left90_CMSG", 5000, true), ("TurnBattle_Right90_CMSG", 5001, true),
            ("TurnBattle_Left180_CMSG", 5002, true), ("TurnBattle_Right180_CMSG", 5003, true),
            ("GuardIdle_CMSG", 30, true), ("GuardStart_CMSG", 1100, true),
            ("GuardEnd_CMSG", 1101, true), ("GuardRun_CMSG", 2130, true),
            ("GuardWalkBack_CMSG", 2031, true), ("GuardWalkLeft_CMSG", 2032, true),
            ("GuardWalkRight_CMSG", 2033, true),
            ("TurnGuard_Left90_CMSG", 5020, true), ("TurnGuard_Right90_CMSG", 5021, true),
            ("TurnGuard_Left180_CMSG", 5022, true), ("TurnGuard_Right180_CMSG", 5023, true),
            ("GuardDamageSmall_LefttoRight_CMSG", 8501, true), ("GuardDamageSmall_RighttoLeft_CMSG", 8500, true),
            ("GuardDamageLarge_LefttoRight_CMSG", 8511, true), ("GuardDamageLarge_RighttoLeft_CMSG", 8510, true),
            ("GuardBreakLeft_CMSG", 8551, true), ("GuardBreakRight_CMSG", 8550, true),
            ("JustGuardDamage_LefttoRight_CMSG", 8401, true), ("JustGuardDamage_RighttoLeft_CMSG", 8400, true),
            ("GuardWalkFront_CMSG", 2030, false),
        };
        foreach (var (name, id, addA100) in extraStates)
        {
            var matches = objs.OfType<hk2018.CustomManualSelectorGenerator>().Where(c => c.m_name == name).ToList();
            if (matches.Count == 0) { Console.WriteLine($"  WARN extra CMSG missing: {name}"); continue; }
            foreach (var cmsg in matches) NormalizeCmsg(cmsg, id, addA100);
        }

        // Add missing P2-only attack states: 3055/3056/3065/3066/3090.
        foreach (int id in new[] { 3055, 3056, 3065, 3066, 3090 })
        {
            string stateName = "Attack" + id;
            if (attackSm.m_states.Any(s => s != null && s.m_name == stateName))
            {
                Console.WriteLine($"  SKIP existing state {stateName}");
                continue;
            }
            string animName = "a100_" + id.ToString("D6");
            int animIdx = EnsureAnimPath(animName);
            var tplCmsg = templateState.m_generator as hk2018.CustomManualSelectorGenerator
                ?? throw new Exception("template Attack3000 generator is not CMSG");
            var tplClip = tplCmsg.m_generators.OfType<hk2018.hkbClipGenerator>().FirstOrDefault()
                ?? throw new Exception("template CMSG has no clip");
            var cloner = new Cloner();
            int stateId = nextStateId++;
            var state = (hk2018.hkbStateMachine.StateInfo)cloner.Clone(templateState)!;
            state.m_stateId = stateId;
            state.m_name = stateName;
            var cmsg = (hk2018.CustomManualSelectorGenerator)cloner.Clone(tplCmsg)!;
            cmsg.m_name = stateName + "_CMSG";
            cmsg.m_animId = id;
            cmsg.m_animeEndEventType = hk2018.CustomManualSelectorGenerator.AnimeEndEventType.FireIdleEvent;
            cmsg.m_enableScript = true;
            cmsg.m_enableTae = true;
            cmsg.m_changeTypeOfSelectedIndexAfterActivate = hk2018.CustomManualSelectorGenerator.ChangeTypeOfSelectedIndexAfterActivate.SELF_TRANSITION;
            cmsg.m_isBasePoseAnim = true;
            cmsg.m_generators = new List<hk2018.hkbGenerator?> { MakeA100Clip(tplClip, id, animIdx) };
            state.m_generator = cmsg;
            attackSm.m_states.Add(state);
            string evName = "W_Attack" + id;
            int ev = AddEvent(evName);
            var wt = (hk2018.hkbStateMachine.TransitionInfo)new Cloner().Clone(wildcardTemplate)!;
            wt.m_eventId = ev;
            wt.m_toStateId = stateId;
            attackSm.m_wildcardTransitions!.m_transitions.Add(wt);
            Console.WriteLine($"  + state {stateId} '{stateName}' anim={animName} wild={evName}({ev})");
        }

        var outSer = new HavokTagfileSerializer(hk2018.ClassSet.For(HavokProfile.NR), TagfileDialect.Hk2018);
        var outBytes = outSer.Write(objs.OfType<hk2018.hkRootLevelContainer>().First());
        File.WriteAllBytes(outPath, outBytes);
        Console.WriteLine($"wrote {outPath} bytes={outBytes.Length} existingCmsgAdded={existingIds} clipsAdded={addedClips}");

        // Readback validation.
        var backObjs = new HavokTagfileSerializer(hk2018.ClassSet.For(HavokProfile.NR), TagfileDialect.Hk2018).ReadAllObjects(outBytes).ToList();
        var backSd = backObjs.OfType<hk2018.hkbBehaviorGraphStringData>().First();
        var backData = backObjs.OfType<hk2018.hkbBehaviorGraphData>().First();
        var backSm = backObjs.OfType<hk2018.hkbStateMachine>().First(x => x.m_name == "Attack_SM");
        Console.WriteLine($"readback anims={backSd.m_animationNames.Count} events={backSd.m_eventNames.Count} eventInfos={backData.m_eventInfos.Count} attackStates={backSm.m_states.Count} wildcards={backSm.m_wildcardTransitions?.m_transitions.Count}");
        foreach (int id in new[] { 3055, 3056, 3065, 3066, 3090 })
        {
            var st = backSm.m_states.FirstOrDefault(s => s != null && s.m_name == "Attack" + id) ?? throw new Exception("readback state missing " + id);
            var cmsg = st.m_generator as hk2018.CustomManualSelectorGenerator;
            var clip = cmsg?.m_generators?.OfType<hk2018.hkbClipGenerator>().FirstOrDefault();
            if (cmsg == null || cmsg.m_animId != id || clip == null || clip.m_animationName != "a100_" + id.ToString("D6"))
                throw new Exception("readback mismatch state Attack" + id);
            if (!backSm.m_wildcardTransitions!.m_transitions.Any(t => t != null && backSd.m_eventNames[t.m_eventId] == "W_Attack" + id && t.m_toStateId == st.m_stateId))
                throw new Exception("readback wildcard missing W_Attack" + id);
            Console.WriteLine($"  readback OK state {st.m_stateId} Attack{id} clip={clip.m_animationName}");
        }
        foreach (int id in new[] { 3000, 3015, 3032, 3060, 5201, 5202, 5203 })
        {
            string cmsgName = $"Attack{id}_CMSG";
            var cmsg = backObjs.OfType<hk2018.CustomManualSelectorGenerator>().First(c => c.m_name == cmsgName);
            var gens = cmsg.m_generators.OfType<hk2018.hkbClipGenerator>().Select(c => c.m_animationName).ToList();
            if (gens.Count != 2 || gens[0] != "a000_" + id.ToString("D6") || gens[1] != "a100_" + id.ToString("D6"))
                throw new Exception($"readback CMSG generator layout wrong in {cmsgName}: {string.Join(",", gens)}");
        }
        foreach (int id in new[] { 3100, 3102 })
        {
            string cmsgName = $"GuardAttack{id}_CMSG";
            foreach (var cmsg in backObjs.OfType<hk2018.CustomManualSelectorGenerator>().Where(c => c.m_name == cmsgName))
                if (!cmsg.m_generators.Any(g => g is hk2018.hkbClipGenerator c && c.m_animationName == "a100_" + id.ToString("D6")))
                    throw new Exception("readback a100 variant missing in " + cmsgName);
        }
        foreach (var (name, id, addA100) in extraStates)
        {
            foreach (var cmsg in backObjs.OfType<hk2018.CustomManualSelectorGenerator>().Where(c => c.m_name == name))
            {
                var gens = cmsg.m_generators.OfType<hk2018.hkbClipGenerator>().Select(c => c.m_animationName).ToList();
                var exp = addA100 ? new[] { "a000_" + id.ToString("D6"), "a100_" + id.ToString("D6") } : new[] { "a000_" + id.ToString("D6") };
                if (gens.Count != exp.Length || !gens.SequenceEqual(exp))
                    throw new Exception($"readback extra CMSG layout wrong in {name}: {string.Join(",", gens)}");
            }
        }
        // S4-B3.42: loop/single playback mode readback.
        foreach (var (cname, mode) in new[]
        {
            ("IdleDefault_CMSG", hk2018.hkbClipGenerator.PlaybackMode.MODE_LOOPING),
            ("IdleBattle_CMSG", hk2018.hkbClipGenerator.PlaybackMode.MODE_LOOPING),
            ("WalkFrontBattle_CMSG", hk2018.hkbClipGenerator.PlaybackMode.MODE_LOOPING),
            ("RunBattle_CMSG", hk2018.hkbClipGenerator.PlaybackMode.MODE_LOOPING),
            ("GuardIdle_CMSG", hk2018.hkbClipGenerator.PlaybackMode.MODE_LOOPING),
            ("GuardRun_CMSG", hk2018.hkbClipGenerator.PlaybackMode.MODE_LOOPING),
            ("GuardWalkLeft_CMSG", hk2018.hkbClipGenerator.PlaybackMode.MODE_LOOPING),
            ("Attack3000_CMSG", hk2018.hkbClipGenerator.PlaybackMode.MODE_SINGLE_PLAY),
            ("TurnBattle_Left90_CMSG", hk2018.hkbClipGenerator.PlaybackMode.MODE_SINGLE_PLAY),
        })
        {
            var cmsg = backObjs.OfType<hk2018.CustomManualSelectorGenerator>().FirstOrDefault(c => c.m_name == cname)
                ?? throw new Exception("readback mode CMSG missing " + cname);
            var clip = cmsg.m_generators.OfType<hk2018.hkbClipGenerator>().LastOrDefault(c => (c.m_animationName ?? "").StartsWith("a100_"))
                ?? throw new Exception("readback a100 clip missing " + cname);
            if (clip.m_mode != mode) throw new Exception($"readback mode mismatch {cname}: {clip.m_mode} != {mode}");
        }
        Console.WriteLine("p2patch readback OK");
    }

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
                    foreach (var item in list) newList.Add(Clone(item));
                    return newList;
                }
                var arr = Array.CreateInstance(fieldType.IsArray ? fieldType.GetElementType()! : typeof(object), list.Count);
                for (int i = 0; i < list.Count; i++) arr.SetValue(Clone(list[i]), i);
                return arr;
            }
            return Clone(val);
        }
    }
}
