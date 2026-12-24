using System;
using System.IO;
using SoulsFormats;
class Program {
  static void Main(string[] args) {
    if (args.Length < 2) { Console.WriteLine("usage: TexDump <tpf> <outdir>"); return; }
    Directory.CreateDirectory(args[1]);
    var tpf = TPF.Read(args[0]);
    foreach (var t in tpf.Textures) {
      File.WriteAllBytes(Path.Combine(args[1], t.Name + ".dds"), t.Bytes.ToArray());
      Console.WriteLine($"{t.Name}\tformat={t.Format}\tlen={t.Bytes.Length}");
    }
  }
}
