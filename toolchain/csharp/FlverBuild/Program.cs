using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text.Json;
using SoulsFormats;

class Program
{
    // Original material index -> (group, texture base, alphaTested)
    static readonly Dictionary<int, (string group, string tex, bool alpha)> Map = new()
    {
        [0] = ("20", "helmet", false),
        [2] = ("20", "eyeshadow", true),
        [3] = ("20", "body", false),
        [4] = ("20", "head", false),
        [5] = ("20", "hair", true),
        [6] = ("20", "kimono_blend", false),
        [7] = ("20", "kimono", false),
        [8] = ("20", "helfur", true),
        [9] = ("20", "hoture", true),
        [21] = ("20", "kimono_blend", false),
        [22] = ("20", "kimono", false),
        [23] = ("20", "hoture", true),
        [24] = ("20", "hair", true),
        [25] = ("20", "helfur", true),
        [26] = ("20", "hair", true),
        // Isshin katana / saya display groups (source NpcParam masks 0, 9, 10)
        [10] = ("00", "weapon00", false),
        [12] = ("09", "weapon00", false),
        [19] = ("10", "weapon00", false),
        [27] = ("00", "weapon00_02", false),
        [28] = ("09", "weapon00_02", false),
        // P2 yari (spear) groups #02#/#03#/#04#/#05#/#11# (source NpcParam mask 2..11=1)
        [11] = ("02", "yari", false),
        [16] = ("03", "yari", false),
        [17] = ("04", "yari", false),
        [18] = ("05", "yari", false),
        [20] = ("11", "yari", false),
        // P2 weapon01 / gun display groups #06#/#07#
        [13] = ("06", "weapon01", false),
        [14] = ("07", "weapon01", false),
    };

    static readonly string[] SamplerParams =
    {
        "C_AMSN__snp_Texture2D_2_AlbedoMap_0",
        "C_AMSN__snp_Texture2D_0_MetallicMap_0",
        "C_AMSN__snp_Texture2D_7_NormalMap_4",
    };

