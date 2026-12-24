using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Reflection;
using Havok;
using Havok.Formats.Tagfile;
using Havok.hk2018;
using hk2018 = Havok.hk2018;
using Havok.Shared;

// Ports the Sekiro hk2016 ragdoll physics (20 bodies incl. neck/clavicles/spine1)
// into a Nightreign hk2018 tagfile, replacing the anim skeleton with our c6390
// skeleton and rebuilding the mapper unmapped-bone list.
static class PortPhysicsTool
{
    static HavokTagfileSerializer Serializer(HavokSdk sdk, byte[]? comp)
    {
        HavokTagfileSerializer s;
        if (sdk == HavokSdk.Hk2018)
            s = new HavokTagfileSerializer(hk2018.ClassSet.For(HavokProfile.NR), TagfileDialect.Hk2018);
        else
            s = new HavokTagfileSerializer(Havok.hk2016.ClassSet.For(HavokProfile.SDT), TagfileDialect.Hk2016);
        if (comp != null) s.LoadCompendium(comp);
        return s;
    }

    public static void Run(string[] args)
    {
        if (args.Length < 7)
        {
            Console.WriteLine("usage: portphysics <srcHk2016.hkx> <ourSkeleton.hkx> <ourCompendium> <templateHk2018.hkx> <out.hkx> <out.hkxpwv>");
            return;
        }
        string srcPath = args[1], ourSkelPath = args[2], compPath = args[3], tplPath = args[4], outPath = args[5], outPwvPath = args[6];

        var srcData = File.ReadAllBytes(srcPath);
        var srcInfo = HavokFileInfo.Read(srcData);
        var srcSer = Serializer(srcInfo.Sdk, null);
        var srcRoot = srcSer.ReadAllObjects(srcData).OfType<Havok.hk2016.hkRootLevelContainer>().First();

        var tplData = File.ReadAllBytes(tplPath);
        var tplInfo = HavokFileInfo.Read(tplData);
        var tplSer = Serializer(tplInfo.Sdk, null);
        var tplObjs = tplSer.ReadAllObjects(tplData);
        var tplMotion = tplObjs.OfType<hk2018.hknpMotionProperties>().FirstOrDefault();

        // Our skeleton (already converted to hk2018 + compendium).
        var skelData = File.ReadAllBytes(ourSkelPath);
        var skelInfo = HavokFileInfo.Read(skelData);
        var skelSer = Serializer(skelInfo.Sdk, File.ReadAllBytes(compPath));
        var skelObjs = skelSer.ReadAllObjects(skelData);
        var srcSkel = skelObjs.OfType<IHavokSkeleton>().First();
        int ourCount = srcSkel.BoneCount;
        var ourNames = Enumerable.Range(0, ourCount).Select(i => srcSkel.GetBoneName(i) ?? "").ToList();
        var ourIndex = new Dictionary<string, int>();
        for (int i = 0; i < ourCount; i++) if (!ourIndex.ContainsKey(ourNames[i])) ourIndex[ourNames[i]] = i;

        var map = new Dictionary<object, object>(ReferenceEqualityComparer.Instance);
        var missingFields = new HashSet<string>();
        var convert = new Converter(map, tplMotion, missingFields);
        var convRoot = (hk2018.hkRootLevelContainer)convert.Value(srcRoot, typeof(hk2018.hkRootLevelContainer))!;
        Console.WriteLine($"converted ~{map.Count} objects; source objects={srcSer.ReadAllObjects(srcData).Count}");

        var convObjects = map.Values.ToList();

        // Replace the anim (Master) skeleton with our skeleton.
        var oldMaster = convObjects.OfType<hkaSkeleton>().First(s => s.m_name == "Master");
        var oldNames = oldMaster.m_bones.Select(b => b.m_name ?? "").ToList();
        oldMaster.m_name = "Master";
        oldMaster.m_parentIndices = new List<short>();
        oldMaster.m_bones = new List<hkaBone>();
        oldMaster.m_referencePose = new List<hkQsTransform>();
        for (int i = 0; i < ourCount; i++)
        {
            var pose = srcSkel.GetReferencePose(i);
            oldMaster.m_parentIndices.Add(srcSkel.GetParent(i));
            oldMaster.m_bones.Add(new hkaBone { m_name = ourNames[i] });
            oldMaster.m_referencePose.Add(new hkQsTransform
            {
                m_translation = new Vector4(pose.Translation, 1f),
                m_rotation = pose.Rotation,
                m_scale = new Vector4(pose.Scale, 0f)
            });
        }
        Console.WriteLine($"replaced anim skeleton: old={oldNames.Count} our={ourCount}");

        // Retarget mapper bone indices by name; rebuild unmappedBones.
        int mapperCount = 0, mappingCount = 0;
        foreach (var mp in convObjects.OfType<hkaSkeletonMapper>())
        {
            var md = mp.m_mapping;
            bool animInA = ReferenceEquals(md.m_skeletonA, oldMaster);
            bool animInB = ReferenceEquals(md.m_skeletonB, oldMaster);
            if (!animInA && !animInB) continue;
            mapperCount++;
            var mappedB = new HashSet<short>();
            foreach (var sm in md.m_simpleMappings)
            {
                short oldIdx = (short)(animInA ? sm.m_boneA : sm.m_boneB);
                string name = oldIdx >= 0 && oldIdx < oldNames.Count ? oldNames[oldIdx] : "";
                if (!ourIndex.TryGetValue(name, out int newIdx))
                {
                    Console.WriteLine($"WARN mapper bone missing: {oldIdx} {name}");
                    continue;
                }
                if (animInA) sm.m_boneA = (short)newIdx;
                else { sm.m_boneB = (short)newIdx; mappedB.Add((short)newIdx); }
                mappingCount++;
            }
            if (animInB)
            {
                var unmapped = Enumerable.Range(0, ourCount)
                    .Where(i => !mappedB.Contains((short)i))
                    .Select(i => (short)i).ToList();
                md.m_unmappedBones = unmapped;
                Console.WriteLine($"mapper Ragdoll->Master: simple={md.m_simpleMappings.Count} uniqueB={mappedB.Count} unmapped={unmapped.Count}");
            }
            else
            {
                md.m_unmappedBones = new List<short>();
                Console.WriteLine($"mapper Master->Ragdoll: simple={md.m_simpleMappings.Count} unmapped cleared");
            }
        }
        Console.WriteLine($"mappers={mapperCount} mappings={mappingCount}");

        foreach (var g in convObjects.GroupBy(o => o.GetType().FullName).OrderByDescending(g => g.Count()))
            Console.WriteLine($"  {g.Count(),4} {g.Key}");

        var outSer = Serializer(HavokSdk.Hk2018, null);
        var outBytes = outSer.Write(convRoot);
        File.WriteAllBytes(outPath, outBytes);
        Console.WriteLine($"wrote {outPath} bytes={outBytes.Length}");

        // Generate hkxpwv v2 for the 20-body ragdoll.
        var ragdoll = convObjects.OfType<hkaSkeleton>().First(s => s.m_name != "Master");
        int n1 = ragdoll.m_bones.Count;
        int n2 = ourCount;
        int n3 = n1;
        int headIdx = -1;
        for (int i = 0; i < n1; i++)
            if ((ragdoll.m_bones[i].m_name ?? "").IndexOf("Head", StringComparison.OrdinalIgnoreCase) >= 0) headIdx = i;
        using (var ms = new MemoryStream())
        using (var bw = new BinaryWriter(ms))
        {
            bw.Write(2);                 // version
            bw.Write((ushort)0);         // unk0
            bw.Write((ushort)n1);
            bw.Write((ushort)n2);
            bw.Write((ushort)n3);
            bw.Write(new byte[0x20 - 12]);
            for (int i = 0; i < n1; i++) bw.Write(0xffffffffu);
            for (int i = 0; i < n2; i++) { bw.Write((ushort)0xffff); bw.Write((ushort)0); bw.Write(0u); }
            for (int i = 0; i < n3; i++)
            {
                bw.Write(-1);
                bw.Write((byte)(i == headIdx ? 31 : 0));
                bw.Write((byte)(i == headIdx ? 0x09 : 0));
                bw.Write((ushort)0);
                bw.Write((byte)0xff);
                bw.Write(new byte[7]);
            }
            File.WriteAllBytes(outPwvPath, ms.ToArray());
            Console.WriteLine($"wrote {outPwvPath} bytes={ms.Length} n1={n1} n2={n2} n3={n3} headIdx={headIdx}");
        }
        if (missingFields.Count > 0)
        {
            Console.WriteLine("MISSING target fields:");
            foreach (var m in missingFields.OrderBy(x => x)) Console.WriteLine("  " + m);
        }
    }

