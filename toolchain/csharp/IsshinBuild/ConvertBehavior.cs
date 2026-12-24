using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Reflection;
using Havok;
using Havok.Formats.Tagfile;
using Havok.Shared;
using hk2016 = Havok.hk2016;
using hk2018 = Havok.hk2018;

// Offline hk2016(SDT) -> hk2018(NR) behavior graph converter for Gate 2 validation.
static class BehConvertTool
{
    public static void Run(string[] args)
    {
        if (args.Length < 3)
        {
            Console.WriteLine("usage: convertbeh <src_hk2016.hkx> <out_hk2018.hkx>");
            return;
        }
        string srcPath = args[1], outPath = args[2];
        var data = File.ReadAllBytes(srcPath);
        var info = HavokFileInfo.Read(data);
        Console.WriteLine($"src={srcPath} info={info}");
        if (info.Sdk != HavokSdk.Hk2016) { Console.WriteLine("ERROR: expected hk2016 source"); return; }

        var ser16 = new HavokTagfileSerializer(hk2016.ClassSet.For(HavokProfile.SDT), TagfileDialect.Hk2016);
        var srcObjs = ser16.ReadAllObjects(data);
        Console.WriteLine($"source objects={srcObjs.Count}");
        var srcRoot = srcObjs.OfType<hk2016.hkRootLevelContainer>().FirstOrDefault();
        if (srcRoot == null) { Console.WriteLine("ERROR: no root"); return; }

        var map = new Dictionary<object, object>(ReferenceEqualityComparer.Instance);
        var missing = new HashSet<string>();
        var conv = new Converter(map, missing);
        var root = (hk2018.hkRootLevelContainer)conv.Value(srcRoot, typeof(hk2018.hkRootLevelContainer))!;
        var convObjs = map.Values.ToList();
        Console.WriteLine($"converted objects={convObjs.Count}");

        int cmsgCount = 0;
        foreach (var c in convObjs.OfType<hk2018.CustomManualSelectorGenerator>())
        {
            c.m_isBasePoseAnim = true;
            c.m_additiveType = 0;
            c.m_rideSync = hk2018.CustomManualSelectorGenerator.RideSync.RideSync_Disable;
            cmsgCount++;
        }

        var ser18 = new HavokTagfileSerializer(hk2018.ClassSet.For(HavokProfile.NR), TagfileDialect.Hk2018);
        var outBytes = ser18.Write(root);
        File.WriteAllBytes(outPath, outBytes);
        Console.WriteLine($"wrote {outPath} bytes={outBytes.Length} cmsg={cmsgCount}");

        var back = new HavokTagfileSerializer(hk2018.ClassSet.For(HavokProfile.NR), TagfileDialect.Hk2018).ReadAllObjects(outBytes);
        Console.WriteLine($"readback objects={back.Count}");
        var sd = back.OfType<hk2018.hkbBehaviorGraphStringData>().FirstOrDefault();
        if (sd != null) Console.WriteLine($"readback strings vars={sd.m_variableNames.Count} events={sd.m_eventNames.Count} anims={sd.m_animationNames.Count}");
        Console.WriteLine($"readback states={back.OfType<hk2018.hkbStateMachine.StateInfo>().Count()} clips={back.OfType<hk2018.hkbClipGenerator>().Count()} cmsg={back.OfType<hk2018.CustomManualSelectorGenerator>().Count()} machines={back.OfType<hk2018.hkbStateMachine>().Count()}");
        if (missing.Count > 0)
        {
            Console.WriteLine("MISSING target fields:");
            foreach (var m in missing.OrderBy(x => x)) Console.WriteLine("  " + m);
        }
    }

    class Converter
    {
        readonly Dictionary<object, object> map;
        readonly HashSet<string> missing;
        public Converter(Dictionary<object, object> map, HashSet<string> missing) { this.map = map; this.missing = missing; }

