using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using SoulsFormats;

class Program
{
    static void Main(string[] args)
    {
        if (args.Length < 2) { Console.WriteLine("usage: TaeBuild info <tae> [template] [id...] | add <baseTae> <outTae> <id=file.hkt>... | flag <baseTae> <outTae> <animId> <start> <end> <flagType> <argA> <argB> <argC> <argD> <stateInfo>"); return; }
        if (args[0] == "mtd")
        {
            if (args.Length < 2) { Console.WriteLine("usage: TaeBuild mtd <file.mtd>..."); return; }
            foreach (var path in args.Skip(1))
            {
                var m = MTD.Read(File.ReadAllBytes(path));
                Console.WriteLine($"=== {Path.GetFileName(path)} shader='{m.ShaderPath}' desc='{m.Description}'");
                foreach (var p in m.Params) Console.WriteLine($"  P {p.Name} = {p}");
                foreach (var t in m.Textures) Console.WriteLine($"  T type='{t.Type}' path='{t.Path}' uv={t.UVNumber} ext={t.Extended} unk=[{string.Join(",", t.UnkFloats)}]");
            }
            return;
        }
        if (args[0] == "bndextract")
        {
            if (args.Length < 3) { Console.WriteLine("usage: TaeBuild bndextract <bnd.dcx> <outDir> [nameFilter]"); return; }
            var bnd = BND4.Read(args[1]);
            string filter = args.Length > 3 ? args[3] : null;
            Directory.CreateDirectory(args[2]);
            int n = 0;
            foreach (var f in bnd.Files)
            {
                string nm = Path.GetFileName(f.Name ?? "");
                if (string.IsNullOrEmpty(nm)) nm = f.ID.ToString();
                if (filter != null && !nm.Contains(filter, StringComparison.OrdinalIgnoreCase)) continue;
                string outPath = Path.Combine(args[2], nm);
                File.WriteAllBytes(outPath, f.Bytes);
                Console.WriteLine($"{f.ID} {nm} {f.Bytes.Length}");
                n++;
            }
            Console.WriteLine($"extracted {n} files -> {args[2]}");
            return;
        }
        if (args[0] == "bndhash")
        {
            if (args.Length < 2) { Console.WriteLine("usage: TaeBuild bndhash <bnd.dcx> [nameFilter]"); return; }
            var bnd = BND4.Read(args[1]);
            string filter = args.Length > 2 ? args[2] : null;
            foreach (var f in bnd.Files)
            {
                if (filter != null && (f.Name == null || !f.Name.Contains(filter, StringComparison.OrdinalIgnoreCase))) continue;
                string h = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(f.Bytes)).ToLowerInvariant();
                Console.WriteLine($"{h} {f.Bytes.Length} {f.ID} {f.Name}");
            }
            return;
        }
        if (args[0] == "bndreplace")
        {
            // bndreplace <inBnd.dcx> <outBnd.dcx> <nameEndsWith> <newFile>
            // Replace one BND4 member's bytes, preserving all other members/IDs.
            if (args.Length < 5)
            {
                Console.WriteLine("usage: TaeBuild bndreplace <inBnd.dcx> <outBnd.dcx> <nameEndsWith> <newFile>");
                return;
            }
            var bnd = BND4.Read(args[1]);
            byte[] repl = File.ReadAllBytes(args[4]);
            int hits = 0;
            foreach (var f in bnd.Files)
            {
                if (f.Name != null && f.Name.EndsWith(args[3], StringComparison.OrdinalIgnoreCase))
                {
                    Console.WriteLine($"replace {f.ID} {f.Name} {f.Bytes.Length} -> {repl.Length}");
                    f.Bytes = repl;
                    hits++;
                }
            }
            if (hits != 1) throw new Exception($"bndreplace matched {hits} members for '{args[3]}'");
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(args[2])));
            bnd.Write(args[2], new DCX.DcxKrakCompressionInfo(6));
            Console.WriteLine($"wrote {args[2]} bytes={new FileInfo(args[2]).Length}");
            return;
        }
        if (args[0] == "copysounds")
        {
            // copysounds <srcTae> <dstTae> <outTae> [animIds]
            // Copy Sekiro PlaySound_CenterBody (128) / PlaySound_BySlot (131) events as NR
            // Wwise_PlaySound_BySlot (129, 32-byte payload) inside a GroupType=128 group.
            if (args.Length < 4)
            {
                Console.WriteLine("usage: TaeBuild copysounds <srcTae> <dstTae> <outTae> [animIds]");
                return;
            }
            var src = TAE.Read(File.ReadAllBytes(args[1]));
            var dst = TAE.Read(File.ReadAllBytes(args[2]));
            var ids = new HashSet<long>();
            if (args.Length > 4)
            {
                foreach (var part in args[4].Split(',', StringSplitOptions.RemoveEmptyEntries))
                {
                    int dash = part.IndexOf('-');
                    if (dash > 0)
                    {
                        long a = long.Parse(part.Substring(0, dash));
                        long b = long.Parse(part.Substring(dash + 1));
                        for (long i = a; i <= b; i++) ids.Add(i);
                    }
                    else ids.Add(long.Parse(part));
                }
            }
            int totalAdded = 0, animCount = 0;
            foreach (var da in dst.Animations.OrderBy(a => a.ID))
            {
                if (ids.Count > 0 && !ids.Contains(da.ID)) continue;
                var sa = src.Animations.FirstOrDefault(a => a.ID == da.ID);
                if (sa == null) continue;
                var srcSounds = sa.Events.Where(e => e.Type == 128 || e.Type == 129 || e.Type == 131).OrderBy(e => e.StartTime).ToList();
                if (srcSounds.Count == 0) continue;

                // Keep existing NR 129 events (e.g. generic kill cues on template anims) and append
                // only source sound events that are not already present.
                var grp = da.EventGroups.FirstOrDefault(g => g.GroupType == 128);
                if (grp == null)
                {
                    grp = new TAE.EventGroup(128);
                    da.EventGroups.Add(grp);
                }
                int added = 0;
                foreach (var ev in srcSounds)
                {
                    var pbSrc = ev.GetParameterBytes(false) ?? Array.Empty<byte>();
                    if (pbSrc.Length < 8) { Console.WriteLine($"anim {da.ID}: skip short sound payload type={ev.Type}"); continue; }
                    int srcSoundType = BitConverter.ToInt32(pbSrc, 0);
                    int soundId = BitConverter.ToInt32(pbSrc, 4);
                    int srcDummy = pbSrc.Length >= 12 ? BitConverter.ToInt32(pbSrc, 8) : 0;
                    int dummy = ev.Type == 128 ? -1 : srcDummy;
                    byte[] pb = new byte[32];
                    BitConverter.GetBytes(1).CopyTo(pb, 0);                  // SoundType (NR play_c<SoundID>)
                    BitConverter.GetBytes(soundId).CopyTo(pb, 4);            // SoundID
                    BitConverter.GetBytes(dummy).CopyTo(pb, 8);              // DummyPolyID
                    BitConverter.GetBytes(-1).CopyTo(pb, 12);                // SlotID
                    BitConverter.GetBytes((short)0).CopyTo(pb, 16);          // StateInfo
                    pb[18] = 0;                                              // PlaybackBehaviorType
                    pb[19] = 1;                                              // UseChrSoundEmitter
                    BitConverter.GetBytes(1).CopyTo(pb, 20);                 // OverrideSoundType
                    BitConverter.GetBytes(0).CopyTo(pb, 24);                 // OverrideSoundID
                    pb[28] = unchecked((byte)(sbyte)-1);                     // SoundIDOffsetType = -1
                    bool exists = da.Events.Any(de => de.Type == 129 &&
                        Math.Abs(de.StartTime - ev.StartTime) < 0.0005f &&
                        Math.Abs(de.EndTime - ev.EndTime) < 0.0005f &&
                        (de.GetParameterBytes(dst.BigEndian)?.Length ?? 0) >= 12 &&
                        BitConverter.ToInt32(de.GetParameterBytes(dst.BigEndian), 4) == soundId &&
                        BitConverter.ToInt32(de.GetParameterBytes(dst.BigEndian), 8) == dummy);
                    if (exists) continue;
                    var ne = new TAE.Event(ev.StartTime, ev.EndTime, 129, ev.Unk04, pb, dst.BigEndian);
                    ne.Group = grp;
                    da.Events.Add(ne);
                    added++; totalAdded++;
                    Console.WriteLine($"anim {da.ID}: sound {ev.Type}->129 srcType={srcSoundType} id={soundId} dummy={dummy} start={ev.StartTime:F3} end={ev.EndTime:F3}");
                }
                if (added > 0)
                {
                    da.Events = da.Events.OrderBy(e => e.StartTime).ThenBy(e => e.Type).ToList();
                    animCount++;
                }
            }
            // Normalize parameter blocks to the eventBank 33 semantic sizes so padding read from
            // the previous file (SoulsFormats keeps alignment bytes inside ParameterBytes) does not grow.
            foreach (var da in dst.Animations)
            {
                if (ids.Count > 0 && !ids.Contains(da.ID)) continue;
                foreach (var ev in da.Events)
                {
                    if (ev.Type == 1)
                    {
                        var pb = ev.GetParameterBytes(dst.BigEndian);
                        if (pb != null && pb.Length > 16) ev.SetParameterBytes(dst.BigEndian, pb.Take(16).ToArray());
                    }
                    else if (ev.Type == 129)
                    {
                        var pb = ev.GetParameterBytes(dst.BigEndian);
                        if (pb != null && pb.Length > 32) ev.SetParameterBytes(dst.BigEndian, pb.Take(32).ToArray());
                    }
                }
            }
            dst.Write(args[3]);
            Console.WriteLine($"copied {totalAdded} sound events across {animCount} anims -> {args[3]} ({new FileInfo(args[3]).Length} bytes)");
            return;
        }
        if (args[0] == "sounds")
        {
            // sounds <tae> [animIdsCsv] [typesCsv]
            var tae = TAE.Read(File.ReadAllBytes(args[1]));
            var animFilter = args.Length > 2 && args[2] != "-" ? args[2].Split(',').Select(long.Parse).ToHashSet() : null;
            var typeFilter = args.Length > 3 && args[3] != "-" ? args[3].Split(',').Select(int.Parse).ToHashSet() : new HashSet<int> { 128, 129, 131 };
            Console.WriteLine($"format={tae.Format} eventBank={tae.EventBank} anims={tae.Animations.Count}");
            int total = 0;
            foreach (var a in tae.Animations.OrderBy(a => a.ID))
            {
                if (animFilter != null && !animFilter.Contains(a.ID)) continue;
                foreach (var ev in a.Events.Where(e => typeFilter.Contains(e.Type)).OrderBy(e => e.StartTime))
                {
                    var pb = ev.GetParameterBytes(tae.BigEndian) ?? Array.Empty<byte>();
                    string grp = ev.Group == null ? "NONE" : ev.Group.GroupType.ToString();
                    string dec = "";
                    if (pb.Length >= 8)
                    {
                        int st = BitConverter.ToInt32(pb, 0), sid = BitConverter.ToInt32(pb, 4);
                        dec = $"type={st} soundId={Math.Abs((long)sid)} rawId={sid}";
                        if (ev.Type == 129 && pb.Length >= 32)
                        {
                            int dmy = BitConverter.ToInt32(pb, 8), slot = BitConverter.ToInt32(pb, 12);
                            short stateInfo = BitConverter.ToInt16(pb, 16);
                            byte play = pb[18], useChr = pb[19];
                            int ovType = BitConverter.ToInt32(pb, 20), ovId = BitConverter.ToInt32(pb, 24);
                            sbyte off = (sbyte)pb[28];
                            dec += $" dummy={dmy} slot={slot} state={stateInfo} play={play} useChr={useChr} ovType={ovType} ovId={ovId} offType={off}";
                        }
                        else if (pb.Length >= 16)
                        {
                            int a2 = BitConverter.ToInt32(pb, 8), a3 = BitConverter.ToInt32(pb, 12);
                            dec += $" a2={a2} a3={a3}";
                        }
                    }
                    Console.WriteLine($"ANIM {a.ID} t={ev.Type} {ev.StartTime:F3}-{ev.EndTime:F3} group={grp} len={pb.Length} {dec} bytes={Convert.ToHexString(pb)}");
                    total++;
                }
            }
            Console.WriteLine($"total={total}");
            return;
        }
        if (args[0] == "audit")
        {
            // audit <tae> <animId> [all]
            if (args.Length < 3) { Console.WriteLine("usage: TaeBuild audit <tae> <animId> [all]"); return; }
            var tae = TAE.Read(File.ReadAllBytes(args[1]));
            long auditId = long.Parse(args[2]);
            bool showAll = args.Length > 3 && args[3] == "all";
            Console.WriteLine($"format={tae.Format} eventBank={tae.EventBank} id={tae.ID} anims={tae.Animations.Count}");
            foreach (var a in tae.Animations.Where(a => a.ID == auditId))
            {
                Console.WriteLine($"ANIM {a.ID} events={a.Events.Count} groups={a.EventGroups.Count} file='{a.AnimFileName}'");
                for (int gi = 0; gi < a.EventGroups.Count; gi++)
                {
                    var g = a.EventGroups[gi];
                    var members = a.Events.Select((ev, i) => (ev, i)).Where(x => x.ev.Group == g)
                        .Select(x => $"#{x.i}(t{x.ev.Type}:{x.ev.StartTime:F3}-{x.ev.EndTime:F3})");
                    Console.WriteLine($"  GROUP[{gi}] type={g.GroupType} members=[{string.Join(", ", members)}]");
                }
                int ungrouped = a.Events.Count(ev => ev.Group == null);
                Console.WriteLine($"  events detail: {a.Events.Count} ungrouped={ungrouped}");
                for (int i = 0; i < a.Events.Count; i++)
                {
                    var ev = a.Events[i];
                    var pb = ev.GetParameterBytes(tae.BigEndian) ?? Array.Empty<byte>();
                    if (!showAll && ev.Type != 0 && ev.Type != 1 && ev.Type != 2 && ev.Type != 67) continue;
                    string grp = ev.Group == null ? "NONE" : ev.Group.GroupType.ToString();
                    string hex = Convert.ToHexString(pb, 0, Math.Min(pb.Length, showAll ? pb.Length : 32));
                    string extra = "";
                    if (ev.Type == 1 && pb.Length >= 12)
                        extra = $" atkType={BitConverter.ToInt32(pb,0)} idx={BitConverter.ToInt32(pb,4)} judge={BitConverter.ToInt32(pb,8)}";
                    Console.WriteLine($"  EV#{i} t={ev.Type} {ev.StartTime:F3}-{ev.EndTime:F3} unk04={ev.Unk04} len={pb.Length} group={grp}{extra} bytes={hex}");
                }
            }
            return;
        }
        if (args[0] == "copyattacks")
        {
            // copyattacks <srcTae> <dstTae> <outTae> <animSpec>
            // Copy AttackBehavior (event type 1) events from same anim IDs in src to dst.
            if (args.Length < 5)
            {
                Console.WriteLine("usage: TaeBuild copyattacks <srcTae> <dstTae> <outTae> <animIds/range>");
                return;
            }
            var src = TAE.Read(File.ReadAllBytes(args[1]));
            var dst = TAE.Read(File.ReadAllBytes(args[2]));
            var ids = new HashSet<long>();
            foreach (var part in args[4].Split(',', StringSplitOptions.RemoveEmptyEntries))
            {
                int dash = part.IndexOf('-');
                if (dash > 0)
                {
                    long a = long.Parse(part.Substring(0, dash));
                    long b = long.Parse(part.Substring(dash + 1));
                    for (long i = a; i <= b; i++) ids.Add(i);
                }
                else ids.Add(long.Parse(part));
            }
            int totalAdded = 0, animCount = 0;
            foreach (var aid in ids.OrderBy(x => x))
            {
                var da = dst.Animations.FirstOrDefault(a => a.ID == aid);
                if (da == null) { Console.WriteLine($"dst anim {aid} missing"); continue; }
                var sa = src.Animations.FirstOrDefault(a => a.ID == aid);
                if (sa == null) { Console.WriteLine($"src anim {aid} missing"); continue; }
                da.Events.RemoveAll(e => e.Type == 1);
                // drop stale type-1 groups that no longer own any events; keep all other groups intact
                da.EventGroups.RemoveAll(g => g.GroupType == 1 && !da.Events.Any(e => e.Group == g));
                var groupMap = new Dictionary<TAE.EventGroup, TAE.EventGroup>();
                TAE.EventGroup? fallbackGroup = null;
                int added = 0;
                foreach (var ev in sa.Events.Where(e => e.Type == 1))
                {
                    var pbSrc = ev.GetParameterBytes(false) ?? Array.Empty<byte>();
                    // c6390 uses c6050's eventBank 33 TAE; its AttackBehavior parameter block is 16 bytes
                    // (same as Sekiro c5400 first 16 bytes). c2130 eventBank 40 uses 32 bytes, but
                    // copying 32 bytes here would not match eventBank 33.
                    byte[] pb = new byte[16];
                    Array.Copy(pbSrc, 0, pb, 0, Math.Min(16, pbSrc.Length));
                    var ne = new TAE.Event(ev.StartTime, ev.EndTime, ev.Type, ev.Unk04, pb, dst.BigEndian);
                    TAE.EventGroup dg;
                    if (ev.Group != null)
                    {
                        if (!groupMap.TryGetValue(ev.Group, out dg!))
                        {
                            dg = new TAE.EventGroup(ev.Group.GroupType);
                            da.EventGroups.Add(dg);
                            groupMap[ev.Group] = dg;
                        }
                    }
                    else
                    {
                        fallbackGroup ??= da.EventGroups.FirstOrDefault(g => g.GroupType == 1);
                        if (fallbackGroup == null)
                        {
                            fallbackGroup = new TAE.EventGroup(1);
                            da.EventGroups.Add(fallbackGroup);
                        }
                        dg = fallbackGroup;
                    }
                    ne.Group = dg;
                    da.Events.Add(ne);
                    int at = BitConverter.ToInt32(pb, 0);
                    int ai = BitConverter.ToInt32(pb, 4);
                    int bj = BitConverter.ToInt32(pb, 8);
                    Console.WriteLine($"anim {aid}: copy AttackBehavior start={ev.StartTime:F3} end={ev.EndTime:F3} srcLen={pbSrc.Length} outLen=16 type={at} index={ai} judge={bj} groupType={dg.GroupType}");
                    added++; totalAdded++;
                }
                if (added > 0)
                {
                    da.Events = da.Events.OrderBy(e => e.StartTime).ThenBy(e => e.Type).ToList();
                    animCount++;
                }
            }
            dst.Write(args[3]);
            Console.WriteLine($"copied {totalAdded} AttackBehavior events across {animCount} anims -> {args[3]} ({new FileInfo(args[3]).Length} bytes)");
            return;
        }
        if (args[0] == "effect")
        {
            // effect <baseTae> <outTae> <animId> <start> <end> <spEffectId>
            if (args.Length < 7)
            {
                Console.WriteLine("usage: TaeBuild effect <baseTae> <outTae> <animId> <start> <end> <spEffectId>");
                return;
            }
            var tae = TAE.Read(File.ReadAllBytes(args[1]));
            long animId = long.Parse(args[3]);
            float start = float.Parse(args[4], CultureInfo.InvariantCulture);
            float end = float.Parse(args[5], CultureInfo.InvariantCulture);
            int spEffectId = int.Parse(args[6], CultureInfo.InvariantCulture);
            var anim = tae.Animations.FirstOrDefault(a => a.ID == animId) ?? throw new Exception("anim not found " + animId);
            byte[] pb = new byte[8];
            Buffer.BlockCopy(BitConverter.GetBytes(spEffectId), 0, pb, 0, 4);
            Buffer.BlockCopy(BitConverter.GetBytes(0), 0, pb, 4, 4);
            var ev = new TAE.Event(start, end, 67, 0, pb, tae.BigEndian);
            var grp = anim.EventGroups.FirstOrDefault(g => g.GroupType == 67);
            if (grp == null) { grp = new TAE.EventGroup(67); anim.EventGroups.Add(grp); }
            ev.Group = grp;
            anim.Events.Add(ev);
            anim.Events = anim.Events.OrderBy(e => e.StartTime).ThenBy(e => e.Type).ToList();
            tae.Write(args[2]);
            Console.WriteLine($"added AddSpEffect(67) to anim {animId}: spEffectId={spEffectId} start={start} end={end}");
            Console.WriteLine($"wrote {args[2]} bytes={new FileInfo(args[2]).Length}");
            return;
        }
        if (args[0] == "flag")
        {
            if (args.Length < 12)
            {
                Console.WriteLine("usage: TaeBuild flag <baseTae> <outTae> <animId> <start> <end> <flagType> <argA> <argB> <argC> <argD> <stateInfo>");
                return;
            }
            var tae = TAE.Read(File.ReadAllBytes(args[1]));
            long animId = long.Parse(args[3]);
            float start = float.Parse(args[4], CultureInfo.InvariantCulture);
            float end = float.Parse(args[5], CultureInfo.InvariantCulture);
            int flagType = int.Parse(args[6], CultureInfo.InvariantCulture);
            float argA = float.Parse(args[7], CultureInfo.InvariantCulture);
            int argB = int.Parse(args[8], CultureInfo.InvariantCulture);
            byte argC = byte.Parse(args[9], CultureInfo.InvariantCulture);
            byte argD = byte.Parse(args[10], CultureInfo.InvariantCulture);
            short stateInfo = short.Parse(args[11], CultureInfo.InvariantCulture);
            var anim = tae.Animations.FirstOrDefault(a => a.ID == animId) ?? throw new Exception("anim not found " + animId);
            var existing = anim.Events.FirstOrDefault(e => e.Type == 0);
            if (existing != null)
            {
                var eb = existing.GetParameterBytes(tae.BigEndian) ?? Array.Empty<byte>();
                Console.WriteLine($"existing type0 event: start={existing.StartTime} end={existing.EndTime} unk04={existing.Unk04} params={Convert.ToHexString(eb)}");
            }
            byte[] pb = new byte[16];
            Buffer.BlockCopy(BitConverter.GetBytes(flagType), 0, pb, 0, 4);
            Buffer.BlockCopy(BitConverter.GetBytes(argA), 0, pb, 4, 4);
            Buffer.BlockCopy(BitConverter.GetBytes(argB), 0, pb, 8, 4);
            pb[12] = argC;
            pb[13] = argD;
            Buffer.BlockCopy(BitConverter.GetBytes(stateInfo), 0, pb, 14, 2);
            var ev = new TAE.Event(start, end, 0, 0, pb, tae.BigEndian);
            var grp = anim.EventGroups.FirstOrDefault(g => g.GroupType == 0);
            if (grp == null) { grp = new TAE.EventGroup(0); anim.EventGroups.Add(grp); }
            ev.Group = grp;
            anim.Events.Add(ev);
            anim.Events = anim.Events.OrderBy(e => e.StartTime).ThenBy(e => e.EndTime).ToList();
            tae.Write(args[2]);
            Console.WriteLine($"added ChrActionFlag to anim {animId}: type={flagType} argA={argA} argB={argB} argC={argC} argD={argD} stateInfo={stateInfo} start={start} end={end}");
            Console.WriteLine($"wrote {args[2]} bytes={new FileInfo(args[2]).Length}");
            return;
        }
        if (args[0] == "add")
        {
            if (args.Length < 4) { Console.WriteLine("usage: TaeBuild add <baseTae> <outTae> <id=file.hkt>..."); return; }
            var tae = TAE.Read(File.ReadAllBytes(args[1]));
            foreach (var spec in args.Skip(3))
            {
                int eq = spec.IndexOf('=');
                if (eq < 0) throw new Exception("bad spec " + spec);
                long id = long.Parse(spec.Substring(0, eq));
                string file = spec.Substring(eq + 1);
                var existing = tae.Animations.FirstOrDefault(a => a.ID == id);
                if (existing != null)
                {
                    existing.AnimFileName = file;
                    if (existing.MiniHeader is TAE.Animation.AnimMiniHeader.Standard st)
                    {
                        st.ImportsHKX = false;
                        st.ImportHKXSourceAnimID = -1;
                    }
                    Console.WriteLine($"updated anim {id} file={file}");
                }
                else
                {
                    var anim = new TAE.Animation(id, new TAE.Animation.AnimMiniHeader.Standard
                    {
                        IsLoopByDefault = false,
                        ImportsHKX = false,
                        AllowDelayLoad = false,
                        ImportHKXSourceAnimID = -1
                    }, file);
                    tae.Animations.Add(anim);
                    Console.WriteLine($"added anim {id} file={file}");
                }
            }
            tae.Animations = tae.Animations.OrderBy(a => a.ID).ToList();
            tae.Write(args[2]);
            Console.WriteLine($"wrote {args[2]} bytes={new FileInfo(args[2]).Length} anims={tae.Animations.Count}");
            return;
        }
        if (args[0] == "keep")
        {
            if (args.Length < 4) { Console.WriteLine("usage: TaeBuild keep <inTae> <outTae> <id,id,...>"); return; }
            var tae = TAE.Read(File.ReadAllBytes(args[1]));
            var keep = args.Skip(3).SelectMany(x => x.Split(',')).Select(long.Parse).ToHashSet();
            int before = tae.Animations.Count;
            tae.Animations = tae.Animations.Where(a => keep.Contains(a.ID)).OrderBy(a => a.ID).ToList();
            tae.Write(args[2]);
            Console.WriteLine($"kept {tae.Animations.Count}/{before} anims; wrote {args[2]} bytes={new FileInfo(args[2]).Length}");
            return;
        }
        if (args[0] == "s4b3turn")
        {
            // s4b3turn <baseTae> <outTae>
            // Add Blend(16) events to turn entries 5000-5003/5010-5013/
            // 5020-5025/5030-5035 matching source c5400 timings.
            if (args.Length < 3)
            {
                Console.WriteLine("usage: TaeBuild s4b3turn <baseTae> <outTae>");
                return;
            }
            var tae = TAE.Read(File.ReadAllBytes(args[1]));
            var specs = new List<(long id, float blendEnd)>();
            foreach (long id in new long[] { 5000, 5001, 5002, 5003 }) specs.Add((id, 0.16666667f));
            foreach (long id in new long[] { 5010, 5011, 5012, 5013 }) specs.Add((id, 0.2f));
            foreach (long id in new long[] { 5020, 5021, 5022, 5023, 5024, 5025 }) specs.Add((id, 0.16666667f));
            foreach (long id in new long[] { 5030, 5031, 5032, 5033, 5034, 5035 }) specs.Add((id, 0.16666667f));
            int patched = 0;
            foreach (var (id, blendEnd) in specs)
            {
                var anim = tae.Animations.FirstOrDefault(a => a.ID == id);
                if (anim == null) { Console.WriteLine($"anim {id} missing"); continue; }
                anim.Events.RemoveAll(e => e.Type == 16);
                anim.EventGroups.RemoveAll(g => g.GroupType == 16 && !anim.Events.Any(e => e.Group == g));
                var grp = anim.EventGroups.FirstOrDefault(g => g.GroupType == 16);
                if (grp == null) { grp = new TAE.EventGroup(16); anim.EventGroups.Add(grp); }
                var ev = new TAE.Event(0f, blendEnd, 16, 0, Array.Empty<byte>(), tae.BigEndian);
                ev.Group = grp;
                anim.Events.Add(ev);
                anim.Events = anim.Events.OrderBy(e => e.StartTime).ThenBy(e => e.Type).ToList();
                patched++;
            }
            tae.Write(args[2]);
            Console.WriteLine($"s4b3turn blend16 patched={patched} -> {args[2]} bytes={new FileInfo(args[2]).Length}");
            return;
        }
        if (args[0] == "s4b34turn")
        {
            // s4b34turn <baseTae> <sekiroC5400Tae> <outTae>
            // Copy EnableTwistModifier(700) events from the corresponding P1
            // Sekiro c5400 turn entries into c6390 turn entries. Blend(16)
            // is left as produced by s4b3turn (source timings).
            if (args.Length < 4)
            {
                Console.WriteLine("usage: TaeBuild s4b34turn <baseTae> <sekiroC5400Tae> <outTae>");
                return;
            }
            var tae = TAE.Read(File.ReadAllBytes(args[1]));
            var src = TAE.Read(File.ReadAllBytes(args[2]));
            var map = new (long target, long srcId)[]
            {
                (5000, 405400), (5001, 405401), (5002, 405402), (5003, 405403),
                (5010, 5400), (5011, 5401), (5012, 5402), (5013, 5403),
                (5020, 505400), (5021, 505401), (5022, 505402), (5023, 505403),
                (5024, 505400), (5025, 505401),
                (5030, 505400), (5031, 505401), (5032, 505402), (5033, 505403),
                (5034, 505400), (5035, 505401),
            };
            int copied700 = 0, blendOk = 0;
            foreach (var (target, srcId) in map)
            {
                var anim = tae.Animations.FirstOrDefault(a => a.ID == target);
                var sa = src.Animations.FirstOrDefault(a => a.ID == srcId);
                if (anim == null || sa == null)
                {
                    Console.WriteLine($"missing target={target} src={srcId}");
                    continue;
                }
                if (anim.Events.Any(e => e.Type == 16)) blendOk++;
                else Console.WriteLine($"WARN anim {target} has no Blend(16)");

                // idempotent: drop previous 700 events + their groups
                anim.Events.RemoveAll(e => e.Type == 700);
                anim.EventGroups.RemoveAll(g => g.GroupType == 700 || !anim.Events.Any(e => e.Group == g));

                foreach (var se in sa.Events.Where(e => e.Type == 700))
                {
                    var pb = se.GetParameterBytes(src.BigEndian) ?? Array.Empty<byte>();
                    var ev = new TAE.Event(se.StartTime, se.EndTime, 700, se.Unk04,
                        (byte[])pb.Clone(), tae.BigEndian);
                    // one group per 700 event, same as source c5400
                    var grp = new TAE.EventGroup(700);
                    anim.EventGroups.Add(grp);
                    ev.Group = grp;
                    anim.Events.Add(ev);
                    copied700++;
                }
                anim.Events = anim.Events.OrderBy(e => e.StartTime).ThenBy(e => e.Type).ToList();
            }
            tae.Write(args[3]);
            Console.WriteLine($"s4b34turn blendPresent={blendOk}/{map.Length} twist700Copied={copied700} -> {args[3]} bytes={new FileInfo(args[3]).Length}");
            return;
        }
        if (args[0] == "s4b36jt")
        {
            // s4b36jt <baseTae> <sekiroC5400Tae> <outTae>
            // S4-B3.6: restore source start times for the AI cancel windows
            // JT23 (Cancel - AI ComboAttack), JT78/79 (Move/Step), JT86
            // (Attack) on all 56 migrated attack animations. Params/args kept
            // from target; open-ended end (100) kept as-is.
            if (args.Length < 4)
            {
                Console.WriteLine("usage: TaeBuild s4b36jt <baseTae> <sekiroC5400Tae> <outTae>");
                return;
            }
            var tae = TAE.Read(File.ReadAllBytes(args[1]));
            var src = TAE.Read(File.ReadAllBytes(args[2]));
            var ids = new List<long>();
            for (long id = 3000; id <= 3038; id++) ids.Add(id);
            ids.AddRange(new long[] { 3041, 3044, 3045, 3046, 3048, 3049, 3050, 3060,
                3070, 3071, 3072, 3075, 3076, 3077, 3083, 5200, 5201, 5202, 5203 });
            var jtIds = new HashSet<int> { 23, 78, 79, 86 };
            int patched = 0, animCount = 0, warn = 0;
            foreach (long id in ids)
            {
                var anim = tae.Animations.FirstOrDefault(a => a.ID == id);
                var sa = src.Animations.FirstOrDefault(a => a.ID == id);
                if (anim == null || sa == null) { Console.WriteLine($"missing id={id}"); warn++; continue; }
                var srcMap = new Dictionary<int, List<TAE.Event>>();
                foreach (var se in sa.Events.Where(e => e.Type == 0))
                {
                    var pb = se.GetParameterBytes(src.BigEndian);
                    if (pb == null || pb.Length < 4) continue;
                    int jt = BitConverter.ToInt32(pb, 0);
                    if (!jtIds.Contains(jt)) continue;
                    if (!srcMap.TryGetValue(jt, out var sl)) srcMap[jt] = sl = new List<TAE.Event>();
                    sl.Add(se);
                }
                var curMap = new Dictionary<int, List<TAE.Event>>();
                foreach (var e in anim.Events.Where(e => e.Type == 0))
                {
                    var pb = e.GetParameterBytes(tae.BigEndian);
                    if (pb == null || pb.Length < 4) continue;
                    int jt = BitConverter.ToInt32(pb, 0);
                    if (!jtIds.Contains(jt)) continue;
                    if (!curMap.TryGetValue(jt, out var cl)) curMap[jt] = cl = new List<TAE.Event>();
                    cl.Add(e);
                }
                bool changed = false;
                foreach (int jt in jtIds)
                {
                    if (!srcMap.TryGetValue(jt, out var sl)) continue;
                    if (!curMap.TryGetValue(jt, out var cl) || cl.Count != sl.Count)
                    {
                        Console.WriteLine($"WARN id={id} jt={jt} srcCount={sl.Count} curCount={(cl == null ? 0 : cl.Count)}");
                        warn++;
                        continue;
                    }
                    for (int k = 0; k < cl.Count; k++)
                    {
                        cl[k].StartTime = sl[k].StartTime;
                        patched++;
                        changed = true;
                    }
                }
                if (changed)
                {
                    anim.Events = anim.Events.OrderBy(e => e.StartTime).ThenBy(e => e.Type).ToList();
                    animCount++;
                }
            }
            tae.Write(args[3]);
            Console.WriteLine($"s4b36jt anims={animCount}/{ids.Count} jtEventsPatched={patched} warn={warn} -> {args[3]} bytes={new FileInfo(args[3]).Length}");
            return;
        }
        if (args[0] == "s4b3move")
        {
            // s4b3move <baseTae> <outTae>
            // Add NR c9997 movement TAE entries 2000-2003 (walk F/B/L/R) and
            // 2100 (run F) so ExecMove IsExistAnime checks pass and walk/run
            // clips play. Times follow source c5400 405000-405003/405010.
            if (args.Length < 3)
            {
                Console.WriteLine("usage: TaeBuild s4b3move <baseTae> <outTae>");
                return;
            }
            var tae = TAE.Read(File.ReadAllBytes(args[1]));
            var defs = new (long id, float blendEnd, float turnSpeed, float turnEnd)[]
            {
                (2000, 0.5f, 90f, 2.5f),
                (2001, 0.5f, 90f, 2.5f),
                (2002, 0.5f, 240f, 2.5f),
                (2003, 0.6f, 240f, 2.5f),
                (2100, 0.53333336f, 240f, 2.5f),
            };
            int added = 0, patched = 0;
            foreach (var d in defs)
            {
                string fileName = $"a000_{d.id:D6}.hkt";
                var anim = tae.Animations.FirstOrDefault(a => a.ID == d.id);
                if (anim == null)
                {
                    anim = new TAE.Animation(d.id, new TAE.Animation.AnimMiniHeader.Standard
                    {
                        IsLoopByDefault = false,
                        ImportsHKX = false,
                        AllowDelayLoad = false,
                        ImportHKXSourceAnimID = -1
                    }, fileName);
                    tae.Animations.Add(anim);
                    added++;
                }
                else
                {
                    anim.AnimFileName = fileName;
                    patched++;
                }
                // idempotent rebuild for our two movement event types
                anim.Events.RemoveAll(e => e.Type == 16 || e.Type == 224);
                anim.EventGroups.RemoveAll(g => (g.GroupType == 16 || g.GroupType == 224) && !anim.Events.Any(e => e.Group == g));
                TAE.EventGroup GetGroup(int gt)
                {
                    var g = anim.EventGroups.FirstOrDefault(x => x.GroupType == gt);
                    if (g == null) { g = new TAE.EventGroup(gt); anim.EventGroups.Add(g); }
                    return g;
                }
                var blend = new TAE.Event(0f, d.blendEnd, 16, 0, Array.Empty<byte>(), tae.BigEndian);
                blend.Group = GetGroup(16);
                anim.Events.Add(blend);
                byte[] pb = new byte[16];
                Buffer.BlockCopy(BitConverter.GetBytes(d.turnSpeed), 0, pb, 0, 4);
                pb[4] = 0;
                pb[5] = 0xFF;
                var turn = new TAE.Event(0f, d.turnEnd, 224, 0, pb, tae.BigEndian);
                turn.Group = GetGroup(224);
                anim.Events.Add(turn);
                anim.Events = anim.Events.OrderBy(e => e.StartTime).ThenBy(e => e.Type).ToList();
            }
            tae.Animations = tae.Animations.OrderBy(a => a.ID).ToList();
            tae.Write(args[2]);
            Console.WriteLine($"s4b3move added={added} patched={patched} anims={tae.Animations.Count} -> {args[2]} bytes={new FileInfo(args[2]).Length}");
            return;
        }
        if (args[0] == "s4a")
        {
            // s4a <baseTae> <outTae> <plan.json>
            if (args.Length < 4)
            {
                Console.WriteLine("usage: TaeBuild s4a <baseTae> <outTae> <plan.json>");
                return;
            }
            var tae = TAE.Read(File.ReadAllBytes(args[1]));
            using var doc = JsonDocument.Parse(File.ReadAllText(args[3]));
            int animCount = 0, totalAdded = 0, turnAdded = 0, jtAdded = 0, blendAdded = 0;
            foreach (var a in doc.RootElement.GetProperty("attacks").EnumerateArray())
            {
                long id = a.GetProperty("id").GetInt64();
                var anim = tae.Animations.FirstOrDefault(x => x.ID == id) ?? throw new Exception("anim not found " + id);
                var remove = new HashSet<int>();
                if (a.TryGetProperty("remove_types", out var rt))
                {
                    foreach (var t in rt.EnumerateArray()) remove.Add(t.GetInt32());
                }
                if (remove.Count > 0)
                {
                    anim.Events.RemoveAll(e => remove.Contains(e.Type));
                    anim.EventGroups.RemoveAll(g => remove.Contains(g.GroupType) && !anim.Events.Any(e => e.Group == g));
                }
                TAE.EventGroup GetGroup(int gt)
                {
                    var g = anim.EventGroups.FirstOrDefault(x => x.GroupType == gt);
                    if (g == null) { g = new TAE.EventGroup(gt); anim.EventGroups.Add(g); }
                    return g;
                }
                void AddEvent(int type, float start, float end, byte[] pb)
                {
                    var ev = new TAE.Event(start, end, type, 0, pb, tae.BigEndian);
                    ev.Group = GetGroup(type);
                    anim.Events.Add(ev);
                    totalAdded++;
                }
                if (a.TryGetProperty("turn_speeds", out var ts))
                {
                    foreach (var x in ts.EnumerateArray())
                    {
                        float start = x.GetProperty("start").GetSingle();
                        float end = x.GetProperty("end").GetSingle();
                        float rate = x.GetProperty("rate").GetSingle();
                        byte[] pb = new byte[16];
                        Buffer.BlockCopy(BitConverter.GetBytes(rate), 0, pb, 0, 4);
                        pb[4] = 0;
                        pb[5] = 0xFF;
                        AddEvent(224, start, end, pb);
                        turnAdded++;
                    }
                }
                if (a.TryGetProperty("jump_tables", out var jts))
                {
                    foreach (var x in jts.EnumerateArray())
                    {
                        int jt = x.GetProperty("jt").GetInt32();
                        float start = x.GetProperty("start").GetSingle();
                        float end = x.GetProperty("end").GetSingle();
                        byte[] pb = new byte[16];
                        Buffer.BlockCopy(BitConverter.GetBytes(jt), 0, pb, 0, 4);
                        Buffer.BlockCopy(BitConverter.GetBytes(0f), 0, pb, 4, 4);
                        Buffer.BlockCopy(BitConverter.GetBytes(-1), 0, pb, 8, 4);
                        pb[12] = 6;
                        pb[13] = 0;
                        pb[14] = 0;
                        pb[15] = 0;
                        AddEvent(0, start, end, pb);
                        jtAdded++;
                    }
                }
                if (a.TryGetProperty("blends", out var bs))
                {
                    foreach (var x in bs.EnumerateArray())
                    {
                        float start = x.GetProperty("start").GetSingle();
                        float end = x.GetProperty("end").GetSingle();
                        AddEvent(16, start, end, Array.Empty<byte>());
                        blendAdded++;
                    }
                }
                anim.Events = anim.Events.OrderBy(e => e.StartTime).ThenBy(e => e.Type).ToList();
                animCount++;
            }
            tae.Write(args[2]);
            Console.WriteLine($"S4-A patched {animCount} anims: turn224={turnAdded} jumpTable0={jtAdded} blend16={blendAdded} totalEventsAdded={totalAdded}");
            Console.WriteLine($"wrote {args[2]} bytes={new FileInfo(args[2]).Length}");
            return;
        }
        if (args[0] == "s4a3")
        {
            // s4a3 <srcTae> <baseTae> <outTae> [animLo] [animHi]
            // Copy remaining source events for the P1 attack set into the S4-A candidate TAE:
            //   JumpTable(0): IDs 3/5/63/73/122
            //   Facing/Rotation: 703/705 -> group 700; 760 -> group 760
            //   AddSpEffect(66/67): only SpEffectID 5353/5352/5350 (NR same-ID rows exist)
            //   Source Wwise 129 -> NR 129 32-byte layout in group 128
            if (args.Length < 4)
            {
                Console.WriteLine("usage: TaeBuild s4a3 <srcTae> <baseTae> <outTae> [animLo] [animHi]");
                return;
            }
            var src = TAE.Read(File.ReadAllBytes(args[1]));
            var dst = TAE.Read(File.ReadAllBytes(args[2]));
            long lo = args.Length > 4 ? long.Parse(args[4]) : 3000;
            long hi = args.Length > 5 ? long.Parse(args[5]) : 3038;
            var jtKeep = new HashSet<int> { 3, 5, 63, 73, 122 };
            var spKeep = new HashSet<int> { 5353, 5352, 5350 };
            int jtAdded = 0, mvAdded = 0, spAdded = 0, sndAdded = 0;
            int animCount = 0;
            foreach (var da in dst.Animations.Where(a => a.ID >= lo && a.ID <= hi).OrderBy(a => a.ID))
            {
                var sa = src.Animations.FirstOrDefault(a => a.ID == da.ID);
                if (sa == null) { Console.WriteLine($"anim {da.ID}: missing in source, skip"); continue; }
                TAE.EventGroup GetGroup(int gt)
                {
                    var g = da.EventGroups.FirstOrDefault(x => x.GroupType == gt);
                    if (g == null) { g = new TAE.EventGroup(gt); da.EventGroups.Add(g); }
                    return g;
                }
                void AddRaw(TAE.Event ev, int outType, int groupType, byte[] pb)
                {
                    var ne = new TAE.Event(ev.StartTime, ev.EndTime, outType, ev.Unk04, pb, dst.BigEndian);
                    ne.Group = GetGroup(groupType);
                    da.Events.Add(ne);
                }
                bool addedAny = false;
                foreach (var ev in sa.Events.OrderBy(e => e.StartTime).ThenBy(e => e.Type))
                {
                    var pbSrc = ev.GetParameterBytes(false) ?? Array.Empty<byte>();
                    if (ev.Type == 0)
                    {
                        if (pbSrc.Length < 4) continue;
                        int flagType = BitConverter.ToInt32(pbSrc, 0);
                        if (!jtKeep.Contains(flagType)) continue;
                        byte[] pb = new byte[16];
                        Array.Copy(pbSrc, 0, pb, 0, Math.Min(16, pbSrc.Length));
                        bool exists = da.Events.Any(de => de.Type == 0 &&
                            Math.Abs(de.StartTime - ev.StartTime) < 0.0005f &&
                            Math.Abs(de.EndTime - ev.EndTime) < 0.0005f &&
                            (de.GetParameterBytes(dst.BigEndian)?.Length ?? 0) >= 4 &&
                            BitConverter.ToInt32(de.GetParameterBytes(dst.BigEndian), 0) == flagType);
                        if (exists) continue;
                        AddRaw(ev, 0, 0, pb);
                        jtAdded++; addedAny = true;
                        Console.WriteLine($"anim {da.ID}: JT{flagType} {ev.StartTime:F3}-{ev.EndTime:F3} bytes={Convert.ToHexString(pb)}");
                    }
                    else if (ev.Type == 703 || ev.Type == 705)
                    {
                        byte[] pb = new byte[16];
                        Array.Copy(pbSrc, 0, pb, 0, Math.Min(16, pbSrc.Length));
                        bool exists = da.Events.Any(de => de.Type == ev.Type &&
                            Math.Abs(de.StartTime - ev.StartTime) < 0.0005f &&
                            Math.Abs(de.EndTime - ev.EndTime) < 0.0005f &&
                            (de.GetParameterBytes(dst.BigEndian) ?? Array.Empty<byte>()).SequenceEqual(pb));
                        if (exists) continue;
                        AddRaw(ev, ev.Type, 700, pb);
                        mvAdded++; addedAny = true;
                        Console.WriteLine($"anim {da.ID}: E{ev.Type} {ev.StartTime:F3}-{ev.EndTime:F3} bytes={Convert.ToHexString(pb)}");
                    }
                    else if (ev.Type == 760)
                    {
                        byte[] pb = new byte[32];
                        Array.Copy(pbSrc, 0, pb, 0, Math.Min(32, pbSrc.Length));
                        bool exists = da.Events.Any(de => de.Type == 760 &&
                            Math.Abs(de.StartTime - ev.StartTime) < 0.0005f &&
                            Math.Abs(de.EndTime - ev.EndTime) < 0.0005f &&
                            (de.GetParameterBytes(dst.BigEndian) ?? Array.Empty<byte>()).SequenceEqual(pb));
                        if (exists) continue;
                        AddRaw(ev, 760, 760, pb);
                        mvAdded++; addedAny = true;
                        Console.WriteLine($"anim {da.ID}: E760 {ev.StartTime:F3}-{ev.EndTime:F3} bytes={Convert.ToHexString(pb)}");
                    }
                    else if (ev.Type == 66 || ev.Type == 67)
                    {
                        if (pbSrc.Length < 4) continue;
                        int spId = BitConverter.ToInt32(pbSrc, 0);
                        if (!spKeep.Contains(spId)) continue;
                        byte[] pb = new byte[16];
                        Array.Copy(pbSrc, 0, pb, 0, Math.Min(16, pbSrc.Length));
                        bool exists = da.Events.Any(de => de.Type == ev.Type &&
                            Math.Abs(de.StartTime - ev.StartTime) < 0.0005f &&
                            Math.Abs(de.EndTime - ev.EndTime) < 0.0005f &&
                            (de.GetParameterBytes(dst.BigEndian)?.Length ?? 0) >= 4 &&
                            BitConverter.ToInt32(de.GetParameterBytes(dst.BigEndian), 0) == spId);
                        if (exists) continue;
                        AddRaw(ev, ev.Type, ev.Type, pb);
                        spAdded++; addedAny = true;
                        Console.WriteLine($"anim {da.ID}: AddSpEffect({ev.Type}) {spId} {ev.StartTime:F3}-{ev.EndTime:F3} bytes={Convert.ToHexString(pb)}");
                    }
                    else if (ev.Type == 129)
                    {
                        if (pbSrc.Length < 8) continue;
                        int srcSoundType = BitConverter.ToInt32(pbSrc, 0);
                        int soundId = BitConverter.ToInt32(pbSrc, 4);
                        int srcDummy = pbSrc.Length >= 12 ? BitConverter.ToInt32(pbSrc, 8) : 0;
                        int dummy = srcDummy;
                        byte[] pb = new byte[32];
                        BitConverter.GetBytes(1).CopyTo(pb, 0);                  // SoundType (NR play_c<SoundID>)
                        BitConverter.GetBytes(soundId).CopyTo(pb, 4);            // SoundID
                        BitConverter.GetBytes(dummy).CopyTo(pb, 8);              // DummyPolyID
                        BitConverter.GetBytes(-1).CopyTo(pb, 12);                // SlotID
                        BitConverter.GetBytes((short)0).CopyTo(pb, 16);          // StateInfo
                        pb[18] = 0;                                              // PlaybackBehaviorType
                        pb[19] = 1;                                              // UseChrSoundEmitter
                        BitConverter.GetBytes(1).CopyTo(pb, 20);                 // OverrideSoundType
                        BitConverter.GetBytes(0).CopyTo(pb, 24);                 // OverrideSoundID
                        pb[28] = unchecked((byte)(sbyte)-1);                     // SoundIDOffsetType = -1
                        bool exists = da.Events.Any(de => de.Type == 129 &&
                            Math.Abs(de.StartTime - ev.StartTime) < 0.0005f &&
                            Math.Abs(de.EndTime - ev.EndTime) < 0.0005f &&
                            (de.GetParameterBytes(dst.BigEndian)?.Length ?? 0) >= 12 &&
                            BitConverter.ToInt32(de.GetParameterBytes(dst.BigEndian), 4) == soundId &&
                            BitConverter.ToInt32(de.GetParameterBytes(dst.BigEndian), 8) == dummy);
                        if (exists) continue;
                        AddRaw(ev, 129, 128, pb);
                        sndAdded++; addedAny = true;
                        Console.WriteLine($"anim {da.ID}: sound129 srcType={srcSoundType} id={soundId} dummy={dummy} {ev.StartTime:F3}-{ev.EndTime:F3}");
                    }
                }
                if (addedAny)
                {
                    da.Events = da.Events.OrderBy(e => e.StartTime).ThenBy(e => e.Type).ToList();
                    animCount++;
                }
            }
            dst.Write(args[3]);
            Console.WriteLine($"S4-A3 patched {animCount} anims: jumpTable={jtAdded} movement={mvAdded} spEffect={spAdded} sound129={sndAdded} total={jtAdded + mvAdded + spAdded + sndAdded}");
            Console.WriteLine($"wrote {args[3]} bytes={new FileInfo(args[3]).Length}");
            return;
        }
        if (args[0] == "s4b2events")
        {
            // s4b2events <srcTae> <baseTae> <outTae> <idCsv> [spIdsCsv]
            // S4-B.2: copy source JumpTables(3/5/63/73/122), movement(703/705/760),
            // and AddSpEffect(66/67) for the given anim IDs, skipping bullets/FFX/sounds.
            if (args.Length < 5)
            {
                Console.WriteLine("usage: TaeBuild s4b2events <srcTae> <baseTae> <outTae> <idCsv> [spIdsCsv]");
                return;
            }
            var src = TAE.Read(File.ReadAllBytes(args[1]));
            var dst = TAE.Read(File.ReadAllBytes(args[2]));
            var ids = args[4].Split(',', StringSplitOptions.RemoveEmptyEntries).Select(long.Parse).ToList();
            var jtKeep = new HashSet<int> { 3, 5, 63, 73, 122 };
            var spKeep = new HashSet<int> { 5353, 5352, 5350, 5034, 5028, 5029, 5036, 3540010, 3540020, 3540041, 205032, 400200 };
            if (args.Length > 5)
            {
                spKeep = args[5].Split(',', StringSplitOptions.RemoveEmptyEntries).Select(int.Parse).ToHashSet();
            }
            int jtAdded = 0, mvAdded = 0, spAdded = 0;
            foreach (var aid in ids.OrderBy(x => x))
            {
                var da = dst.Animations.FirstOrDefault(a => a.ID == aid);
                if (da == null) { Console.WriteLine($"dst anim {aid} missing"); continue; }
                var sa = src.Animations.FirstOrDefault(a => a.ID == aid);
                if (sa == null) { Console.WriteLine($"src anim {aid} missing"); continue; }
                TAE.EventGroup GetGroup(int gt)
                {
                    var g = da.EventGroups.FirstOrDefault(x => x.GroupType == gt);
                    if (g == null) { g = new TAE.EventGroup(gt); da.EventGroups.Add(g); }
                    return g;
                }
                void AddRaw(TAE.Event ev, int outType, int groupType, byte[] pb)
                {
                    var ne = new TAE.Event(ev.StartTime, ev.EndTime, outType, ev.Unk04, pb, dst.BigEndian);
                    ne.Group = GetGroup(groupType);
                    da.Events.Add(ne);
                }
                bool addedAny = false;
                foreach (var ev in sa.Events.OrderBy(e => e.StartTime).ThenBy(e => e.Type))
                {
                    var pbSrc = ev.GetParameterBytes(false) ?? Array.Empty<byte>();
                    if (ev.Type == 0)
                    {
                        if (pbSrc.Length < 4) continue;
                        int flagType = BitConverter.ToInt32(pbSrc, 0);
                        if (!jtKeep.Contains(flagType)) continue;
                        byte[] pb = new byte[16];
                        Array.Copy(pbSrc, 0, pb, 0, Math.Min(16, pbSrc.Length));
                        bool exists = da.Events.Any(de => de.Type == 0 &&
                            Math.Abs(de.StartTime - ev.StartTime) < 0.0005f &&
                            Math.Abs(de.EndTime - ev.EndTime) < 0.0005f &&
                            (de.GetParameterBytes(dst.BigEndian)?.Length ?? 0) >= 4 &&
                            BitConverter.ToInt32(de.GetParameterBytes(dst.BigEndian), 0) == flagType);
                        if (exists) continue;
                        AddRaw(ev, 0, 0, pb); jtAdded++; addedAny = true;
                    }
                    else if (ev.Type == 703 || ev.Type == 705)
                    {
                        byte[] pb = new byte[16];
                        Array.Copy(pbSrc, 0, pb, 0, Math.Min(16, pbSrc.Length));
                        bool exists = da.Events.Any(de => de.Type == ev.Type &&
                            Math.Abs(de.StartTime - ev.StartTime) < 0.0005f &&
                            Math.Abs(de.EndTime - ev.EndTime) < 0.0005f &&
                            (de.GetParameterBytes(dst.BigEndian) ?? Array.Empty<byte>()).SequenceEqual(pb));
                        if (exists) continue;
                        AddRaw(ev, ev.Type, 700, pb); mvAdded++; addedAny = true;
                    }
                    else if (ev.Type == 760)
                    {
                        byte[] pb = new byte[32];
                        Array.Copy(pbSrc, 0, pb, 0, Math.Min(32, pbSrc.Length));
                        bool exists = da.Events.Any(de => de.Type == 760 &&
                            Math.Abs(de.StartTime - ev.StartTime) < 0.0005f &&
                            Math.Abs(de.EndTime - ev.EndTime) < 0.0005f &&
                            (de.GetParameterBytes(dst.BigEndian) ?? Array.Empty<byte>()).SequenceEqual(pb));
                        if (exists) continue;
                        AddRaw(ev, 760, 760, pb); mvAdded++; addedAny = true;
                    }
                    else if (ev.Type == 66 || ev.Type == 67)
                    {
                        if (pbSrc.Length < 4) continue;
                        int spId = BitConverter.ToInt32(pbSrc, 0);
                        if (!spKeep.Contains(spId)) continue;
                        byte[] pb = new byte[16];
                        Array.Copy(pbSrc, 0, pb, 0, Math.Min(16, pbSrc.Length));
                        bool exists = da.Events.Any(de => de.Type == ev.Type &&
                            Math.Abs(de.StartTime - ev.StartTime) < 0.0005f &&
                            Math.Abs(de.EndTime - ev.EndTime) < 0.0005f &&
                            (de.GetParameterBytes(dst.BigEndian)?.Length ?? 0) >= 4 &&
                            BitConverter.ToInt32(de.GetParameterBytes(dst.BigEndian), 0) == spId);
                        if (exists) continue;
                        AddRaw(ev, ev.Type, ev.Type, pb); spAdded++; addedAny = true;
                    }
                }
                if (addedAny) da.Events = da.Events.OrderBy(e => e.StartTime).ThenBy(e => e.Type).ToList();
            }
            dst.Write(args[3]);
            Console.WriteLine($"S4-B2 events patched: ids={ids.Count} jt={jtAdded} movement={mvAdded} spEffect={spAdded}");
            Console.WriteLine($"wrote {args[3]} bytes={new FileInfo(args[3]).Length}");
            return;
        }
        if (args[0] == "s4b310f")
        {
            // s4b310f <srcTae> <baseTae> <outTae>
            // S4-B3.10f Stage B-1: replace 3101 events with source type0 (guard flag
            // + JT windows) and type67 marker 639100 0-0.4 (maps source 200220).
            if (args.Length < 4)
            {
                Console.WriteLine("usage: TaeBuild s4b310f <srcTae> <baseTae> <outTae>");
                return;
            }
            var src = TAE.Read(File.ReadAllBytes(args[1]));
            var dst = TAE.Read(File.ReadAllBytes(args[2]));
            long aid = 3101;
            var sa = src.Animations.FirstOrDefault(a => a.ID == aid);
            var da = dst.Animations.FirstOrDefault(a => a.ID == aid);
            if (sa == null || da == null) throw new Exception("missing anim 3101");
            int rm = da.Events.RemoveAll(e => e.Type == 0 || e.Type == 67);
            TAE.EventGroup GetGroup(int gt)
            {
                var g = da.EventGroups.FirstOrDefault(x => x.GroupType == gt);
                if (g == null) { g = new TAE.EventGroup(gt); da.EventGroups.Add(g); }
                return g;
            }
            int n0 = 0, n67 = 0;
            foreach (var ev in sa.Events.Where(e => e.Type == 0 || e.Type == 67).OrderBy(e => e.StartTime).ThenBy(e => e.Type))
            {
                var pbSrc = ev.GetParameterBytes(false) ?? Array.Empty<byte>();
                if (ev.Type == 0)
                {
                    if (pbSrc.Length < 4) continue;
                    byte[] pb = new byte[16];
                    Array.Copy(pbSrc, 0, pb, 0, Math.Min(16, pbSrc.Length));
                    var ne = new TAE.Event(ev.StartTime, ev.EndTime, 0, ev.Unk04, pb, dst.BigEndian);
                    ne.Group = GetGroup(0);
                    da.Events.Add(ne); n0++;
                }
                else
                {
                    if (pbSrc.Length < 4) continue;
                    int spId = BitConverter.ToInt32(pbSrc, 0);
                    int outId = spId == 200220 ? 639100 : spId;
                    if (outId != 639100) continue;
                    byte[] pb = new byte[16];
                    Array.Copy(pbSrc, 0, pb, 0, Math.Min(16, pbSrc.Length));
                    BitConverter.GetBytes(outId).CopyTo(pb, 0);
                    var ne = new TAE.Event(ev.StartTime, ev.EndTime, 67, ev.Unk04, pb, dst.BigEndian);
                    ne.Group = GetGroup(67);
                    da.Events.Add(ne); n67++;
                }
            }
            da.Events = da.Events.OrderBy(e => e.StartTime).ThenBy(e => e.Type).ToList();
            // Stage B-1: remove dev passive guard flags from Idle20/Walk/Run states.
            int passiveRemoved = 0;
            foreach (long pid in new long[] { 20, 2000, 2001, 2002, 2003, 2100 })
            {
                var pa = dst.Animations.FirstOrDefault(a => a.ID == pid);
                if (pa == null) continue;
                int n = pa.Events.RemoveAll(e =>
                {
                    if (e.Type != 0) return false;
                    var pb = e.GetParameterBytes(dst.BigEndian);
                    return pb != null && pb.Length >= 12 &&
                           BitConverter.ToInt32(pb, 0) == 3 &&
                           BitConverter.ToInt32(pb, 8) == 900;
                });
                passiveRemoved += n;
            }
            dst.Write(args[3]);
            Console.WriteLine($"s4b310f anim {aid}: removed={rm} added(flag={n0}, sp={n67} map 200220->639100) passiveGuardRemoved={passiveRemoved}");
            Console.WriteLine($"wrote {args[3]} bytes={new FileInfo(args[3]).Length}");
            return;
        }
        if (args[0] == "s4b310a")
        {
            // s4b310a <srcTae> <baseTae> <outTae>
            // S4-B3.10 Stage A: replace guard anim source events (type 0 ChrActionFlag
            // and type 67 AddSpEffect) for 8500/3100 from Sekiro c5400 TAE.
            // 8500: guard flag 0-0.4, AddSpEffect 200216 0-2.3 / 200250 0-0.033,
            //       JT73/122/23/86/79/78 (source starts).
            // 3100: guard flag 0-0.4 + source JT windows.
            if (args.Length < 4)
            {
                Console.WriteLine("usage: TaeBuild s4b310a <srcTae> <baseTae> <outTae>");
                return;
            }
            var src = TAE.Read(File.ReadAllBytes(args[1]));
            var dst = TAE.Read(File.ReadAllBytes(args[2]));
            int removed = 0, added = 0;
            void PatchAnim(long aid)
            {
                var sa = src.Animations.FirstOrDefault(a => a.ID == aid);
                var da = dst.Animations.FirstOrDefault(a => a.ID == aid);
                if (sa == null || da == null) { Console.WriteLine($"missing anim {aid} (src={(sa != null)} dst={(da != null)})"); return; }
                // Remove target events we are about to replace (type 0 and 67 only).
                int rm = da.Events.RemoveAll(e => e.Type == 0 || e.Type == 67);
                removed += rm;
                TAE.EventGroup GetGroup(int gt)
                {
                    var g = da.EventGroups.FirstOrDefault(x => x.GroupType == gt);
                    if (g == null) { g = new TAE.EventGroup(gt); da.EventGroups.Add(g); }
                    return g;
                }
                int n0 = 0, n67 = 0;
                foreach (var ev in sa.Events.Where(e => e.Type == 0 || e.Type == 67).OrderBy(e => e.StartTime).ThenBy(e => e.Type))
                {
                    var pbSrc = ev.GetParameterBytes(false) ?? Array.Empty<byte>();
                    if (ev.Type == 0)
                    {
                        if (pbSrc.Length < 4) continue;
                        byte[] pb = new byte[16];
                        Array.Copy(pbSrc, 0, pb, 0, Math.Min(16, pbSrc.Length));
                        var ne = new TAE.Event(ev.StartTime, ev.EndTime, 0, ev.Unk04, pb, dst.BigEndian);
                        ne.Group = GetGroup(0);
                        da.Events.Add(ne); n0++; added++;
                    }
                    else
                    {
                        if (pbSrc.Length < 4) continue;
                        int spId = BitConverter.ToInt32(pbSrc, 0);
                        // Only known defensive signal SpEffects; skip unrelated source rows.
                        if (spId != 200210 && spId != 200215 && spId != 200216 && spId != 200250) continue;
                        byte[] pb = new byte[16];
                        Array.Copy(pbSrc, 0, pb, 0, Math.Min(16, pbSrc.Length));
                        var ne = new TAE.Event(ev.StartTime, ev.EndTime, 67, ev.Unk04, pb, dst.BigEndian);
                        ne.Group = GetGroup(67);
                        da.Events.Add(ne); n67++; added++;
                    }
                }
                da.Events = da.Events.OrderBy(e => e.StartTime).ThenBy(e => e.Type).ToList();
                Console.WriteLine($"anim {aid}: removed={rm} added(flag={n0}, sp={n67})");
            }
            PatchAnim(8500);
            PatchAnim(3100);
            dst.Write(args[3]);
            Console.WriteLine($"s4b310a patched: removed={removed} added={added}");
            Console.WriteLine($"wrote {args[3]} bytes={new FileInfo(args[3]).Length}");
            return;
        }
        if (args[0] == "s4b1guard")
        {
            // s4b1guard <baseTae> <outTae> [noimmunity]
            // DEV-only guard test preparation: add Set Guard Type(3,argB=900,argC=6)
            // and optionally SpEffect 639000 (damage immunity) to existing/new guard clips.
            if (args.Length < 3) { Console.WriteLine("usage: TaeBuild s4b1guard <baseTae> <outTae> [noimmunity]"); return; }
            bool addImmunity = !(args.Length >= 4 && args[3] == "noimmunity");
            var tae = TAE.Read(File.ReadAllBytes(args[1]));
            int flagAdded = 0, spAdded = 0;
            var guardSpecs = new (long id, float dur, bool immunity)[] {
                (30, 5.0f, true), (1100, 0.7f, true), (1101, 0.6f, false),
                (8200, 1.6f, false), (8201, 1.6f, false), (8210, 1.6f, false),
                (8220, 1.8f, false), (8221, 1.8f, false),
                (5020, 0.9f, false), (5021, 0.9f, false), (5022, 1.05f, false),
                (5023, 1.05f, false), (5024, 0.9f, false), (5025, 0.9f, false),
                (2030, 2.3f, false), (2031, 2.3f, false), (2032, 2.3f, false),
                (2033, 2.3f, false), (2130, 0.6f, false),
                (8400, 2.0f, true), (8401, 2.0f, true),
                (8500, 1.6667f, true), (8501, 1.6667f, true),
                (8510, 1.8333f, true), (8511, 1.8333f, true),
                (8550, 3.1667f, true), (8551, 3.1667f, true),
            };
            TAE.EventGroup GetGroup(TAE.Animation a, int gt)
            {
                var g = a.EventGroups.FirstOrDefault(x => x.GroupType == gt);
                if (g == null) { g = new TAE.EventGroup(gt); a.EventGroups.Add(g); }
                return g;
            }
            foreach (var (id, dur, immunity) in guardSpecs)
            {
                var anim = tae.Animations.FirstOrDefault(a => a.ID == id);
                if (anim == null) { Console.WriteLine($"skip missing anim {id}"); continue; }
                var g0 = GetGroup(anim, 0);
                bool hasFlag = anim.Events.Any(e => e.Type == 0 &&
                    (e.GetParameterBytes(tae.BigEndian)?.Length ?? 0) >= 16 &&
                    BitConverter.ToInt32(e.GetParameterBytes(tae.BigEndian), 0) == 3 &&
                    BitConverter.ToInt32(e.GetParameterBytes(tae.BigEndian), 8) == 900);
                if (!hasFlag)
                {
                    byte[] pb = new byte[16];
                    BitConverter.GetBytes(3).CopyTo(pb, 0);
                    BitConverter.GetBytes(0f).CopyTo(pb, 4);
                    BitConverter.GetBytes(900).CopyTo(pb, 8);
                    pb[12] = 6; pb[13] = 0;
                    BitConverter.GetBytes((short)0).CopyTo(pb, 14);
                    var ev = new TAE.Event(0f, dur, 0, 0, pb, tae.BigEndian);
                    ev.Group = g0;
                    anim.Events.Add(ev);
                    flagAdded++;
                    Console.WriteLine($"anim {id}: +GuardFlag 0-{dur:F2} argB=900 argC=6");
                }
                if (immunity && addImmunity)
                {
                    var g67 = GetGroup(anim, 67);
                    var spans = id == 30
                        ? new (float s, float e)[] { (0f, 5f), (2f, 5f), (4f, 5f) }
                        : new (float s, float e)[] { (0f, dur) };
                    foreach (var (st, en) in spans)
                    {
                        bool hasSp = anim.Events.Any(e => e.Type == 67 &&
                            Math.Abs(e.StartTime - st) < 0.0005f &&
                            Math.Abs(e.EndTime - en) < 0.0005f &&
                            (e.GetParameterBytes(tae.BigEndian)?.Length ?? 0) >= 4 &&
                            BitConverter.ToInt32(e.GetParameterBytes(tae.BigEndian), 0) == 639000);
                        if (hasSp) continue;
                        byte[] pb = new byte[16];
                        BitConverter.GetBytes(639000).CopyTo(pb, 0);
                        var ev = new TAE.Event(st, en, 67, 0, pb, tae.BigEndian);
                        ev.Group = g67;
                        anim.Events.Add(ev);
                        spAdded++;
                    }
                    Console.WriteLine($"anim {id}: +SpEffect639000 spans={spans.Length}");
                }
                anim.Events = anim.Events.OrderBy(e => e.StartTime).ThenBy(e => e.Type).ToList();
            }
            tae.Write(args[2]);
            Console.WriteLine($"S4-B1 guard test TAE patched: flagAdded={flagAdded} spAdded={spAdded} immunity={(addImmunity ? "on" : "off")}");
            Console.WriteLine($"wrote {args[2]} bytes={new FileInfo(args[2]).Length}");
            return;
        }
        if (args[0] == "s4b311a")
        {
            // s4b311a <baseTae> <srcTae> <outTae>
            // S4-B3.11a Step 2: migrate c5400 defense AddSpEffect(67) signals to
            // Isshin-owned 6392xx empty SpEffect token IDs and add GuardStance/
            // GuardAttack/5025/5027 tokens to c6390 animations.
            if (args.Length < 4)
            {
                Console.WriteLine("usage: TaeBuild s4b311a <baseTae> <srcTae> <outTae>");
                return;
            }
            var baseTae = TAE.Read(File.ReadAllBytes(args[1]));
            var srcTae = TAE.Read(File.ReadAllBytes(args[2]));
            var spMap = new Dictionary<int, int>
            {
                { 200216, 639200 },
                { 200215, 639201 },
                { 200210, 639202 },
                { 200211, 639203 },
                { 200226, 639204 },
                { 200229, 639205 },
                { 200231, 639206 },
                { 400210, 639207 },
                { 200220, 639208 },
                { 5025, 639209 },
                { 5027, 639210 },
                { 200250, 639211 },
                { 5026, 639212 },
            };
            var sourceSignalIds = new HashSet<int>(spMap.Keys);
            var modified = new HashSet<long>();
            int removed = 0, added = 0;

            TAE.EventGroup GetGroup(TAE.Animation anim, int gt)
            {
                var g = anim.EventGroups.FirstOrDefault(x => x.GroupType == gt);
                if (g == null) { g = new TAE.EventGroup(gt); anim.EventGroups.Add(g); }
                return g;
            }
            int RemoveSp(TAE.Animation anim, HashSet<int> ids)
            {
                int n = anim.Events.RemoveAll(e =>
                {
                    if (e.Type != 67) return false;
                    var pb = e.GetParameterBytes(baseTae.BigEndian);
                    if (pb == null || pb.Length < 4) return false;
                    int sp = BitConverter.ToInt32(pb, 0);
                    return ids.Contains(sp);
                });
                removed += n;
                if (n > 0) modified.Add(anim.ID);
                return n;
            }
            void AddSp(TAE.Animation anim, float start, float end, int spId)
            {
                byte[] pb = new byte[16];
                BitConverter.GetBytes(spId).CopyTo(pb, 0);
                var ev = new TAE.Event(start, end, 67, 0, pb, baseTae.BigEndian);
                ev.Group = GetGroup(anim, 67);
                anim.Events.Add(ev);
                modified.Add(anim.ID);
                added++;
                Console.WriteLine($"  anim {anim.ID}: +AddSpEffect({spId}) {start:F4}-{end:F4}");
            }

            // 1) Direct source animation signal migration (8500/8501/8400/8401/
            //    8510/3101/3102/3103). Existing source or custom token events on
            //    these animations are replaced; unrelated 66/67 events stay.
            var direct = new (long dstId, long srcId)[]
            {
                (8500, 8500), (8501, 8501), (8400, 8400), (8401, 8401),
                (8510, 8510), (3101, 3101), (3102, 3102), (3103, 3103),
            };
            foreach (var (dstId, srcId) in direct)
            {
                var da = baseTae.Animations.FirstOrDefault(a => a.ID == dstId);
                var sa = srcTae.Animations.FirstOrDefault(a => a.ID == srcId);
                if (da == null) { Console.WriteLine($"  WARN missing base anim {dstId}"); continue; }
                if (sa == null) { Console.WriteLine($"  WARN missing source anim {srcId}"); continue; }
                var adds = new List<(int sp, float start, float end)>();
                foreach (var ev in sa.Events.Where(e => e.Type == 67).OrderBy(e => e.StartTime))
                {
                    var pb = ev.GetParameterBytes(srcTae.BigEndian);
                    if (pb == null || pb.Length < 4) continue;
                    int sp = BitConverter.ToInt32(pb, 0);
                    if (spMap.TryGetValue(sp, out int custom))
                        adds.Add((custom, ev.StartTime, ev.EndTime));
                }
                RemoveSp(da, sourceSignalIds);
                if (adds.Count > 0)
                {
                    var customIds = new HashSet<int>();
                    foreach (var a in adds) customIds.Add(a.sp);
                    RemoveSp(da, customIds);
                    foreach (var a in adds) AddSp(da, a.start, a.end, a.sp);
                }
                else
                {
                    Console.WriteLine($"  anim {dstId}: no mapped source AddSpEffect events (src={srcId})");
                }
            }

            // 2) Guard stance/start/end/walk/turn -> 639207 (source 400210).
            //    Durations follow the source clips mapped onto our NR guard anims.
            var guardStance = new (long id, float dur)[]
            {
                (30, 5.4f), (1100, 0.76666665f), (1101, 0.5f),
                (2030, 2.5f), (2031, 2.5f), (2032, 2.5f), (2033, 2.5f),
                (5020, 0.96666664f), (5021, 0.96666664f),
                (5022, 1.2f), (5023, 1.2f),
                (5024, 0.96666664f), (5025, 0.96666664f),
            };
            foreach (var (id, dur) in guardStance)
            {
                var anim = baseTae.Animations.FirstOrDefault(a => a.ID == id);
                if (anim == null) { Console.WriteLine($"  WARN missing guard stance anim {id}"); continue; }
                RemoveSp(anim, new HashSet<int> { 400210, 639207 });
                AddSp(anim, 0f, dur, 639207);
            }

            // 3) Attack 5027 branch windows -> 639210 (source a100 3016/3017/3021).
            var attackTokens = new (long id, float start, float end)[]
            {
                (3016, 1.4f, 1.4333333f), (3017, 1.4f, 1.4333333f), (3021, 3.3666666f, 3.4f),
            };
            foreach (var (id, start, end) in attackTokens)
            {
                var anim = baseTae.Animations.FirstOrDefault(a => a.ID == id);
                if (anim == null) { Console.WriteLine($"  WARN missing attack token anim {id}"); continue; }
                RemoveSp(anim, new HashSet<int> { 5027, 639210 });
                AddSp(anim, start, end, 639210);
            }

            // 4) Legacy passive guard fallback anim 8210: migrate pair 200216/200250
            //    to 639200/639211 keeping its existing windows.
            var legacy = baseTae.Animations.FirstOrDefault(a => a.ID == 8210);
            if (legacy != null)
            {
                var legacyAdds = new List<(int sp, float start, float end)>();
                foreach (var ev in legacy.Events.Where(e => e.Type == 67))
                {
                    var pb = ev.GetParameterBytes(baseTae.BigEndian);
                    if (pb == null || pb.Length < 4) continue;
                    int sp = BitConverter.ToInt32(pb, 0);
                    if (sp == 200216 || sp == 639200) legacyAdds.Add((639200, ev.StartTime, ev.EndTime));
                    else if (sp == 200250 || sp == 639211) legacyAdds.Add((639211, ev.StartTime, ev.EndTime));
                }
                RemoveSp(legacy, new HashSet<int> { 200216, 200250, 639200, 639211 });
                foreach (var a in legacyAdds) AddSp(legacy, a.start, a.end, a.sp);
            }

            foreach (var id in modified)
            {
                var anim = baseTae.Animations.First(x => x.ID == id);
                anim.Events = anim.Events.OrderBy(e => e.StartTime).ThenBy(e => e.Type).ToList();
            }

            // Final guard: report any remaining source defense signal IDs in AddSpEffect(67).
            int remaining = 0;
            foreach (var anim in baseTae.Animations)
            {
                foreach (var ev in anim.Events.Where(e => e.Type == 67))
                {
                    var pb = ev.GetParameterBytes(baseTae.BigEndian);
                    if (pb == null || pb.Length < 4) continue;
                    int sp = BitConverter.ToInt32(pb, 0);
                    if (sourceSignalIds.Contains(sp))
                    {
                        Console.WriteLine($"  REMAINING source signal {sp} on anim {anim.ID}");
                        remaining++;
                    }
                }
            }

            baseTae.Write(args[3]);
            Console.WriteLine($"s4b311a: removed={removed} added={added} modifiedAnims={modified.Count} remainingSourceSignals={remaining}");
            Console.WriteLine($"wrote {args[3]} bytes={new FileInfo(args[3]).Length}");
            return;
        }
        if (args[0] == "s4b312a")
        {
            // s4b312a <baseTae> <outTae>
            // S4-B3.12a: migrate remaining P1 AI/attack AddSpEffect tokens
            // 5028-5039 / 3540010 / 3540020 / 3540040 / 3540041 to Isshin-owned
            // 639300-639315, preserving exact start/end/group and event count.
            if (args.Length < 3)
            {
                Console.WriteLine("usage: TaeBuild s4b312a <baseTae> <outTae>");
                return;
            }
            var tae = TAE.Read(File.ReadAllBytes(args[1]));
            var spMap = new Dictionary<int, int>
            {
                { 5028, 639300 }, { 5029, 639301 }, { 5030, 639302 }, { 5031, 639303 },
                { 5032, 639304 }, { 5033, 639305 }, { 5034, 639306 }, { 5035, 639307 },
                { 5036, 639308 }, { 5037, 639309 }, { 5038, 639310 }, { 5039, 639311 },
                { 3540010, 639312 }, { 3540020, 639313 }, { 3540040, 639314 }, { 3540041, 639315 },
            };
            TAE.EventGroup GetGroup(TAE.Animation anim, int gt)
            {
                var g = anim.EventGroups.FirstOrDefault(x => x.GroupType == gt);
                if (g == null) { g = new TAE.EventGroup(gt); anim.EventGroups.Add(g); }
                return g;
            }
            int changed = 0;
            var perMap = new Dictionary<int, int>();
            foreach (var anim in tae.Animations)
            {
                var adds = new List<(float s, float e, int sp, TAE.EventGroup g)>();
                anim.Events.RemoveAll(ev =>
                {
                    if (ev.Type != 67) return false;
                    var pb = ev.GetParameterBytes(tae.BigEndian);
                    if (pb == null || pb.Length < 4) return false;
                    int sp = BitConverter.ToInt32(pb, 0);
                    if (!spMap.TryGetValue(sp, out int custom)) return false;
                    adds.Add((ev.StartTime, ev.EndTime, custom, ev.Group));
                    perMap[sp] = perMap.TryGetValue(sp, out int n) ? n + 1 : 1;
                    return true;
                });
                foreach (var a in adds)
                {
                    byte[] npb = new byte[16];
                    BitConverter.GetBytes(a.sp).CopyTo(npb, 0);
                    var ne = new TAE.Event(a.s, a.e, 67, 0, npb, tae.BigEndian);
                    ne.Group = a.g ?? GetGroup(anim, 67);
                    anim.Events.Add(ne);
                    changed++;
                    Console.WriteLine($"  anim {anim.ID}: {a.sp} {a.s:F4}-{a.e:F4}");
                }
                if (adds.Count > 0)
                    anim.Events = anim.Events.OrderBy(e => e.StartTime).ThenBy(e => e.Type).ToList();
            }
            int remaining = 0;
            foreach (var anim in tae.Animations)
                foreach (var ev in anim.Events.Where(e => e.Type == 67))
                {
                    var pb = ev.GetParameterBytes(tae.BigEndian);
                    if (pb == null || pb.Length < 4) continue;
                    int sp = BitConverter.ToInt32(pb, 0);
                    if (spMap.ContainsKey(sp)) { Console.WriteLine($"  REMAINING {sp} on anim {anim.ID}"); remaining++; }
                }
            tae.Write(args[2]);
            Console.WriteLine($"s4b312a: changed={changed} remaining={remaining} map=" + string.Join(",", perMap.OrderBy(k => k.Key).Select(k => $"{k.Key}->{spMap[k.Key]}x{k.Value}")));
            Console.WriteLine($"wrote {args[2]} bytes={new FileInfo(args[2]).Length}");
            return;
        }
        if (args[0] == "s4b316a")
        {
            // s4b316a <srcTae> <baseTae> <outTae>
            // S4-B3.16a: copy source P1 59-anim FFX events (96/112/118).
            // Source-only FFXIDs remap to 900xxx (900000000 + srcId); existing
            // NR IDs (0/1/431/401001) keep; 654061 missing in source bundles -> skip.
            if (args.Length < 4)
            {
                Console.WriteLine("usage: TaeBuild s4b316a <srcTae> <baseTae> <outTae>");
                return;
            }
            var src = TAE.Read(File.ReadAllBytes(args[1]));
            var dst = TAE.Read(File.ReadAllBytes(args[2]));
            var ids = new List<long>();
            for (long id = 3000; id <= 3038; id++) ids.Add(id);
            ids.AddRange(new long[] { 3041, 3044, 3045, 3046, 3048, 3049, 3050, 3060,
                3070, 3071, 3072, 3075, 3076, 3077, 3083, 3104, 5200, 5201, 5202, 5203 });
            int MapFfx(int id)
            {
                if (id == 0 || id == 1 || id == 431 || id == 401001) return id;
                if (id == 654061) return -1; // missing in all source sfxbnds
                return 900000000 + id;
            }
            int PayloadLen(int type)
            {
                switch (type)
                {
                    case 96: return 24;
                    case 112: return 24;
                    case 118: return 16;
                    default: return -1;
                }
            }
            TAE.EventGroup GetGroup(TAE.Animation anim, int gt)
            {
                var g = anim.EventGroups.FirstOrDefault(x => x.GroupType == gt);
                if (g == null) { g = new TAE.EventGroup(gt); anim.EventGroups.Add(g); }
                return g;
            }
            int added = 0, skippedMissing = 0;
            var perType = new Dictionary<int, int>();
            int animChanged = 0;
            foreach (long aid in ids)
            {
                var sa = src.Animations.FirstOrDefault(a => a.ID == aid);
                var da = dst.Animations.FirstOrDefault(a => a.ID == aid);
                if (sa == null || da == null) continue;
                bool changed = false;
                foreach (var ev in sa.Events.Where(e => e.Type == 96 || e.Type == 112 || e.Type == 118).OrderBy(e => e.StartTime).ThenBy(e => e.Type))
                {
                    int len = PayloadLen(ev.Type);
                    var raw = ev.GetParameterBytes(false) ?? Array.Empty<byte>();
                    if (raw.Length < 4) { skippedMissing++; continue; }
                    int srcFfx = BitConverter.ToInt32(raw, 0);
                    int dstFfx = MapFfx(srcFfx);
                    if (dstFfx < 0) { skippedMissing++; Console.WriteLine($"  skip anim {aid} type{ev.Type} srcFFX={srcFfx} {ev.StartTime:F4}-{ev.EndTime:F4} (source missing)"); continue; }
                    var pb = new byte[len];
                    Array.Copy(raw, 0, pb, 0, Math.Min(len, raw.Length));
                    BitConverter.GetBytes(dstFfx).CopyTo(pb, 0);
                    bool exists = da.Events.Any(de =>
                    {
                        if (de.Type != ev.Type) return false;
                        if (Math.Abs(de.StartTime - ev.StartTime) > 0.0005f || Math.Abs(de.EndTime - ev.EndTime) > 0.0005f) return false;
                        var dpb = de.GetParameterBytes(dst.BigEndian) ?? Array.Empty<byte>();
                        return dpb.Length == pb.Length && dpb.SequenceEqual(pb);
                    });
                    if (exists) continue;
                    int groupType = ev.Group != null ? ev.Group.GroupType : ev.Type;
                    var ne = new TAE.Event(ev.StartTime, ev.EndTime, ev.Type, ev.Unk04, pb, dst.BigEndian);
                    ne.Group = GetGroup(da, groupType);
                    da.Events.Add(ne);
                    added++;
                    changed = true;
                    perType[ev.Type] = perType.TryGetValue(ev.Type, out int cc) ? cc + 1 : 1;
                }
                if (changed)
                {
                    da.Events = da.Events.OrderBy(e => e.StartTime).ThenBy(e => e.Type).ToList();
                    animChanged++;
                }
            }
            dst.Write(args[3]);
            Console.WriteLine($"s4b316a: animsChanged={animChanged} added={added} skipped={skippedMissing} perType=" + string.Join(",", perType.OrderBy(k => k.Key).Select(k => $"{k.Key}:{k.Value}")));
            Console.WriteLine($"wrote {args[3]} bytes={new FileInfo(args[3]).Length}");
            return;
        }
        if (args[0] == "s4b315a")
        {
            // s4b315a <srcTae> <baseTae> <outTae>
            // S4-B3.15a: copy 9 source type2 InvokeBulletBehavior events for P1
            // (source payload 32B -> NR payload 24B; keep first 24 bytes).
            if (args.Length < 4)
            {
                Console.WriteLine("usage: TaeBuild s4b315a <srcTae> <baseTae> <outTae>");
                return;
            }
            var src = TAE.Read(File.ReadAllBytes(args[1]));
            var dst = TAE.Read(File.ReadAllBytes(args[2]));
            var animIds = new long[] { 3003, 3005, 3017, 3026, 3045, 3050, 3077, 3104 };
            TAE.EventGroup GetGroup(TAE.Animation anim, int gt)
            {
                var g = anim.EventGroups.FirstOrDefault(x => x.GroupType == gt);
                if (g == null) { g = new TAE.EventGroup(gt); anim.EventGroups.Add(g); }
                return g;
            }
            int added = 0;
            foreach (long aid in animIds)
            {
                var sa = src.Animations.FirstOrDefault(a => a.ID == aid);
                var da = dst.Animations.FirstOrDefault(a => a.ID == aid);
                if (sa == null) { Console.WriteLine($"src anim {aid} missing"); continue; }
                if (da == null) { Console.WriteLine($"dst anim {aid} missing"); continue; }
                foreach (var ev in sa.Events.Where(e => e.Type == 2).OrderBy(e => e.StartTime))
                {
                    var raw = ev.GetParameterBytes(false) ?? Array.Empty<byte>();
                    if (raw.Length < 24)
                    {
                        Console.WriteLine($"  WARN anim {aid} type2 payload {raw.Length} < 24, skipped");
                        continue;
                    }
                    var pb = new byte[24];
                    Array.Copy(raw, 0, pb, 0, 24);
                    bool exists = da.Events.Any(de =>
                    {
                        if (de.Type != 2) return false;
                        if (Math.Abs(de.StartTime - ev.StartTime) > 0.0005f || Math.Abs(de.EndTime - ev.EndTime) > 0.0005f) return false;
                        var dpb = de.GetParameterBytes(dst.BigEndian) ?? Array.Empty<byte>();
                        return dpb.SequenceEqual(pb);
                    });
                    if (exists) continue;
                    int groupType = ev.Group != null ? ev.Group.GroupType : 2;
                    var ne = new TAE.Event(ev.StartTime, ev.EndTime, 2, ev.Unk04, pb, dst.BigEndian);
                    ne.Group = GetGroup(da, groupType);
                    da.Events.Add(ne);
                    added++;
                    Console.WriteLine($"  anim {aid} type2 {ev.StartTime:F4}-{ev.EndTime:F4} dmy={BitConverter.ToInt32(pb,0)} judge={BitConverter.ToInt32(pb,8)} group={groupType}");
                }
                da.Events = da.Events.OrderBy(e => e.StartTime).ThenBy(e => e.Type).ToList();
            }
            dst.Write(args[3]);
            Console.WriteLine($"s4b315a: added={added}");
            Console.WriteLine($"wrote {args[3]} bytes={new FileInfo(args[3]).Length}");
            return;
        }
        if (args[0] == "s4b314a")
        {
            // s4b314a <srcTae> <baseTae> <outTae>
            // S4-B3.14a: copy safe non-judgment TAE events for the P1 animation
            // set, migrate 3032 type66 5028->639300, and fill 3104 safe data
            // (excluding Bullet 2, FFX 96/112/118, Debug 603, and 200220).
            if (args.Length < 4)
            {
                Console.WriteLine("usage: TaeBuild s4b314a <srcTae> <baseTae> <outTae>");
                return;
            }
            var src = TAE.Read(File.ReadAllBytes(args[1]));
            var dst = TAE.Read(File.ReadAllBytes(args[2]));
            var ids = new List<long>();
            for (long id = 3000; id <= 3038; id++) ids.Add(id);
            ids.AddRange(new long[] { 3041, 3044, 3045, 3046, 3048, 3049, 3050, 3060,
                3070, 3071, 3072, 3075, 3076, 3077, 3083, 3104, 5200, 5201, 5202, 5203 });
            var safeTypes = new HashSet<int> { 700, 960, 792, 144 };
            var special3104Types = new HashSet<int> { 0, 1, 16, 66, 224, 760 };

            TAE.EventGroup GetGroup(TAE.Animation anim, int gt)
            {
                var g = anim.EventGroups.FirstOrDefault(x => x.GroupType == gt);
                if (g == null) { g = new TAE.EventGroup(gt); anim.EventGroups.Add(g); }
                return g;
            }
            byte[] Norm(byte[] pbSrc, int len)
            {
                if (len == 0) return Array.Empty<byte>();
                byte[] pb = new byte[len];
                if (pbSrc != null && pbSrc.Length > 0)
                    Array.Copy(pbSrc, 0, pb, 0, Math.Min(len, pbSrc.Length));
                return pb;
            }
            bool Exists(TAE.Animation da, int type, float s, float e, byte[] pb)
            {
                return da.Events.Any(de =>
                {
                    if (de.Type != type) return false;
                    if (Math.Abs(de.StartTime - s) > 0.0005f || Math.Abs(de.EndTime - e) > 0.0005f) return false;
                    var dpb = de.GetParameterBytes(dst.BigEndian) ?? Array.Empty<byte>();
                    return dpb.SequenceEqual(pb);
                });
            }
            int AddRaw(TAE.Animation da, TAE.Event ev, int type, int groupType, byte[] pb)
            {
                if (Exists(da, type, ev.StartTime, ev.EndTime, pb)) return 0;
                var ne = new TAE.Event(ev.StartTime, ev.EndTime, type, ev.Unk04, pb, dst.BigEndian);
                ne.Group = GetGroup(da, groupType);
                da.Events.Add(ne);
                return 1;
            }
            int PayloadLen(int type)
            {
                switch (type)
                {
                    case 16: return 0;
                    case 0: case 1: case 66: case 224: case 792: case 144: case 960: return 16;
                    case 760: return 32;
                    case 700: return 48;
                    default: return -1;
                }
            }

            int TotalAdded = 0;
            var perType = new Dictionary<int, int>();
            int animChanged = 0;
            foreach (long aid in ids)
            {
                var da = dst.Animations.FirstOrDefault(a => a.ID == aid);
                if (da == null) { Console.WriteLine($"dst anim {aid} missing"); continue; }
                var sa = src.Animations.FirstOrDefault(a => a.ID == aid);
                if (sa == null) { Console.WriteLine($"src anim {aid} missing"); continue; }
                bool changed = false;
                foreach (var ev in sa.Events.OrderBy(e => e.StartTime).ThenBy(e => e.Type))
                {
                    int type = ev.Type;
                    bool take = safeTypes.Contains(type) || (aid == 3104 && special3104Types.Contains(type));
                    if (!take) continue;
                    int len = PayloadLen(type);
                    if (len < 0) continue;
                    var pbSrc = ev.GetParameterBytes(false) ?? Array.Empty<byte>();
                    byte[] pb = Norm(pbSrc, len);
                    int groupType = ev.Group != null ? ev.Group.GroupType : type;
                    if (type == 224) groupType = 224; // source uses group 210; target convention is 224
                    int added = AddRaw(da, ev, type, groupType, pb);
                    if (added > 0)
                    {
                        changed = true;
                        TotalAdded++;
                        perType[type] = perType.TryGetValue(type, out int n) ? n + 1 : 1;
                    }
                }
                if (changed)
                {
                    da.Events = da.Events.OrderBy(e => e.StartTime).ThenBy(e => e.Type).ToList();
                    animChanged++;
                }
            }

            // 3032 type66 5028 -> 639300
            int spMigrated = 0;
            var a3032 = dst.Animations.FirstOrDefault(a => a.ID == 3032) ?? throw new Exception("dst anim 3032 missing");
            for (int i = 0; i < a3032.Events.Count; i++)
            {
                var ev = a3032.Events[i];
                if (ev.Type != 66) continue;
                var pb = ev.GetParameterBytes(dst.BigEndian);
                if (pb == null || pb.Length < 4) continue;
                if (BitConverter.ToInt32(pb, 0) != 5028) continue;
                var npb = (byte[])pb.Clone();
                BitConverter.GetBytes(639300).CopyTo(npb, 0);
                var ne = new TAE.Event(ev.StartTime, ev.EndTime, ev.Type, ev.Unk04, npb, dst.BigEndian);
                ne.Group = ev.Group ?? GetGroup(a3032, 66);
                a3032.Events[i] = ne;
                spMigrated++;
                Console.WriteLine($"  anim 3032 type66 5028->639300 {ev.StartTime:F4}-{ev.EndTime:F4}");
            }
            if (spMigrated > 0)
                a3032.Events = a3032.Events.OrderBy(e => e.StartTime).ThenBy(e => e.Type).ToList();

            dst.Write(args[3]);
            Console.WriteLine($"s4b314a: animsChanged={animChanged} added={TotalAdded} perType=" + string.Join(",", perType.OrderBy(k => k.Key).Select(k => $"{k.Key}:{k.Value}")) + $" 3032spMigrated={spMigrated}");
            Console.WriteLine($"wrote {args[3]} bytes={new FileInfo(args[3]).Length}");
            return;
        }
        if (args[0] == "s4b314b")
        {
            // s4b314b <baseTae> <outTae>
            // S4-B3.14b: remove the single 3003 type144 RumbleCam event (NR
            // camera shake duration for source RumbleCamID 100 does not match).
            if (args.Length < 3)
            {
                Console.WriteLine("usage: TaeBuild s4b314b <baseTae> <outTae>");
                return;
            }
            var tae = TAE.Read(File.ReadAllBytes(args[1]));
            var anim = tae.Animations.FirstOrDefault(a => a.ID == 3003) ?? throw new Exception("anim 3003 missing");
            int before = anim.Events.Count;
            int removed = anim.Events.RemoveAll(e => e.Type == 144);
            if (removed > 0)
            {
                anim.EventGroups.RemoveAll(g => !anim.Events.Any(e => e.Group == g));
                anim.Events = anim.Events.OrderBy(e => e.StartTime).ThenBy(e => e.Type).ToList();
            }
            tae.Write(args[2]);
            Console.WriteLine($"s4b314b: anim 3003 events {before}->{anim.Events.Count} removedType144={removed}");
            Console.WriteLine($"wrote {args[2]} bytes={new FileInfo(args[2]).Length}");
            return;
        }
        if (args[0] == "s4b316c")
        {
            // s4b316c <baseTae> <outTae>
            // S4-B3.16c: remove all source type144/147 RumbleCam events.
            // NR camera_100..105 clips differ from Sekiro in amplitude/duration
            // (already observed on 3003 in B3.14b and 3021 in B3.16b).
            if (args.Length < 3)
            {
                Console.WriteLine("usage: TaeBuild s4b316c <baseTae> <outTae>");
                return;
            }
            var tae = TAE.Read(File.ReadAllBytes(args[1]));
            int removed = 0, changedAnims = 0;
            var perAnim = new List<string>();
            foreach (var a in tae.Animations)
            {
                int r = a.Events.RemoveAll(e => e.Type == 144 || e.Type == 147);
                if (r == 0) continue;
                removed += r;
                changedAnims++;
                perAnim.Add($"{a.ID}:{r}");
                a.EventGroups.RemoveAll(g => !a.Events.Any(e => e.Group == g));
                a.Events = a.Events.OrderBy(e => e.StartTime).ThenBy(e => e.Type).ToList();
            }
            tae.Write(args[2]);
            Console.WriteLine($"s4b316c: removedRumbleCam={removed} changedAnims={changedAnims} [" + string.Join(",", perAnim) + "]");
            Console.WriteLine($"wrote {args[2]} bytes={new FileInfo(args[2]).Length}");
            return;
        }
        if (args[0] == "s4b321")
        {
            // s4b321 <srcTae> <baseTae> <outTae>
            // Add source 8400 JustGuard spark FFX 30212 (-> 900030212) and remap
            // raw FFX 431 references to converted 900000431.
            if (args.Length < 4)
            {
                Console.WriteLine("usage: TaeBuild s4b321 <srcTae> <baseTae> <outTae>");
                return;
            }
            var src = TAE.Read(File.ReadAllBytes(args[1]));
            var dst = TAE.Read(File.ReadAllBytes(args[2]));
            TAE.EventGroup GetGroup(TAE.Animation anim, int gt)
            {
                var g = anim.EventGroups.FirstOrDefault(x => x.GroupType == gt);
                if (g == null) { g = new TAE.EventGroup(gt); anim.EventGroups.Add(g); }
                return g;
            }
            int added = 0, remapped = 0;
            // 1) add source 8400 SpawnOneShotFFX 30212 if missing
            var sa = src.Animations.FirstOrDefault(a => a.ID == 8400);
            var da = dst.Animations.FirstOrDefault(a => a.ID == 8400);
            if (sa != null && da != null)
            {
                foreach (var ev in sa.Events.Where(e => e.Type == 96))
                {
                    var raw = ev.GetParameterBytes(false);
                    if (raw == null || raw.Length < 4) continue;
                    int srcFfx = BitConverter.ToInt32(raw, 0);
                    if (srcFfx != 30212) continue;
                    var pb = (byte[])raw.Clone();
                    BitConverter.GetBytes(900030212).CopyTo(pb, 0);
                    bool exists = da.Events.Any(de => de.Type == 96 && Math.Abs(de.StartTime - ev.StartTime) < 0.0005f && Math.Abs(de.EndTime - ev.EndTime) < 0.0005f
                        && (de.GetParameterBytes(dst.BigEndian)?.Length > 3 ? BitConverter.ToInt32(de.GetParameterBytes(dst.BigEndian), 0) : -1) == 900030212);
                    if (exists) continue;
                    var ne = new TAE.Event(ev.StartTime, ev.EndTime, ev.Type, ev.Unk04, pb, dst.BigEndian);
                    ne.Group = GetGroup(da, ev.Group != null ? ev.Group.GroupType : ev.Type);
                    da.Events.Add(ne);
                    da.Events = da.Events.OrderBy(e => e.StartTime).ThenBy(e => e.Type).ToList();
                    added++;
                    Console.WriteLine($"8400 add FFX 30212->900030212 t={ev.StartTime}-{ev.EndTime} group={(ev.Group != null ? ev.Group.GroupType : ev.Type)}");
                }
            }
            // 2) remap raw 431 -> 900000431 in all animations
            foreach (var a in dst.Animations)
            {
                foreach (var ev in a.Events.Where(e => e.Type == 96))
                {
                    var raw = ev.GetParameterBytes(dst.BigEndian);
                    if (raw == null || raw.Length < 4) continue;
                    int cur = BitConverter.ToInt32(raw, 0);
                    if (cur == 431)
                    {
                        var pb = (byte[])raw.Clone();
                        BitConverter.GetBytes(900000431).CopyTo(pb, 0);
                        ev.SetParameterBytes(dst.BigEndian, pb);
                        remapped++;
                        Console.WriteLine($"anim {a.ID} t={ev.StartTime:F3} FFX 431->900000431");
                    }
                }
            }
            dst.Write(args[3]);
            Console.WriteLine($"s4b321: added={added} remapped431={remapped}");
            Console.WriteLine($"wrote {args[3]} bytes={new FileInfo(args[3]).Length}");
            return;
        }
        if (args[0] == "s4b322")
        {
            // s4b322 <baseTae> <outTae> <ffxId> [baseDmy] [tipDmy]
            // Diagnostic: add SpawnFFX_Blade (type 118) on every AttackBehavior
            // (type 1) window using body dummies (default 301 base / 300 tip).
            if (args.Length < 4)
            {
                Console.WriteLine("usage: TaeBuild s4b322 <baseTae> <outTae> <ffxId> [baseDmy] [tipDmy]");
                return;
            }
            var dst = TAE.Read(File.ReadAllBytes(args[1]));
            int ffxId = int.Parse(args[3]);
            short baseDmy = args.Length > 4 ? short.Parse(args[4]) : (short)301;
            short tipDmy = args.Length > 5 ? short.Parse(args[5]) : (short)300;
            TAE.EventGroup GetGroup(TAE.Animation anim, int gt)
            {
                var g = anim.EventGroups.FirstOrDefault(x => x.GroupType == gt);
                if (g == null) { g = new TAE.EventGroup(gt); anim.EventGroups.Add(g); }
                return g;
            }
            // template raw 118 bytes from existing event (anim 3024) if any
            byte[] tpl = null;
            foreach (var a0 in dst.Animations)
                foreach (var e0 in a0.Events.Where(e => e.Type == 118))
                { tpl = e0.GetParameterBytes(dst.BigEndian); if (tpl != null && tpl.Length >= 16) break; }
            if (tpl == null || tpl.Length < 16)
            {
                Console.WriteLine("no existing type118 template; using zero 16 bytes");
                tpl = new byte[16];
            }
            int added = 0, skippedExisting = 0, animsTouched = 0;
            foreach (var a in dst.Animations)
            {
                var atks = a.Events.Where(e => e.Type == 1).OrderBy(e => e.StartTime).ToList();
                if (atks.Count == 0) continue;
                bool touched = false;
                foreach (var atk in atks)
                {
                    // skip if same anim already has a 118 in this window
                    bool exists = a.Events.Any(e => e.Type == 118 && Math.Abs(e.StartTime - atk.StartTime) < 0.02f);
                    if (exists) { skippedExisting++; continue; }
                    var pb = (byte[])tpl.Clone();
                    BitConverter.GetBytes(ffxId).CopyTo(pb, 0);
                    BitConverter.GetBytes((short)0).CopyTo(pb, 4);          // DummyPolySource = body
                    BitConverter.GetBytes(baseDmy).CopyTo(pb, 6);
                    BitConverter.GetBytes(tipDmy).CopyTo(pb, 8);
                    BitConverter.GetBytes((short)0).CopyTo(pb, 10);         // SlotID
                    BitConverter.GetBytes((int)0).CopyTo(pb, 12);
                    float st = atk.StartTime;
                    float en = atk.EndTime + 0.0666667f;
                    var ne = new TAE.Event(st, en, 118, 0, pb, dst.BigEndian);
                    ne.Group = GetGroup(a, 118);
                    a.Events.Add(ne);
                    a.Events = a.Events.OrderBy(e => e.StartTime).ThenBy(e => e.Type).ToList();
                    added++; touched = true;
                }
                if (touched) animsTouched++;
            }
            dst.Write(args[2]);
            Console.WriteLine($"s4b322: ffx={ffxId} dmy={baseDmy}/{tipDmy} animsTouched={animsTouched} added={added} skippedExisting={skippedExisting}");
            Console.WriteLine($"wrote {args[2]} bytes={new FileInfo(args[2]).Length}");
            return;
        }
        if (args[0] == "s4b325")
        {
            // s4b325 <baseTae> <outTae> [ffxId] [baseDmy] [tipDmy] [slot]
            // Copy MMV Gael's blade-trail recipe: SpawnFFX_Blade (118) with
            // FFX 401001 (Proxy->401000), body, base/tip dummies, SlotID=1,
            // plus DisableDefaultWeaponTrail (790) over the window.
            if (args.Length < 3)
            {
                Console.WriteLine("usage: TaeBuild s4b325 <baseTae> <outTae> [ffxId] [baseDmy] [tipDmy] [slot]");
                return;
            }
            var dst = TAE.Read(File.ReadAllBytes(args[1]));
            int ffxId = args.Length > 3 ? int.Parse(args[3]) : 401001;
            short baseDmy = args.Length > 4 ? short.Parse(args[4]) : (short)301;
            short tipDmy = args.Length > 5 ? short.Parse(args[5]) : (short)300;
            short slot = args.Length > 6 ? short.Parse(args[6]) : (short)1;
            TAE.EventGroup GetGroup(TAE.Animation anim, int gt)
            {
                var g = anim.EventGroups.FirstOrDefault(x => x.GroupType == gt);
                if (g == null) { g = new TAE.EventGroup(gt); anim.EventGroups.Add(g); }
                return g;
            }
            byte[] tpl = null;
            foreach (var a0 in dst.Animations)
                foreach (var e0 in a0.Events.Where(e => e.Type == 118))
                { tpl = e0.GetParameterBytes(dst.BigEndian); if (tpl != null && tpl.Length >= 16) break; }
            if (tpl == null || tpl.Length < 16)
            {
                Console.WriteLine("no existing type118 template; using zero 16 bytes");
                tpl = new byte[16];
            }
            int animsTouched = 0, added118 = 0, added790 = 0, skippedExisting = 0;
            foreach (var a in dst.Animations)
            {
                var atks = a.Events.Where(e => e.Type == 1).OrderBy(e => e.StartTime).ToList();
                if (atks.Count == 0) continue;
                if (a.Events.Any(e => e.Type == 118)) { skippedExisting++; continue; }
                float minSt = float.MaxValue, maxEn = float.MinValue;
                foreach (var atk in atks)
                {
                    var pb = (byte[])tpl.Clone();
                    BitConverter.GetBytes(ffxId).CopyTo(pb, 0);
                    BitConverter.GetBytes((short)0).CopyTo(pb, 4);
                    BitConverter.GetBytes(baseDmy).CopyTo(pb, 6);
                    BitConverter.GetBytes(tipDmy).CopyTo(pb, 8);
                    BitConverter.GetBytes(slot).CopyTo(pb, 10);
                    BitConverter.GetBytes((int)0).CopyTo(pb, 12);
                    float st = Math.Max(0f, atk.StartTime - 0.2f);
                    float en = atk.EndTime + 0.3f;
                    var ne = new TAE.Event(st, en, 118, 0, pb, dst.BigEndian);
                    ne.Group = GetGroup(a, 118);
                    a.Events.Add(ne);
                    added118++;
                    if (st < minSt) minSt = st;
                    if (en > maxEn) maxEn = en;
                }
                // DisableDefaultWeaponTrail (SDT layout: 2 x s32 = 8 bytes)
                var p790 = new byte[8];
                var n790 = new TAE.Event(Math.Max(0f, minSt - 0.1f), maxEn + 0.2f, 790, 0, p790, dst.BigEndian);
                n790.Group = GetGroup(a, 790);
                a.Events.Add(n790);
                added790++;
                a.Events = a.Events.OrderBy(e => e.StartTime).ThenBy(e => e.Type).ToList();
                animsTouched++;
            }
            dst.Write(args[2]);
            Console.WriteLine($"s4b325: ffx={ffxId} dmy={baseDmy}/{tipDmy} slot={slot} animsTouched={animsTouched} added118={added118} added790={added790} skippedExistingAnims={skippedExisting}");
            Console.WriteLine($"wrote {args[2]} bytes={new FileInfo(args[2]).Length}");
            return;
        }
        if (args[0] == "s4b336b")
        {
            // s4b336b <baseTae> <outTae>
            // S4-B3.36b: migrate P1 attack/recovery passive perfect-guard
            // windows (source AddSpEffect 200220 -> Isshin-owned 639208).
            // P1-reachable source windows: 3003/3009/3011/3012.
            // 3037/3038 are old Isshin (543000); 3090 is P2 (540010/540310).
            if (args.Length < 3)
            {
                Console.WriteLine("usage: TaeBuild s4b336b <baseTae> <outTae>");
                return;
            }
            var tae = TAE.Read(File.ReadAllBytes(args[1]));
            var windows = new (long anim, float start, float end)[]
            {
                (3003, 1.700f, 3.167f),
                (3009, 1.933f, 2.733f),
                (3011, 1.700f, 2.833f),
                (3012, 0.000f, 0.300f),
            };
            TAE.EventGroup GetGroup(TAE.Animation anim, int gt)
            {
                var g = anim.EventGroups.FirstOrDefault(x => x.GroupType == gt);
                if (g == null) { g = new TAE.EventGroup(gt); anim.EventGroups.Add(g); }
                return g;
            }
            int added = 0, replaced = 0, existing = 0;
            foreach (var w in windows)
            {
                var anim = tae.Animations.FirstOrDefault(a => a.ID == w.anim)
                    ?? throw new Exception("anim not found " + w.anim);
                int removed200220 = anim.Events.RemoveAll(ev =>
                {
                    if (ev.Type != 67) return false;
                    var pb = ev.GetParameterBytes(tae.BigEndian);
                    if (pb == null || pb.Length < 4) return false;
                    return BitConverter.ToInt32(pb, 0) == 200220;
                });
                bool has = anim.Events.Any(ev =>
                {
                    if (ev.Type != 67) return false;
                    var pb = ev.GetParameterBytes(tae.BigEndian);
                    if (pb == null || pb.Length < 4) return false;
                    if (BitConverter.ToInt32(pb, 0) != 639208) return false;
                    return Math.Abs(ev.StartTime - w.start) < 0.0005f && Math.Abs(ev.EndTime - w.end) < 0.0005f;
                });
                if (has && removed200220 == 0)
                {
                    existing++;
                    Console.WriteLine($"anim {w.anim}: 639208 already present {w.start:F3}-{w.end:F3}");
                    continue;
                }
                if (!has)
                {
                    byte[] npb = new byte[16];
                    BitConverter.GetBytes(639208).CopyTo(npb, 0);
                    var ev = new TAE.Event(w.start, w.end, 67, 0, npb, tae.BigEndian);
                    ev.Group = GetGroup(anim, 67);
                    anim.Events.Add(ev);
                    added++;
                    Console.WriteLine($"anim {w.anim}: added 639208 {w.start:F3}-{w.end:F3}");
                }
                if (removed200220 > 0) replaced += removed200220;
                anim.Events = anim.Events.OrderBy(e => e.StartTime).ThenBy(e => e.Type).ToList();
            }
            // Verify no 200220 remains anywhere, and each target window has 639208.
            int remaining = 0;
            foreach (var anim in tae.Animations)
                foreach (var ev in anim.Events.Where(e => e.Type == 67))
                {
                    var pb = ev.GetParameterBytes(tae.BigEndian);
                    if (pb == null || pb.Length < 4) continue;
                    if (BitConverter.ToInt32(pb, 0) == 200220)
                    {
                        Console.WriteLine($"  REMAINING 200220 on anim {anim.ID} {ev.StartTime:F3}-{ev.EndTime:F3}");
                        remaining++;
                    }
                }
            foreach (var w in windows)
            {
                var anim = tae.Animations.FirstOrDefault(a => a.ID == w.anim) ?? throw new Exception("anim missing after edit " + w.anim);
                bool ok = anim.Events.Any(ev =>
                {
                    if (ev.Type != 67) return false;
                    var pb = ev.GetParameterBytes(tae.BigEndian);
                    if (pb == null || pb.Length < 4) return false;
                    if (BitConverter.ToInt32(pb, 0) != 639208) return false;
                    return Math.Abs(ev.StartTime - w.start) < 0.0005f && Math.Abs(ev.EndTime - w.end) < 0.0005f;
                });
                if (!ok) throw new Exception($"missing 639208 window on anim {w.anim}");
            }
            if (remaining != 0) throw new Exception($"remaining 200220 events: {remaining}");
            tae.Write(args[2]);
            Console.WriteLine($"s4b336b: added={added} replaced200220={replaced} existing={existing} windows={windows.Length}");
            Console.WriteLine($"wrote {args[2]} bytes={new FileInfo(args[2]).Length}");
            return;
        }
        if (args[0] == "s4b336l")
        {
            // s4b336l <srcTae> <baseTae> <outTae>
            // S4-B3.36l passive-perfect-guard experiment:
            // - strip guard flags from non-finisher/non-reaction anims;
            // - copy source type0 events for 8400 (guard 0-0.4 + source JT23/86/78/79/73/122).
            if (args.Length < 4)
            {
                Console.WriteLine("usage: TaeBuild s4b336l <srcTae> <baseTae> <outTae>");
                return;
            }
            var src = TAE.Read(File.ReadAllBytes(args[1]));
            var dst = TAE.Read(File.ReadAllBytes(args[2]));
            var stripIds = new long[] { 20, 30, 1100, 1101, 2000, 2001, 2002, 2003,
                2030, 2031, 2032, 2033, 2100, 2130, 5020, 5021, 5022, 5023,
                5024, 5025, 8200, 8201, 8210, 8220, 8221 };
            int removed = 0;
            foreach (long id in stripIds)
            {
                var a = dst.Animations.FirstOrDefault(x => x.ID == id);
                if (a == null) { Console.WriteLine($"WARN missing strip anim {id}"); continue; }
                int n = a.Events.RemoveAll(e =>
                {
                    if (e.Type != 0) return false;
                    var pb = e.GetParameterBytes(dst.BigEndian);
                    return pb != null && pb.Length >= 12 &&
                           BitConverter.ToInt32(pb, 0) == 3 &&
                           BitConverter.ToInt32(pb, 8) == 900;
                });
                if (n > 0) Console.WriteLine($"strip guard flag anim {id}: removed={n}");
                removed += n;
            }
            var sa = src.Animations.FirstOrDefault(a => a.ID == 8400)
                ?? throw new Exception("source 8400 missing");
            var da = dst.Animations.FirstOrDefault(a => a.ID == 8400)
                ?? throw new Exception("dst 8400 missing");
            int oldType0 = da.Events.RemoveAll(e => e.Type == 0);
            TAE.EventGroup GetGroup(TAE.Animation anim, int gt)
            {
                var g = anim.EventGroups.FirstOrDefault(x => x.GroupType == gt);
                if (g == null) { g = new TAE.EventGroup(gt); anim.EventGroups.Add(g); }
                return g;
            }
            int added = 0;
            foreach (var ev in sa.Events.Where(e => e.Type == 0).OrderBy(e => e.StartTime))
            {
                var pbSrc = ev.GetParameterBytes(src.BigEndian) ?? Array.Empty<byte>();
                if (pbSrc.Length < 4) continue;
                byte[] pb = new byte[16];
                Array.Copy(pbSrc, 0, pb, 0, Math.Min(16, pbSrc.Length));
                var ne = new TAE.Event(ev.StartTime, ev.EndTime, 0, ev.Unk04, pb, dst.BigEndian);
                ne.Group = GetGroup(da, 0);
                da.Events.Add(ne);
                added++;
            }
            da.Events = da.Events.OrderBy(e => e.StartTime).ThenBy(e => e.Type).ToList();
            // verify
            bool hasJT23 = da.Events.Any(e =>
            {
                if (e.Type != 0) return false;
                var pb = e.GetParameterBytes(dst.BigEndian);
                return pb != null && pb.Length >= 12 && BitConverter.ToInt32(pb, 0) == 23 &&
                       Math.Abs(e.StartTime - 0.1f) < 0.002f;
            });
            if (!hasJT23) throw new Exception("8400 JT23 0.1 missing after patch");
            foreach (long gid in new long[] { 3003, 3009, 3011, 3012 })
            {
                var ga = dst.Animations.FirstOrDefault(a => a.ID == gid)
                    ?? throw new Exception("finisher missing " + gid);
                bool hasGuard = ga.Events.Any(e =>
                {
                    if (e.Type != 0) return false;
                    var pb = e.GetParameterBytes(dst.BigEndian);
                    return pb != null && pb.Length >= 12 && BitConverter.ToInt32(pb, 0) == 3 &&
                           BitConverter.ToInt32(pb, 8) == 900;
                });
                if (!hasGuard) throw new Exception("finisher lost guard flag " + gid);
            }
            dst.Write(args[3]);
            Console.WriteLine($"s4b336l: strippedGuardFlags={removed} anim8400Type0={oldType0}->{added}");
            Console.WriteLine($"wrote {args[3]} bytes={new FileInfo(args[3]).Length}");
            return;
        }
        if (args[0] == "s4b336n")
        {
            // s4b336n <baseTae> <outTae>
            // S4-B3.36n: restore passive guard flag (0-5s) on walk/run
            // 2000/2001/2002/2003/2100. B3.36l ExecGuardBlock routes any
            // DAMAGE_TYPE_GUARD to 8400, and MoveCommonFunction calls
            // ExecPassiveTransition with ignore_guard_block=FALSE.
            if (args.Length < 3)
            {
                Console.WriteLine("usage: TaeBuild s4b336n <baseTae> <outTae>");
                return;
            }
            var dst = TAE.Read(File.ReadAllBytes(args[1]));
            var moveIds = new long[] { 2000, 2001, 2002, 2003, 2100 };
            TAE.EventGroup GetGroup(TAE.Animation anim, int gt)
            {
                var g = anim.EventGroups.FirstOrDefault(x => x.GroupType == gt);
                if (g == null) { g = new TAE.EventGroup(gt); anim.EventGroups.Add(g); }
                return g;
            }
            int removed = 0, added = 0;
            foreach (long id in moveIds)
            {
                var a = dst.Animations.FirstOrDefault(x => x.ID == id)
                    ?? throw new Exception("movement anim missing " + id);
                removed += a.Events.RemoveAll(e =>
                {
                    if (e.Type != 0) return false;
                    var pb = e.GetParameterBytes(dst.BigEndian);
                    return pb != null && pb.Length >= 12 &&
                           BitConverter.ToInt32(pb, 0) == 3 &&
                           BitConverter.ToInt32(pb, 8) == 900;
                });
                byte[] pb = new byte[16];
                BitConverter.GetBytes(3).CopyTo(pb, 0);
                BitConverter.GetBytes(0f).CopyTo(pb, 4);
                BitConverter.GetBytes(900).CopyTo(pb, 8);
                pb[12] = 6; pb[13] = 0;
                BitConverter.GetBytes((short)0).CopyTo(pb, 14);
                var ev = new TAE.Event(0f, 5.0f, 0, 0, pb, dst.BigEndian);
                ev.Group = GetGroup(a, 0);
                a.Events.Add(ev);
                a.Events = a.Events.OrderBy(e => e.StartTime).ThenBy(e => e.Type).ToList();
                added++;
                Console.WriteLine($"anim {id}: guard flag 0-5.0 (type=3 argB=900 argC=6)");
            }
            foreach (long id in moveIds)
            {
                var a = dst.Animations.FirstOrDefault(x => x.ID == id)
                    ?? throw new Exception("movement anim missing after patch " + id);
                int n = a.Events.Count(e =>
                {
                    if (e.Type != 0) return false;
                    var pb = e.GetParameterBytes(dst.BigEndian);
                    return pb != null && pb.Length >= 12 &&
                           BitConverter.ToInt32(pb, 0) == 3 &&
                           BitConverter.ToInt32(pb, 8) == 900;
                });
                if (n != 1) throw new Exception($"movement anim {id} guard flag count={n}");
            }
            foreach (long gid in new long[] { 3003, 3009, 3011, 3012 })
            {
                var ga = dst.Animations.FirstOrDefault(a => a.ID == gid)
                    ?? throw new Exception("finisher missing " + gid);
                bool hasGuard = ga.Events.Any(e =>
                {
                    if (e.Type != 0) return false;
                    var pb = e.GetParameterBytes(dst.BigEndian);
                    return pb != null && pb.Length >= 12 && BitConverter.ToInt32(pb, 0) == 3 &&
                           BitConverter.ToInt32(pb, 8) == 900;
                });
                if (!hasGuard) throw new Exception("finisher lost guard flag " + gid);
            }
            dst.Write(args[2]);
            Console.WriteLine($"s4b336n: movementGuardAnims={moveIds.Length} removedOld={removed} added={added}");
            Console.WriteLine($"wrote {args[2]} bytes={new FileInfo(args[2]).Length}");
            return;
        }
        if (args[0] == "s4b336o")
        {
            // s4b336o <baseTae> <outTae>
            // S4-B3.36o: restore passive guard flag (0-100s) on idle 20 and
            // battle/default turn 5000-5003, 5010-5013. B3.36l ExecGuardBlock
            // routes any DAMAGE_TYPE_GUARD to 8400.
            if (args.Length < 3)
            {
                Console.WriteLine("usage: TaeBuild s4b336o <baseTae> <outTae>");
                return;
            }
            var dst = TAE.Read(File.ReadAllBytes(args[1]));
            var idleTurnIds = new long[] { 20, 5000, 5001, 5002, 5003, 5010, 5011, 5012, 5013 };
            TAE.EventGroup GetGroup(TAE.Animation anim, int gt)
            {
                var g = anim.EventGroups.FirstOrDefault(x => x.GroupType == gt);
                if (g == null) { g = new TAE.EventGroup(gt); anim.EventGroups.Add(g); }
                return g;
            }
            int removed = 0, added = 0;
            foreach (long id in idleTurnIds)
            {
                var a = dst.Animations.FirstOrDefault(x => x.ID == id)
                    ?? throw new Exception("idle/turn anim missing " + id);
                removed += a.Events.RemoveAll(e =>
                {
                    if (e.Type != 0) return false;
                    var pb = e.GetParameterBytes(dst.BigEndian);
                    return pb != null && pb.Length >= 12 &&
                           BitConverter.ToInt32(pb, 0) == 3 &&
                           BitConverter.ToInt32(pb, 8) == 900;
                });
                byte[] pb = new byte[16];
                BitConverter.GetBytes(3).CopyTo(pb, 0);
                BitConverter.GetBytes(0f).CopyTo(pb, 4);
                BitConverter.GetBytes(900).CopyTo(pb, 8);
                pb[12] = 6; pb[13] = 0;
                BitConverter.GetBytes((short)0).CopyTo(pb, 14);
                var ev = new TAE.Event(0f, 100.0f, 0, 0, pb, dst.BigEndian);
                ev.Group = GetGroup(a, 0);
                a.Events.Add(ev);
                a.Events = a.Events.OrderBy(e => e.StartTime).ThenBy(e => e.Type).ToList();
                added++;
                Console.WriteLine($"anim {id}: guard flag 0-100.0 (type=3 argB=900 argC=6)");
            }
            foreach (long id in idleTurnIds)
            {
                var a = dst.Animations.FirstOrDefault(x => x.ID == id)
                    ?? throw new Exception("idle/turn anim missing after patch " + id);
                int n = a.Events.Count(e =>
                {
                    if (e.Type != 0) return false;
                    var pb = e.GetParameterBytes(dst.BigEndian);
                    return pb != null && pb.Length >= 12 &&
                           BitConverter.ToInt32(pb, 0) == 3 &&
                           BitConverter.ToInt32(pb, 8) == 900;
                });
                if (n != 1) throw new Exception($"idle/turn anim {id} guard flag count={n}");
            }
            foreach (long gid in new long[] { 2000, 2001, 2002, 2003, 2100, 3003, 3009, 3011, 3012 })
            {
                var ga = dst.Animations.FirstOrDefault(a => a.ID == gid)
                    ?? throw new Exception("guarded anim missing " + gid);
                bool hasGuard = ga.Events.Any(e =>
                {
                    if (e.Type != 0) return false;
                    var pb = e.GetParameterBytes(dst.BigEndian);
                    return pb != null && pb.Length >= 12 && BitConverter.ToInt32(pb, 0) == 3 &&
                           BitConverter.ToInt32(pb, 8) == 900;
                });
                if (!hasGuard) throw new Exception("guarded anim lost guard flag " + gid);
            }
            dst.Write(args[2]);
            Console.WriteLine($"s4b336o: idleTurnGuardAnims={idleTurnIds.Length} removedOld={removed} added={added}");
            Console.WriteLine($"wrote {args[2]} bytes={new FileInfo(args[2]).Length}");
            return;
        }
        if (args[0] == "s4b336p")
        {
            // s4b336p <baseTae> <outTae>
            // S4-B3.36p: swap Isshin 8400 perfect-guard FX/sound to Executor
            // DemonSword perfect-deflect (c0000 anim 10005):
            // - type96 SpawnOneShotFFX: FFXID 462801 (common f000462801.fxr),
            //   DummyPoly 220 (Isshin clash point; source player 5110), 0-0.2s,
            //   follow flags copied from 10005;
            // - type129 sound 0-0.1s: SoundType=1, SoundID=639090001
            //   (private bank event play_c639090001 with 809001 samples).
            if (args.Length < 3)
            {
                Console.WriteLine("usage: TaeBuild s4b336p <baseTae> <outTae>");
                return;
            }
            var dst = TAE.Read(File.ReadAllBytes(args[1]));
            var a = dst.Animations.FirstOrDefault(x => x.ID == 8400)
                ?? throw new Exception("anim 8400 missing");
            TAE.EventGroup GetGroup(TAE.Animation anim, int gt)
            {
                var g = anim.EventGroups.FirstOrDefault(x => x.GroupType == gt);
                if (g == null) { g = new TAE.EventGroup(gt); anim.EventGroups.Add(g); }
                return g;
            }
            int removed96 = a.Events.RemoveAll(e => e.Type == 96);
            int removed129 = a.Events.RemoveAll(e => e.Type == 129);
            byte[] pb96 = new byte[32];
            BitConverter.GetBytes(462801).CopyTo(pb96, 0);
            BitConverter.GetBytes(220).CopyTo(pb96, 4);
            BitConverter.GetBytes(-1).CopyTo(pb96, 8);
            pb96[12] = 0; pb96[13] = 1; pb96[14] = 1; pb96[15] = 0;
            var ev96 = new TAE.Event(0f, 0.2f, 96, 0, pb96, dst.BigEndian);
            ev96.Group = GetGroup(a, 96);
            a.Events.Add(ev96);
            byte[] pb129 = Convert.FromHexString(
                "0100000029580C00FFFFFFFFFFFFFFFF000000010100000000000000FF000000");
            BitConverter.GetBytes(639090001).CopyTo(pb129, 4);
            var ev129 = new TAE.Event(0f, 0.1f, 129, 0, pb129, dst.BigEndian);
            ev129.Group = GetGroup(a, 128);
            a.Events.Add(ev129);
            a.Events = a.Events.OrderBy(e => e.StartTime).ThenBy(e => e.Type).ToList();

            // verify
            var v96 = a.Events.FirstOrDefault(e => e.Type == 96);
            var v96pb = v96?.GetParameterBytes(dst.BigEndian);
            if (v96 == null || v96pb == null || v96pb.Length < 16 ||
                BitConverter.ToInt32(v96pb, 0) != 462801 || BitConverter.ToInt32(v96pb, 4) != 220 ||
                Math.Abs(v96.StartTime) > 0.001f || Math.Abs(v96.EndTime - 0.2f) > 0.001f)
                throw new Exception("8400 type96 verify failed");
            var v129 = a.Events.FirstOrDefault(e => e.Type == 129);
            var v129pb = v129?.GetParameterBytes(dst.BigEndian);
            if (v129 == null || v129pb == null || v129pb.Length < 12 ||
                BitConverter.ToInt32(v129pb, 0) != 1 || BitConverter.ToInt32(v129pb, 4) != 639090001 ||
                Math.Abs(v129.EndTime - 0.1f) > 0.001f)
                throw new Exception("8400 type129 verify failed");
            int type0 = a.Events.Count(e => e.Type == 0);
            int type67 = a.Events.Count(e => e.Type == 67);
            if (type0 != 7 || type67 != 1)
                throw new Exception($"8400 other events changed: type0={type0} type67={type67}");
            dst.Write(args[2]);
            Console.WriteLine($"s4b336p: 8400 type96 removed={removed96} added(ffx=462801,dmy=220,0-0.2) type129 removed={removed129} added(sound=639090001,0-0.1) type0={type0} type67={type67}");
            Console.WriteLine($"wrote {args[2]} bytes={new FileInfo(args[2]).Length}");
            return;
        }
        if (args[0] == "s4b332")
        {
            // s4b332 <baseTae> <outTae>
            // Remap TAE 8400 JustGuard spark FFX 900030212 -> private 63930212
            // (302xx conflict cleanup; source 30212->30202 preserved in FXR).
            if (args.Length < 3)
            {
                Console.WriteLine("usage: TaeBuild s4b332 <baseTae> <outTae>");
                return;
            }
            var dst = TAE.Read(File.ReadAllBytes(args[1]));
            int n = 0;
            foreach (var a in dst.Animations)
            {
                foreach (var ev in a.Events.Where(e => e.Type == 96))
                {
                    var raw = ev.GetParameterBytes(dst.BigEndian);
                    if (raw == null || raw.Length < 4) continue;
                    int cur = BitConverter.ToInt32(raw, 0);
                    if (cur != 900030212) continue;
                    var pb = (byte[])raw.Clone();
                    BitConverter.GetBytes(63930212).CopyTo(pb, 0);
                    ev.SetParameterBytes(dst.BigEndian, pb);
                    n++;
                    Console.WriteLine($"anim {a.ID} t={ev.StartTime:F3} FFX 900030212->63930212");
                }
            }
            if (n != 1) throw new Exception($"expected 1 FFX 900030212 event, got {n}");
            dst.Write(args[2]);
            Console.WriteLine($"s4b332: remapped={n}");
            Console.WriteLine($"wrote {args[2]} bytes={new FileInfo(args[2]).Length}");
            return;
        }
        if (args[0] == "s4b337")
        {
            // s4b337 <srcTae> <baseTae> <outTae>
            if (args.Length < 4)
            {
                Console.WriteLine("usage: TaeBuild s4b337 <srcTae> <baseTae> <outTae>");
                return;
            }
            var src = TAE.Read(File.ReadAllBytes(args[1]));
            var dst = TAE.Read(File.ReadAllBytes(args[2]));
            var cleanup = new HashSet<long> { 3010, 3014, 3020, 3022, 3029, 3030, 3031, 3032,
                3033, 3034, 3035, 3036, 3037, 3038, 3039, 3101, 3103 };
            int removed = dst.Animations.RemoveAll(a => cleanup.Contains(a.ID));
            var p2ids = new List<int>();
            for (int i = 3000; i <= 3032; i++) p2ids.Add(i);
            p2ids.AddRange(new[] { 3055, 3056, 3060, 3065, 3066, 3090, 3100, 3102, 5201, 5202, 5203 });
            var spMap = new Dictionary<int, int>
            {
                { 5027, 639210 }, { 5028, 639300 }, { 5029, 639301 }, { 5030, 639302 },
                { 5031, 639303 }, { 5032, 639304 }, { 5033, 639305 }, { 5034, 639306 },
                { 5035, 639307 }, { 5036, 639308 }, { 5037, 639309 }, { 5038, 639310 },
                { 5039, 639311 }, { 3540010, 639312 }, { 3540020, 639313 }, { 3540040, 639314 },
                { 3540041, 639315 }, { 200050, 639316 }, { 200051, 639317 },
                { 200031, 639340 }, { 3540050, 639341 }, { 3540080, 639342 },
                { 3540060, 639343 }, { 400240, 639344 },
                { 5900, 639346 }, { 200231, 639206 },
            };
            int MapFfx(int id)
            {
                if (id == 0 || id == 1 || id == 431 || id == 401001) return id;
                return 900000000 + id;
            }
            var jtKeep = new HashSet<int> { 3, 5, 63, 73, 122 };
            int addedTotal = 0, skippedType2 = 0, skippedOther = 0;
            var perType = new Dictionary<int, int>();
            foreach (int baseId in p2ids)
            {
                long dstId = 100000000L + baseId;
                dst.Animations.RemoveAll(a => a.ID == dstId);
                var sa = src.Animations.FirstOrDefault(a => a.ID == dstId);
                if (sa == null) { Console.WriteLine($"  WARN source a100 anim missing {dstId}"); continue; }
                var anim = new TAE.Animation(dstId, new TAE.Animation.AnimMiniHeader.Standard
                {
                    IsLoopByDefault = false,
                    ImportsHKX = false,
                    AllowDelayLoad = false,
                    ImportHKXSourceAnimID = -1
                }, $"a100_{baseId:D6}.hkt");
                TAE.EventGroup GetGroup(int gt)
                {
                    var g = anim.EventGroups.FirstOrDefault(x => x.GroupType == gt);
                    if (g == null) { g = new TAE.EventGroup(gt); anim.EventGroups.Add(g); }
                    return g;
                }
                void Add(int type, float start, float end, int unk04, byte[] pb, int groupType)
                {
                    var ne = new TAE.Event(start, end, type, unk04, pb, dst.BigEndian);
                    ne.Group = GetGroup(groupType);
                    anim.Events.Add(ne);
                    addedTotal++;
                    perType[type] = perType.TryGetValue(type, out int cc) ? cc + 1 : 1;
                }
                foreach (var ev in sa.Events.OrderBy(e => e.StartTime).ThenBy(e => e.Type))
                {
                    var raw = ev.GetParameterBytes(false) ?? Array.Empty<byte>();
                    switch (ev.Type)
                    {
                        case 0:
                            if (raw.Length < 4) break;
                            int jt = BitConverter.ToInt32(raw, 0);
                            if (!jtKeep.Contains(jt)) break;
                            { var pb = new byte[16]; Array.Copy(raw, 0, pb, 0, Math.Min(16, raw.Length)); Add(0, ev.StartTime, ev.EndTime, ev.Unk04, pb, 0); }
                            break;
                        case 1:
                            { var pb = new byte[16]; Array.Copy(raw, 0, pb, 0, Math.Min(16, raw.Length)); Add(1, ev.StartTime, ev.EndTime, ev.Unk04, pb, 1); }
                            break;
                        case 2:
                            {
                                // S4-B3.42: source payload 32B -> NR payload 24B (keep first 24B;
                                // malformed/short events are skipped). Judge at offset 8.
                                if (raw.Length < 24) { skippedType2++; break; }
                                var pb = new byte[24];
                                Array.Copy(raw, 0, pb, 0, 24);
                                int groupType = ev.Group != null ? ev.Group.GroupType : 2;
                                Add(2, ev.StartTime, ev.EndTime, ev.Unk04, pb, groupType);
                            }
                            break;
                        case 16:
                        case 224:
                            break;
                        case 66:
                        case 67:
                            if (raw.Length < 4) break;
                            int sp = BitConverter.ToInt32(raw, 0);
                            if (spMap.TryGetValue(sp, out int mappedSp)) sp = mappedSp;
                            { var pb = new byte[16]; Array.Copy(raw, 0, pb, 0, Math.Min(16, raw.Length)); BitConverter.GetBytes(sp).CopyTo(pb, 0); Add(ev.Type, ev.StartTime, ev.EndTime, ev.Unk04, pb, ev.Type); }
                            break;
                        case 96:
                            {
                                if (raw.Length < 4) break;
                                int ffx = BitConverter.ToInt32(raw, 0); ffx = MapFfx(ffx);
                                var pb = new byte[32]; Array.Copy(raw, 0, pb, 0, Math.Min(32, raw.Length)); BitConverter.GetBytes(ffx).CopyTo(pb, 0);
                                Add(96, ev.StartTime, ev.EndTime, ev.Unk04, pb, 96);
                            }
                            break;
                        case 112:
                            {
                                if (raw.Length < 4) break;
                                int ffx = BitConverter.ToInt32(raw, 0); ffx = MapFfx(ffx);
                                var pb = new byte[32]; Array.Copy(raw, 0, pb, 0, Math.Min(32, raw.Length)); BitConverter.GetBytes(ffx).CopyTo(pb, 0);
                                Add(112, ev.StartTime, ev.EndTime, ev.Unk04, pb, 112);
                            }
                            break;
                        case 118:
                            {
                                if (raw.Length < 4) break;
                                int ffx = BitConverter.ToInt32(raw, 0); ffx = MapFfx(ffx);
                                var pb = new byte[16]; Array.Copy(raw, 0, pb, 0, Math.Min(16, raw.Length)); BitConverter.GetBytes(ffx).CopyTo(pb, 0);
                                Add(118, ev.StartTime, ev.EndTime, ev.Unk04, pb, 96);
                            }
                            break;
                        case 128:
                        case 129:
                        case 131:
                            {
                                if (raw.Length < 8) break;
                                int soundId = BitConverter.ToInt32(raw, 4);
                                int dummy = ev.Type == 128 ? -1 : (raw.Length >= 12 ? BitConverter.ToInt32(raw, 8) : 0);
                                var pb = new byte[32];
                                BitConverter.GetBytes(1).CopyTo(pb, 0);
                                BitConverter.GetBytes(soundId).CopyTo(pb, 4);
                                BitConverter.GetBytes(dummy).CopyTo(pb, 8);
                                BitConverter.GetBytes(-1).CopyTo(pb, 12);
                                BitConverter.GetBytes((short)0).CopyTo(pb, 16);
                                pb[18] = 0; pb[19] = 1;
                                BitConverter.GetBytes(1).CopyTo(pb, 20);
                                BitConverter.GetBytes(0).CopyTo(pb, 24);
                                pb[28] = unchecked((byte)(sbyte)-1);
                                Add(129, ev.StartTime, ev.EndTime, ev.Unk04, pb, 128);
                            }
                            break;
                        case 700:
                            { var pb = new byte[48]; Array.Copy(raw, 0, pb, 0, Math.Min(48, raw.Length)); Add(700, ev.StartTime, ev.EndTime, ev.Unk04, pb, 700); }
                            break;
                        case 703:
                        case 705:
                            { var pb = new byte[16]; Array.Copy(raw, 0, pb, 0, Math.Min(16, raw.Length)); Add(ev.Type, ev.StartTime, ev.EndTime, ev.Unk04, pb, 700); }
                            break;
                        case 760:
                            { var pb = new byte[32]; Array.Copy(raw, 0, pb, 0, Math.Min(32, raw.Length)); Add(760, ev.StartTime, ev.EndTime, ev.Unk04, pb, 760); }
                            break;
                        case 792:
                            { var pb = new byte[16]; Array.Copy(raw, 0, pb, 0, Math.Min(16, raw.Length)); Add(792, ev.StartTime, ev.EndTime, ev.Unk04, pb, 96); }
                            break;
                        case 960:
                            { var pb = new byte[16]; Array.Copy(raw, 0, pb, 0, Math.Min(16, raw.Length)); Add(960, ev.StartTime, ev.EndTime, ev.Unk04, pb, 224); }
                            break;
                        default:
                            skippedOther++;
                            break;
                    }
                }
                anim.Events = anim.Events.OrderBy(e => e.StartTime).ThenBy(e => e.Type).ToList();
                anim.EventGroups = anim.EventGroups.OrderBy(g => g.GroupType).ToList();
                dst.Animations.Add(anim);
            }
            {
                var a3015 = dst.Animations.FirstOrDefault(a => a.ID == 3015) ?? throw new Exception("dst 3015 missing");
                var sa3015 = src.Animations.FirstOrDefault(a => a.ID == 3015);
                float swStart = 2.2666667f, swEnd = 2.3666668f;
                if (sa3015 != null)
                {
                    foreach (var ev in sa3015.Events.Where(e => e.Type == 67))
                    {
                        var raw = ev.GetParameterBytes(false) ?? Array.Empty<byte>();
                        if (raw.Length >= 4 && BitConverter.ToInt32(raw, 0) == 200031) { swStart = ev.StartTime; swEnd = ev.EndTime; break; }
                    }
                }
                var g67 = a3015.EventGroups.FirstOrDefault(g => g.GroupType == 67);
                if (g67 == null) { g67 = new TAE.EventGroup(67); a3015.EventGroups.Add(g67); }
                void Add3015Sp(int spId, float st, float en)
                {
                    a3015.Events.RemoveAll(e =>
                    {
                        if (e.Type != 67) return false;
                        var pb = e.GetParameterBytes(dst.BigEndian);
                        return pb != null && pb.Length >= 4 && BitConverter.ToInt32(pb, 0) == spId;
                    });
                    var pb = new byte[16];
                    BitConverter.GetBytes(spId).CopyTo(pb, 0);
                    var ev = new TAE.Event(st, en, 67, 0, pb, dst.BigEndian);
                    ev.Group = g67;
                    a3015.Events.Add(ev);
                }
                Add3015Sp(639340, swStart, swEnd);
                Add3015Sp(639345, 0f, 7.6f);
                a3015.Events = a3015.Events.OrderBy(e => e.StartTime).ThenBy(e => e.Type).ToList();
                Console.WriteLine($"3015: +639340 {swStart:F3}-{swEnd:F3}, +639345 0.000-7.600");
            }
            dst.Animations = dst.Animations.OrderBy(a => a.ID).ToList();
            dst.Write(args[3]);
            Console.WriteLine($"s4b337: removed={removed} addedA100={p2ids.Count} events={addedTotal} skippedBullet={skippedType2} skippedOther={skippedOther} anims={dst.Animations.Count} perType=" + string.Join(",", perType.OrderBy(k => k.Key).Select(k => $"{k.Key}:{k.Value}")));
            Console.WriteLine($"wrote {args[3]} bytes={new FileInfo(args[3]).Length}");
            return;
        }

        if (args[0] == "s4b338")
        {
            // s4b338 <inTae> <outTae> <cIdsCsv>
            // Clone c6390 a000 TAE events into new a100 entries for the P2
            // idle/movement/guard states whose motion clips were remapped from
            // source c5400 a100 clips.
            if (args.Length < 4) { Console.WriteLine("usage: s4b338 <inTae> <outTae> <cIdsCsv>"); return; }
            var dst = TAE.Read(File.ReadAllBytes(args[1]));
            var ids = args[3].Split(',', StringSplitOptions.RemoveEmptyEntries).Select(int.Parse).ToList();
            int added = 0, eventsTotal = 0;
            foreach (int id in ids)
            {
                long dstId = 100000000L + id;
                var sa = dst.Animations.FirstOrDefault(a => a.ID == id);
                if (sa == null) { Console.WriteLine($"  WARN a000 TAE missing {id}"); continue; }
                dst.Animations.RemoveAll(a => a.ID == dstId);
                var st = sa.MiniHeader as TAE.Animation.AnimMiniHeader.Standard;
                var anim = new TAE.Animation(dstId, new TAE.Animation.AnimMiniHeader.Standard
                {
                    IsLoopByDefault = st?.IsLoopByDefault ?? false,
                    ImportsHKX = false,
                    AllowDelayLoad = false,
                    ImportHKXSourceAnimID = -1
                }, $"a100_{id:D6}.hkt");
                var groupMap = new Dictionary<TAE.EventGroup, TAE.EventGroup>();
                TAE.EventGroup GetDstGroup(TAE.EventGroup srcGroup, int? fallbackType)
                {
                    if (srcGroup == null)
                    {
                        int gt = fallbackType ?? 0;
                        var fg = anim.EventGroups.FirstOrDefault(x => x.GroupType == gt);
                        if (fg == null) { fg = new TAE.EventGroup(gt); anim.EventGroups.Add(fg); }
                        return fg;
                    }
                    if (!groupMap.TryGetValue(srcGroup, out var dg))
                    {
                        dg = new TAE.EventGroup(srcGroup.GroupType);
                        anim.EventGroups.Add(dg);
                        groupMap[srcGroup] = dg;
                    }
                    return dg;
                }
                int ec = 0;
                foreach (var ev in sa.Events.OrderBy(e => e.StartTime).ThenBy(e => e.Type))
                {
                    var raw = ev.GetParameterBytes(false) ?? Array.Empty<byte>();
                    var ne = new TAE.Event(ev.StartTime, ev.EndTime, ev.Type, ev.Unk04, raw, dst.BigEndian);
                    ne.Group = GetDstGroup(ev.Group, ev.Group?.GroupType ?? 0);
                    anim.Events.Add(ne);
                    ec++; eventsTotal++;
                }
                dst.Animations.Add(anim);
                added++;
                Console.WriteLine($"  + a100 {dstId} from a000 {id} events={ec} loop={(st?.IsLoopByDefault ?? false)}");
            }
            dst.Animations = dst.Animations.OrderBy(a => a.ID).ToList();
            dst.Write(args[2]);
            Console.WriteLine($"s4b338: ids={ids.Count} added={added} events={eventsTotal} anims={dst.Animations.Count} bytes={new FileInfo(args[2]).Length}");
            return;
        }
        if (args[0] == "s4b339")
        {
            // s4b339 <inTae> <outTae>: strip source SpEffect 5900 (NR 5900 triggers
            // behavior Event20000 / a000_020000 for 5s on P2 attacks 3007/3009/
            // 3012/3020/3022/3055/3056).
            if (args.Length < 3) { Console.WriteLine("usage: s4b339 <inTae> <outTae>"); return; }
            var tae = TAE.Read(File.ReadAllBytes(args[1]));
            int removed = 0;
            foreach (var anim in tae.Animations)
            {
                int n = anim.Events.RemoveAll(ev =>
                {
                    if (ev.Type != 66 && ev.Type != 67) return false;
                    var pb = ev.GetParameterBytes(false);
                    return pb != null && pb.Length >= 4 && BitConverter.ToInt32(pb, 0) == 5900;
                });
                removed += n;
            }
            tae.Write(args[2]);
            Console.WriteLine($"s4b339: stripped SpEffect 5900 events={removed} anims={tae.Animations.Count} bytes={new FileInfo(args[2]).Length}");
            return;
        }
        if (args[0] == "s4b341")
        {
            // s4b341 <inTae> <outTae>: remap NR-colliding/missing source SpEffects
            // in type66/67 events: 5900 -> 639346 (rebuilt marker), 200231 -> 639206.
            if (args.Length < 3) { Console.WriteLine("usage: s4b341 <inTae> <outTae>"); return; }
            var tae = TAE.Read(File.ReadAllBytes(args[1]));
            var map = new Dictionary<int, int> { { 5900, 639346 }, { 200231, 639206 } };
            int changed = 0;
            foreach (var anim in tae.Animations)
            {
                for (int i = 0; i < anim.Events.Count; i++)
                {
                    var ev = anim.Events[i];
                    if (ev.Type != 66 && ev.Type != 67) continue;
                    var raw = ev.GetParameterBytes(false);
                    if (raw == null || raw.Length < 4) continue;
                    int sp = BitConverter.ToInt32(raw, 0);
                    if (!map.TryGetValue(sp, out int nsp)) continue;
                    var pb = (byte[])raw.Clone();
                    BitConverter.GetBytes(nsp).CopyTo(pb, 0);
                    var ne = new TAE.Event(ev.StartTime, ev.EndTime, ev.Type, ev.Unk04, pb, tae.BigEndian);
                    ne.Group = ev.Group;
                    anim.Events[i] = ne;
                    changed++;
                    Console.WriteLine($"  anim {anim.ID}: {sp} -> {nsp} @{ev.StartTime:F3}-{ev.EndTime:F3}");
                }
            }
            tae.Write(args[2]);
            Console.WriteLine($"s4b341: remapped={changed} anims={tae.Animations.Count} bytes={new FileInfo(args[2]).Length}");
            return;
        }
        if (args[0] == "s4b342")
        {
            // s4b342 <srcTae> <inTae> <outTae>
            // S4-B3.42: incrementally copy source type2 InvokeBulletBehavior events
            // into existing target a100 animations (source 32B -> NR 24B).
            if (args.Length < 4) { Console.WriteLine("usage: s4b342 <srcTae> <inTae> <outTae>"); return; }
            var src = TAE.Read(File.ReadAllBytes(args[1]));
            var dst = TAE.Read(File.ReadAllBytes(args[2]));
            int sourceBullets = 0, added = 0, animChanged = 0, skippedShort = 0;
            foreach (var da in dst.Animations.Where(a => a.ID >= 100000000L).OrderBy(a => a.ID))
            {
                var sa = src.Animations.FirstOrDefault(a => a.ID == da.ID);
                if (sa == null) continue;
                var srcEvents = sa.Events.Where(e => e.Type == 2).OrderBy(e => e.StartTime).ThenBy(e => e.EndTime).ToList();
                if (srcEvents.Count == 0) continue;
                sourceBullets += srcEvents.Count;
                bool changed = false;
                TAE.EventGroup GetGroup(int gt)
                {
                    var g = da.EventGroups.FirstOrDefault(x => x.GroupType == gt);
                    if (g == null) { g = new TAE.EventGroup(gt); da.EventGroups.Add(g); }
                    return g;
                }
                foreach (var ev in srcEvents)
                {
                    var raw = ev.GetParameterBytes(false) ?? Array.Empty<byte>();
                    if (raw.Length < 24) { skippedShort++; Console.WriteLine($"  WARN anim {da.ID} type2 payload {raw.Length} < 24"); continue; }
                    var pb = new byte[24];
                    Array.Copy(raw, 0, pb, 0, 24);
                    bool exists = da.Events.Any(de =>
                    {
                        if (de.Type != 2) return false;
                        if (Math.Abs(de.StartTime - ev.StartTime) > 0.0005f || Math.Abs(de.EndTime - ev.EndTime) > 0.0005f) return false;
                        var dpb = de.GetParameterBytes(dst.BigEndian) ?? Array.Empty<byte>();
                        return dpb.Length == 24 && dpb.SequenceEqual(pb);
                    });
                    if (exists) continue;
                    int groupType = ev.Group != null ? ev.Group.GroupType : 2;
                    var ne = new TAE.Event(ev.StartTime, ev.EndTime, 2, ev.Unk04, pb, dst.BigEndian);
                    ne.Group = GetGroup(groupType);
                    da.Events.Add(ne);
                    added++;
                    changed = true;
                    Console.WriteLine($"  + anim {da.ID} type2 {ev.StartTime:F3}-{ev.EndTime:F3} dmy={BitConverter.ToInt32(pb, 0)} judge={BitConverter.ToInt32(pb, 8)} group={groupType}");
                }
                if (changed)
                {
                    da.Events = da.Events.OrderBy(e => e.StartTime).ThenBy(e => e.Type).ToList();
                    da.EventGroups = da.EventGroups.OrderBy(g => g.GroupType).ToList();
                    animChanged++;
                }
            }
            dst.Write(args[3]);
            Console.WriteLine($"s4b342: sourceBullets={sourceBullets} added={added} skippedShort={skippedShort} animsChanged={animChanged} anims={dst.Animations.Count}");
            Console.WriteLine($"wrote {args[3]} bytes={new FileInfo(args[3]).Length}");
            return;
        }
        if (args[0] == "s4b343")
        {
            // s4b343 <srcTae> <inTae> <outTae>
            // S4-B3.43: restore source JT23/86/78/79 AI combo-cancel window starts
            // on target a100 animations (end=100 per B3.6 recipe). B3.37 plan
            // generated later starts for these four jump tables.
            if (args.Length < 4) { Console.WriteLine("usage: s4b343 <srcTae> <inTae> <outTae>"); return; }
            var src = TAE.Read(File.ReadAllBytes(args[1]));
            var dst = TAE.Read(File.ReadAllBytes(args[2]));
            var jtSet = new HashSet<int> { 23, 86, 78, 79 };
            int animChanged = 0, fixedEvents = 0;
            foreach (var da in dst.Animations.Where(a => a.ID >= 100000000L).OrderBy(a => a.ID))
            {
                var sa = src.Animations.FirstOrDefault(a => a.ID == da.ID);
                if (sa == null) continue;
                var srcJts = new List<(int jt, float start, float end, int unk04, byte[] raw)>();
                foreach (var ev in sa.Events.Where(e => e.Type == 0))
                {
                    var raw = ev.GetParameterBytes(false) ?? Array.Empty<byte>();
                    if (raw.Length < 4) continue;
                    int jt = BitConverter.ToInt32(raw, 0);
                    if (!jtSet.Contains(jt)) continue;
                    var pb = new byte[16];
                    Array.Copy(raw, 0, pb, 0, Math.Min(16, raw.Length));
                    srcJts.Add((jt, ev.StartTime, ev.EndTime, ev.Unk04, pb));
                }
                if (srcJts.Count == 0) continue;
                bool changed = false;
                TAE.EventGroup GetGroup(int gt)
                {
                    var g = da.EventGroups.FirstOrDefault(x => x.GroupType == gt);
                    if (g == null) { g = new TAE.EventGroup(gt); da.EventGroups.Add(g); }
                    return g;
                }
                foreach (var (jt, start, end, unk04, pb) in srcJts)
                {
                    int before = da.Events.Count;
                    da.Events.RemoveAll(e =>
                    {
                        if (e.Type != 0) return false;
                        var raw = e.GetParameterBytes(false);
                        return raw != null && raw.Length >= 4 && BitConverter.ToInt32(raw, 0) == jt;
                    });
                    var ne = new TAE.Event(start, 100f, 0, unk04, pb, dst.BigEndian);
                    ne.Group = GetGroup(0);
                    da.Events.Add(ne);
                    fixedEvents++;
                    changed = true;
                }
                if (changed)
                {
                    da.Events = da.Events.OrderBy(e => e.StartTime).ThenBy(e => e.Type).ToList();
                    animChanged++;
                }
            }
            dst.Write(args[3]);
            Console.WriteLine($"s4b343: jtFixed={fixedEvents} animsChanged={animChanged} anims={dst.Animations.Count}");
            Console.WriteLine($"wrote {args[3]} bytes={new FileInfo(args[3]).Length}");
            return;
        }
        if (args[0] == "s4b347")
        {
            // s4b347 <inTae> <outTae>
            // S4-B3.47: add P2 passive perfect-guard windows on the five
            // tester-confirmed finisher/recovery animations. Each window gets
            // one type0 guard flag (3,0,900,6) and one type67 SpEffect 639208.
            if (args.Length < 3)
            {
                Console.WriteLine("usage: TaeBuild s4b347 <inTae> <outTae>");
                return;
            }
            var tae = TAE.Read(File.ReadAllBytes(args[1]));
            var windows = new (long anim, float start, float end)[]
            {
                (100003028, 0.50f, 2.03f),
                (100003021, 3.40f, 4.87f),
                (100003032, 2.60f, 4.08f),
                (100003009, 1.40f, 3.20f),
                (100003007, 1.40f, 3.07f),
            };
            TAE.EventGroup GetGroup(TAE.Animation anim, int gt)
            {
                var g = anim.EventGroups.FirstOrDefault(x => x.GroupType == gt);
                if (g == null) { g = new TAE.EventGroup(gt); anim.EventGroups.Add(g); }
                return g;
            }
            int guardAdded = 0, spAdded = 0, guardRemoved = 0, spRemoved = 0;
            foreach (var w in windows)
            {
                var anim = tae.Animations.FirstOrDefault(a => a.ID == w.anim)
                    ?? throw new Exception("P2 anim not found " + w.anim);
                guardRemoved += anim.Events.RemoveAll(e =>
                {
                    if (e.Type != 0) return false;
                    var pb = e.GetParameterBytes(tae.BigEndian);
                    return pb != null && pb.Length >= 12 &&
                           BitConverter.ToInt32(pb, 0) == 3 &&
                           BitConverter.ToInt32(pb, 8) == 900;
                });
                spRemoved += anim.Events.RemoveAll(e =>
                {
                    if (e.Type != 67) return false;
                    var pb = e.GetParameterBytes(tae.BigEndian);
                    return pb != null && pb.Length >= 4 &&
                           BitConverter.ToInt32(pb, 0) == 639208;
                });
                byte[] pb0 = new byte[16];
                BitConverter.GetBytes(3).CopyTo(pb0, 0);
                BitConverter.GetBytes(0f).CopyTo(pb0, 4);
                BitConverter.GetBytes(900).CopyTo(pb0, 8);
                pb0[12] = 6; pb0[13] = 0;
                BitConverter.GetBytes((short)0).CopyTo(pb0, 14);
                var ev0 = new TAE.Event(w.start, w.end, 0, 0, pb0, tae.BigEndian);
                ev0.Group = GetGroup(anim, 0);
                anim.Events.Add(ev0);
                guardAdded++;
                byte[] pb67 = new byte[16];
                BitConverter.GetBytes(639208).CopyTo(pb67, 0);
                var ev67 = new TAE.Event(w.start, w.end, 67, 0, pb67, tae.BigEndian);
                ev67.Group = GetGroup(anim, 67);
                anim.Events.Add(ev67);
                spAdded++;
                anim.Events = anim.Events.OrderBy(e => e.StartTime).ThenBy(e => e.Type).ToList();
                Console.WriteLine($"anim {w.anim}: guard flag + 639208 {w.start:F2}-{w.end:F2}");
            }
            foreach (var w in windows)
            {
                var anim = tae.Animations.FirstOrDefault(a => a.ID == w.anim)
                    ?? throw new Exception("P2 anim missing after patch " + w.anim);
                int guardCount = anim.Events.Count(e =>
                {
                    if (e.Type != 0) return false;
                    var pb = e.GetParameterBytes(tae.BigEndian);
                    return pb != null && pb.Length >= 12 &&
                           BitConverter.ToInt32(pb, 0) == 3 &&
                           BitConverter.ToInt32(pb, 8) == 900 &&
                           Math.Abs(e.StartTime - w.start) < 0.0005f &&
                           Math.Abs(e.EndTime - w.end) < 0.0005f;
                });
                int spCount = anim.Events.Count(e =>
                {
                    if (e.Type != 67) return false;
                    var pb = e.GetParameterBytes(tae.BigEndian);
                    return pb != null && pb.Length >= 4 &&
                           BitConverter.ToInt32(pb, 0) == 639208 &&
                           Math.Abs(e.StartTime - w.start) < 0.0005f &&
                           Math.Abs(e.EndTime - w.end) < 0.0005f;
                });
                if (guardCount != 1 || spCount != 1)
                    throw new Exception($"anim {w.anim} readback guard={guardCount} sp={spCount}");
                var jt86 = anim.Events
                    .Where(e =>
                    {
                        if (e.Type != 0) return false;
                        var pb = e.GetParameterBytes(tae.BigEndian);
                        return pb != null && pb.Length >= 4 && BitConverter.ToInt32(pb, 0) == 86;
                    })
                    .Select(e => e.StartTime)
                    .DefaultIfEmpty(float.MaxValue)
                    .Min();
                if (w.end >= jt86)
                    throw new Exception($"anim {w.anim} window end {w.end} >= JT86 {jt86}");
            }
            var trans = tae.Animations.FirstOrDefault(a => a.ID == 100003015)
                ?? throw new Exception("P2 3015 anim missing");
            bool transGuard = trans.Events.Any(e =>
            {
                if (e.Type != 0) return false;
                var pb = e.GetParameterBytes(tae.BigEndian);
                return pb != null && pb.Length >= 12 &&
                       BitConverter.ToInt32(pb, 0) == 3 &&
                       BitConverter.ToInt32(pb, 8) == 900;
            });
            if (transGuard) throw new Exception("P2 3015 must not have a guard flag");
            tae.Write(args[2]);
            Console.WriteLine($"s4b347: windows={windows.Length} guardAdded={guardAdded} spAdded={spAdded} guardRemoved={guardRemoved} spRemoved={spRemoved} anims={tae.Animations.Count}");
            Console.WriteLine($"wrote {args[2]} bytes={new FileInfo(args[2]).Length}");
            return;
        }
        if (args[0] == "s4b348")
        {
            // s4b348 <srcTae> <inTae> <outTae>
            // S4-B3.48: rebuild 224 SetTurnSpeed and JT7 hold windows for the
            // animations whose source 224 data has overlapping override slices
            // (positive-rate event overriding a longer zero-rate interval).
            if (args.Length < 4)
            {
                Console.WriteLine("usage: TaeBuild s4b348 <srcTae> <inTae> <outTae>");
                return;
            }
            var src = TAE.Read(File.ReadAllBytes(args[1]));
            var dst = TAE.Read(File.ReadAllBytes(args[2]));
            var targetIds = new long[] { 3009, 3021, 3044, 3050, 100003022, 100003029, 100003065 };
            TAE.EventGroup GetGroup(TAE.Animation anim, int gt)
            {
                var g = anim.EventGroups.FirstOrDefault(x => x.GroupType == gt);
                if (g == null) { g = new TAE.EventGroup(gt); anim.EventGroups.Add(g); }
                return g;
            }
            foreach (long aid in targetIds)
            {
                var sa = src.Animations.FirstOrDefault(a => a.ID == aid)
                    ?? throw new Exception("source anim missing " + aid);
                var da = dst.Animations.FirstOrDefault(a => a.ID == aid)
                    ?? throw new Exception("target anim missing " + aid);
                var srcEvs = new List<(float s, float e, float rate, int order)>();
                int order = 0;
                foreach (var ev in sa.Events.Where(e => e.Type == 224))
                {
                    var raw = ev.GetParameterBytes(false);
                    if (raw == null || raw.Length < 4) continue;
                    float rate = BitConverter.ToSingle(raw, 0);
                    if (ev.EndTime <= ev.StartTime + 1e-5f) continue;
                    srcEvs.Add((ev.StartTime, ev.EndTime, rate, order++));
                }
                if (srcEvs.Count == 0) throw new Exception("source 224 missing on " + aid);
                var xs = new SortedSet<float>();
                xs.Add(0f);
                foreach (var ev in srcEvs) { xs.Add(ev.s); xs.Add(ev.e); }
                var old224 = da.Events.Where(e => e.Type == 224).ToList();
                if (old224.Count > 0)
                {
                    xs.Add(old224.Min(e => e.StartTime));
                    xs.Add(old224.Max(e => e.EndTime));
                }
                var bounds = xs.OrderBy(x => x).ToList();
                var segs = new List<(float s, float e, float rate)>();
                for (int i = 0; i < bounds.Count - 1; i++)
                {
                    float s = bounds[i], e = bounds[i + 1];
                    if (e - s <= 1e-4f) continue;
                    float mid = (s + e) * 0.5f;
                    var active = srcEvs.Where(x => x.s <= mid + 1e-5f && mid <= x.e - 1e-5f).ToList();
                    float rate = 0f;
                    if (active.Count > 0)
                    {
                        var pos = active.Where(x => Math.Abs(x.rate) > 1e-4f).OrderBy(x => x.order).ToList();
                        rate = pos.Count > 0
                            ? pos[pos.Count - 1].rate
                            : active.OrderBy(x => x.order).Last().rate;
                    }
                    segs.Add((s, e, rate));
                }
                var merged = new List<(float s, float e, float rate)>();
                foreach (var seg in segs)
                {
                    if (merged.Count > 0 &&
                        Math.Abs(merged[merged.Count - 1].e - seg.s) < 1e-4f &&
                        Math.Abs(merged[merged.Count - 1].rate - seg.rate) < 1e-4f)
                        merged[merged.Count - 1] = (merged[merged.Count - 1].s, seg.e, seg.rate);
                    else
                        merged.Add(seg);
                }
                // remove old 224 and JT7 events; keep all other events untouched
                da.Events.RemoveAll(e => e.Type == 224);
                da.Events.RemoveAll(e =>
                {
                    if (e.Type != 0) return false;
                    var pb = e.GetParameterBytes(false);
                    return pb != null && pb.Length >= 4 && BitConverter.ToInt32(pb, 0) == 7;
                });
                var g224 = GetGroup(da, 224);
                var g0 = GetGroup(da, 0);
                int posCount = 0, zeroCount = 0;
                foreach (var seg in merged)
                {
                    byte[] pb224 = new byte[16];
                    BitConverter.GetBytes(seg.rate).CopyTo(pb224, 0);
                    pb224[4] = 0;
                    pb224[5] = 0xFF;
                    var ev224 = new TAE.Event(seg.s, seg.e, 224, 0, pb224, dst.BigEndian);
                    ev224.Group = g224;
                    da.Events.Add(ev224);
                    if (Math.Abs(seg.rate) > 1e-4f)
                    {
                        posCount++;
                    }
                    else
                    {
                        zeroCount++;
                        byte[] pbjt = new byte[16];
                        BitConverter.GetBytes(7).CopyTo(pbjt, 0);
                        BitConverter.GetBytes(0f).CopyTo(pbjt, 4);
                        BitConverter.GetBytes(-1).CopyTo(pbjt, 8);
                        pbjt[12] = 6;
                        var evjt = new TAE.Event(seg.s, seg.e, 0, 0, pbjt, dst.BigEndian);
                        evjt.Group = g0;
                        da.Events.Add(evjt);
                    }
                }
                da.Events = da.Events.OrderBy(e => e.StartTime).ThenBy(e => e.Type).ToList();
                // verify every source positive-rate interval is fully covered by
                // a matching positive-rate target segment.
                foreach (var p in srcEvs.Where(x => Math.Abs(x.rate) > 1e-4f))
                {
                    float covered = 0f;
                    foreach (var m in merged)
                    {
                        float os = Math.Max(p.s, m.s), oe = Math.Min(p.e, m.e);
                        if (oe > os + 1e-5f && Math.Abs(m.rate - p.rate) < 1e-3f) covered += oe - os;
                    }
                    if (covered < (p.e - p.s) - 0.002f)
                        throw new Exception($"anim {aid} positive turn window {p.s}-{p.e} rate={p.rate} only covered {covered}");
                }
                Console.WriteLine($"anim {aid}: segs={merged.Count} pos={posCount} jt7={zeroCount}");
            }
            dst.Write(args[3]);
            Console.WriteLine($"s4b348: targets={targetIds.Length} anims={dst.Animations.Count}");
            Console.WriteLine($"wrote {args[3]} bytes={new FileInfo(args[3]).Length}");
            return;
        }
        if (args[0] == "s4b353")
        {
            // s4b353 <inTae> <outTae>
            // S4-B3.53: P3 passive perfect-guard windows on 3055 (thunder) and
            // 3090 (Dragon Flash variant) recovery. Each window gets one type0
            // guard flag (3,0,900,6) and one type67 SpEffect 639208.
            if (args.Length < 3)
            {
                Console.WriteLine("usage: TaeBuild s4b353 <inTae> <outTae>");
                return;
            }
            var tae = TAE.Read(File.ReadAllBytes(args[1]));
            var windows = new (long anim, float start, float end)[]
            {
                (100003055, 1.90f, 3.00f),
                (100003090, 2.40f, 3.97f),
            };
            TAE.EventGroup GetGroup(TAE.Animation anim, int gt)
            {
                var g = anim.EventGroups.FirstOrDefault(x => x.GroupType == gt);
                if (g == null) { g = new TAE.EventGroup(gt); anim.EventGroups.Add(g); }
                return g;
            }
            int guardAdded = 0, spAdded = 0, guardRemoved = 0, spRemoved = 0;
            foreach (var w in windows)
            {
                var anim = tae.Animations.FirstOrDefault(a => a.ID == w.anim)
                    ?? throw new Exception("P3 anim not found " + w.anim);
                // Find last active hit end and earliest JT86 start for assertions.
                float lastActiveEnd = anim.Events
                    .Where(e => e.Type == 1)
                    .Select(e => e.EndTime)
                    .DefaultIfEmpty(-1f)
                    .Max();
                float jt86 = anim.Events
                    .Where(e =>
                    {
                        if (e.Type != 0) return false;
                        var pb = e.GetParameterBytes(tae.BigEndian);
                        return pb != null && pb.Length >= 4 && BitConverter.ToInt32(pb, 0) == 86;
                    })
                    .Select(e => e.StartTime)
                    .DefaultIfEmpty(float.MaxValue)
                    .Min();
                if (lastActiveEnd < 0f || jt86 == float.MaxValue)
                    throw new Exception($"anim {w.anim} missing active/JT86 (activeEnd={lastActiveEnd}, jt86={jt86})");
                if (w.start <= lastActiveEnd)
                    throw new Exception($"anim {w.anim} window start {w.start} <= active end {lastActiveEnd}");
                if (w.end >= jt86)
                    throw new Exception($"anim {w.anim} window end {w.end} >= JT86 {jt86}");
                guardRemoved += anim.Events.RemoveAll(e =>
                {
                    if (e.Type != 0) return false;
                    var pb = e.GetParameterBytes(tae.BigEndian);
                    return pb != null && pb.Length >= 12 &&
                           BitConverter.ToInt32(pb, 0) == 3 &&
                           BitConverter.ToInt32(pb, 8) == 900;
                });
                spRemoved += anim.Events.RemoveAll(e =>
                {
                    if (e.Type != 67) return false;
                    var pb = e.GetParameterBytes(tae.BigEndian);
                    return pb != null && pb.Length >= 4 &&
                           BitConverter.ToInt32(pb, 0) == 639208;
                });
                byte[] pb0 = new byte[16];
                BitConverter.GetBytes(3).CopyTo(pb0, 0);
                BitConverter.GetBytes(0f).CopyTo(pb0, 4);
                BitConverter.GetBytes(900).CopyTo(pb0, 8);
                pb0[12] = 6; pb0[13] = 0;
                BitConverter.GetBytes((short)0).CopyTo(pb0, 14);
                var ev0 = new TAE.Event(w.start, w.end, 0, 0, pb0, tae.BigEndian);
                ev0.Group = GetGroup(anim, 0);
                anim.Events.Add(ev0);
                guardAdded++;
                byte[] pb67 = new byte[16];
                BitConverter.GetBytes(639208).CopyTo(pb67, 0);
                var ev67 = new TAE.Event(w.start, w.end, 67, 0, pb67, tae.BigEndian);
                ev67.Group = GetGroup(anim, 67);
                anim.Events.Add(ev67);
                spAdded++;
                anim.Events = anim.Events.OrderBy(e => e.StartTime).ThenBy(e => e.Type).ToList();
                Console.WriteLine($"anim {w.anim}: guard flag + 639208 {w.start:F2}-{w.end:F2} (activeEnd={lastActiveEnd:F3}, jt86={jt86:F3})");
            }
            foreach (var w in windows)
            {
                var anim = tae.Animations.FirstOrDefault(a => a.ID == w.anim)
                    ?? throw new Exception("P3 anim missing after patch " + w.anim);
                int guardCount = anim.Events.Count(e =>
                {
                    if (e.Type != 0) return false;
                    var pb = e.GetParameterBytes(tae.BigEndian);
                    return pb != null && pb.Length >= 12 &&
                           BitConverter.ToInt32(pb, 0) == 3 &&
                           BitConverter.ToInt32(pb, 8) == 900 &&
                           Math.Abs(e.StartTime - w.start) < 0.0005f &&
                           Math.Abs(e.EndTime - w.end) < 0.0005f;
                });
                int spCount = anim.Events.Count(e =>
                {
                    if (e.Type != 67) return false;
                    var pb = e.GetParameterBytes(tae.BigEndian);
                    return pb != null && pb.Length >= 4 &&
                           BitConverter.ToInt32(pb, 0) == 639208 &&
                           Math.Abs(e.StartTime - w.start) < 0.0005f &&
                           Math.Abs(e.EndTime - w.end) < 0.0005f;
                });
                if (guardCount != 1 || spCount != 1)
                    throw new Exception($"anim {w.anim} readback guard={guardCount} sp={spCount}");
            }
            tae.Write(args[2]);
            Console.WriteLine($"s4b353: windows={windows.Length} guardAdded={guardAdded} spAdded={spAdded} guardRemoved={guardRemoved} spRemoved={spRemoved} anims={tae.Animations.Count}");
            Console.WriteLine($"wrote {args[2]} bytes={new FileInfo(args[2]).Length}");
            return;
        }
        if (args[0] == "info")
        {
            var bytes = File.ReadAllBytes(args[1]);
            var tae = TAE.Read(bytes);
            Console.WriteLine($"format={tae.Format} eventBank={tae.EventBank} id={tae.ID} skeleton='{tae.SkeletonName}' sib='{tae.SibName}' flags={tae.Flags?.Length} anims={tae.Animations.Count} animCount2={tae.AnimCount2Value}");
            int idx = 2;
            if (idx < args.Length && args[idx].EndsWith(".xml") && File.Exists(args[idx]))
            {
                try
                {
                    var tpl = TAE.Template.ReadXMLFile(args[idx]);
                    tae.ApplyTemplate(tpl, strict: false);
                    Console.WriteLine("template applied");
                }
                catch (Exception e) { Console.WriteLine("template apply error: " + e.Message); }
                idx++;
            }
            var ids = args.Skip(idx).Select(long.Parse).ToHashSet();
            foreach (var a in tae.Animations.Where(a => ids.Count == 0 || ids.Contains(a.ID)).OrderBy(a => a.ID))
            {
                string mh = a.MiniHeader == null ? "null" : a.MiniHeader.IsNullHeader ? "Null" : a.MiniHeader.Type.ToString();
                string extra = "";
                if (a.MiniHeader is TAE.Animation.AnimMiniHeader.Standard st) extra = $" imports={st.ImportsHKX} from={st.ImportHKXSourceAnimID} loop={st.IsLoopByDefault} delay={st.AllowDelayLoad}";
                else if (a.MiniHeader is TAE.Animation.AnimMiniHeader.ImportOtherAnim io) extra = $" importFrom={io.ImportFromAnimID} unk={io.Unknown}";
                Console.WriteLine($"ANIM {a.ID} mh={mh}{extra} file='{a.AnimFileName}' events={a.Events.Count} groups={a.EventGroups.Count}");
                foreach (var eg in a.Events.GroupBy(ev => ev.Type).OrderBy(g => g.Key))
                {
                    var e0 = eg.First();
                    Console.WriteLine($"    ev type={eg.Key} name='{e0.TypeName ?? "?"}' count={eg.Count()}");
                }
            }
            return;
        }
        Console.WriteLine("unknown cmd");
    }
}