    class Converter
    {
        readonly Dictionary<object, object> map;
        readonly hk2018.hknpMotionProperties? tplMotion;
        readonly HashSet<string> missing;
        public Converter(Dictionary<object, object> map, hk2018.hknpMotionProperties? tplMotion, HashSet<string> missing)
        { this.map = map; this.tplMotion = tplMotion; this.missing = missing; }

        public object? Value(object? oldVal, Type? targetType)
        {
            if (oldVal == null) return null;
            var oldType = oldVal.GetType();

            if (oldVal is string) return oldVal;
            if (oldVal is Vector2 || oldVal is Vector3 || oldVal is Vector4 || oldVal is Quaternion || oldVal is Matrix4x4)
                return oldVal;
            if (targetType != null && targetType.IsEnum)
            {
                if (oldType == targetType) return oldVal;
                var under = Enum.GetUnderlyingType(targetType);
                var num = Convert.ChangeType(oldVal, under);
                return Enum.ToObject(targetType, num!);
            }
            if (oldType.IsPrimitive || oldType == typeof(decimal) || oldType == typeof(IntPtr) || oldType == typeof(UIntPtr))
                return oldVal;
            if (targetType != null && oldType == targetType && !oldType.IsArray && !oldType.IsGenericType)
                return oldVal;

