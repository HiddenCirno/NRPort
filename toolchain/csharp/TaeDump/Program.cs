using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using SoulsFormats;

class Program
{
    static string FormatTime(float t) => t.ToString("0.###", CultureInfo.InvariantCulture);

    static void Main(string[] args)
    {
        string taePath = null, anibndPath = null, templatePath = null, outDir = null;
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i] == "--tae" && i + 1 < args.Length) taePath = args[++i];
            else if (args[i] == "--anibnd" && i + 1 < args.Length) anibndPath = args[++i];
            else if (args[i] == "--template" && i + 1 < args.Length) templatePath = args[++i];
            else if (args[i] == "--out" && i + 1 < args.Length) outDir = args[++i];
        }
        if (taePath == null || outDir == null)
        {
            Console.WriteLine("usage: TaeDump --tae <tae> --anibnd <anibnd> --template <xml> --out <dir>");
            return;
        }
        Directory.CreateDirectory(outDir);

        var tae = TAE.Read(File.ReadAllBytes(taePath));
        if (templatePath != null && File.Exists(templatePath))
        {
            try
            {
                var template = TAE.Template.ReadXMLFile(templatePath);
                TAE.ValidateEventBank = false;
                try { tae.ApplyTemplate(template, strict: false); }
                catch (Exception e) { Console.Error.WriteLine("ApplyTemplate: " + e.Message); }
            }
            catch (Exception e) { Console.Error.WriteLine("Template load: " + e.Message); }
        }

        var hkxFiles = new Dictionary<long, (string name, long size)>();
        if (anibndPath != null && File.Exists(anibndPath))
        {
            var bnd = BND4.Read(anibndPath);
            foreach (var f in bnd.Files)
            {
                var name = f.Name ?? "";
                var baseName = Path.GetFileName(name);
                var m = System.Text.RegularExpressions.Regex.Match(baseName, @"a(000|100)_(\d+)\.hkx$", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                if (m.Success && long.TryParse(m.Groups[2].Value, out var id))
                {
                    if (m.Groups[1].Value == "100") id += 100_000_000L;
                    hkxFiles[id] = (baseName, f.Bytes.LongLength);
                }
            }
        }

        var records = new List<Dictionary<string, object>>();
        var lines = new List<string>();
        lines.Add("anim_id,mini_header,imports_hkx,import_from,hkx_file,hkx_size,event_count,event_types,attack_like_events");
        foreach (var anim in tae.Animations.OrderBy(a => a.ID))
        {
            var miniType = anim.MiniHeader?.Type.ToString() ?? "";
            bool importsHkx = false;
            int importFrom = -1;
            if (anim.MiniHeader is TAE.Animation.AnimMiniHeader.Standard std)
            {
                importsHkx = std.ImportsHKX;
                importFrom = std.ImportHKXSourceAnimID;
            }
            else if (anim.MiniHeader is TAE.Animation.AnimMiniHeader.ImportOtherAnim other)
            {
                importsHkx = true;
                importFrom = other.ImportFromAnimID;
            }

            var evTypes = anim.Events.GroupBy(e => e.Type)
                .OrderBy(g => g.Key)
                .Select(g => $"{g.Key}:{(g.First().TypeName ?? "?")}({g.Count()})")
                .ToList();
            var attackLike = anim.Events.Where(e =>
            {
                var n = e.TypeName ?? "";
                return n.Contains("Attack", StringComparison.OrdinalIgnoreCase)
                    || n.Contains("Damage", StringComparison.OrdinalIgnoreCase)
                    || n.Contains("Hit", StringComparison.OrdinalIgnoreCase)
                    || n.Contains("Behavior", StringComparison.OrdinalIgnoreCase)
                    || n.Contains("Bullet", StringComparison.OrdinalIgnoreCase)
                    || n.Contains("SpEffect", StringComparison.OrdinalIgnoreCase)
                    || n.Contains("JumpTable", StringComparison.OrdinalIgnoreCase);
            }).Select(e => $"{e.Type}:{e.TypeName ?? "?"}").Distinct().ToList();

            var hkx = hkxFiles.TryGetValue(anim.ID, out var h) ? h : (name: "", size: 0L);
            lines.Add(string.Join(",",
                anim.ID,
                miniType,
                importsHkx ? "1" : "0",
                importFrom,
                hkx.name,
                hkx.size,
                anim.Events.Count,
                string.Join(";", evTypes).Replace(",", " "),
                string.Join(";", attackLike).Replace(",", " ")));

            var rec = new Dictionary<string, object>
            {
                ["id"] = anim.ID,
                ["mini_header"] = miniType,
                ["imports_hkx"] = importsHkx,
                ["import_from"] = importFrom,
                ["hkx_file"] = hkx.name,
                ["hkx_size"] = hkx.size,
                ["events"] = anim.Events.Select(e => new Dictionary<string, object>
                {
                    ["type"] = e.Type,
                    ["type_name"] = e.TypeName,
                    ["start"] = e.StartTime,
                    ["end"] = e.EndTime,
                    ["params"] = e.Parameters?.Values?.ToDictionary(k => k.Key, k => k.Value?.ToString())
                }).ToList()
            };
            records.Add(rec);
        }

        File.WriteAllLines(Path.Combine(outDir, "tae_actions.csv"), lines, new UTF8Encoding(false));
        File.WriteAllText(Path.Combine(outDir, "tae_actions.json"),
            JsonSerializer.Serialize(records, new JsonSerializerOptions { WriteIndented = false, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }),
            new UTF8Encoding(false));
        Console.WriteLine($"animations: {records.Count}, hkx matched: {hkxFiles.Count}");
    }
}
