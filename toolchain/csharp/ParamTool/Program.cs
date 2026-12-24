using System;
using System.IO;
using System.Linq;
using System.Text;
using Andre.Formats;
using SoulsFormats;

class Program
{
    static string DefDir = Environment.GetEnvironmentVariable("NR_PARAM_DEF_DIR") ?? "<NR_PARAM_DEF_DIR>";

    static BND4 OpenReg(string path)
    {
        return SFUtil.DecryptNightreignRegulation(File.ReadAllBytes(path));
    }

    static (Param p, string name) LoadParam(BND4 bnd, string paramName, string defName)
    {
        string pn = paramName.EndsWith(".param", StringComparison.OrdinalIgnoreCase) ? paramName : paramName + ".param";
        string dn = defName.EndsWith(".xml", StringComparison.OrdinalIgnoreCase) ? defName : defName + ".xml";
        var file = bnd.Files.FirstOrDefault(f => Path.GetFileName(f.Name) == pn);
        if (file == null) throw new Exception("param not found: " + pn);
        var p = Param.Read(file.Bytes);
        var def = PARAMDEF.XmlDeserialize(Path.Combine(DefDir, dn));
        p.ApplyParamdef(def);
        return (p, pn);
    }

    static void Main(string[] args)
    {
        Console.OutputEncoding = Encoding.UTF8;
        if (args.Length < 2) { Console.WriteLine("usage: ParamTool dump <reg> <param> <def> <rowid> | list <reg> <param> <def> [filter]"); return; }
        string cmd = args[0];
        if (cmd == "dumpbnd" || cmd == "listbnd")
        {
            if (args.Length < 4) { Console.WriteLine("usage: ParamTool dumpbnd/listbnd <parambnd.dcx> <param> <defxml> [rowid|filter]"); return; }
            var b = BND4.Read(args[1]);
            string pn = args[2].EndsWith(".param", StringComparison.OrdinalIgnoreCase) ? args[2] : args[2] + ".param";
            var file = b.Files.FirstOrDefault(f => Path.GetFileName(f.Name) == pn) ?? throw new Exception("param not found: " + pn);
            var p2 = Param.Read(file.Bytes);
            var def2 = PARAMDEF.XmlDeserialize(args[3]);
            p2.ApplyParamdef(def2);
            if (cmd == "listbnd")
            {
                string filter = args.Length > 4 ? args[4] : null;
                foreach (var row in p2.Rows)
                {
                    string s2 = $"{row.ID}	{row.Name}";
                    if (filter == null || s2.Contains(filter)) Console.WriteLine(s2);
                }
                return;
            }
            int id2 = int.Parse(args[4]);
            var row2 = p2[id2];
            if (row2 == null) { Console.WriteLine("row not found: " + id2); return; }
            Console.WriteLine($"ROW {row2.ID} name='{row2.Name}'");
            foreach (var col in p2.Columns)
            {
                var cell = row2[col.Def.InternalName];
                object val = cell?.Value;
                string vs = val is byte[] bs ? "byte[" + bs.Length + "]" : val?.ToString();
                Console.WriteLine($"{col.Def.InternalName} = {vs}");
            }
            return;
        }
        if (cmd == "dumpraw")
        {
            // dumpraw <paramFile> <defXml> <rowid>
            var p = Param.Read(File.ReadAllBytes(args[1]));
            var def = PARAMDEF.XmlDeserialize(args[2]);
            p.ApplyParamdef(def);
            var row = p[int.Parse(args[3])];
            if (row == null) { Console.WriteLine("row not found: " + args[3]); return; }
            Console.WriteLine($"ROW {row.ID} name='{row.Name}'");
            foreach (var col in p.Columns)
            {
                var cell = row[col.Def.InternalName];
                object val = cell?.Value;
                string vs = val is byte[] bs ? "byte[" + bs.Length + "]" : val?.ToString();
                Console.WriteLine($"{col.Def.InternalName} = {vs}");
            }
            return;
        }
        if (cmd == "scanfields")
        {
            // scanfields <paramFile> <defXml> <idMin> <idMax> <fieldsComma> [onlyNonDefault]
            var p = Param.Read(File.ReadAllBytes(args[1]));
            var def = PARAMDEF.XmlDeserialize(args[2]);
            p.ApplyParamdef(def);
            int lo = int.Parse(args[3]), hi = int.Parse(args[4]);
            var fields = args[5].Split(',', StringSplitOptions.RemoveEmptyEntries);
            bool nonDefault = args.Length > 6 && args[6] == "1";
            foreach (var row in p.Rows.OrderBy(r => r.ID))
            {
                if (row.ID < lo || row.ID > hi) continue;
                var parts = new List<string> { row.ID.ToString() };
                bool any = false;
                foreach (var f in fields)
                {
                    string v = Convert.ToString(row[f]?.Value);
                    parts.Add($"{f}={v}");
                    if (v != null && v != "0" && v != "-1" && v != "False") any = true;
                }
                if (nonDefault && !any) continue;
                Console.WriteLine(string.Join(" | ", parts));
            }
            return;
        }
        var bnd = OpenReg(args[1]);
        if (cmd == "diffrows")
        {
            var bndB = OpenReg(args[2]);
            var (pa, _) = LoadParam(bnd, args[3], args[4]);
            var (pb, _) = LoadParam(bndB, args[3], args[4]);
            int added = 0, removed = 0, changed = 0;
            foreach (var r in pa.Rows)
            {
                var rb = pb[r.ID];
                if (rb == null) { removed++; Console.WriteLine($"REMOVED {r.ID} {r.Name}"); continue; }
                if (!rb.GetRawData().AsSpan().SequenceEqual(r.GetRawData()))
                {
                    changed++; Console.WriteLine($"CHANGED {r.ID} {r.Name}");
                }
            }
            foreach (var r in pb.Rows)
            {
                if (pa[r.ID] == null) { added++; Console.WriteLine($"ADDED {r.ID} {r.Name}"); }
            }
            Console.WriteLine($"diffrows {args[3]}: added={added} removed={removed} changed={changed}");
            return;
        }
        if (cmd == "listparams")
        {
            foreach (var f in bnd.Files.Where(f => f.Name.EndsWith(".param", StringComparison.OrdinalIgnoreCase)))
                Console.WriteLine(Path.GetFileName(f.Name));
            return;
        }
        if (cmd == "scanval")
        {
            // scanval <reg> <intCsv> : raw little-endian int scan across all .param files
            var targets = args[2].Split(',', StringSplitOptions.RemoveEmptyEntries).Select(int.Parse).ToList();
            foreach (var f in bnd.Files.Where(f => f.Name.EndsWith(".param", StringComparison.OrdinalIgnoreCase)))
            {
                var data = f.Bytes.ToArray();
                foreach (var t in targets)
                {
                    var pat = BitConverter.GetBytes(t);
                    int off = 0, hits = 0;
                    while (true)
                    {
                        var idx = data.AsSpan(off).IndexOf(pat);
                        if (idx < 0) break;
                        hits++;
                        Console.WriteLine($"{Path.GetFileName(f.Name)} offset={off + idx} val={t}");
                        off += idx + 1;
                    }
                }
            }
            return;
        }
        if (cmd == "findval")
        {
            // findval <reg> <param> <def> <int>
            var (p, _) = LoadParam(bnd, args[2], args[3]);
            long want = long.Parse(args[4]);
            foreach (var row in p.Rows)
            {
                foreach (var col in p.Columns)
                {
                    var v = row[col.Def.InternalName]?.Value;
                    if (v == null) continue;
                    try { if (Convert.ToInt64(v) == want) Console.WriteLine($"{row.ID}\t{row.Name}\t{col.Def.InternalName}={want}"); }
                    catch { }
                }
            }
            return;
        }
        if (cmd == "chains")
        {
            // chains <reg> <param> <def> : summarize HitBulletID/interval children EmittePosType
            var (p, _) = LoadParam(bnd, args[2], args[3]);
            int parents = 0, children = 0;
            var childPos = new Dictionary<string, int>();
            var missing = new List<int>();
            var rows = p.Rows.ToDictionary(r => r.ID, r => r);
            foreach (var r in p.Rows)
            {
                var hb = Convert.ToInt64(r["HitBulletID"]?.Value ?? -1);
                var ib = Convert.ToInt64(r["intervalCreateBulletId"]?.Value ?? -1);
                var kids = new List<long>();
                if (hb >= 0) kids.Add(hb);
                if (ib >= 0) kids.Add(ib);
                if (kids.Count == 0) continue;
                parents++;
                foreach (var k in kids)
                {
                    if (!rows.ContainsKey((int)k)) { missing.Add((int)k); continue; }
                    children++;
                    var c = rows[(int)k];
                    var pos = Convert.ToString(c["EmittePosType"]?.Value) ?? "?";
                    childPos[pos] = childPos.GetValueOrDefault(pos) + 1;
                }
            }
            Console.WriteLine($"parents={parents} childrefs={children} missing={missing.Count}");
            foreach (var kv in childPos.OrderByDescending(k => k.Value)) Console.WriteLine($"child EmittePosType {kv.Key}: {kv.Value}");
            return;
        }
        if (cmd == "chainrows")
        {
            // chainrows <reg> <param> <def> <id>
            var (p, _) = LoadParam(bnd, args[2], args[3]);
            var r = p[int.Parse(args[4])];
            if (r == null) { Console.WriteLine("row not found"); return; }
            string[] keys = { "HitBulletID", "intervalCreateBulletId", "intervalCreateTimeMin", "intervalCreateTimeMax", "intervalCreateWaitTime", "EmittePosType", "shootAngle", "shootAngleXZ", "launchConditionType", "FollowType", "expDelay", "life", "hitRadius", "spreadTime", "initVellocity", "maxVellocity", "isInheritSpeedToChild", "sfxId_Bullet", "sfxId_Hit" };
            Console.Write($"ROW {r.ID}:");
            foreach (var k in keys) Console.Write($" {k}={r[k]?.Value}");
            Console.WriteLine();
            return;
        }
        if (cmd == "delayedbullets")
        {
            // delayedbullets <reg> <param> <def> : stationary long-life bullets with HitBulletID
            var (p, _) = LoadParam(bnd, args[2], args[3]);
            int n = 0;
            foreach (var r in p.Rows)
            {
                long hb = Convert.ToInt64(r["HitBulletID"]?.Value ?? -1);
                float life = Convert.ToSingle(r["life"]?.Value ?? 0);
                float iv = Convert.ToSingle(r["initVellocity"]?.Value ?? 0);
                if (hb < 0 || iv != 0 || life < 0.4f) continue;
                n++;
                Console.WriteLine($"{r.ID} life={life} hitBullet={hb} launch={r["launchConditionType"]?.Value} pos={r["EmittePosType"]?.Value} penMap={r["isPenetrateMap"]?.Value} hitR={r["hitRadius"]?.Value} spreadT={r["spreadTime"]?.Value} atk={r["atkId_Bullet"]?.Value} sfx={r["sfxId_Bullet"]?.Value}");
                if (n >= 80) break;
            }
            Console.WriteLine("count(first)=" + n);
            return;
        }
        if (cmd == "downbullets")
        {
            var (p, _) = LoadParam(bnd, args[2], args[3]);
            int n = 0;
            foreach (var r in p.Rows)
            {
                int ang = Convert.ToInt32(r["shootAngleXZ"]?.Value ?? 0);
                long hb = Convert.ToInt64(r["HitBulletID"]?.Value ?? -1);
                if (ang > -45 || hb < 0) continue;
                n++;
                var cr = p[(int)hb];
                Console.WriteLine($"PARENT {r.ID} ang={ang} life={r["life"]?.Value} vel={r["initVellocity"]?.Value} hb={hb} launch={r["launchConditionType"]?.Value} pos={r["EmittePosType"]?.Value} penMap={r["isPenetrateMap"]?.Value} | CHILD {hb} life={cr?["life"]?.Value} hitB={cr?["HitBulletID"]?.Value} launch={cr?["launchConditionType"]?.Value} pos={cr?["EmittePosType"]?.Value} penMap={cr?["isPenetrateMap"]?.Value} vel={cr?["initVellocity"]?.Value} sfx={cr?["sfxId_Bullet"]?.Value}");
                if (n >= 60) break;
            }
            Console.WriteLine("count(first)=" + n);
            return;
        }
        if (cmd == "piercescan")
        {
            // piercescan <reg> <Bullet> <Bullet.xml>
            var (p, _) = LoadParam(bnd, args[2], args[3]);
            int nHit = 0, nNoAtk = 0, nAtk = 0, nNoAtkPen = 0, nAtkPen = 0;
            int shown = 0;
            foreach (var r in p.Rows)
            {
                long hb = Convert.ToInt64(r["HitBulletID"]?.Value ?? -1);
                if (hb < 0) continue;
                long atk = Convert.ToInt64(r["atkId_Bullet"]?.Value ?? -1);
                int pen = Convert.ToInt32(r["isPenetrateChr"]?.Value ?? 0);
                nHit++;
                if (atk < 0) nNoAtk++; else nAtk++;
                if (pen != 0) { if (atk < 0) nNoAtkPen++; else nAtkPen++; }
                if (pen != 0 && atk < 0 && shown < 15)
                {
                    shown++;
                    Console.WriteLine($"EX {r.ID} penChr={pen} atk={atk} hb={hb} launch={r["launchConditionType"]?.Value} life={r["life"]?.Value} vel={r["initVellocity"]?.Value} pos={r["EmittePosType"]?.Value}");
                }
            }
            Console.WriteLine($"rowsHit={nHit} atkNeg={nNoAtk} atkPos={nAtk} penChr_atkNeg={nNoAtkPen} penChr_atkPos={nAtkPen}");
            return;
        }
        if (cmd == "behsearch")
        {
            // behsearch <reg> <variationId> [limit]
            var (p, _) = LoadParam(bnd, "BehaviorParam", "BehaviorParam");
            int varId = int.Parse(args[2]);
            int lim = args.Length > 3 ? int.Parse(args[3]) : 20;
            int n = 0;
            foreach (var row in p.Rows.OrderBy(r => r.ID))
            {
                try { if (Convert.ToInt32(row["variationId"]?.Value) != varId) continue; } catch { continue; }
                Console.WriteLine($"ROW {row.ID} judge={row["behaviorJudgeId"]?.Value} refType={row["refType"]?.Value} refId={row["refId"]?.Value} cat={row["category"]?.Value} ez={row["ezStateBehaviorType_old"]?.Value} hero={row["heroPoint"]?.Value}");
                if (++n >= lim) break;
            }
            Console.WriteLine("shown=" + n);
            return;
        }
        if (cmd == "idlist")
        {
            // idlist <reg> <param> <def> <lo> <hi> [limit]
            var (p, _) = LoadParam(bnd, args[2], args[3]);
            int lo = int.Parse(args[4]), hi = int.Parse(args[5]);
            int lim = args.Length > 6 ? int.Parse(args[6]) : 50;
            int n = 0;
            foreach (var row in p.Rows.OrderBy(r => r.ID))
            {
                if (row.ID < lo || row.ID > hi) continue;
                Console.WriteLine(row.ID + " " + (row.Name ?? ""));
                if (++n >= lim) break;
            }
            return;
        }
        if (cmd == "fielddist")
        {
            // fielddist <reg> <param> <def> <field> [filterIdMin filterIdMax]
            var (p, _) = LoadParam(bnd, args[2], args[3]);
            string fld = args[4];
            int lo = args.Length > 5 ? int.Parse(args[5]) : int.MinValue, hi = args.Length > 6 ? int.Parse(args[6]) : int.MaxValue;
            var d = new Dictionary<string, int>();
            var samples = new Dictionary<string, List<int>>();
            foreach (var row in p.Rows)
            {
                if (row.ID < lo || row.ID > hi) continue;
                string v = Convert.ToString(row[fld]?.Value);
                d[v] = d.GetValueOrDefault(v) + 1;
                if (!samples.TryGetValue(v, out var ls)) samples[v] = ls = new List<int>();
                if (ls.Count < 5) ls.Add(row.ID);
            }
            foreach (var kv in d.OrderByDescending(k => k.Value).Take(25))
                Console.WriteLine($"{kv.Value} x {fld}={kv.Key}  e.g. {string.Join(",", samples[kv.Key])}");
            return;
        }
        if (cmd == "scan9")
        {
            // scan9 <reg> <param> <def> <fieldsCsv>
            var (p, _) = LoadParam(bnd, args[2], args[3]);
            var fields = args[4].Split(',', StringSplitOptions.RemoveEmptyEntries);
            int n = 0;
            foreach (var row in p.Rows)
            {
                foreach (var f in fields)
                {
                    var v = row[f]?.Value;
                    if (v == null) continue;
                    long x;
                    try { x = Convert.ToInt64(v); } catch { continue; }
                    if (x >= 900000000 && x < 1000000000)
                    {
                        n++;
                        if (n <= 60) Console.WriteLine($"{row.ID} {f}={x}");
                    }
                }
            }
            Console.WriteLine("matches=" + n);
            return;
        }
        if (cmd == "tracedist")
        {
            // tracedist <reg> <param> <def>
            var (p, _) = LoadParam(bnd, args[2], args[3]);
            var dist = new Dictionary<string, int>();
            var slotdist = new Dictionary<int, int>();
            var multi = 0;
            var ids = new List<int>();
            int tlo = args.Length > 4 ? int.Parse(args[4]) : -1, thi = args.Length > 5 ? int.Parse(args[5]) : -1;
            foreach (var row in p.Rows)
            {
                if (thi >= 0 && (row.ID < tlo || row.ID > thi)) continue;
                int usedSlots = 0;
                for (int i = 0; i < 8; i++)
                {
                    var sv = row["traceSfxId" + i]?.Value;
                    long sfx = sv == null ? -1 : Convert.ToInt64(sv);
                    if (sfx < 0) continue;
                    usedSlots++; slotdist[i] = slotdist.GetValueOrDefault(i) + 1;
                    long h = Convert.ToInt64(row["traceDmyIdHead" + i]?.Value ?? -1);
                    long t = Convert.ToInt64(row["traceDmyIdTail" + i]?.Value ?? -1);
                    string k = $"sfx={sfx} head={h} tail={t}";
                    dist[k] = dist.GetValueOrDefault(k) + 1;
                    if (ids.Count < 12) ids.Add(row.ID);
                }
                if (usedSlots > 1) multi++;
            }
            Console.WriteLine("slots=" + string.Join(",", slotdist.OrderBy(k => k.Key).Select(k => k.Key + ":" + k.Value)) + " multiSlotRows=" + multi);
            foreach (var kv in dist.OrderByDescending(k => k.Value).Take(40)) Console.WriteLine(kv.Value + " x " + kv.Key);
            Console.WriteLine("sampleRows=" + string.Join(",", ids));
            return;
        }
        if (cmd == "scantraces")
        {
            // scantraces <reg> <param> <def>
            var (p, _) = LoadParam(bnd, args[2], args[3]);
            var dist = new Dictionary<string, int>();
            var high = new List<string>();
            foreach (var row in p.Rows)
            {
                var vals = new List<string>();
                for (int i = 0; i < 8; i++)
                {
                    var v = row["traceSfxId" + i]?.Value;
                    long n = v == null ? -1 : Convert.ToInt64(v);
                    if (n >= 0) { string k = "trace" + i + ":" + n; dist[k] = dist.GetValueOrDefault(k) + 1; vals.Add("trace" + i + "=" + n); }
                }
                if (vals.Any(x => { var n = long.Parse(x.Split('=')[1]); return n >= 1000000; })) high.Add(row.ID + " " + string.Join(",", vals));
            }
            foreach (var kv in dist.OrderByDescending(k => k.Value).Take(30)) Console.WriteLine(kv.Key + " x" + kv.Value);
            Console.WriteLine("rowsWith>=1e6=" + high.Count);
            foreach (var h in high.Take(30)) Console.WriteLine("  " + h);
            return;
        }
        if (cmd == "raw")
        {
            var (p, _) = LoadParam(bnd, args[2], args[3]);
            int id = int.Parse(args[4]);
            var row = p[id];
            if (row == null) { Console.WriteLine("row not found: " + id); return; }
            Console.WriteLine(Convert.ToHexString(row.GetRawData()));
            return;
        }
        if (cmd == "dump")
        {
            var (p, _) = LoadParam(bnd, args[2], args[3]);
            int id = int.Parse(args[4]);
            var row = p[id];
            if (row == null) { Console.WriteLine("row not found: " + id); return; }
            Console.WriteLine($"ROW {row.ID} name='{row.Name}'");
            foreach (var col in p.Columns)
            {
                var cell = row[col.Def.InternalName];
                object val = cell?.Value;
                string vs = val is byte[] bs ? "byte[" + bs.Length + "]" : val?.ToString();
                Console.WriteLine($"{col.Def.InternalName} = {vs}");
            }
            return;
        }
        if (cmd == "list")
        {
            var (p, _) = LoadParam(bnd, args[2], args[3]);
            string filter = args.Length > 4 ? args[4] : null;
            foreach (var row in p.Rows)
            {
                string s = $"{row.ID}\t{row.Name}";
                if (filter == null || s.Contains(filter)) Console.WriteLine(s);
            }
            return;
        }
        if (cmd == "ids")
        {
            var (p, _) = LoadParam(bnd, args[2], args[3]);
            foreach (var row in p.Rows)
                Console.WriteLine($"{row.ID}\t{row.Name}");
            return;
        }
        if (cmd == "find")
        {
            var (p, _) = LoadParam(bnd, args[2], args[3]);
            string field = args[4];
            string want = args[5];
            foreach (var row in p.Rows)
            {
                var cell = row[field];
                string vs = cell?.Value?.ToString();
                if (string.Equals(vs, want, StringComparison.OrdinalIgnoreCase))
                    Console.WriteLine($"{row.ID}\t{row.Name}\t{field}={vs}");
            }
            return;
        }
        Console.WriteLine("unknown cmd");
    }
}