            if (oldVal is Array oldArr)
            {
                Type elemT = targetType != null && targetType.IsArray ? targetType.GetElementType()! : oldType.GetElementType()!;
                var tgtElem = TranslateType(elemT);
                var ranks = oldArr.Rank;
                if (ranks == 1)
                {
                    var arr = Array.CreateInstance(tgtElem, oldArr.Length);
                    for (int i = 0; i < oldArr.Length; i++)
                        arr.SetValue(Value(oldArr.GetValue(i), tgtElem), i);
                    return arr;
                }
                // multi-dim (rare here)
                var lengths = Enumerable.Range(0, ranks).Select(r => oldArr.GetLength(r)).ToArray();
                var md = Array.CreateInstance(tgtElem, lengths);
                var idx = new int[ranks];
                void CopyRec(int dim)
                {
                    if (dim == ranks) { md.SetValue(Value(oldArr.GetValue(idx), tgtElem), idx); return; }
                    for (int i = 0; i < lengths[dim]; i++) { idx[dim] = i; CopyRec(dim + 1); }
                }
                CopyRec(0);
                return md;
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

            // Havok object graph class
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
                CopyFields(oldVal, obj);
                if (obj is hk2018.hknpMotionProperties mp)
                {
                    // hk2016 deactivation fields -> hk2018 nested DeactivationSettings
                    var deactType = typeof(hk2018.hknpMotionProperties.DeactivationSettings);
                    var deact = obj.GetType().GetField("m_deactivationSettings")!.GetValue(obj)
                                ?? Activator.CreateInstance(deactType)!;
                    CopyNamedField(oldVal, oldType, "m_maxDistSqrd", deact, deactType, "m_maxDistSqrd");
                    CopyNamedField(oldVal, oldType, "m_maxRotSqrd", deact, deactType, "m_maxRotSqrd");
                    CopyNamedField(oldVal, oldType, "m_invBlockSize", deact, deactType, "m_invBlockSize");
                    CopyNamedField(oldVal, oldType, "m_pathingUpperThreshold", deact, deactType, "m_pathingUpperThreshold");
                    CopyNamedField(oldVal, oldType, "m_pathingLowerThreshold", deact, deactType, "m_pathingLowerThreshold");
                    CopyNamedField(oldVal, oldType, "m_numDeactivationFrequencyPasses", deact, deactType, "m_numDeactivationFrequencyPasses");
                    CopyNamedField(oldVal, oldType, "m_deactivationVelocityScaleSquare", deact, deactType, "m_deactivationVelocityScaleSquare");
                    CopyNamedField(oldVal, oldType, "m_minimumPathingVelocityScaleSquare", deact, deactType, "m_minimumPathingVelocityScaleSquare");
                    CopyNamedField(oldVal, oldType, "m_spikingVelocityScaleThresholdSquared", deact, deactType, "m_spikingVelocityScaleThresholdSquared");
                    CopyNamedField(oldVal, oldType, "m_minimumSpikingVelocityScaleSquared", deact, deactType, "m_minimumSpikingVelocityScaleSquared");
                    obj.GetType().GetField("m_deactivationSettings")!.SetValue(obj, deact);
                    // FullCastSettings does not exist in hk2016; clone defaults from template.
                    if (tplMotion != null)
                    {
                        var fcT = typeof(hk2018.hknpMotionProperties.FullCastSettings);
                        var fc = Activator.CreateInstance(fcT)!;
                        foreach (var f in fcT.GetFields(BindingFlags.Public | BindingFlags.Instance))
                            f.SetValue(fc, f.GetValue(tplMotion.m_fullCastSettings));
                        obj.GetType().GetField("m_fullCastSettings")!.SetValue(obj, fc);
                    }
                }
                return obj;
            }