    static void Main(string[] args)
    {
        if (args.Length < 2)
        {
            Console.WriteLine("usage: FlverBuild <src.flver> <out.flver>");
            return;
        }
        if (args[0] == "meshbones")
        {
            var flp = FLVER2.Read(args[1]);
            int minWeightCount = args.Length > 2 ? int.Parse(args[2]) : 1;
            Console.WriteLine($"mesh count={flp.Meshes.Count} mats={flp.Materials.Count}");
            for (int mi = 0; mi < flp.Meshes.Count; mi++)
            {
                var m = flp.Meshes[mi];
                string matName = m.MaterialIndex >= 0 && m.MaterialIndex < flp.Materials.Count ? flp.Materials[m.MaterialIndex].Name : "?";
                string mtd = m.MaterialIndex >= 0 && m.MaterialIndex < flp.Materials.Count ? flp.Materials[m.MaterialIndex].MTD : "?";
                string nodeName = m.NodeIndex >= 0 && m.NodeIndex < flp.Nodes.Count ? flp.Nodes[m.NodeIndex].Name : "?";
                var bounds = m.BoundingBox;
                string bb = bounds != null ? $"bbMin=({bounds.Min.X:0.###},{bounds.Min.Y:0.###},{bounds.Min.Z:0.###}) bbMax=({bounds.Max.X:0.###},{bounds.Max.Y:0.###},{bounds.Max.Z:0.###})" : "bb=none";
                var boneWeights = new Dictionary<int, double>();
                int unweighted = 0;
                foreach (var v in m.Vertices)
                {
                    bool any = false;
                    for (int k = 0; k < v.BoneIndices.Length; k++)
                    {
                        int bi = v.BoneIndices[k];
                        float bw = v.BoneWeights[k];
                        if (bw > 0 && bi >= 0 && bi < flp.Nodes.Count)
                        {
                            boneWeights[bi] = boneWeights.GetValueOrDefault(bi) + bw;
                            any = true;
                        }
                    }
                    if (!any) unweighted++;
                }
                var top = boneWeights.OrderByDescending(kv => kv.Value).Take(6)
                    .Select(kv => $"{kv.Key}:{flp.Nodes[kv.Key].Name}({kv.Value / Math.Max(1, m.Vertices.Count):0.##})");
                // actual vertex space bounds / centres split by dominant bone
                if (m.Vertices.Count > 0)
                {
                    var pmin = new Vector3(float.MaxValue); var pmax = new Vector3(float.MinValue);
                    var byBone = new Dictionary<int, (Vector3 sum, Vector3 mn, Vector3 mx, int n)>();
                    foreach (var v in m.Vertices)
                    {
                        var pp = v.Position;
                        pmin = Vector3.Min(pmin, pp); pmax = Vector3.Max(pmax, pp);
                        int dom = -1; float best = 0;
                        for (int k = 0; k < v.BoneIndices.Length; k++)
                            if (v.BoneWeights[k] > best) { best = v.BoneWeights[k]; dom = v.BoneIndices[k]; }
                        if (dom >= 0 && dom < flp.Nodes.Count)
                        {
                            byBone.TryGetValue(dom, out var acc);
                            if (acc.n == 0) { acc.mn = pp; acc.mx = pp; }
                            else { acc.mn = Vector3.Min(acc.mn, pp); acc.mx = Vector3.Max(acc.mx, pp); }
                            acc.sum += pp; acc.n++;
                            byBone[dom] = acc;
                        }
                    }
                    bb += $" vMin=({pmin.X:0.##},{pmin.Y:0.##},{pmin.Z:0.##}) vMax=({pmax.X:0.##},{pmax.Y:0.##},{pmax.Z:0.##})";
                    var clusters = byBone.OrderByDescending(kv => kv.Value.n).Take(4)
                        .Select(kv => $"{flp.Nodes[kv.Key].Name}:n={kv.Value.n},c=({kv.Value.sum.X / kv.Value.n:0.##},{kv.Value.sum.Y / kv.Value.n:0.##},{kv.Value.sum.Z / kv.Value.n:0.##}),min=({kv.Value.mn.X:0.##},{kv.Value.mn.Y:0.##},{kv.Value.mn.Z:0.##})/max=({kv.Value.mx.X:0.##},{kv.Value.mx.Y:0.##},{kv.Value.mx.Z:0.##})");
                    bb += $" clusters=[{string.Join(" | ", clusters)}]";
                }
                Console.WriteLine($"Mesh{mi} mat={m.MaterialIndex} '{matName}' mtd='{mtd}' node={m.NodeIndex} '{nodeName}' verts={m.Vertices.Count} faces={m.FaceSets.Sum(f => f.Indices.Count) / 3} unweighted={unweighted} {bb} bones=[{string.Join(", ", top)}]");
            }
            return;
        }
        if (args[0] == "diff")
        {
            Diff(args[1], args[2]);
            return;
        }
        var src = args[0];
        var outPath = args[1];
        var fl = FLVER2.Read(src);
        string prefix = args.Length > 2 ? args[2] : "c6390";
        Console.WriteLine($"read {src}: version=0x{fl.Header.Version:X} nodes={fl.Nodes.Count} mats={fl.Materials.Count} meshes={fl.Meshes.Count} dummies={fl.Dummies.Count} gxLists={fl.GXLists.Count}");

        // Select meshes whose material is in the visible body group.
        var usedOldMats = fl.Meshes.Select(m => m.MaterialIndex).Distinct().OrderBy(x => x).ToList();
        var selectedMeshes = new List<(int meshIdx, int oldMat)>();
        for (int i = 0; i < fl.Meshes.Count; i++)
        {
            int mi = fl.Meshes[i].MaterialIndex;
            if (Map.ContainsKey(mi))
                selectedMeshes.Add((i, mi));
        }
        Console.WriteLine($"selected meshes: {selectedMeshes.Count}/{fl.Meshes.Count}");
        foreach (var grp in selectedMeshes.GroupBy(x => x.oldMat).OrderBy(x => x.Key))
            Console.WriteLine($"  old mat {grp.Key} -> meshes {string.Join(",", grp.Select(x => x.meshIdx))}");

        // Build new material list for used old materials.
        var oldMatToNew = new Dictionary<int, int>();
        var newMats = new List<FLVER2.Material>();
        var newMatInfo = new List<Dictionary<string, object>>();
        foreach (var oldMat in selectedMeshes.Select(x => x.oldMat).Distinct().OrderBy(x => x))
        {
            var (group, tex, alpha) = Map[oldMat];
            var orig = fl.Materials[oldMat];
            string mtd = tex == "hair"
                ? "C[AMSN]_Hair_black_e.matbin"
                : (alpha ? "C[AMSN]_e.matbin" : "C[AMSN].matbin");
            // Body materials keep no mask prefix (always visible as before); weapon parts keep the
            // source #NN# mask prefix so NpcParam modelDispMaskNN controls their visibility.
            string matName = group == "20"
                ? $"isshin_{oldMat:D2}_{tex}{(alpha ? "_e" : "")}"
                : $"#{group}#isshin_{oldMat:D2}_{tex}{(alpha ? "_e" : "")}";
            var mat = new FLVER2.Material
            {
                Name = matName,
                MTD = mtd,
                GXIndex = 0,
                Index = 0,
                Textures = new List<FLVER2.Texture>
                {
                    new FLVER2.Texture(SamplerParams[0], $"{prefix}_{tex}_a.tif", Vector2.One, FLVER2.Texture.TilingType.Repeat, FLVER2.Texture.TilingType.Repeat, 0, 0, 0),
                    new FLVER2.Texture(SamplerParams[1], $"{prefix}_{tex}_m.tif", Vector2.One, FLVER2.Texture.TilingType.Repeat, FLVER2.Texture.TilingType.Repeat, 0, 0, 0),
                    new FLVER2.Texture(SamplerParams[2], $"{prefix}_{tex}_n.tif", Vector2.One, FLVER2.Texture.TilingType.None, FLVER2.Texture.TilingType.None, 0, 0, 0),
                }
            };
            oldMatToNew[oldMat] = newMats.Count;
            newMats.Add(mat);
            newMatInfo.Add(new Dictionary<string, object>
            {
                ["old_index"] = oldMat,
                ["old_name"] = orig.Name,
                ["new_index"] = newMats.Count - 1,
                ["new_name"] = mat.Name,
                ["old_mtd"] = orig.MTD,
                ["new_mtd"] = mat.MTD,
                ["tex_base"] = tex,
                ["mask_group"] = group,
                ["alpha_test"] = alpha,
            });
        }
        // Material.Index = own index in the material list. NR FLVERs (e.g. c1011)
        // set this to self; collapsing same-MTD materials to index 0 makes every
        // C[AMSN] mesh sample material 0's textures (helmet) instead of its own.
        for (int i = 0; i < newMats.Count; i++)
            newMats[i].Index = i;

        // Rebuild mesh list preserving selected mesh objects, remap material indices.
        var newMeshes = new List<FLVER2.Mesh>();
        foreach (var (meshIdx, oldMat) in selectedMeshes)
        {
            var m = fl.Meshes[meshIdx];
            m.MaterialIndex = oldMatToNew[oldMat];
            newMeshes.Add(m);
        }
        fl.Materials = newMats;
        fl.Meshes = newMeshes;

        // Keep node table, skeletons and dummy tables identical to source for the first show build.
        EnsureDummyFixedNode(fl);

        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outPath))!);
        fl.Write(outPath);
        var jsonPath = Path.ChangeExtension(outPath, ".materials.json");
        File.WriteAllText(jsonPath, JsonSerializer.Serialize(newMatInfo, new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));
        Console.WriteLine($"wrote {outPath} bytes={new FileInfo(outPath).Length} materials={fl.Materials.Count} meshes={fl.Meshes.Count}");
        Console.WriteLine($"wrote {jsonPath}");
    }

    static void Diff(string srcPath, string outPath)
    {
        var a = FLVER2.Read(srcPath);
        var b = FLVER2.Read(outPath);
        Console.WriteLine($"src meshes={a.Meshes.Count} mats={a.Materials.Count}; out meshes={b.Meshes.Count} mats={b.Materials.Count}");
        foreach (var bm in b.Meshes)
        {
            var am = a.Meshes.FirstOrDefault(m => m.NodeIndex == bm.NodeIndex && m.Vertices.Count == bm.Vertices.Count);
            if (am == null) { Console.WriteLine($"  out mesh node={bm.NodeIndex} mat={bm.MaterialIndex} NO MATCH (verts {bm.Vertices.Count})"); continue; }
            if (am.Vertices.Count != bm.Vertices.Count) { Console.WriteLine($"  out mesh node={bm.NodeIndex} mat={bm.MaterialIndex} VERT COUNT {am.Vertices.Count} vs {bm.Vertices.Count}"); continue; }
            double maxPos = 0, maxUv = 0, maxNorm = 0, maxTan = 0;
            for (int i = 0; i < bm.Vertices.Count; i++)
            {
                var av = am.Vertices[i]; var bv = bm.Vertices[i];
                maxPos = Math.Max(maxPos, (av.Position - bv.Position).Length());
                if (av.UVs.Count > 0 && bv.UVs.Count > 0)
                    maxUv = Math.Max(maxUv, (av.UVs[0] - bv.UVs[0]).Length());
                if (av.Normals.Count > 0 && bv.Normals.Count > 0)
                    maxNorm = Math.Max(maxNorm, (av.Normal - bv.Normal).Length());
                if (av.Tangents.Count > 0 && bv.Tangents.Count > 0)
                    maxTan = Math.Max(maxTan, (av.Tangents[0] - bv.Tangents[0]).Length());
            }
            Console.WriteLine($"  mesh node={bm.NodeIndex} mat={bm.MaterialIndex} verts={bm.Vertices.Count} uvSets={(bm.Vertices.Count>0?bm.Vertices[0].UVs.Count:-1)} maxPos={maxPos:0.######} maxUv={maxUv:0.######} maxNorm={maxNorm:0.######} maxTan={maxTan:0.######}");
        }
    }

    static void EnsureDummyFixedNode(FLVER2 fl)
    {
        // Log dummy owner / parent information for later review; no destructive edit here yet.
        int fixedIdx = -1;
        for (int i = 0; i < fl.Nodes.Count; i++)
        {
            if (fl.Nodes[i].Name.Contains("SFX") && fl.Nodes[i].Name.Contains("固定")) fixedIdx = i;
        }
        Console.WriteLine($"fixed SFX node: {fixedIdx}");
        var lockOn = fl.Dummies.Where(d => d.ReferenceID == 220).ToList();
        Console.WriteLine($"lock-on dummies (ref 220): {lockOn.Count}, first={(lockOn.FirstOrDefault()?.ParentBoneIndex ?? -999)}/{lockOn.FirstOrDefault()?.AttachBoneIndex ?? -999}");
        if (fixedIdx < 0)
        {
            // name may be mojibake in console; try any Dmypoly_SFX owner node
            for (int i = 0; i < fl.Nodes.Count; i++)
                if (fl.Nodes[i].Name.StartsWith("Dmypoly_SFX")) fixedIdx = i;
        }
        Console.WriteLine($"fixed SFX node resolved: {fixedIdx}");
    }
}
