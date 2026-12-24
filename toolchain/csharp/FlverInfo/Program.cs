using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using SoulsFormats;

class Program
{
    static void Main(string[] args)
    {
        Console.OutputEncoding = System.Text.Encoding.UTF8;
        foreach (var path in args)
        {
            Console.WriteLine("===== " + path);
            if (path.EndsWith(".tpf", StringComparison.OrdinalIgnoreCase))
            {
                try
                {
                    var tpf = TPF.Read(path);
                    Console.WriteLine($"TPF platform={tpf.Platform} encoding={tpf.Encoding} flag2={tpf.Flag2} textures={tpf.Textures.Count}");
                    foreach (var t in tpf.Textures)
                    {
                        string magic = t.Bytes != null && t.Bytes.Length >= 4 ? System.Text.Encoding.ASCII.GetString(t.Bytes, 0, 4) : "";
                        uint dxgi = 0; int w=0,h=0,mips=0;
                        if (magic == "DDS " && t.Bytes.Length >= 148)
                        {
                            h = BitConverter.ToInt32(t.Bytes, 12); w = BitConverter.ToInt32(t.Bytes, 16); mips = BitConverter.ToInt32(t.Bytes, 28);
                            dxgi = BitConverter.ToUInt32(t.Bytes, 128);
                        }
                        Console.WriteLine($"  {t.Name,-35} fmt={t.Format} flags1={t.Flags1} type={t.Type} mipsHdr={t.Mipmaps} bytes={t.Bytes?.Length} magic={magic} {w}x{h} mips={mips} dxgi={dxgi}");
                    }
                }
                catch (Exception e) { Console.WriteLine("tpf error: " + e.Message); }
                continue;
            }
            if (path.EndsWith(".matbin", StringComparison.OrdinalIgnoreCase))
            {
                try
                {
                    var mb = MATBIN.Read(path);
                    Console.WriteLine($"MATBIN shader='{mb.ShaderPath}' source='{mb.SourcePath}' key={mb.Key} params={mb.Params.Count} samplers={mb.Samplers.Count}");
                    foreach (var pr in mb.Params)
                    {
                        string pv = pr.Value is Array arr ? "[" + string.Join(",", arr.Cast<object>()) + "]" : Convert.ToString(pr.Value);
                        Console.WriteLine($"  param {pr.Name} = {pv} (type={pr.Type})");
                    }
                    foreach (var sm in mb.Samplers) Console.WriteLine($"  sampler type={sm.Type} path='{sm.Path}'");
                }
                catch (Exception e) { Console.WriteLine("matbin error: " + e.Message); }
                continue;
            }
            FLVER2 fl;
            try { fl = FLVER2.Read(path); }
            catch (Exception e) { Console.WriteLine("read error: " + e.Message); continue; }
            Console.WriteLine($"version=0x{fl.Header.Version:X} nodes={fl.Nodes.Count} mats={fl.Materials.Count} meshes={fl.Meshes.Count} dummies={fl.Dummies.Count} buffers={fl.BufferLayouts.Count} baseSkeleton={fl.Skeletons?.BaseSkeleton?.Count ?? 0} allSkeletons={fl.Skeletons?.AllSkeletons?.Count ?? 0}");
            Console.WriteLine($"header: bigEndian={fl.Header.BigEndian} unicode={fl.Header.Unicode} unk4C={fl.Header.Unk4C}");

            int weightedNodeCount = 0;
            var usedBones = new HashSet<int>();
            var maxBoneIndices = new List<int>();
            var vertexTotal = 0;
            var triTotal = 0;
            var usedWeightedNodes = new HashSet<int>();
            foreach (var m in fl.Meshes)
            {
                vertexTotal += m.Vertices.Count;
                triTotal += m.FaceSets.Sum(f => f.Indices.Count / 3);
                foreach (var v in m.Vertices)
                {
                    for (int i = 0; i < v.BoneIndices.Length; i++)
                        if (v.BoneWeights[i] != 0)
                            usedBones.Add(v.BoneIndices[i]);
                }
                if (m.BoneIndices.Count > 0)
                    maxBoneIndices.Add(m.BoneIndices.Max());
            }
            foreach (var n in fl.Nodes)
                if (((int)n.Flags & 9) == 8) weightedNodeCount++;
            Console.WriteLine($"vertices={vertexTotal} tris={triTotal} weightedFlagNodes={weightedNodeCount} usedBonesInWeights={usedBones.Count} maxUsedBone={usedBones.DefaultIfEmpty(-1).Max()} meshBoneListMax={maxBoneIndices.DefaultIfEmpty(-1).Max()}");

            // Node flags summary
            var flagCounts = fl.Nodes.GroupBy(n => (int)n.Flags).OrderByDescending(g => g.Count()).Take(10);
            Console.WriteLine("node flags: " + string.Join(", ", flagCounts.Select(g => $"0x{g.Key:X}:{g.Count()}")));
            // first / last nodes and parents sanity
            Console.WriteLine("first nodes: " + string.Join(" | ", fl.Nodes.Take(8).Select((n, i) => $"{i}:{n.Name}(p{n.ParentIndex},f{(int)n.Flags})")));
            // weighted nodes list (flag 8 only, not mesh)
            var weightedIdx = fl.Nodes.Select((n, i) => (n, i)).Where(x => ((int)x.n.Flags & 9) == 8).Select(x => x.i).ToList();
            Console.WriteLine($"weighted node idx count={weightedIdx.Count} min={weightedIdx.DefaultIfEmpty(-1).Min()} max={weightedIdx.DefaultIfEmpty(-1).Max()}");
            // check ordering: weighted nodes first contiguous?
            bool contiguous = true;
            for (int i = 0; i < weightedIdx.Count; i++) if (weightedIdx[i] != i) { contiguous = false; break; }
            Console.WriteLine($"weighted contiguous from 0: {contiguous}");
            // GX lists
            Console.WriteLine($"gxLists={fl.GXLists.Count}");
            for (int gi = 0; gi < fl.GXLists.Count; gi++)
            {
                var g = fl.GXLists[gi];
                Console.WriteLine($"  GX[{gi}] terminator={g.TerminatorID} termLen={g.TerminatorLength} items={g.Count}");
                foreach (var item in g)
                    Console.WriteLine($"    {item.ID} unk04={item.Unk04} len={item.Data?.Length} data={Convert.ToHexString(item.Data ?? Array.Empty<byte>())}");
            }
            // materials
            Console.WriteLine("materials:");
            for (int i = 0; i < fl.Materials.Count; i++)
            {
                var mat = fl.Materials[i];
                Console.WriteLine($"  [{i}] name='{mat.Name}' mtd='{mat.MTD}' gx={mat.GXIndex} index={mat.Index} tex={mat.Textures.Count}");
                foreach (var t in mat.Textures)
                    Console.WriteLine($"      {t.ParamName} = {t.Path} | scale={t.TilingScale} u={t.TilingTypeU} v={t.TilingTypeV} unk={t.Unk14},{t.Unk18},{t.Unk1C}");
            }
            Console.WriteLine("meshes:");
            for (int i = 0; i < fl.Meshes.Count; i++)
            {
                var m = fl.Meshes[i];
                Console.WriteLine($"  [{i}] mat={m.MaterialIndex} node={m.NodeIndex} useBoneWeights={m.UseBoneWeights} verts={m.Vertices.Count} faces={m.FaceSets.Sum(f=>f.Indices.Count)/3} bones={m.BoneIndices.Count} bb={(m.BoundingBox!=null?"yes":"no")}");
            }
            foreach (var ni in new[]{64,81,25,26}) if (ni < fl.Nodes.Count) { var nn=fl.Nodes[ni]; Console.WriteLine($"NODE{ni} {nn.Name} parent={nn.ParentIndex} pos={nn.Translation.X:0.###},{nn.Translation.Y:0.###},{nn.Translation.Z:0.###}"); }
            Console.WriteLine("weapon mesh bone usage:");
            for (int mi = 0; mi < fl.Meshes.Count; mi++)
            {
                var mm = fl.Meshes[mi];
                var hs = new HashSet<int>();
                foreach (var vv in mm.Vertices)
                    for (int bi = 0; bi < vv.BoneIndices.Length; bi++)
                        if (vv.BoneWeights[bi] != 0) hs.Add(vv.BoneIndices[bi]);
                if (mi == 9 || mi == 10 || mi == 11 || mi == 21 || mi == 22)
                {
                    float minx=float.MaxValue,miny=float.MaxValue,minz=float.MaxValue,maxx=float.MinValue,maxy=float.MinValue,maxz=float.MinValue;
                    foreach (var vv in mm.Vertices) { var p=vv.Position; if(p.X<minx)minx=p.X; if(p.Y<miny)miny=p.Y; if(p.Z<minz)minz=p.Z; if(p.X>maxx)maxx=p.X; if(p.Y>maxy)maxy=p.Y; if(p.Z>maxz)maxz=p.Z; }
                    Console.WriteLine($"M{mi} mat={mm.MaterialIndex} node={mm.NodeIndex} bones={string.Join(",", hs.OrderBy(x=>x).Take(30))} vmin={minx:0.###},{miny:0.###},{minz:0.###} vmax={maxx:0.###},{maxy:0.###},{maxz:0.###}");
                    for (int targetBone = 0; targetBone < 2; targetBone++)
                    {
                        int wanted = targetBone == 0 ? 81 : 82; float bminx=float.MaxValue,bminy=float.MaxValue,bminz=float.MaxValue,bmaxx=float.MinValue,bmaxy=float.MinValue,bmaxz=float.MinValue; int cnt=0;
                        foreach (var vv in mm.Vertices)
                        {
                            bool has=false; for (int bi=0; bi<vv.BoneIndices.Length; bi++) if (vv.BoneWeights[bi]!=0 && vv.BoneIndices[bi]==wanted) { has=true; break; }
                            if (!has) continue; cnt++; var p=vv.Position; if(p.X<bminx)bminx=p.X; if(p.Y<bminy)bminy=p.Y; if(p.Z<bminz)bminz=p.Z; if(p.X>bmaxx)bmaxx=p.X; if(p.Y>bmaxy)bmaxy=p.Y; if(p.Z>bmaxz)bmaxz=p.Z;
                        }
                        if (cnt>0) Console.WriteLine($"  M{mi} bone{wanted} n={cnt} min={bminx:0.###},{bminy:0.###},{bminz:0.###} max={bmaxx:0.###},{bmaxy:0.###},{bmaxz:0.###}");
                    }
                }
            }
            // dummies reference id summary
            var refCounts = fl.Dummies.GroupBy(d => d.ReferenceID).OrderByDescending(g => g.Count()).Take(20);
            Console.WriteLine("dummies: " + string.Join(", ", refCounts.Select(g => $"{g.Key}:{g.Count()}")));
            Console.WriteLine("dummy parent/attach: " + string.Join(", ", fl.Dummies.Take(12).Select(d => $"{d.ReferenceID}(p{d.ParentBoneIndex},a{d.AttachBoneIndex})")));
            // skeleton sets
            Console.WriteLine($"baseSkeleton={fl.Skeletons?.BaseSkeleton?.Count ?? 0} allSkeletons={fl.Skeletons?.AllSkeletons?.Count ?? 0}");
            Console.WriteLine($"SKEL base first: " + string.Join(", ", (fl.Skeletons?.BaseSkeleton ?? new List<SoulsFormats.FLVER2.SkeletonSet.Bone>()).Take(12).Select(b => $"{b.NodeIndex}(p{b.ParentIndex},c{b.FirstChildIndex},n{b.NextSiblingIndex})")));
            Console.WriteLine($"SKEL base last: " + string.Join(", ", (fl.Skeletons?.BaseSkeleton ?? new List<SoulsFormats.FLVER2.SkeletonSet.Bone>()).Skip(Math.Max(0, (fl.Skeletons?.BaseSkeleton?.Count ?? 0)-8)).Select(b => $"{b.NodeIndex}(p{b.ParentIndex})")));
            Console.WriteLine($"SKEL all first: " + string.Join(", ", (fl.Skeletons?.AllSkeletons ?? new List<SoulsFormats.FLVER2.SkeletonSet.Bone>()).Take(12).Select(b => $"{b.NodeIndex}(p{b.ParentIndex},c{b.FirstChildIndex},n{b.NextSiblingIndex})")));
            Console.WriteLine($"SKEL all last: " + string.Join(", ", (fl.Skeletons?.AllSkeletons ?? new List<SoulsFormats.FLVER2.SkeletonSet.Bone>()).Skip(Math.Max(0, (fl.Skeletons?.AllSkeletons?.Count ?? 0)-8)).Select(b => $"{b.NodeIndex}(p{b.ParentIndex})")));
            Console.WriteLine("--- NODE TABLE ---");
            for (int i = 0; i < fl.Nodes.Count; i++)
            {
                var n = fl.Nodes[i];
                Console.WriteLine($"N{i}	{n.ParentIndex}	0x{(int)n.Flags:X}	{n.Name}");
            }
            Console.WriteLine("--- MESH NODES ---");
            for (int i = 0; i < fl.Meshes.Count; i++)
                Console.WriteLine($"Mesh{i}	mat={fl.Meshes[i].MaterialIndex}	node={fl.Meshes[i].NodeIndex}");
            Console.WriteLine("--- DUMMY LIST ---");
            for (int i = 0; i < fl.Dummies.Count; i++)
            {
                var d = fl.Dummies[i];
                Console.WriteLine($"D{i}	ref={d.ReferenceID}	p={d.ParentBoneIndex}	a={d.AttachBoneIndex}	useAttach={d.UsesAttachBoneIndex}	pos={d.Position.X:0.###},{d.Position.Y:0.###},{d.Position.Z:0.###}	fwd={d.Forward.X:0.###},{d.Forward.Y:0.###},{d.Forward.Z:0.###}	up={d.Upward.X:0.###},{d.Upward.Y:0.###},{d.Upward.Z:0.###}	useUp={d.UseUpwardVector}	col={d.Color}	unk30={d.Unk30}");
            }
        }
    }
}
