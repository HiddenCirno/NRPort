using System.Reflection;
using System.Text;
using Havok;
using Havok.Formats.Tagfile;
using Havok.hk2016;
using Havok.hk2018;
using StudioCore.Utilities;
using StudioCore.Renderer;

class Program
{
    static void Main(string[] args)
    {
        if (args.Length < 2) { Console.WriteLine("usage: IsshinBuild <cmd> ..."); return; }
        switch (args[0])
        {
            case "inspect": Inspect(args[1], args.Length > 2 ? args[2] : null); break;
            case "names": DumpNames(args[1], args.Length > 2 ? args[2] : null); break;
            case "skeleton": BuildSkeleton(args); break;
            case "clip": BuildClip(args); break;
            case "identity": BuildIdentity(args); break;
            case "behbnd": BuildBehbnd(args); break;
            case "physics": BuildPhysics(args); break;
            case "portphysics": PortPhysicsTool.Run(args); break;
            case "hitpatch": PatchHitReaction(args); break;
            case "convertbeh": BehConvertTool.Run(args); break;
            case "patchcmsg": PatchCmsgCommand(args); break;
            case "rebindclip": RebindClips(args); break;
            case "guardmerge": GuardMergeTool.Run(args); break;
            case "guardinspect": GuardPatchTool.Inspect(args); break;
            case "guarddirpatch": GuardPatchTool.Run(args); break;
            case "guarddirect": GuardDirectTool.Run(args); break;
            case "guardhit": GuardHitDirectTool.Run(args); break;
            case "attackpatch": AttackPatchTool.Run(args); break;
            case "p2patch": P2PatchTool.Run(args); break;
            case "animpose": AnimPoseTool.Run(args); break;
            case "dummytrace": DummyTraceTool.Run(args); break;
            case "bonetrace": BoneTraceTool.Run(args); break;
            default: Console.WriteLine("unknown cmd " + args[0]); break;
        }
    }

    static HavokTagfileSerializer Serializer(HavokSdk sdk, byte[]? compendium)
    {
        HavokTagfileSerializer s;
        if (sdk == HavokSdk.Hk2018)
            s = new HavokTagfileSerializer(Havok.hk2018.ClassSet.For(HavokProfile.NR), TagfileDialect.Hk2018);
        else
            s = new HavokTagfileSerializer(Havok.hk2016.ClassSet.For(HavokProfile.SDT), TagfileDialect.Hk2016);
        if (compendium != null)
        {
            if (sdk == HavokSdk.Hk2018)
            {
                // compendium read with same class set
                s.LoadCompendium(compendium);
            }
            else
            {
                s.LoadCompendium(compendium);
            }
        }
        return s;
    }

