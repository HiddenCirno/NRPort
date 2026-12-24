using System;
using System.Collections.Generic;
using System.IO;
using Andre.Core;
using Andre.Core.Util;
using Andre.Formats;
using SoulsFormats;

class Program
{
    static void Main(string[] args)
    {
        if (args.Length < 4)
        {
            Console.WriteLine("usage: NRGameExtract <gameRoot> <dictionary> <outDir> <archivePath> [archivePath...]");
            return;
        }
        string gameRoot = args[0];
        string dictPath = args[1];
        string outDir = args[2];
        Directory.CreateDirectory(outDir);
        var dict = new BhdDictionary(File.ReadAllText(dictPath), BHD5.Game.EldenRing);
        var archives = new List<BinderArchive>();
        foreach (var name in BinderArchive.NightreignArchiveNames)
        {
            string bhd = Path.Combine(gameRoot, name + ".bhd");
            string bdt = Path.Combine(gameRoot, name + ".bdt");
            if (File.Exists(bhd) && File.Exists(bdt)) archives.Add(new BinderArchive(bhd, bdt, Game.NR));
        }
        foreach (var rawPath in args.Skip(3))
        {
            string path = rawPath.StartsWith("/") ? rawPath : "/" + rawPath;
            ulong hash = BhdDictionary.ComputeHash(path, BHD5.Game.EldenRing);
            byte[] data = null;
            foreach (var a in archives)
            {
                var f = a.TryGetFileFromHash(hash);
                if (f != null) { data = a.ReadFile(f); break; }
            }
            if (data == null) { Console.WriteLine($"MISS {path}"); continue; }
            string outName = path.TrimStart('/').Replace('/', '_');
            File.WriteAllBytes(Path.Combine(outDir, outName), data);
            Console.WriteLine($"OK {path} {data.Length}");
        }
        foreach (var a in archives) a.Dispose();
    }
}
