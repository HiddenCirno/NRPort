using System;
using System.IO;
using SoulsFormats;

class Program
{
    static void Main(string[] args)
    {
        if (args.Length < 3)
        {
            Console.WriteLine("usage: TpfRetag <src.tpf> <out.tpf> <newName>");
            return;
        }
        var tpf = TPF.Read(args[0]);
        if (tpf.Textures.Count != 1)
            throw new Exception($"expected 1 texture, got {tpf.Textures.Count}");
        var t = tpf.Textures[0];
        Console.WriteLine($"src name={t.Name} fmt={t.Format} flags1={t.Flags1} mip={t.Mipmaps} len={t.Bytes.Length} platform={t.Platform}");
        t.Name = args[2];
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(args[1]))!);
        tpf.Write(args[1]);
        var r = TPF.Read(args[1]);
        var rt = r.Textures[0];
        Console.WriteLine($"out name={rt.Name} fmt={rt.Format} flags1={rt.Flags1} mip={rt.Mipmaps} len={rt.Bytes.Length} platform={rt.Platform} file={new FileInfo(args[1]).Length}");
    }
}
