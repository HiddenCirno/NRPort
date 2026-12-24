using System;
using System.IO;
using System.Linq;
using System.Text;
using SoulsFormats;

class Program
{
    static void Main(string[] args)
    {
        Console.OutputEncoding = Encoding.UTF8;
        if (args.Length < 2)
        {
            Console.WriteLine("usage: MsgTool list <msgbnd> | find <msgbnd> <fmgName> <id|text> | set <msgbnd> <fmgName> <id> <text> <out> | del <msgbnd> <fmgName> <id> <out> | names <msgbnd>");
            return;
        }
        string cmd = args[0];
        string path = args[1];
        var bnd = BND4.Read(path);
        if (cmd == "list")
        {
            foreach (var f in bnd.Files)
            {
                string fn = Path.GetFileName(f.Name);
                if (!fn.EndsWith(".fmg", StringComparison.OrdinalIgnoreCase)) continue;
                try
                {
                    var fmg = FMG.Read(f.Bytes.ToArray());
                    Console.WriteLine($"{fn}\tentries={fmg.Entries.Count}\tlast={fmg.Entries.Max(e => e.ID)}");
                }
                catch (Exception e) { Console.WriteLine($"{fn}\tFAIL {e.GetType().Name}: {e.Message}"); }
            }
            return;
        }
        if (cmd == "find")
        {
            if (args.Length < 4) { Console.WriteLine("need fmgName and id|text"); return; }
            string wantFmg = args[2];
            string want = args[3];
            int wantId = int.TryParse(want, out var x) ? x : int.MinValue;
            foreach (var f in bnd.Files)
            {
                string fn = Path.GetFileName(f.Name);
                if (!fn.Equals(wantFmg, StringComparison.OrdinalIgnoreCase) && !fn.Equals(wantFmg + ".fmg", StringComparison.OrdinalIgnoreCase)) continue;
                var fmg = FMG.Read(f.Bytes.ToArray());
                foreach (var e in fmg.Entries)
                {
                    if (wantId != int.MinValue && e.ID != wantId) continue;
                    if (wantId == int.MinValue && (e.Text == null || !e.Text.Contains(want))) continue;
                    Console.WriteLine($"{fn}\t{e.ID}\t{e.Text}");
                }
            }
            return;
        }
        if (cmd == "dump")
        {
            if (args.Length < 3) { Console.WriteLine("need fmgName"); return; }
            string wantFmg = args[2];
            int minId = args.Length > 3 ? int.Parse(args[3]) : int.MinValue;
            int maxId = args.Length > 4 ? int.Parse(args[4]) : int.MaxValue;
            foreach (var f in bnd.Files)
            {
                string fn = Path.GetFileName(f.Name);
                if (!fn.Equals(wantFmg, StringComparison.OrdinalIgnoreCase) && !fn.Equals(wantFmg + ".fmg", StringComparison.OrdinalIgnoreCase)) continue;
                var fmg = FMG.Read(f.Bytes.ToArray());
                foreach (var e in fmg.Entries)
                {
                    if (e.ID < minId || e.ID > maxId) continue;
                    Console.WriteLine($"{e.ID}	{e.Text}");
                }
            }
            return;
        }
        if (cmd == "set")
        {
            if (args.Length < 6) { Console.WriteLine("need fmgName id text out"); return; }
            string wantFmg = args[2];
            int id = int.Parse(args[3]);
            string text = args[4];
            string outPath = args[5];
            var file = bnd.Files.FirstOrDefault(f =>
            {
                string fn = Path.GetFileName(f.Name);
                return fn.Equals(wantFmg, StringComparison.OrdinalIgnoreCase) || fn.Equals(wantFmg + ".fmg", StringComparison.OrdinalIgnoreCase);
            });
            if (file == null) { Console.WriteLine("fmg not found: " + wantFmg); return; }
            var fmg = FMG.Read(file.Bytes.ToArray());
            var existing = fmg.Entries.FirstOrDefault(e => e.ID == id);
            if (existing != null)
            {
                existing.Text = text;
                Console.WriteLine($"updated {wantFmg} {id}: {text}");
            }
            else
            {
                fmg.Entries.Add(new FMG.Entry(id, text));
                fmg.Entries.Sort((a, b) => a.ID.CompareTo(b.ID));
                Console.WriteLine($"added {wantFmg} {id}: {text}");
            }
            file.Bytes = fmg.Write();
            bnd.Write(outPath, new DCX.DcxKrakCompressionInfo(6));
            Console.WriteLine($"wrote {outPath}");
            return;
        }
        if (cmd == "del")
        {
            if (args.Length < 5) { Console.WriteLine("need fmgName id out"); return; }
            string wantFmg = args[2];
            int id = int.Parse(args[3]);
            string outPath = args[4];
            var file = bnd.Files.FirstOrDefault(f =>
            {
                string fn = Path.GetFileName(f.Name);
                return fn.Equals(wantFmg, StringComparison.OrdinalIgnoreCase) || fn.Equals(wantFmg + ".fmg", StringComparison.OrdinalIgnoreCase);
            });
            if (file == null) { Console.WriteLine("fmg not found: " + wantFmg); return; }
            var fmg = FMG.Read(file.Bytes.ToArray());
            var existing = fmg.Entries.FirstOrDefault(e => e.ID == id);
            if (existing == null) { Console.WriteLine($"not found {wantFmg} {id}"); return; }
            fmg.Entries.Remove(existing);
            file.Bytes = fmg.Write();
            bnd.Write(outPath, new DCX.DcxKrakCompressionInfo(6));
            Console.WriteLine($"deleted {wantFmg} {id}; remaining={fmg.Entries.Count}; wrote {outPath}");
            return;
        }
        Console.WriteLine("unknown cmd");
    }
}
