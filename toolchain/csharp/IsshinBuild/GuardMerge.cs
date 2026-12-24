using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Numerics;
using Havok;
using Havok.Formats.Tagfile;
using hk2018 = Havok.hk2018;

// Merge NR Guard_SM / Parry_SM / GuardBlend_SM subtrees from a donor graph into our graph.
static class GuardMergeTool
{
    public static void Run(string[] args)
    {
        if (args.Length < 4)
        {
            Console.WriteLine("usage: guardmerge <our.hkx> <donor.hkx> <out.hkx>");
            return;
        }
        string ourPath = args[1], donorPath = args[2], outPath = args[3];
        var serOur = new HavokTagfileSerializer(hk2018.ClassSet.For(HavokProfile.NR), TagfileDialect.Hk2018);
        var serDonor = new HavokTagfileSerializer(hk2018.ClassSet.For(HavokProfile.NR), TagfileDialect.Hk2018);
        var ourBytes = File.ReadAllBytes(ourPath);
        var donorBytes = File.ReadAllBytes(donorPath);
        Console.WriteLine($"our={ourPath} ({HavokFileInfo.Read(ourBytes)})");
        Console.WriteLine($"donor={donorPath} ({HavokFileInfo.Read(donorBytes)})");
        var ourObjs = serOur.ReadAllObjects(ourBytes).ToList();
        var donorObjs = serDonor.ReadAllObjects(donorBytes).ToList();
        Console.WriteLine($"our objects={ourObjs.Count} donor objects={donorObjs.Count}");

        var ourRoot = ourObjs.OfType<hk2018.hkRootLevelContainer>().First();
        var ourSD = ourObjs.OfType<hk2018.hkbBehaviorGraphStringData>().First();
        var donorSD = donorObjs.OfType<hk2018.hkbBehaviorGraphStringData>().First();

        // event / variable tables must be index-identical (NR c9997 template)
        if (ourSD.m_eventNames.Count != donorSD.m_eventNames.Count || ourSD.m_variableNames.Count != donorSD.m_variableNames.Count)
            throw new Exception($"string table size mismatch events {ourSD.m_eventNames.Count}/{donorSD.m_eventNames.Count} vars {ourSD.m_variableNames.Count}/{donorSD.m_variableNames.Count}");
        for (int i = 0; i < ourSD.m_eventNames.Count; i++)
            if (ourSD.m_eventNames[i] != donorSD.m_eventNames[i])
                throw new Exception($"event name mismatch at {i}: our='{ourSD.m_eventNames[i]}' donor='{donorSD.m_eventNames[i]}'");
        for (int i = 0; i < ourSD.m_variableNames.Count; i++)
            if (ourSD.m_variableNames[i] != donorSD.m_variableNames[i])
                throw new Exception($"variable name mismatch at {i}: our='{ourSD.m_variableNames[i]}' donor='{donorSD.m_variableNames[i]}'");
        Console.WriteLine("event/variable tables identical");

        hk2018.hkbStateMachine FindSM(List<object> objs, string name)
        {
            var sm = objs.OfType<hk2018.hkbStateMachine>().FirstOrDefault(x => x.m_name == name);
            if (sm == null) throw new Exception("missing state machine " + name);
            return sm;
        }
        var ourMaster = FindSM(ourObjs, "Master_SM");
        var donorMaster = FindSM(donorObjs, "Master_SM");
        var donorGuard = FindSM(donorObjs, "Guard_SM");
        var donorParry = FindSM(donorObjs, "Parry_SM");
        var donorGuardBlend = FindSM(donorObjs, "GuardBlend_SM");
        var ourGuardBlend = FindSM(ourObjs, "GuardBlend_SM");

        // animation string index remap: donor animationNames -> our animationNames
        var animPathFix = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        string MapAnimPath(string donorPathStr)
        {
            string file = donorPathStr.Replace('\\', '/');
            int slash = file.LastIndexOf('/');
            if (slash >= 0) file = file.Substring(slash + 1);
            for (int i = 0; i < ourSD.m_animationNames.Count; i++)
            {
                var n = ourSD.m_animationNames[i] ?? "";
                if (n.Replace('\\', '/').EndsWith("/" + file, StringComparison.OrdinalIgnoreCase))
                    return n;
            }
            string newPath = @"..\..\..\..\..\Model\chr\c6390\hkx\" + file;
            ourSD.m_animationNames.Add(newPath);
            Console.WriteLine($"  + animString[{ourSD.m_animationNames.Count - 1}] = {newPath}");
            return newPath;
        }
        int MapAnimIndex(int donorIdx)
        {
            if (donorIdx < 0 || donorIdx >= donorSD.m_animationNames.Count)
            {
                Console.WriteLine($"  WARN donor anim index out of range: {donorIdx}");
                return donorIdx;
            }
            string path = donorSD.m_animationNames[donorIdx] ?? "";
            if (animPathFix.TryGetValue(path, out var cached))
                return ourSD.m_animationNames.IndexOf(cached);
            string mapped = MapAnimPath(path);
            animPathFix[path] = mapped;
            int idx = ourSD.m_animationNames.IndexOf(mapped);
            Console.WriteLine($"  anim map donor[{donorIdx}] '{path}' -> our[{idx}] '{mapped}'");
            return idx;
        }

        var ourTurnSM = ourObjs.OfType<hk2018.hkbStateMachine>().FirstOrDefault(x => x.m_name == "Turn StateMachine");
        var donorTurnSM = donorObjs.OfType<hk2018.hkbStateMachine>().FirstOrDefault(x => x.m_name == "Turn StateMachine");
        var ourMoveBattleSM = ourObjs.OfType<hk2018.hkbStateMachine>().FirstOrDefault(x => x.m_name == "MoveBattle_SM");
        var donorMoveBattleSM = donorObjs.OfType<hk2018.hkbStateMachine>().FirstOrDefault(x => x.m_name == "MoveBattle_SM");
        var cloner = new Cloner();
        var clonedGuard = (hk2018.hkbStateMachine)cloner.Clone(donorGuard)!;
        var clonedParry = (hk2018.hkbStateMachine)cloner.Clone(donorParry)!;
        var clonedGuardBlend = (hk2018.hkbStateMachine)cloner.Clone(donorGuardBlend)!;
        var clonedTurnSM = ourTurnSM != null && donorTurnSM != null ? (hk2018.hkbStateMachine)cloner.Clone(donorTurnSM)! : null;
        var clonedMoveBattleSM = ourMoveBattleSM != null && donorMoveBattleSM != null ? (hk2018.hkbStateMachine)cloner.Clone(donorMoveBattleSM)! : null;
        var clonedGuardStateInfo = (hk2018.hkbStateMachine.StateInfo)cloner.Clone(donorMaster.m_states.First(s => s != null && s.m_stateId == 24)!)!;
        var clonedParryStateInfo = (hk2018.hkbStateMachine.StateInfo)cloner.Clone(donorMaster.m_states.First(s => s != null && s.m_stateId == 26)!)!;
        Console.WriteLine($"cloned objects={cloner.Map.Count} guard={clonedGuard.m_name} states={clonedGuard.m_states.Count} parry states={clonedParry.m_states.Count} guardblend states={clonedGuardBlend.m_states.Count}");

        // Keep only the a000 animation variant in cloned CMSGs (c6390 anibnd only ships a000 clips).
        int prunedCmsg = 0, prunedClips = 0;
        foreach (var kv in cloner.Map)
        {
            if (kv.Value is not hk2018.CustomManualSelectorGenerator cmsg) continue;
            if (cmsg.m_generators == null || cmsg.m_generators.Count == 0) continue;
            var clipGens = cmsg.m_generators.OfType<hk2018.hkbClipGenerator>().ToList();
            if (clipGens.Count == 0) continue;
            var a000 = clipGens.FirstOrDefault(c => (c.m_animationName ?? "").StartsWith("a000_", StringComparison.OrdinalIgnoreCase)) ?? clipGens[0];
            if (cmsg.m_generators.Count > 1)
            {
                prunedClips += cmsg.m_generators.Count - 1;
                cmsg.m_generators.Clear();
                cmsg.m_generators.Add(a000);
                prunedCmsg++;
            }
        }
        Console.WriteLine($"pruned CMSG variants: cmsg={prunedCmsg} clips={prunedClips}");

        // remap clip animation internal ids for all cloned clips
        int remappedClips = 0;
        foreach (var kv in cloner.Map)
        {
            if (kv.Value is not hk2018.hkbClipGenerator dstClip) continue;
            var srcClip = (hk2018.hkbClipGenerator)kv.Key;
            int oldIdx = srcClip.m_animationInternalId;
            int newIdx = MapAnimIndex(oldIdx);
            dstClip.m_animationInternalId = (short)newIdx;
            string wantName = Path.GetFileNameWithoutExtension((donorSD.m_animationNames[oldIdx] ?? "").Replace('\\', '/'));
            if (!string.IsNullOrEmpty(wantName) && dstClip.m_animationName != wantName)
                Console.WriteLine($"  NOTE clip {dstClip.m_name}: name='{dstClip.m_animationName}' donorFile='{wantName}'");
            remappedClips++;
        }
        Console.WriteLine($"remapped clips={remappedClips} our animationNames={ourSD.m_animationNames.Count}");

        // Replace our Turn/MoveBattle state machines with donor clones (full default/battle turn + guard/parry move states)
        if (clonedTurnSM != null && ourTurnSM != null)
        {
            int n = ReplaceReference(ourObjs, ourTurnSM, clonedTurnSM);
            Console.WriteLine($"replaced Turn StateMachine refs={n} states={clonedTurnSM.m_states.Count}");
            if (n == 0) throw new Exception("Turn StateMachine not referenced");
        }
        if (clonedMoveBattleSM != null && ourMoveBattleSM != null)
        {
            int n = ReplaceReference(ourObjs, ourMoveBattleSM, clonedMoveBattleSM);
            Console.WriteLine($"replaced MoveBattle_SM refs={n} states={clonedMoveBattleSM.m_states.Count}");
            if (n == 0) throw new Exception("MoveBattle_SM not referenced");
        }

        // Replace our GuardBlend_SM with donor clone everywhere in our graph
        int replacedRefs = ReplaceReference(ourObjs, ourGuardBlend, clonedGuardBlend);
        Console.WriteLine($"replaced GuardBlend_SM refs={replacedRefs}");
        if (replacedRefs == 0) throw new Exception("GuardBlend_SM not referenced");

        // Add Guard/Parry states to Master_SM
        if (ourMaster.m_states.Any(s => s != null && (s.m_stateId == 24 || s.m_stateId == 26)))
            throw new Exception("Master_SM already has state 24/26");
        clonedGuardStateInfo.m_generator = clonedGuard;
        clonedParryStateInfo.m_generator = clonedParry;
        ourMaster.m_states.Add(clonedGuardStateInfo);
        ourMaster.m_states.Add(clonedParryStateInfo);
        Console.WriteLine($"Master_SM states now {ourMaster.m_states.Count}: added 24:Guard 26:Parry");
        bool noTurn = args.Any(a => a == "--noturn");
        if (noTurn)
        {
            void RemoveTurnWildcards(hk2018.hkbStateMachine sm)
            {
                var wt = sm.m_wildcardTransitions;
                if (wt == null) return;
                for (int i = wt.m_transitions.Count - 1; i >= 0; i--)
                {
                    var t = wt.m_transitions[i];
                    if (t == null) continue;
                    string en = t.m_eventId >= 0 && t.m_eventId < ourSD.m_eventNames.Count ? (ourSD.m_eventNames[t.m_eventId] ?? "") : "";
                    if (en.StartsWith("W_TurnGuard_", StringComparison.OrdinalIgnoreCase) || en.StartsWith("W_TurnParry_", StringComparison.OrdinalIgnoreCase))
                    {
                        Console.WriteLine($"  - {sm.m_name} wildcard ev={t.m_eventId}({en}) -> {t.m_toStateId}");
                        wt.m_transitions.RemoveAt(i);
                    }
                }
            }
            RemoveTurnWildcards(clonedGuard);
            RemoveTurnWildcards(clonedParry);
        }

        // Wildcard transitions: original W_Guard/W_Parry + actual HKS-fired W_GuardStart/W_ParryStart
        if (ourMaster.m_wildcardTransitions == null) ourMaster.m_wildcardTransitions = new hk2018.hkbStateMachine.TransitionInfoArray();
        var donorWt = donorMaster.m_wildcardTransitions?.m_transitions ?? new List<hk2018.hkbStateMachine.TransitionInfo?>();
        var srcGuardTrans = donorWt.FirstOrDefault(t => t != null && t.m_eventId == 230 && t.m_toStateId == 24)
            ?? throw new Exception("donor W_Guard transition not found");
        var srcParryTrans = donorWt.FirstOrDefault(t => t != null && t.m_eventId == 231 && t.m_toStateId == 26)
            ?? throw new Exception("donor W_Parry transition not found");
        void AddWildcard(int ev, int to, hk2018.hkbStateMachine.TransitionInfo template)
        {
            if (ourMaster.m_wildcardTransitions!.m_transitions.Any(t => t != null && t.m_eventId == ev && t.m_toStateId == to)) return;
            var nt = (hk2018.hkbStateMachine.TransitionInfo)new Cloner().Clone(template)!;
            nt.m_eventId = ev;
            nt.m_toStateId = to;
            ourMaster.m_wildcardTransitions.m_transitions.Add(nt);
            Console.WriteLine($"  + Master_SM wildcard ev={ev}({ourSD.m_eventNames[ev]}) -> {to}");
        }
        AddWildcard(230, 24, srcGuardTrans); // W_Guard
        AddWildcard(231, 26, srcParryTrans); // W_Parry
        AddWildcard(7, 24, srcGuardTrans);   // W_GuardStart (NR c9997 actually fires this)
        AddWildcard(228, 26, srcParryTrans); // W_ParryStart (NR c9997 actually fires this)

        // Write & readback
        var serOut = new HavokTagfileSerializer(hk2018.ClassSet.For(HavokProfile.NR), TagfileDialect.Hk2018);
        var outBytes = serOut.Write(ourRoot);
        File.WriteAllBytes(outPath, outBytes);
        Console.WriteLine($"wrote {outPath} bytes={outBytes.Length}");
        var back = new HavokTagfileSerializer(hk2018.ClassSet.For(HavokProfile.NR), TagfileDialect.Hk2018).ReadAllObjects(outBytes);
        var backSD = back.OfType<hk2018.hkbBehaviorGraphStringData>().FirstOrDefault();
        var backMaster = back.OfType<hk2018.hkbStateMachine>().FirstOrDefault(x => x.m_name == "Master_SM");
        var backGuard = back.OfType<hk2018.hkbStateMachine>().FirstOrDefault(x => x.m_name == "Guard_SM");
        var backParry = back.OfType<hk2018.hkbStateMachine>().FirstOrDefault(x => x.m_name == "Parry_SM");
        var backGB = back.OfType<hk2018.hkbStateMachine>().FirstOrDefault(x => x.m_name == "GuardBlend_SM");
        Console.WriteLine($"readback objects={back.Count} clips={back.OfType<hk2018.hkbClipGenerator>().Count()} cmsg={back.OfType<hk2018.CustomManualSelectorGenerator>().Count()} sm={back.OfType<hk2018.hkbStateMachine>().Count()} states={back.OfType<hk2018.hkbStateMachine.StateInfo>().Count()}");
        Console.WriteLine($"readback Master states={backMaster?.m_states.Count} wildcards={backMaster?.m_wildcardTransitions?.m_transitions.Count} guard={backGuard != null}({backGuard?.m_states.Count}) parry={backParry != null}({backParry?.m_states.Count}) guardblend={backGB != null}({backGB?.m_states.Count}) animStrings={backSD?.m_animationNames.Count}");
        if (backMaster == null || !backMaster.m_states.Any(s => s?.m_stateId == 24) || !backMaster.m_states.Any(s => s?.m_stateId == 26) || backGuard == null || backParry == null)
            throw new Exception("readback verification failed");
    }

    static int ReplaceReference(IEnumerable<object> objects, object oldRef, object newRef)
    {
        int count = 0;
        foreach (var obj in objects)
        {
            foreach (var f in obj.GetType().GetFields(BindingFlags.Public | BindingFlags.Instance))
            {
                if (f.FieldType.IsValueType || f.FieldType == typeof(string)) continue;
                object? v;
                try { v = f.GetValue(obj); } catch { continue; }
                if (ReferenceEquals(v, oldRef)) { f.SetValue(obj, newRef); count++; }
                else if (v is IList list && !(v is string))
                {
                    for (int i = 0; i < list.Count; i++)
                        if (ReferenceEquals(list[i], oldRef)) { list[i] = newRef; count++; }
                }
            }
        }
        return count;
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