    static void Inspect(string path, string compPath)
    {
        var data = File.ReadAllBytes(path);
        var info = HavokFileInfo.Read(data);
        Console.WriteLine($"{path}: {info} usesCompendium={info.UsesCompendium}");
        byte[]? comp = null;
        if (compPath != null && File.Exists(compPath)) comp = File.ReadAllBytes(compPath);
        var ser = Serializer(info.Sdk, comp);
        var objects = ser.ReadAllObjects(data);
        Console.WriteLine($"objects={objects.Count}");
        foreach (var g in objects.GroupBy(o => o.GetType().FullName).OrderByDescending(g => g.Count()))
            Console.WriteLine($"  {g.Count(),4} {g.Key}");
        foreach (var o in objects)
        {
            var tn = o.GetType().Name;
            if (tn is "hkaSkeleton" or "hkaAnimationContainer" or "hkaAnimationBinding" or "hkaSplineCompressedAnimation" or "hkaDefaultAnimatedReferenceFrame" or "hkRootLevelContainer" or "hkRootLevelContainer+NamedVariant" or "hkbCharacterData" or "hkbCharacterStringData" or "hkbFootIkDriverInfo" or "hkbHandIkDriverInfo" or "hkbBehaviorGraphStringData" or "hkbModifierGenerator" or "hkbGetHandleOnBoneModifier" or "hkbHandIkControlsModifier" or "hkbFootIkControlsModifier" or "hkbBehaviorReferenceGenerator" or "hkbModifierList" or "hkbVariableBindingSet" or "hkaSkeletonMapperData")
            {
                Console.WriteLine($"--- {tn}");
                foreach (var f in o.GetType().GetFields(BindingFlags.Public | BindingFlags.Instance))
                {
                    object? v;
                    try { v = f.GetValue(o); } catch { continue; }
                    if (v == null) { Console.WriteLine($"  {f.Name}=null"); continue; }
                    if (v is string s) { Console.WriteLine($"  {f.Name}=\"{s}\""); continue; }
                    if (v.GetType().IsPrimitive || v.GetType().IsEnum) { Console.WriteLine($"  {f.Name}={v}"); continue; }
                    if (v is System.Collections.ICollection col)
                    {
                        string preview = "";
                        int n = 0;
                        foreach (var it in col) { if (n++ < 4) preview += (it?.ToString() ?? "null") + "; "; }
                        Console.WriteLine($"  {f.Name}=list({col.Count}) [{preview}]");
                    }
                    else Console.WriteLine($"  {f.Name}={v.GetType().Name}");
                }
            }
            if (tn == "hkaSkeletonMapper")
            {
                var md = o.GetType().GetField("m_mapping")?.GetValue(o);
                var sa = md?.GetType().GetField("m_skeletonA")?.GetValue(md) as Havok.hk2018.hkaSkeleton;
                var sb = md?.GetType().GetField("m_skeletonB")?.GetValue(md) as Havok.hk2018.hkaSkeleton;
                var sm = md?.GetType().GetField("m_simpleMappings")?.GetValue(md) as System.Collections.IList;
                var mdT = md?.GetType();
                var pmap = mdT?.GetField("m_partitionMap")?.GetValue(md) as System.Collections.IList;
                var sranges = mdT?.GetField("m_simpleMappingPartitionRanges")?.GetValue(md) as System.Collections.IList;
                var cranges = mdT?.GetField("m_chainMappingPartitionRanges")?.GetValue(md) as System.Collections.IList;
                var unm = mdT?.GetField("m_unmappedBones")?.GetValue(md) as System.Collections.IList;
                var ch = mdT?.GetField("m_chainMappings")?.GetValue(md) as System.Collections.IList;
                var keep = mdT?.GetField("m_keepUnmappedLocal")?.GetValue(md);
                var mtype = mdT?.GetField("m_mappingType")?.GetValue(md);
                string pmPrev = pmap != null ? string.Join(",", pmap.Cast<object>().Select(x => x.ToString())) : "";
                string srPrev = sranges != null ? string.Join(";", sranges.Cast<object>().Select(x => x?.GetType().GetField("m_startMappingIndex")?.GetValue(x) + "+" + x?.GetType().GetField("m_numMappings")?.GetValue(x))) : "";
                string umPrev = unm != null ? string.Join(",", unm.Cast<object>().Select(x => x.ToString())) : "";
                Console.WriteLine($"  MAPPER A={sa?.m_name}({sa?.m_bones.Count}) B={sb?.m_name}({sb?.m_bones.Count}) simple={sm?.Count} chain={ch?.Count} partMap={pmap?.Count}[{pmPrev}] simpleRanges={sranges?.Count}[{srPrev}] chainRanges={cranges?.Count} unmapped={unm?.Count}[{umPrev}] keepUnmappedLocal={keep} mappingType={mtype}");
                if (sm != null)
                {
                    var preview = new List<string>();
                    foreach (var it in sm)
                    {
                        var a = it?.GetType().GetField("m_boneA")?.GetValue(it);
                        var b = it?.GetType().GetField("m_boneB")?.GetValue(it);
                        string an = "", bn = "";
                        try {
                            if (sa != null && a is short ai && ai >= 0 && ai < sa.m_bones.Count) an = sa.m_bones[ai].m_name;
                            if (sb != null && b is short bi && bi >= 0 && bi < sb.m_bones.Count) bn = sb.m_bones[bi].m_name;
                        } catch {}
                        preview.Add($"{a}({an})->{b}({bn})");
                        if (preview.Count >= 64) break;
                    }
                    Console.WriteLine("    mappings: " + string.Join(", ", preview));
                    double maxT = 0, rotDev = 0, sDev = 0;
                    foreach (var it in sm)
                    {
                        var tr = it?.GetType().GetField("m_aFromBTransform")?.GetValue(it);
                        if (tr == null) continue;
                        var tt = tr.GetType();
                        var tv = (System.Numerics.Vector4)tt.GetField("m_translation").GetValue(tr);
                        var rv = (System.Numerics.Quaternion)tt.GetField("m_rotation").GetValue(tr);
                        var sv = (System.Numerics.Vector4)tt.GetField("m_scale").GetValue(tr);
                        maxT = Math.Max(maxT, Math.Max(Math.Abs(tv.X), Math.Max(Math.Abs(tv.Y), Math.Abs(tv.Z))));
                        rotDev = Math.Max(rotDev, Math.Min(1.0, Math.Abs(1.0 - Math.Abs(rv.W))));
                        sDev = Math.Max(sDev, Math.Max(Math.Abs(sv.X - 1), Math.Max(Math.Abs(sv.Y - 1), Math.Abs(sv.Z - 1))));
                    }
                    Console.WriteLine($"    aFromBTransform max |t|={maxT:0.#####} rotDev={rotDev:0.#####} scaleDev={sDev:0.#####}");
                }
            }
            if (tn == "hkaSkeleton")
            {
                var bones = (o.GetType().GetField("m_bones")?.GetValue(o) as System.Collections.IList);
                if (bones != null)
                {
                    var names = bones.Cast<object>().Select(b => b?.GetType().GetField("m_name")?.GetValue(b)?.ToString() ?? "?").ToList();
                    Console.WriteLine($"  SKEL_BONES({names.Count}): " + string.Join(",", names.Take(20)) + (names.Count > 20 ? " ... " + string.Join(",", names.Skip(Math.Max(0, names.Count - 5))) : ""));
                }
            }
            if (tn == "hkaSkeletonMapperData")
            {
                var sa = o.GetType().GetField("m_skeletonA")?.GetValue(o) as Havok.hk2018.hkaSkeleton;
                var sb = o.GetType().GetField("m_skeletonB")?.GetValue(o) as Havok.hk2018.hkaSkeleton;
                var sm = o.GetType().GetField("m_simpleMappings")?.GetValue(o) as System.Collections.IList;
                var pmap = o.GetType().GetField("m_partitionMap")?.GetValue(o) as System.Collections.IList;
                var sranges = o.GetType().GetField("m_simpleMappingPartitionRanges")?.GetValue(o) as System.Collections.IList;
                var cranges = o.GetType().GetField("m_chainMappingPartitionRanges")?.GetValue(o) as System.Collections.IList;
                var unm = o.GetType().GetField("m_unmappedBones")?.GetValue(o) as System.Collections.IList;
                var ch = o.GetType().GetField("m_chainMappings")?.GetValue(o) as System.Collections.IList;
                var keep = o.GetType().GetField("m_keepUnmappedLocal")?.GetValue(o);
                var mtype = o.GetType().GetField("m_mappingType")?.GetValue(o);
                string pmPrev = pmap != null ? string.Join(",", pmap.Cast<object>().Select(x => x.ToString())) : "";
                string srPrev = sranges != null ? string.Join(";", sranges.Cast<object>().Select(x => x?.GetType().GetField("m_startMappingIndex")?.GetValue(x) + "+" + x?.GetType().GetField("m_numMappings")?.GetValue(x))) : "";
                string umPrev = unm != null ? string.Join(",", unm.Cast<object>().Select(x => x.ToString())) : "";
                Console.WriteLine($"  MAPPER A={sa?.m_name}({sa?.m_bones.Count}) B={sb?.m_name}({sb?.m_bones.Count}) simple={sm?.Count} chain={ch?.Count} partMap={pmap?.Count}[{pmPrev}] simpleRanges={sranges?.Count}[{srPrev}] chainRanges={cranges?.Count} unmapped={unm?.Count}[{umPrev}] keepUnmappedLocal={keep} mappingType={mtype}");
                if (sm != null)
                {
                    var preview = new List<string>();
                    foreach (var it in sm)
                    {
                        var a = it?.GetType().GetField("m_boneA")?.GetValue(it);
                        var b = it?.GetType().GetField("m_boneB")?.GetValue(it);
                        string an = "", bn = "";
                        try {
                            if (sa != null && a is short ai && ai >= 0 && ai < sa.m_bones.Count) an = sa.m_bones[ai].m_name;
                            if (sb != null && b is short bi && bi >= 0 && bi < sb.m_bones.Count) bn = sb.m_bones[bi].m_name;
                        } catch {}
                        preview.Add($"{a}({an})->{b}({bn})");
                        if (preview.Count >= 64) break;
                    }
                    Console.WriteLine("    mappings: " + string.Join(", ", preview));
                }
            }
            if (tn == "hkbCharacterStringData")
            {
                var names = (o.GetType().GetField("m_characterPropertyNames")?.GetValue(o) as System.Collections.IEnumerable)?.Cast<object>().ToList() ?? new List<object>();
                Console.WriteLine("  PROPERTY_NAMES: " + string.Join(", ", names.Select((x, i) => $"{i}={x}")));
            }
            if (tn == "hkbVariableValueSet")
            {
                var words = (o.GetType().GetField("m_wordVariableValues")?.GetValue(o) as System.Collections.IEnumerable)?.Cast<object>().ToList() ?? new List<object>();
                Console.WriteLine("  WORD_VALUES: " + string.Join(", ", words.Select((x, i) => $"{i}={x?.GetType().GetField("m_value")?.GetValue(x)}")));
                var quads = (o.GetType().GetField("m_quadVariableValues")?.GetValue(o) as System.Collections.IEnumerable)?.Cast<object>().ToList() ?? new List<object>();
                Console.WriteLine("  QUAD_VALUES: " + string.Join(", ", quads.Select((x, i) => $"{i}={x}")));
            }
            if (tn == "hkbMirroredSkeletonInfo")
            {
                var fields = o.GetType().GetFields(BindingFlags.Public | BindingFlags.Instance);
                foreach (var f in fields)
                {
                    var v = f.GetValue(o);
                    if (v is System.Collections.ICollection col) Console.WriteLine($"  {f.Name}=list({col.Count})");
                    else Console.WriteLine($"  {f.Name}={v}");
                }
            }
        }
    }