            // Same-namespace/other value type or class
            if (targetType != null && targetType.IsAssignableFrom(oldType)) return oldVal;
            Console.WriteLine($"WARN unconverted value {oldFull} -> {targetType?.FullName}");
            return oldVal;
        }

        void CopyNamedField(object src, Type srcType, string srcName, object dst, Type dstType, string dstName)
        {
            var sf = srcType.GetField(srcName, BindingFlags.Public | BindingFlags.Instance);
            var df = dstType.GetField(dstName, BindingFlags.Public | BindingFlags.Instance);
            if (sf == null || df == null) return;
            df.SetValue(dst, Value(sf.GetValue(src), df.FieldType));
        }

        void CopyFields(object src, object dst)
        {
            var st = src.GetType(); var dt = dst.GetType();
            foreach (var of in st.GetFields(BindingFlags.Public | BindingFlags.Instance))
            {
                var tf = dt.GetField(of.Name, BindingFlags.Public | BindingFlags.Instance);
                if (tf == null)
                {
                    missing.Add(st.Name + "." + of.Name);
                    continue;
                }
                object? ov = of.GetValue(src);
                if (tf.IsInitOnly)
                {
                    object? tv = tf.GetValue(dst);
                    if (tv is Array ta && ov is Array oa)
                    {
                        var elemT = ta.GetType().GetElementType() ?? typeof(object);
                        int n = Math.Min(ta.Length, oa.Length);
                        for (int i = 0; i < n; i++) ta.SetValue(Value(oa.GetValue(i), elemT), i);
                    }
                    continue;
                }
                tf.SetValue(dst, Value(ov, tf.FieldType));
            }
            // Also copy any public fields visible only on base classes not returned above (GetFields includes base public).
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
                var ng = t.FullName != null && t.FullName.StartsWith("Havok.hk2016.") ? t : g;
                return g.MakeGenericType(args);
            }
            if (t.IsArray) return TranslateType(t.GetElementType()!).MakeArrayType();
            return t;
        }
    }
}
