using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using SoulsFormats;

class Program
{
    static BND4 MakeBnd(string templatePath, string rootName, (int id, string rel, byte[] bytes)[] entries)
    {
        BND4 tpl = BND4.Read(templatePath);
        var bnd = new BND4
        {
            Version = tpl.Version,
            Format = tpl.Format,
            Unk04 = tpl.Unk04,
            Unk05 = tpl.Unk05,
            BigEndian = tpl.BigEndian,
            BitBigEndian = tpl.BitBigEndian,
            Unicode = tpl.Unicode,
            Extended = tpl.Extended,
        };
        foreach (var e in entries)
        {
            string name = rootName + "\\" + e.rel.Replace('/', '\\');
            bnd.Files.Add(new BinderFile(Binder.FileFlags.Flag1, e.id, name, e.bytes));
        }
        return bnd;
    }

    static byte[] FileBytes(string path) => File.ReadAllBytes(path);

    static void Main(string[] args)
    {
        if (args.Length >= 6 && args[0] == "luabnd")
        {
            // luabnd <template.luabnd.dcx> <in.lua> <out.luabnd.dcx> <oldStem> <newStem>
            string tplPath = args[1], luaPath = args[2], outPath = args[3], oldStem = args[4], newStem = args[5];
            var tpl = BND4.Read(tplPath);
            var bnd = new BND4
            {
                Version = tpl.Version, Format = tpl.Format, Unk04 = tpl.Unk04, Unk05 = tpl.Unk05,
                BigEndian = tpl.BigEndian, BitBigEndian = tpl.BitBigEndian, Unicode = tpl.Unicode, Extended = tpl.Extended,
            };
            byte[] lua = FileBytes(luaPath);
            foreach (var f in tpl.Files)
            {
                string name = string.IsNullOrEmpty(oldStem) ? f.Name : f.Name.Replace(oldStem, newStem);
                byte[] bytes = name.EndsWith(".lua", StringComparison.OrdinalIgnoreCase) ? lua : f.Bytes.ToArray();
                bnd.Files.Add(new BinderFile(f.Flags, f.ID, name, bytes));
                Console.WriteLine($"entry id={f.ID} name={name} bytes={bytes.Length}");
            }
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outPath)));
            bnd.Write(outPath, new DCX.DcxKrakCompressionInfo(6));
            Console.WriteLine($"wrote {outPath} bytes={new FileInfo(outPath).Length}");
            return;
        }
        if (args.Length < 4)
        {
            Console.WriteLine("usage: PackAssets <build_assets_dir> <build_tex_dir> <tpl_dir> <out_mod_dir> [hksSrc] [newName]");
            return;
        }
        string assets = args[0];
        string tex = args[1];
        string tplDir = args[2];
        string outMod = args[3];
        string newName = args.Length > 5 ? args[5] : "c6390";
        Directory.CreateDirectory(Path.Combine(outMod, "chr"));
        Directory.CreateDirectory(Path.Combine(outMod, "action", "script"));

        string Root(string n) => $"N:\\GR\\data\\INTERROOT_win64\\chr\\{n}";
        string FlverName = newName + ".flver";
        string TpfName(string suffix) => newName + "_" + suffix + ".tpf";

        // chrbnd
        {
            var bnd = MakeBnd(Path.Combine(tplDir, "c6050.chrbnd.dcx"), Root(newName), new[]
            {
                (200, newName + ".flver", FileBytes(Path.Combine(assets, FlverName))),
                (300, newName + ".hkx", FileBytes(Path.Combine(assets, "physics.hkx"))),
                (500, newName + ".hkxpwv", FileBytes(Path.Combine(assets, "physics.hkxpwv"))),
            });
            var outPath = Path.Combine(outMod, "chr", newName + ".chrbnd.dcx");
            bnd.Write(outPath, new DCX.DcxKrakCompressionInfo(6));
            Console.WriteLine($"wrote {outPath} {new FileInfo(outPath).Length}");
        }

        // behbnd (files under assets/behbnd should be named newName already)
        {
            var beh = Path.Combine(assets, "behbnd");
            var bnd = MakeBnd(Path.Combine(tplDir, "c6050.behbnd.dcx"), Root(newName), new[]
            {
                (7000300, newName + ".hkx", FileBytes(Path.Combine(beh, newName + ".hkx"))),
                (7000400, "Characters\\" + newName + ".hkx", FileBytes(Path.Combine(beh, "Characters", newName + ".hkx"))),
                (7000500, "Behaviors\\" + newName + ".hkx", FileBytes(Path.Combine(beh, "Behaviors", newName + ".hkx"))),
                (7000501, "Behaviors\\c9997.hkx", FileBytes(Path.Combine(beh, "Behaviors", "c9997.hkx"))),
            });
            var outPath = Path.Combine(outMod, "chr", newName + ".behbnd.dcx");
            bnd.Write(outPath, new DCX.DcxKrakCompressionInfo(6));
            Console.WriteLine($"wrote {outPath} {new FileInfo(outPath).Length}");
        }

        // anibnd
        {
            var tpl = BND4.Read(Path.Combine(tplDir, "c6050.anibnd.dcx"));
            var bnd = new BND4
            {
                Version = tpl.Version, Format = tpl.Format, Unk04 = tpl.Unk04, Unk05 = tpl.Unk05,
                BigEndian = tpl.BigEndian, BitBigEndian = tpl.BitBigEndian, Unicode = tpl.Unicode, Extended = tpl.Extended,
            };
            void Add(int id, string rel, byte[] bytes) => bnd.Files.Add(new BinderFile(Binder.FileFlags.Flag1, id, Root(newName) + "\\" + rel, bytes));
            Add(1000000, "hkx_compendium\\skeleton.hkx", FileBytes(Path.Combine(assets, "skeleton.hkx")));
            var taeSrc = Path.Combine(assets, newName + ".tae");
            if (!File.Exists(taeSrc)) taeSrc = Path.Combine(tplDir, "c6050.tae");
            Add(3000000, "tae\\" + newName + ".tae", FileBytes(taeSrc));
            Add(7000000, "hkx_compendium\\" + newName + ".compendium", FileBytes(Path.Combine(tplDir, "c6050.compendium")));
            foreach (var animId in new long[] { 0, 20, 30, 40, 1100, 1101, 1200, 1210, 2030, 2031, 2032, 2033, 2040, 2041, 2042, 2043, 2130, 2140, 3000, 3001, 3002, 3003, 3004, 3005, 3006, 3007, 3008, 3009, 3010, 3011, 3012, 3013, 3014, 3015, 3016, 3017, 3018, 3019, 3020, 3021, 3022, 3023, 3024, 3025, 3026, 3027, 3028, 3029, 3030, 3031, 3032, 3033, 3034, 3035, 3036, 3037, 3038, 3039, 3100, 3101, 3102, 3103, 3104, 4000, 5000, 5001, 5002, 5003, 5010, 5011, 5012, 5013, 5020, 5021, 5022, 5023, 5024, 5025, 5030, 5031, 5032, 5033, 5034, 5035, 8060, 8081, 8082, 8083, 8200, 8201, 8210, 8220, 8221, 8400, 8401, 8500, 8501, 8510, 8511, 8550, 8551, 8700, 9000, 9080, 9500, 10000, 10001 })
            {
                string hkxName = $"a000_{animId:D6}.hkx";
                string hkxPath = Path.Combine(assets, hkxName);
                if (!File.Exists(hkxPath)) { Console.WriteLine($"WARN missing anim asset {hkxName}"); continue; }
                Add((int)(1000000000L + animId), "hkx_compendium\\" + hkxName, FileBytes(hkxPath));
            }
            var outPath = Path.Combine(outMod, "chr", newName + ".anibnd.dcx");
            bnd.Write(outPath, new DCX.DcxKrakCompressionInfo(6));
            Console.WriteLine($"wrote {outPath} {new FileInfo(outPath).Length}");
        }

        // texbnd high and low
        foreach (var (suffix, tplName) in new[] { ("h", "c6050_h.texbnd.dcx"), ("l", "c6050_l.texbnd.dcx") })
        {
            var bnd = MakeBnd(Path.Combine(tplDir, tplName), Root(newName), new[]
            {
                (100, $"{newName}_{suffix}.tpf", FileBytes(Path.Combine(tex, TpfName(suffix)))),
            });
            var outPath = Path.Combine(outMod, "chr", $"{newName}_{suffix}.texbnd.dcx");
            bnd.Write(outPath, new DCX.DcxKrakCompressionInfo(6));
            Console.WriteLine($"wrote {outPath} {new FileInfo(outPath).Length}");
        }

        var hksSrc = args.Length > 4 ? args[4] : null;
        if (!string.IsNullOrEmpty(hksSrc) && File.Exists(hksSrc))
        {
            var dstHks = Path.Combine(outMod, "action", "script", newName + ".hks");
            File.Copy(hksSrc, dstHks, true);
            Console.WriteLine($"copied {dstHks}");
        }
    }
}