    static void DumpNames(string path, string compPath)
    {
        var data = File.ReadAllBytes(path);
        var info = HavokFileInfo.Read(data);
        byte[]? comp = null;
        if (compPath != null && File.Exists(compPath)) comp = File.ReadAllBytes(compPath);
        var ser = Serializer(info.Sdk, comp);
        var objects = ser.ReadAllObjects(data);
        foreach (var o in objects)
        {
            if (o is Havok.hk2018.hkaSkeleton sk)
            {
                Console.WriteLine($"SKEL {sk.m_name} bones={sk.m_bones.Count}");
                for (int i = 0; i < sk.m_bones.Count; i++)
                    Console.WriteLine($"  {i}	{sk.m_bones[i].m_name}	parent={sk.m_parentIndices[i]}");
            }
            if (o is Havok.hk2018.hkaSkeletonMapper mp)
            {
                var md = mp.m_mapping;
                Console.WriteLine($"MAPPER {md.m_skeletonA?.m_name}({md.m_skeletonA?.m_bones.Count}) -> {md.m_skeletonB?.m_name}({md.m_skeletonB?.m_bones.Count}) simple={md.m_simpleMappings?.Count}");
                if (md.m_simpleMappings != null)
                {
                    int j = 0;
                    foreach (var sm in md.m_simpleMappings)
                    {
                        var fields = sm.GetType().GetFields();
                        string txt = string.Join(",", fields.Select(f => f.Name + "=" + f.GetValue(sm)));
                        if (j < 2)
                        {
                            var tf = sm.GetType().GetField("m_aFromBTransform")?.GetValue(sm);
                            if (tf != null)
                            {
                                var tfFields = tf.GetType().GetFields();
                                foreach (var f in tfFields)
                                {
                                    var v = f.GetValue(tf);
                                    if (v is System.Numerics.Vector4 v4) txt += $" | {f.Name}={v4}";
                                    else if (v is System.Numerics.Quaternion q) txt += $" | {f.Name}={q}";
                                    else txt += $" | {f.Name}={v}";
                                }
                            }
                        }
                        Console.WriteLine($"  M{j++}: {txt}");
                    }
                }
            }
        }
    }


