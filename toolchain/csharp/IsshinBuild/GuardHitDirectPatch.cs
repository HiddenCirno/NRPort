using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Havok;
using Havok.Formats.Tagfile;
using hk2018 = Havok.hk2018;

// S4-B3.36k: add direct Master entries for hit-time Guard reactions.
// Clones Guard_SM twice with start states 120 (8500) and 124 (8400),
// and adds Master wildcard transitions for the corresponding guard damage events.
static class GuardHitDirectTool
{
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

    public static void Run(string[] args)
    {
        if (args.Length < 3)
        {
            Console.WriteLine("usage: guardhit <in.hkx> <out.hkx>");
            return;
        }
        string inPath = args[1], outPath = args[2];
        var bytes = File.ReadAllBytes(inPath);
        var ser = new HavokTagfileSerializer(hk2018.ClassSet.For(HavokProfile.NR), TagfileDialect.Hk2018);
        var objs = ser.ReadAllObjects(bytes).ToList();
        var root = objs.OfType<hk2018.hkRootLevelContainer>().First();
        var sd = objs.OfType<hk2018.hkbBehaviorGraphStringData>().First();
        var master = objs.OfType<hk2018.hkbStateMachine>().FirstOrDefault(x => x.m_name == "Master_SM")
            ?? throw new Exception("Master_SM not found");
        var guard = objs.OfType<hk2018.hkbStateMachine>().FirstOrDefault(x => x.m_name == "Guard_SM")
            ?? throw new Exception("Guard_SM not found");
        var stSmall = guard.m_states.FirstOrDefault(s => s != null && s.m_name == "GuardDamageSmall_RighttoLeft")
            ?? throw new Exception("Guard_SM GuardDamageSmall_RighttoLeft not found");
        var stJust = guard.m_states.FirstOrDefault(s => s != null && s.m_name == "JustGuardDamage_RighttoLeft")
            ?? throw new Exception("Guard_SM JustGuardDamage_RighttoLeft not found");
        var masterGuardState = master.m_states.FirstOrDefault(s => s != null && s.m_stateId == 24)
            ?? throw new Exception("Master_SM state24 Guard not found");
        var wtGuardStart = master.m_wildcardTransitions?.m_transitions
            .FirstOrDefault(t => t != null && sd.m_eventNames[t.m_eventId] == "W_GuardStart")
            ?? throw new Exception("Master_SM W_GuardStart wildcard not found");

        int EventId(string name)
        {
            for (int i = 0; i < sd.m_eventNames.Count; i++)
                if (string.Equals(sd.m_eventNames[i], name, StringComparison.Ordinal)) return i;
            throw new Exception("event not found: " + name);
        }

        int nextId = master.m_states.Where(s => s != null).Max(s => s!.m_stateId) + 1;
        var specs = new[]
        {
            (smName: "GuardHitSmall_SM", stateName: "GuardHitSmall", evName: "W_GuardDamageSmall_RighttoLeft", startState: stSmall.m_stateId),
            (smName: "GuardHitJust_SM", stateName: "GuardHitJust", evName: "W_JustGuardDamage_RighttoLeft", startState: stJust.m_stateId),
        };
        foreach (var spec in specs)
        {
            if (master.m_states.Any(s => s != null && (s.m_name == spec.stateName || (s.m_generator as hk2018.hkbStateMachine)?.m_name == spec.smName)))
                throw new Exception("master already has " + spec.stateName + "/" + spec.smName);
            var cloner = new Cloner();
            var state = (hk2018.hkbStateMachine.StateInfo)cloner.Clone(masterGuardState)!;
            var sm = state.m_generator as hk2018.hkbStateMachine
                ?? throw new Exception("cloned Guard state has no state machine");
            sm.m_name = spec.smName;
            sm.m_startStateId = spec.startState;
            state.m_stateId = nextId;
            state.m_name = spec.stateName;
            state.m_enable = true;
            master.m_states.Add(state);

            var nt = (hk2018.hkbStateMachine.TransitionInfo)new Cloner().Clone(wtGuardStart)!;
            nt.m_eventId = EventId(spec.evName);
            nt.m_toStateId = nextId;
            if (master.m_wildcardTransitions == null)
                master.m_wildcardTransitions = new hk2018.hkbStateMachine.TransitionInfoArray();
            master.m_wildcardTransitions.m_transitions.Add(nt);
            Console.WriteLine($"  + Master state {nextId} '{spec.stateName}' -> {spec.smName}(start={spec.startState}) wildcard ev={nt.m_eventId}({spec.evName})");
            nextId++;
        }

        var outSer = new HavokTagfileSerializer(hk2018.ClassSet.For(HavokProfile.NR), TagfileDialect.Hk2018);
        var outBytes = outSer.Write(root);
        File.WriteAllBytes(outPath, outBytes);
        Console.WriteLine($"wrote {outPath} bytes={outBytes.Length}");

        // readback
        var backObjs = new HavokTagfileSerializer(hk2018.ClassSet.For(HavokProfile.NR), TagfileDialect.Hk2018)
            .ReadAllObjects(outBytes).ToList();
        var backSd = backObjs.OfType<hk2018.hkbBehaviorGraphStringData>().First();
        var backMaster = backObjs.OfType<hk2018.hkbStateMachine>().First(x => x.m_name == "Master_SM");
        var backGuard = backObjs.OfType<hk2018.hkbStateMachine>().First(x => x.m_name == "Guard_SM");
        Console.WriteLine($"readback Master states={backMaster.m_states.Count} wildcards={backMaster.m_wildcardTransitions?.m_transitions.Count} Guard start={backGuard.m_startStateId} states={backGuard.m_states.Count}");
        if (backGuard.m_startStateId != 100 || backGuard.m_states.All(s => s == null || s.m_name != "GuardStart"))
            throw new Exception("original Guard_SM changed unexpectedly");
        foreach (var spec in specs)
        {
            var st = backMaster.m_states.FirstOrDefault(s => s != null && s.m_name == spec.stateName)
                ?? throw new Exception("readback missing master state " + spec.stateName);
            var sm = st.m_generator as hk2018.hkbStateMachine
                ?? throw new Exception("readback generator missing " + spec.stateName);
            if (sm.m_name != spec.smName || sm.m_startStateId != spec.startState)
                throw new Exception($"readback SM mismatch {spec.stateName}: {sm.m_name} start={sm.m_startStateId}");
            if (!sm.m_states.Any(s => s != null && s.m_name == "GuardDamageSmall_RighttoLeft")
                || !sm.m_states.Any(s => s != null && s.m_name == "JustGuardDamage_RighttoLeft"))
                throw new Exception("readback cloned SM missing expected guard damage states");
            if (!backMaster.m_wildcardTransitions!.m_transitions.Any(t => t != null && backSd.m_eventNames[t.m_eventId] == spec.evName && t.m_toStateId == st.m_stateId))
                throw new Exception("readback missing master wildcard " + spec.evName);
            Console.WriteLine($"  readback OK {st.m_stateId} {spec.stateName} -> {sm.m_name} start={sm.m_startStateId} states={sm.m_states.Count}");
        }
    }
}