        public object? Value(object? oldVal, Type? targetType)
        {
            if (oldVal == null) return null;
            var oldType = oldVal.GetType();
            if (oldVal is string) return oldVal;
            if (oldVal is Vector2 || oldVal is Vector3 || oldVal is Vector4 || oldVal is Quaternion || oldVal is Matrix4x4) return oldVal;
            if (targetType != null && targetType.IsEnum)
            {
                if (oldType == targetType) return oldVal;
                var under = Enum.GetUnderlyingType(targetType);
                return Enum.ToObject(targetType, Convert.ChangeType(oldVal, under)!);
            }
            if (oldType.IsPrimitive || oldType == typeof(decimal) || oldType == typeof(IntPtr) || oldType == typeof(UIntPtr))
                return oldVal;
            if (oldVal is Array oldArr)
            {
                Type elemT = targetType != null && targetType.IsArray ? targetType.GetElementType()! : oldType.GetElementType()!;
                var tgtElem = TranslateType(elemT);
                var arr = Array.CreateInstance(tgtElem, oldArr.Length);
                for (int i = 0; i < oldArr.Length; i++) arr.SetValue(Value(oldArr.GetValue(i), tgtElem), i);
                return arr;
            }
            if (oldVal is IEnumerable en)
            {
                Type elemT = typeof(object);
                if (targetType != null && targetType.IsGenericType) elemT = targetType.GetGenericArguments()[0];
                else if (oldType.IsGenericType) elemT = oldType.GetGenericArguments()[0];
                var listT = typeof(List<>).MakeGenericType(TranslateType(elemT));
                var list = (IList)Activator.CreateInstance(listT)!;
                foreach (var item in en) list.Add(Value(item, elemT));
                return list;
            }
            string oldFull = oldType.FullName ?? oldType.Name;
            if (oldFull.StartsWith("Havok.hk2016."))
            {
                if (map.TryGetValue(oldVal, out var existing)) return existing;
                string newFull = "Havok.hk2018." + oldFull.Substring("Havok.hk2016.".Length);
                var targetRuntime = typeof(hk2018.hkRootLevelContainer).Assembly.GetType(newFull);
                if (targetRuntime == null)
                {
                    Console.WriteLine("ERROR no target type for " + oldFull + " -> " + newFull);
                    return null;
                }
                var obj = Activator.CreateInstance(targetRuntime)!;
                map[oldVal] = obj;
                var st = oldType; var dt = targetRuntime;
                foreach (var of in st.GetFields(BindingFlags.Public | BindingFlags.Instance))
                {
                    var tf = dt.GetField(of.Name, BindingFlags.Public | BindingFlags.Instance);
                    if (tf == null) { missing.Add(st.Name + "." + of.Name); continue; }
                    object? ov = of.GetValue(oldVal);
                    if (tf.IsInitOnly)
                    {
                        object? tv = tf.GetValue(obj);
                        if (tv is Array ta && ov is Array oa)
                        {
                            var elemT = ta.GetType().GetElementType() ?? typeof(object);
                            int n = Math.Min(ta.Length, oa.Length);
                            for (int i = 0; i < n; i++) ta.SetValue(Value(oa.GetValue(i), elemT), i);
                        }
                        continue;
                    }
                    tf.SetValue(obj, Value(ov, tf.FieldType));
                }
                return obj;
            }
            if (targetType != null && targetType.IsAssignableFrom(oldType)) return oldVal;
            Console.WriteLine($"WARN unconverted value {oldFull} -> {targetType?.FullName}");
            return oldVal;
        }

        static Type TranslateType(Type t)
        {
            if (t.FullName != null && t.FullName.StartsWith("Havok.hk2016."))
            {
                string n = "Havok.hk2018." + t.FullName.Substring("Havok.hk2016.".Length);
                return typeof(hk2018.hkRootLevelContainer).Assembly.GetType(n) ?? t;
            }
            if (t.IsGenericType)
            {
                var g = t.GetGenericTypeDefinition();
                var args = t.GetGenericArguments().Select(TranslateType).ToArray();
                return g.MakeGenericType(args);
            }
            if (t.IsArray) return TranslateType(t.GetElementType()!).MakeArrayType();
            return t;
        }
    }
}