    static void BuildPhysics(string[] args)
    {
        // physics <tplPhysicsHkx> <tplHkxpwv> <ourSkeletonHkx> <ourCompendium> <outHkx> <outHkxpwv>
        if (args.Length < 7) { Console.WriteLine("usage: physics <tplPhysics.hkx> <tpl.hkxpwv> <ourSkeleton.hkx> <ourCompendium> <out.hkx> <out.hkxpwv>"); return; }
        var physData = File.ReadAllBytes(args[1]);
        var physInfo = HavokFileInfo.Read(physData);
        var physSer = Serializer(physInfo.Sdk, null);
        var objs = physSer.ReadAllObjects(physData);
        var root = objs.OfType<Havok.hk2018.hkRootLevelContainer>().First();

        var skelData = File.ReadAllBytes(args[3]);
        var skelInfo = HavokFileInfo.Read(skelData);
        var skelSer = Serializer(skelInfo.Sdk, File.ReadAllBytes(args[4]));
        var skelObjs = skelSer.ReadAllObjects(skelData);
        var srcSkel = skelObjs.OfType<Havok.Shared.IHavokSkeleton>().First();
        int ourCount = srcSkel.BoneCount;
        var ourNames = Enumerable.Range(0, ourCount).Select(i => srcSkel.GetBoneName(i) ?? "").ToList();
        var ourIndex = new Dictionary<string, int>();
        for (int i = 0; i < ourCount; i++) if (!ourIndex.ContainsKey(ourNames[i])) ourIndex[ourNames[i]] = i;

        var oldMaster = objs.OfType<Havok.hk2018.hkaSkeleton>().First(s => s.m_name == "Master");
        int oldCount = oldMaster.m_bones.Count;
        var oldNames = oldMaster.m_bones.Select(b => b.m_name ?? "").ToList();

        // Replace anim skeleton copy with our 199-bone skeleton.
        oldMaster.m_name = "Master";
        oldMaster.m_parentIndices = new List<short>();
        oldMaster.m_bones = new List<Havok.hk2018.hkaBone>();
        oldMaster.m_referencePose = new List<Havok.hk2018.hkQsTransform>();
        for (int i = 0; i < ourCount; i++)
        {
            var pose = srcSkel.GetReferencePose(i);
            oldMaster.m_parentIndices.Add(srcSkel.GetParent(i));
            oldMaster.m_bones.Add(new Havok.hk2018.hkaBone { m_name = ourNames[i] });
            oldMaster.m_referencePose.Add(new Havok.hk2018.hkQsTransform
            {
                m_translation = new System.Numerics.Vector4(pose.Translation, 1f),
                m_rotation = pose.Rotation,
                m_scale = new System.Numerics.Vector4(pose.Scale, 0f)
            });
        }
        Console.WriteLine($"replaced physics anim skeleton: old={oldCount} our={ourCount}");

        // Retarget mapper indices from old anim skeleton names to our skeleton indices.
        int mapperCount = 0, mappingCount = 0;
        foreach (var mp in objs.OfType<Havok.hk2018.hkaSkeletonMapper>())
        {
            var md = mp.m_mapping;
            var sa = md.m_skeletonA;
            var sb = md.m_skeletonB;
            bool animInA = ReferenceEquals(sa, oldMaster);
            bool animInB = ReferenceEquals(sb, oldMaster);
            if (!animInA && !animInB) continue;
            mapperCount++;
            var list = md.m_simpleMappings;
            if (list == null) continue;
            var mappedB = new HashSet<short>();
            foreach (var sm in list)
            {
                var t = sm.GetType();
                var fa = t.GetField("m_boneA");
                var fb = t.GetField("m_boneB");
                short oldIdx = (short)(animInA ? fa.GetValue(sm) : fb.GetValue(sm));
                string name = oldIdx >= 0 && oldIdx < oldNames.Count ? oldNames[oldIdx] : "";
                if (!ourIndex.TryGetValue(name, out int newIdx))
                {
                    Console.WriteLine($"WARN mapper bone missing: {oldIdx} {name}");
                    continue;
                }
                if (animInA) fa.SetValue(sm, (short)newIdx);
                else { fb.SetValue(sm, (short)newIdx); mappedB.Add((short)newIdx); }
                mappingCount++;
            }
            // m_unmappedBones refers to skeleton B bones without a mapping (for
            // Ragdoll->Master this is the old Master's unmapped bone list). Rebuild it
            // for the replaced skeleton so keepUnmappedLocal covers the new bone set.
            if (animInB)
            {
                var unmapped = Enumerable.Range(0, ourCount)
                    .Where(i => !mappedB.Contains((short)i))
                    .Select(i => (short)i)
                    .ToList();
                md.m_unmappedBones = unmapped;
                Console.WriteLine($"rebuilt mapper unmappedBones: {unmapped.Count} (B=Master {ourCount})");
            }
            else
            {
                md.m_unmappedBones = new List<short>();
                Console.WriteLine("cleared mapper unmappedBones (B=Ragdoll all mapped)");
            }
        }
        Console.WriteLine($"mappers={mapperCount} mappings={mappingCount}");
        var outHkx = physSer.Write(root);
        File.WriteAllBytes(args[5], outHkx);
        Console.WriteLine($"wrote {args[5]} bytes={outHkx.Length}");

        // Rebuild hkxpwv: adjust anim-bone count and pad bone mapping section.
        var pwv = File.ReadAllBytes(args[2]);
        int ver = BitConverter.ToInt32(pwv, 0);
        ushort unk0 = BitConverter.ToUInt16(pwv, 4);
        ushort n1 = BitConverter.ToUInt16(pwv, 6);
        ushort n2 = BitConverter.ToUInt16(pwv, 8);
        ushort n3 = BitConverter.ToUInt16(pwv, 10);
        int off = 0x20;
        byte[] sec1 = pwv[off..(off + n1 * 4)]; off += n1 * 4;
        byte[] sec2Old = pwv[off..(off + n2 * 8)]; off += n2 * 8;
        byte[] sec3 = pwv[off..(off + n3 * 16)];
        byte[] sec2 = new byte[ourCount * 8];
        // Existing entries are (u16 0xffff, u16 0, u32 0) placeholders; copy prefix and pad the rest.
        int copyEntries = Math.Min(n2, ourCount);
        Array.Copy(sec2Old, sec2, copyEntries * 8);
        for (int i = n2; i < ourCount; i++)
        {
            // default entry: 8 bytes of ff ff 00 00 00 00 00 00 if template used that
            Array.Copy(sec2Old, 0, sec2, i * 8, 8);
        }
        using (var ms = new MemoryStream())
        using (var bw = new BinaryWriter(ms))
        {
            bw.Write(ver); bw.Write(unk0); bw.Write(n1); bw.Write((ushort)ourCount); bw.Write(n3);
            bw.Write(new byte[0x20 - 12]);
            bw.Write(sec1); bw.Write(sec2); bw.Write(sec3);
            File.WriteAllBytes(args[6], ms.ToArray());
            Console.WriteLine($"wrote {args[6]} bytes={ms.Length} n1={n1} n2={ourCount} n3={n3}");
        }
    }

    static void BuildSkeleton(string[] args)
    {
        // skeleton <src> <srcComp> <template> <templateComp> <out> <name>
        if (args.Length < 7) { Console.WriteLine("usage: skeleton <src> <srcComp> <template> <templateComp> <out> <name>"); return; }
        var srcData = File.ReadAllBytes(args[1]);
        var srcInfo = HavokFileInfo.Read(srcData);
        var srcSer = Serializer(srcInfo.Sdk, File.ReadAllBytes(args[2]));
        var srcObjs = srcSer.ReadAllObjects(srcData);
        var srcSkel = srcObjs.OfType<Havok.Shared.IHavokSkeleton>().First();

        var tplData = File.ReadAllBytes(args[3]);
        var tplInfo = HavokFileInfo.Read(tplData);
        var tplSer = Serializer(tplInfo.Sdk, File.ReadAllBytes(args[4]));
        var tplObjs = tplSer.ReadAllObjects(tplData);
        var root = tplObjs.OfType<Havok.hk2018.hkRootLevelContainer>().First();
        var skel = tplObjs.OfType<Havok.hk2018.hkaSkeleton>().First();
        var count = srcSkel.BoneCount;
        skel.m_name = args[6];
        skel.m_parentIndices = new List<short>();
        skel.m_bones = new List<Havok.hk2018.hkaBone>();
        skel.m_referencePose = new List<Havok.hk2018.hkQsTransform>();
        for (int i = 0; i < count; i++)
        {
            var pose = srcSkel.GetReferencePose(i);
            skel.m_parentIndices.Add(srcSkel.GetParent(i));
            skel.m_bones.Add(new Havok.hk2018.hkaBone { m_name = srcSkel.GetBoneName(i) ?? "" });
            skel.m_referencePose.Add(new Havok.hk2018.hkQsTransform
            {
                m_translation = new System.Numerics.Vector4(pose.Translation, 1f),
                m_rotation = pose.Rotation,
                m_scale = new System.Numerics.Vector4(pose.Scale, 0f)
            });
        }
        var outBytes = tplSer.Write(root);
        File.WriteAllBytes(args[5], outBytes);
        Console.WriteLine($"wrote skeleton {args[5]} bones={count} bytes={outBytes.Length}");
    }

    static HavokTransformData SampleTrack(SplineCompressedAnimation.TransformTrack t, float frameInBlock)
    {
        var x = new HavokTransformData();
        if (t.SplineScale != null)
        {
            x.Scale = new System.Numerics.Vector3(
                t.SplineScale.GetValueX(frameInBlock) ?? 1f,
                t.SplineScale.GetValueY(frameInBlock) ?? 1f,
                t.SplineScale.GetValueZ(frameInBlock) ?? 1f);
        }
        else x.Scale = t.StaticScale;
        if (t.SplineRotation != null) x.Rotation = t.SplineRotation.GetValue(frameInBlock);
        else if (t.HasStaticRotation) x.Rotation = t.StaticRotation;
        else x.Rotation = System.Numerics.Quaternion.Identity;
        if (t.SplinePosition != null)
        {
            x.Translation = new System.Numerics.Vector3(
                t.SplinePosition.GetValueX(frameInBlock) ?? 0f,
                t.SplinePosition.GetValueY(frameInBlock) ?? 0f,
                t.SplinePosition.GetValueZ(frameInBlock) ?? 0f);
        }
        else x.Translation = t.StaticPosition;
        if (!float.IsFinite(x.Rotation.X + x.Rotation.Y + x.Rotation.Z + x.Rotation.W)) x.Rotation = System.Numerics.Quaternion.Identity;
        if (!float.IsFinite(x.Translation.X + x.Translation.Y + x.Translation.Z)) x.Translation = System.Numerics.Vector3.Zero;
        if (!float.IsFinite(x.Scale.X + x.Scale.Y + x.Scale.Z)) x.Scale = System.Numerics.Vector3.One;
        return x;
    }

