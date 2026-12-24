using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using SoulsFormats;

class Program
{
    // usage: FlverRetag <src.flver> <out.flver> <newMtd> <map.txt>
    // map.txt lines: oldSampler|newSampler|newTextureBaseName
    // Only material fields are changed; mesh/geometry/buffers are untouched.
    static void Main(string[] args)
    {
        if (args.Length < 4)
        {
            Console.WriteLine("usage: FlverRetag <src.flver> <out.flver> <newMtd> <map.txt>");
            return;
        }
        var fl = FLVER2.Read(args[0]);
        var map = new Dictionary<string, (string sampler, string path)>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in File.ReadAllLines(args[3]))
        {
            if (string.IsNullOrWhiteSpace(line) || line.StartsWith("#")) continue;
            var p = line.Split('|');
            if (p.Length != 3) throw new Exception("bad map line: " + line);
            map[p[0].Trim()] = (p[1].Trim(), p[2].Trim());
        }
        Console.WriteLine($"read {args[0]}: version=0x{fl.Header.Version:X} nodes={fl.Nodes.Count} mats={fl.Materials.Count} meshes={fl.Meshes.Count}");
        if (fl.Materials.Count != 1) throw new Exception($"expected 1 material, got {fl.Materials.Count}");
        for (int i = 0; i < fl.Materials.Count; i++)
        {
            var m = fl.Materials[i];
            Console.WriteLine($"mat[{i}] '{m.Name}' oldMtd='{m.MTD}' oldIndex={m.Index}");
            m.MTD = args[2];
            m.Index = i;
            foreach (var t in m.Textures)
            {
                Console.WriteLine($"  old sampler='{t.ParamName}' path='{t.Path}' scale={t.TilingScale} u={t.TilingTypeU} v={t.TilingTypeV}");
                if (!map.TryGetValue(t.ParamName, out var nt))
                    throw new Exception($"no mapping for sampler {t.ParamName}");
                t.ParamName = nt.sampler;
                t.Path = nt.path;
                Console.WriteLine($"  new sampler='{t.ParamName}' path='{t.Path}'");
            }
            Console.WriteLine($"mat[{i}] newMtd='{m.MTD}' newIndex={m.Index}");
        }
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(args[1]))!);
        fl.Write(args[1]);
        Console.WriteLine($"wrote {args[1]} bytes={new FileInfo(args[1]).Length}");
    }
}