    static void BuildClip(string[] args)
    {
        // clip <src_hkx> <srcComp> <template_nr_hkx> <template_nrComp> <out> <skeletonName> [blendHint] [startFrame] [outFrameCount]
        if (args.Length < 7) { Console.WriteLine("usage: clip <src> <srcComp> <tpl> <tplComp> <out> <skeletonName> [blendHint] [startFrame] [outFrameCount]"); return; }
        var srcData = File.ReadAllBytes(args[1]);
        var srcInfo = HavokFileInfo.Read(srcData);
        var srcSer = Serializer(srcInfo.Sdk, File.ReadAllBytes(args[2]));
        var srcObjs = srcSer.ReadAllObjects(srcData);
        var srcAnim = srcObjs.OfType<Havok.Shared.IHavokSplineAnimation>().First();
        var srcRef = srcObjs.OfType<Havok.Shared.IHavokReferenceFrame>().FirstOrDefault();
        int trackCount = srcAnim.TransformTrackCount;
        int srcFrameCount = srcAnim.FrameCount;
        int startFrame = args.Length > 8 ? int.Parse(args[8]) : 0;
        int frameCount = args.Length > 9 ? int.Parse(args[9]) : srcFrameCount - startFrame;
        if (startFrame < 0 || startFrame >= srcFrameCount || frameCount < 2 || startFrame + frameCount > srcFrameCount)
            throw new Exception($"bad clip range start={startFrame} count={frameCount} srcFrames={srcFrameCount}");
        int blocks = srcAnim.BlockCount;
        int maxFramesPerBlock = srcAnim.MaxFramesPerBlock;
        var blockOffsets = srcAnim.BlockOffsets?.ToArray();
        int floatTracks = srcAnim.FloatTrackCount;
        var dataBytes = srcAnim.Data.ToArray();
        Console.WriteLine($"source clip: tracks={trackCount} frames={srcFrameCount} blocks={blocks} maxFramesPerBlock={maxFramesPerBlock} frameDur={srcAnim.FrameDuration} data={dataBytes.Length} ref={srcRef?.SampleCount ?? 0} range=[{startFrame},{startFrame + frameCount})");
        if (blocks < 1) { Console.WriteLine("no blocks"); return; }
        var decoded = SplineCompressedAnimation.ReadSplineCompressedAnimByteBlock(false, dataBytes, trackCount, blocks, blockOffsets, floatTracks);

        HavokTransformData Sample(int track, float frame)
        {
            float srcFrame = frame + startFrame;
            int span = maxFramesPerBlock - 1;
            if (span <= 0) span = 1;
            int block = Math.Clamp((int)(srcFrame / span), 0, decoded.Count - 1);
            float fib = Math.Max(0f, srcFrame - block * span);
            return SampleTrack(decoded[block][track], fib);
        }

        var settings = SplineEncodeSettings.ForCharacterClips();
        var enc = SplineCompressedEncoder.Encode(frameCount, trackCount, 0, Sample, null, srcAnim.FrameDuration, settings);
        Console.WriteLine($"encoded: frames={enc.FrameCount} blocks={enc.BlockCount} maxFrames={enc.MaxFramesPerBlock} data={enc.Data.Length} worst={enc.WorstErrorRatio} missed={enc.MissedGroups}");

        var tplData = File.ReadAllBytes(args[3]);
        var tplInfo = HavokFileInfo.Read(tplData);
        var tplSer = Serializer(tplInfo.Sdk, File.ReadAllBytes(args[4]));
        var tplObjs = tplSer.ReadAllObjects(tplData);
        var root = tplObjs.OfType<Havok.hk2018.hkRootLevelContainer>().First();
        var anim = tplObjs.OfType<Havok.hk2018.hkaSplineCompressedAnimation>().FirstOrDefault();
        var binding = tplObjs.OfType<Havok.hk2018.hkaAnimationBinding>().First();
        if (anim == null) { Console.WriteLine("template has no spline animation"); return; }
        anim.m_type = Havok.hk2018.hkaAnimation.AnimationType.HK_SPLINE_COMPRESSED_ANIMATION;
        anim.m_duration = enc.Duration;
        anim.m_numberOfTransformTracks = enc.TransformTrackCount;
        anim.m_numberOfFloatTracks = 0;
        anim.m_numFrames = enc.FrameCount;
        anim.m_numBlocks = enc.BlockCount;
        anim.m_maxFramesPerBlock = enc.MaxFramesPerBlock;
        anim.m_maskAndQuantizationSize = enc.MaskAndQuantizationSize;
        anim.m_blockDuration = enc.BlockDuration;
        anim.m_blockInverseDuration = enc.BlockInverseDuration;
        anim.m_frameDuration = enc.FrameDuration;
        anim.m_blockOffsets = enc.BlockOffsets.ToList();
        anim.m_floatBlockOffsets = enc.FloatBlockOffsets.ToList();
        anim.m_data = enc.Data.ToList();
        anim.m_endian = 0;
        var refTpl = tplObjs.OfType<Havok.hk2018.hkaDefaultAnimatedReferenceFrame>().FirstOrDefault();
        if (srcRef != null && refTpl != null && srcRef.SampleCount > 0)
        {
            refTpl.m_up = srcRef.Up;
            refTpl.m_forward = srcRef.Forward;
            refTpl.m_duration = enc.Duration;
            refTpl.m_referenceFrameSamples.Clear();
            System.Numerics.Vector4 RefSample(int outFrame)
            {
                if (srcRef.SampleCount == 1) return srcRef.GetSample(0);
                if (srcRef.SampleCount == srcFrameCount)
                    return srcRef.GetSample(Math.Clamp(startFrame + outFrame, 0, srcRef.SampleCount - 1));
                float f = frameCount <= 1 ? 0f : (startFrame + outFrame) * (srcRef.SampleCount - 1f) / Math.Max(1, srcFrameCount - 1);
                int i0 = Math.Clamp((int)MathF.Floor(f), 0, srcRef.SampleCount - 1);
                int i1 = Math.Min(srcRef.SampleCount - 1, i0 + 1);
                return System.Numerics.Vector4.Lerp(srcRef.GetSample(i0), srcRef.GetSample(i1), f - i0);
            }
            var baseS = RefSample(0);
            for (int i = 0; i < enc.FrameCount; i++)
            {
                var s = RefSample(i);
                refTpl.m_referenceFrameSamples.Add(new System.Numerics.Vector4(s.X - baseS.X, s.Y - baseS.Y, s.Z - baseS.Z, s.W - baseS.W));
            }
            anim.m_extractedMotion = refTpl;
            var lastS = refTpl.m_referenceFrameSamples[^1];
            Console.WriteLine($"root motion: samples={refTpl.m_referenceFrameSamples.Count} last=({lastS.X:0.###},{lastS.Y:0.###},{lastS.Z:0.###},{lastS.W:0.###})");
        }
        else
        {
            anim.m_extractedMotion = null;
            Console.WriteLine("root motion: none");
        }
        anim.m_annotationTracks = new List<Havok.hk2018.hkaAnnotationTrack>();
        binding.m_originalSkeletonName = args[6];
        binding.m_transformTrackToBoneIndices = Enumerable.Range(0, trackCount).Select(i => (short)i).ToList();
        binding.m_floatTrackToFloatSlotIndices = new List<short>();
        binding.m_partitionIndices = new List<short>();
        int blendHint = args.Length > 7 ? int.Parse(args[7]) : 0;
        binding.m_blendHint = (Havok.hk2018.hkaAnimationBinding.BlendHint)blendHint;
        var outBytes = tplSer.Write(root);
        File.WriteAllBytes(args[5], outBytes);
        Console.WriteLine($"wrote clip {args[5]} bytes={outBytes.Length}");
    }

    static void BuildIdentity(string[] args)
    {
        // identity <tpl_nr_hkx> <tpl_nrComp> <out> <skeletonName> <trackCount> [blendHint=1]
        if (args.Length < 6) { Console.WriteLine("usage: identity <tpl> <tplComp> <out> <skeletonName> <trackCount> [blendHint]"); return; }
        int trackCount = int.Parse(args[5]);
        int blend = args.Length > 6 ? int.Parse(args[6]) : 1;
        int frameCount = 2;
        float frameDuration = 1f / 30f;
        HavokTransformData Sample(int t, float f) => new HavokTransformData
        {
            Translation = System.Numerics.Vector3.Zero,
            Rotation = System.Numerics.Quaternion.Identity,
            Scale = System.Numerics.Vector3.One
        };
        var enc = SplineCompressedEncoder.Encode(frameCount, trackCount, 0, Sample, null, frameDuration, SplineEncodeSettings.ForCharacterClips());
        var tplData = File.ReadAllBytes(args[1]);
        var tplInfo = HavokFileInfo.Read(tplData);
        var tplSer = Serializer(tplInfo.Sdk, File.ReadAllBytes(args[2]));
        var tplObjs = tplSer.ReadAllObjects(tplData);
        var root = tplObjs.OfType<Havok.hk2018.hkRootLevelContainer>().First();
        var anim = tplObjs.OfType<Havok.hk2018.hkaSplineCompressedAnimation>().First();
        var binding = tplObjs.OfType<Havok.hk2018.hkaAnimationBinding>().First();
        anim.m_type = Havok.hk2018.hkaAnimation.AnimationType.HK_SPLINE_COMPRESSED_ANIMATION;
        anim.m_duration = enc.Duration; anim.m_numberOfTransformTracks = enc.TransformTrackCount; anim.m_numberOfFloatTracks = 0;
        anim.m_numFrames = enc.FrameCount; anim.m_numBlocks = enc.BlockCount; anim.m_maxFramesPerBlock = enc.MaxFramesPerBlock;
        anim.m_maskAndQuantizationSize = enc.MaskAndQuantizationSize; anim.m_blockDuration = enc.BlockDuration;
        anim.m_blockInverseDuration = enc.BlockInverseDuration; anim.m_frameDuration = enc.FrameDuration;
        anim.m_blockOffsets = enc.BlockOffsets.ToList(); anim.m_floatBlockOffsets = enc.FloatBlockOffsets.ToList();
        anim.m_data = enc.Data.ToList(); anim.m_endian = 0; anim.m_extractedMotion = null;
        anim.m_annotationTracks = new List<Havok.hk2018.hkaAnnotationTrack>();
        binding.m_originalSkeletonName = args[4];
        binding.m_transformTrackToBoneIndices = Enumerable.Range(0, trackCount).Select(i => (short)i).ToList();
        binding.m_floatTrackToFloatSlotIndices = new List<short>();
        binding.m_partitionIndices = new List<short>();
        binding.m_blendHint = (Havok.hk2018.hkaAnimationBinding.BlendHint)blend;
        var outBytes = tplSer.Write(root);
        File.WriteAllBytes(args[3], outBytes);
        Console.WriteLine($"wrote identity {args[3]} tracks={trackCount} blend={blend} bytes={outBytes.Length}");
    }

    static void PatchStrings(object obj, string oldS, string newS, HashSet<object> seen)
    {
        if (obj == null || obj is string || obj.GetType().IsPrimitive || obj.GetType().IsEnum) return;
        if (!seen.Add(obj)) return;
        if (obj is System.Collections.IEnumerable en && !(obj is string))
        {
            foreach (var item in en)
            {
                if (item is string str) { /* handled by caller list? cannot replace in place */ }
                else if (item != null) PatchStrings(item, oldS, newS, seen);
            }
            return;
        }
        foreach (var f in obj.GetType().GetFields(BindingFlags.Public | BindingFlags.Instance))
        {
            object? v;
            try { v = f.GetValue(obj); } catch { continue; }
            if (v == null) continue;
            if (v is string str)
            {
                if (str.Contains(oldS))
                {
                    try { f.SetValue(obj, str.Replace(oldS, newS)); } catch { }
                }
                continue;
            }
            if (v.GetType().IsPrimitive || v.GetType().IsEnum) continue;
            if (v is System.Collections.IList list)
            {
                for (int i = 0; i < list.Count; i++)
                {
                    var item = list[i];
                    if (item is string s2 && s2.Contains(oldS)) list[i] = s2.Replace(oldS, newS);
                    else if (item != null && !(item is string)) PatchStrings(item, oldS, newS, seen);
                }
                continue;
            }
            if (v is Havok.IHavokObject)
                PatchStrings(v, oldS, newS, seen);
            else if (!v.GetType().IsValueType)
                PatchStrings(v, oldS, newS, seen);
        }
    }

    static void PatchCmsgCommand(string[] args)
    {
        // patchcmsg <in.hkx> <out.hkx> <animId> <animName> <internalIdx> <cmsgName>...
        if (args.Length < 7) { Console.WriteLine("usage: patchcmsg <in.hkx> <out.hkx> <animId> <animName> <internalIdx> <cmsgName>..."); return; }
        var data = File.ReadAllBytes(args[1]);
        var info = HavokFileInfo.Read(data);
        var ser = Serializer(info.Sdk, null);
        var objs = ser.ReadAllObjects(data);
        var root = objs.OfType<Havok.hk2018.hkRootLevelContainer>().First();
        int animId = int.Parse(args[3]);
        string animName = args[4];
        short internalIdx = short.Parse(args[5]);
        for (int a = 6; a < args.Length; a++)
        {
            var cmsg = objs.OfType<Havok.hk2018.CustomManualSelectorGenerator>().FirstOrDefault(c => c.m_name == args[a]);
            if (cmsg == null) { Console.WriteLine("WARN missing CMSG " + args[a]); continue; }
            cmsg.m_animId = animId;
            int n = 0;
            foreach (var g in cmsg.m_generators)
            {
                if (g is Havok.hk2018.hkbClipGenerator clip && (clip.m_animationName ?? "").StartsWith("a000_"))
                {
                    Console.WriteLine($"  {args[a]}: clip {clip.m_name}: {clip.m_animationName}({clip.m_mode}) -> {animName}({internalIdx}, MODE_SINGLE_PLAY)");
                    clip.m_animationName = animName;
                    clip.m_animationInternalId = internalIdx;
                    clip.m_mode = Havok.hk2018.hkbClipGenerator.PlaybackMode.MODE_SINGLE_PLAY;
                    n++;
                }
            }
            if (n == 0) Console.WriteLine("WARN no a000 clip in " + args[a]);
        }
        var outBytes = ser.Write(root);
        File.WriteAllBytes(args[2], outBytes);
        Console.WriteLine($"wrote {args[2]} bytes={outBytes.Length}");
    }

    static void PatchHitReaction(string[] args)
    {
        // hitpatch <in.hkx> <out.hkx> [smallMiddleAnimId=8081] [largeAnimId=8082]
        if (args.Length < 3) { Console.WriteLine("usage: hitpatch <in.hkx> <out.hkx> [smallMiddleAnimId] [largeAnimId]"); return; }
        int smallId = args.Length > 3 ? int.Parse(args[3]) : 8081;
        int largeId = args.Length > 4 ? int.Parse(args[4]) : 8082;
        string smallName = $"a000_{smallId:D6}";
        string largeName = $"a000_{largeId:D6}";
        var data = File.ReadAllBytes(args[1]);
        var info = HavokFileInfo.Read(data);
        var ser = Serializer(info.Sdk, null);
        var objs = ser.ReadAllObjects(data);
        var root = objs.OfType<Havok.hk2018.hkRootLevelContainer>().First();
        var sd = objs.OfType<Havok.hk2018.hkbBehaviorGraphStringData>().First();
        int idx81 = sd.m_animationNames.Count;
        sd.m_animationNames.Add(@"..\..\..\..\..\Model\chr\c6390\hkx\" + smallName + ".hkx");
        int idx82 = idx81;
        if (largeId != smallId) {
            idx82 = sd.m_animationNames.Count;
            sd.m_animationNames.Add(@"..\..\..\..\..\Model\chr\c6390\hkx\" + largeName + ".hkx");
        }
        void Patch(string cmsgName, int animId, string animName, int internalIdx)
        {
            var cmsg = objs.OfType<Havok.hk2018.CustomManualSelectorGenerator>().FirstOrDefault(c => c.m_name == cmsgName);
            if (cmsg == null) { Console.WriteLine("WARN missing CMSG " + cmsgName); return; }
            cmsg.m_animId = animId;
            cmsg.m_animeEndEventType = Havok.hk2018.CustomManualSelectorGenerator.AnimeEndEventType.FireIdleEvent;
            int n = 0;
            foreach (var g in cmsg.m_generators)
            {
                if (g is Havok.hk2018.hkbClipGenerator clip && (clip.m_animationName ?? "").StartsWith("a000_"))
                {
                    Console.WriteLine($"  {cmsgName}: clip {clip.m_name}: {clip.m_animationName}(internal={clip.m_animationInternalId},{clip.m_mode}) -> {animName}(internal={internalIdx}, MODE_SINGLE_PLAY)");
                    clip.m_animationName = animName;
                    clip.m_animationInternalId = (short)internalIdx;
                    clip.m_mode = Havok.hk2018.hkbClipGenerator.PlaybackMode.MODE_SINGLE_PLAY;
                    n++;
                }
            }
            if (n == 0) Console.WriteLine("WARN no a000 clip in " + cmsgName);
        }
        Patch("DamageSmallFrontFireBlend_NoAdd_CMSG", smallId, smallName, idx81);
        Patch("DamageMiddleFrontFireBlend_NoAdd_CMSG", smallId, smallName, idx81);
        Patch("DamageLargeFrontFireBlend_NoAdd_CMSG", largeId, largeName, idx82);
        // c2130 (boss graph) only keeps the fire-element weighted child; unbind its weight
        // so normal (non-fire) hits actually blend the full-body reaction clip above.
        void Unbind(string blendName)
        {
            var bg = objs.OfType<Havok.hk2018.hkbBlenderGenerator>().FirstOrDefault(b => b.m_name == blendName);
            if (bg == null) { Console.WriteLine("WARN missing blender " + blendName); return; }
            foreach (var ch in bg.m_children)
            {
                if (ch == null) continue;
                string genName = ch.m_generator is Havok.hk2018.hkbGenerator gg ? (gg.m_name ?? gg.GetType().Name) : "null";
                Console.WriteLine($"  unbind {blendName}: child={ch.m_generator?.GetType().Name}({genName}) weight={ch.m_weight} worldWeight={ch.m_worldFromModelWeight} bindings={ch.m_variableBindingSet?.m_bindings.Count ?? 0}");
                ch.m_variableBindingSet = null;
                ch.m_weight = 1f;
            }
        }
        Unbind("DamageSmallFront Blend");
        Unbind("DamageMiddleFront Blend");
        Unbind("DamageLargeFront Blend");
        var outBytes = ser.Write(root);
        File.WriteAllBytes(args[2], outBytes);
        Console.WriteLine($"wrote {args[2]} bytes={outBytes.Length} anims={sd.m_animationNames.Count}");
    }

    static void RebindClips(string[] args)
    {
        // rebindclip <in.hkx> <out.hkx> <oldAnim>=<newAnim> ...
        // Replaces every hkbClipGenerator whose m_animationName equals oldAnim
        // (all selectors, e.g. Attack/Ridden/Ride variants) with newAnim and
        // points m_animationInternalId at an animationNames entry for newAnim.
        if (args.Length < 4) { Console.WriteLine("usage: rebindclip <in.hkx> <out.hkx> <oldAnim>=<newAnim> ..."); return; }
        var data = File.ReadAllBytes(args[1]);
        var info = HavokFileInfo.Read(data);
        var ser = Serializer(info.Sdk, null);
        var objs = ser.ReadAllObjects(data);
        var root = objs.OfType<Havok.hk2018.hkRootLevelContainer>().First();
        var sd = objs.OfType<Havok.hk2018.hkbBehaviorGraphStringData>().First();
        int EnsureAnimPath(string animName)
        {
            for (int i = 0; i < sd.m_animationNames.Count; i++)
            {
                var n = (sd.m_animationNames[i] ?? "").Replace('\\', '/');
                if (n.EndsWith("/" + animName + ".hkx", StringComparison.OrdinalIgnoreCase)) return i;
            }
            string path = @"..\..\..\..\..\Model\chr\c6390\hkx\" + animName + ".hkx";
            sd.m_animationNames.Add(path);
            Console.WriteLine($"  + animString[{sd.m_animationNames.Count - 1}] = {path}");
            return sd.m_animationNames.Count - 1;
        }
        int changed = 0;
        for (int a = 3; a < args.Length; a++)
        {
            var parts = args[a].Split('=', 2);
            if (parts.Length != 2) { Console.WriteLine("WARN bad mapping " + args[a]); continue; }
            string oldName = parts[0], newName = parts[1];
            int newIdx = EnsureAnimPath(newName);
            int n = 0;
            foreach (var clip in objs.OfType<Havok.hk2018.hkbClipGenerator>())
            {
                if (!string.Equals(clip.m_animationName, oldName, StringComparison.OrdinalIgnoreCase)) continue;
                Console.WriteLine($"  clip {clip.m_name}: {clip.m_animationName}(internal={clip.m_animationInternalId}) -> {newName}(internal={newIdx})");
                clip.m_animationName = newName;
                clip.m_animationInternalId = (short)newIdx;
                if ((clip.m_name ?? "").StartsWith(oldName, StringComparison.OrdinalIgnoreCase))
                    clip.m_name = newName + clip.m_name!.Substring(oldName.Length);
                n++; changed++;
            }
            Console.WriteLine($"  {oldName} -> {newName}: clips={n}");
        }
        var outBytes = ser.Write(root);
        File.WriteAllBytes(args[2], outBytes);
        Console.WriteLine($"wrote {args[2]} bytes={outBytes.Length} changedClips={changed} anims={sd.m_animationNames.Count}");
    }

    static void BuildBehbnd(string[] args)
    {
        // behbnd <donor_dir> <out_dir> <oldName> <newName>
        if (args.Length < 5) { Console.WriteLine("usage: behbnd <donor_dir> <out_dir> <oldName> <newName>"); return; }
        string donor = args[1], outDir = args[2], oldN = args[3], newN = args[4];
        Directory.CreateDirectory(Path.Combine(outDir, "Characters"));
        Directory.CreateDirectory(Path.Combine(outDir, "Behaviors"));
        var hk = HavokProfile.NR;
        HavokTagfileSerializer Ser() => new HavokTagfileSerializer(Havok.hk2018.ClassSet.For(hk), TagfileDialect.Hk2018);

        // Main graph copied verbatim.
        File.Copy(Path.Combine(donor, "Behaviors", "c9997.hkx"), Path.Combine(outDir, "Behaviors", "c9997.hkx"), true);

        // Project/root file.
        foreach (var (srcRel, dstRel, mode) in new[] {
            ($"c2130.hkx", $"{newN}.hkx", "root"),
            ($"Behaviors/c2130.hkx", $"Behaviors/{newN}.hkx", "wrapper"),
            ($"Characters/c2130.hkx", $"Characters/{newN}.hkx", "characters")
        })
        {
            var srcPath = Path.Combine(donor, srcRel.Replace('/', Path.DirectorySeparatorChar));
            var data = File.ReadAllBytes(srcPath);
            var ser = Ser();
            var objs = ser.ReadAllObjects(data);
            var root = objs.OfType<Havok.hk2018.hkRootLevelContainer>().First();
            PatchStrings(root, oldN, newN, new HashSet<object>(ReferenceEqualityComparer.Instance));
            if (mode == "wrapper")
            {
                foreach (var o in objs)
                {
                    var tn = o.GetType().Name;
                    if (tn == "hkbFootIkControlsModifier" || tn == "hkbHandIkControlsModifier")
                    {
                        var f = o.GetType().GetField("m_enable");
                        f?.SetValue(o, false);
                    }
                    if (tn == "hkbGetHandleOnBoneModifier")
                    {
                        o.GetType().GetField("m_enable")?.SetValue(o, false);
                        o.GetType().GetField("m_animationBoneIndex")?.SetValue(o, (short)-1);
                        o.GetType().GetField("m_ragdollBoneIndex")?.SetValue(o, (short)-1);
                    }
                }
            }
            if (mode == "characters")
            {
                var charData = objs.OfType<Havok.hk2018.hkbCharacterData>().First();
                var sd = charData.m_stringData!;
                var vs = charData.m_characterPropertyValues!;
                var names = sd.m_characterPropertyNames.Select(x => x ?? "").ToList();
                void SetProp(string name, int value)
                {
                    int idx = names.IndexOf(name);
                    if (idx >= 0 && idx < vs.m_wordVariableValues.Count)
                    {
                        vs.m_wordVariableValues[idx].m_value = value;
                        Console.WriteLine($"  prop {name}[{idx}] = {value}");
                    }
                }
                // Isshin skeleton indices: Spine=39, Spine1=40, Spine2=41, Neck=72, Head=73.
                SetProp("RefTwistNeckStart", 72);
                SetProp("RefTwistNeckEnd", 73);
                SetProp("RefTwistSpineStart", 39);
                SetProp("RefTwistSpineEnd", 41);
                SetProp("RefTwistEnable", 0);
                SetProp("RefQuadrupedTwistEnable", 0);
                foreach (var o in objs)
                {
                    var tn = o.GetType().Name;
                    if (tn == "hkbFootIkDriverInfo")
                    {
                        var f = o.GetType().GetField("m_legs");
                        (f?.GetValue(o) as System.Collections.IList)?.Clear();
                    }
                    if (tn == "hkbHandIkDriverInfo")
                    {
                        var f = o.GetType().GetField("m_hands");
                        (f?.GetValue(o) as System.Collections.IList)?.Clear();
                    }
                }
            }
            var outBytes = ser.Write(root);
            var dstPath = Path.Combine(outDir, dstRel.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(dstPath)!);
            File.WriteAllBytes(dstPath, outBytes);
            Console.WriteLine($"wrote {dstPath} bytes={outBytes.Length}");
        }
    }
}
