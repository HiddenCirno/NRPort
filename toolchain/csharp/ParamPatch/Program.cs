using System;
using System.IO;
using System.Linq;
using System.Text;
using Andre.Formats;
using SoulsFormats;

class Program
{
    static string DefDir = Environment.GetEnvironmentVariable("NR_PARAM_DEF_DIR") ?? "<NR_PARAM_DEF_DIR>";

    static Param LoadParam(BND4 bnd, string paramName, string defName)
    {
        string pn = paramName + ".param";
        string dn = defName + ".xml";
        var file = bnd.Files.FirstOrDefault(f => Path.GetFileName(f.Name) == pn);
        if (file == null) throw new Exception("param not found: " + pn);
        var p = Param.Read(file.Bytes);
        var def = PARAMDEF.XmlDeserialize(Path.Combine(DefDir, dn));
        p.ApplyParamdef(def);
        return p;
    }

    static void SaveParam(BND4 bnd, string paramName, Param p)
    {
        string pn = paramName + ".param";
        var file = bnd.Files.FirstOrDefault(f => Path.GetFileName(f.Name) == pn);
        if (file == null) throw new Exception("param not found: " + pn);
        // Nightreign param rows must stay sorted by ID; appending a clone to the end
        // makes lookup miss on rows such as NpcParam 63900000.
        p.Rows = p.Rows.OrderBy(r => r.ID).ToList();
        file.Bytes = p.Write();
        Console.WriteLine($"saved {pn} rows={p.Rows.Count} bytes={file.Bytes.Length}");
    }

    static void Set(Param.Row row, string field, object value)
    {
        var cell = row[field];
        if (cell == null) throw new Exception($"field not found: {field}");
        var c = cell.Value;
        var current = c.Value;
        if (current == null)
        {
            c.SetValue(value);
            return;
        }
        object converted;
        if (current is byte) converted = Convert.ToByte(value);
        else if (current is sbyte) converted = Convert.ToSByte(value);
        else if (current is short) converted = Convert.ToInt16(value);
        else if (current is ushort) converted = Convert.ToUInt16(value);
        else if (current is int) converted = Convert.ToInt32(value);
        else if (current is uint) converted = Convert.ToUInt32(value);
        else if (current is long) converted = Convert.ToInt64(value);
        else if (current is ulong) converted = Convert.ToUInt64(value);
        else if (current is float) converted = Convert.ToSingle(value);
        else if (current is bool) converted = Convert.ToBoolean(value);
        else if (current is byte[]) converted = (byte[])value;
        else converted = Convert.ChangeType(value, current.GetType());
        c.SetValue(converted);
        Console.WriteLine($"  {row.ID}.{field} = {converted}");
    }

    static Param.Row CloneRow(Param p, int srcId, int dstId, string dstName)
    {
        var src = p[srcId];
        if (src == null) throw new Exception($"source row not found: {srcId}");
        if (p[dstId] != null) throw new Exception($"target row already exists: {dstId}");
        var clone = new Param.Row(src, p) { ID = dstId, Name = dstName };
        p.AddRow(clone);
        return clone;
    }

    static string SdtGameParam = Environment.GetEnvironmentVariable("SEKIRO_GAMEPARAM") ?? "<SEKIRO_ROOT>/param/gameparam/gameparam.parambnd.dcx";
    static string SdtDefDir = Environment.GetEnvironmentVariable("SDT_PARAM_DEF_DIR") ?? "<SDT_PARAM_DEF_DIR>";

    static Param LoadSdtParam(BND4 srcBnd, string paramName, string defName)
    {
        string pn = paramName + ".param";
        string dn = defName + ".xml";
        var file = srcBnd.Files.FirstOrDefault(f => Path.GetFileName(f.Name) == pn);
        if (file == null) throw new Exception("source param not found: " + pn);
        var p = Param.Read(file.Bytes);
        var def = PARAMDEF.XmlDeserialize(Path.Combine(SdtDefDir, dn));
        p.ApplyParamdef(def);
        return p;
    }

    static void SetCore(Param.Row row, string field, object value, bool log)
    {
        var cell = row[field];
        if (cell == null) throw new Exception($"field not found: {field}");
        var c = cell.Value;
        var current = c.Value;
        if (current == null)
        {
            c.SetValue(value);
            if (log) Console.WriteLine($"  {row.ID}.{field} = {value}");
            return;
        }
        object converted;
        if (current is byte) converted = Convert.ToByte(value);
        else if (current is sbyte) converted = Convert.ToSByte(value);
        else if (current is short) converted = Convert.ToInt16(value);
        else if (current is ushort) converted = Convert.ToUInt16(value);
        else if (current is int) converted = Convert.ToInt32(value);
        else if (current is uint) converted = Convert.ToUInt32(value);
        else if (current is long) converted = Convert.ToInt64(value);
        else if (current is ulong) converted = Convert.ToUInt64(value);
        else if (current is float) converted = Convert.ToSingle(value);
        else if (current is double) converted = Convert.ToDouble(value);
        else if (current is bool) converted = Convert.ToBoolean(value);
        else if (current is byte[]) converted = (byte[])value;
        else converted = Convert.ChangeType(value, current.GetType());
        c.SetValue(converted);
        if (log) Console.WriteLine($"  {row.ID}.{field} = {converted}");
    }

    static void SetQuiet(Param.Row row, string field, object value)
    {
        SetCore(row, field, value, false);
    }

    static object GetSourceValue(Param.Row row, string field)
    {
        var cell = row[field];
        if (cell == null) return null;
        return cell.Value.Value;
    }

    static int GetSourceInt(Param.Row row, string field, int fallback = 0)
    {
        var v = GetSourceValue(row, field);
        if (v == null) return fallback;
        return Convert.ToInt32(v);
    }

    static Param.Row NewDefaultRow(Param p, int id, string name)
    {
        if (p[id] != null) throw new Exception($"target row already exists: {id}");
        var row = new Param.Row(id, name, p);
        foreach (var col in p.Columns)
        {
            if (col.Def.ArrayLength > 1) continue;
            var def = col.Def.Default;
            if (def == null || def is string || def is byte[]) continue;
            try { SetCore(row, col.Def.InternalName, def, false); }
            catch (Exception ex) { Console.WriteLine($"  default warn {id}.{col.Def.InternalName}: {ex.Message}"); }
        }
        p.AddRow(row);
        return row;
    }

    static void CopyMatchingFields(Param srcParam, Param.Row srcRow, Param dstParam, Param.Row dstRow)
    {
        int copied = 0;
        foreach (var col in dstParam.Columns)
        {
            string name = col.Def.InternalName;
            if (col.Def.ArrayLength > 1) continue;
            var sc = srcRow[name];
            if (sc == null) continue;
            var v = sc.Value.Value;
            if (v == null || v is byte[]) continue;
            var dc = dstRow[name];
            if (dc == null) continue;
            var cur = dc.Value.Value;
            if (cur is byte[] || cur is string) continue;
            try { SetCore(dstRow, name, v, false); copied++; }
            catch (Exception ex) { Console.WriteLine($"  copy skip {dstRow.ID}.{name}: {ex.Message}"); }
        }
        Console.WriteLine($"  copied {copied} common fields -> {dstRow.ID}");
    }

    static void PatchS4B315A(string baseReg, string outReg)
    {
        var bnd = SFUtil.DecryptNightreignRegulation(baseReg);
        var srcBnd = BND4.Read(SdtGameParam);
        var srcBeh = LoadSdtParam(srcBnd, "BehaviorParam", "BehaviorParam");
        var srcBullet = LoadSdtParam(srcBnd, "Bullet", "BulletParam");
        var srcAtk = LoadSdtParam(srcBnd, "AtkParam_Npc", "AtkParam");
        var srcSp = LoadSdtParam(srcBnd, "SpEffectParam", "SpEffect");
        var srcSpVfx = LoadSdtParam(srcBnd, "SpEffectVfxParam", "SpEffectVfx");

        int MapBulletId(int v) => v >= 54000000 && v < 54001000 ? v + 9900000 : v;
        int MapAtkId(int v) => v == 8 ? 6390008 : v == 54000270 ? 6390270 : v == 54000360 ? 6390360
            : throw new Exception($"unmapped atkId_Bullet: {v}");
        int MapBulletRef(int v)
        {
            if (v <= 0) return v;
            if (v >= 54000000 && v < 54001000) return v + 9900000;
            throw new Exception($"unmapped bullet ref: {v}");
        }
        var spMap = new Dictionary<int, int>
        {
            { 211000, 639318 }, { 9123, 639319 }, { 104002, 639320 },
            { 100392, 639321 }, { 107623, 639322 }
        };
        var spVfxMap = new Dictionary<int, int>
        {
            { 48100, 639330 }, { 4510, 639331 }, { 40010, 639332 },
            { 48010, 639333 }, { 9802, 639334 }
        };

        // BehaviorParam
        {
            var p = LoadParam(bnd, "BehaviorParam", "BehaviorParam");
            int[] judges = { 980, 981, 270, 275, 360 };
            foreach (int judge in judges)
            {
                int srcId = 254000000 + judge;
                int dstId = 200000000 + 63900 * 1000 + judge;
                var sr = srcBeh[srcId] ?? throw new Exception($"source BehaviorParam missing: {srcId}");
                var dr = NewDefaultRow(p, dstId, "");
                CopyMatchingFields(srcBeh, sr, p, dr);
                SetQuiet(dr, "variationId", 63900);
                SetQuiet(dr, "behaviorJudgeId", judge);
                SetQuiet(dr, "ezStateBehaviorType_old", 2);
                SetQuiet(dr, "refType", 1);
                SetQuiet(dr, "refId", 63900000 + judge);
                SetQuiet(dr, "category", 6);
                Console.WriteLine($"  + BehaviorParam {dstId} <- {srcId} refId={63900000 + judge}");
            }
            SaveParam(bnd, "BehaviorParam", p);
        }

        // Bullet
        {
            var p = LoadParam(bnd, "Bullet", "Bullet");
            int[] srcIds = { 54000980, 54000981, 54000270, 54000271, 54000272,
                54000273, 54000274, 54000275, 54000360, 54000361, 54000362 };
            foreach (int srcId in srcIds)
            {
                var sr = srcBullet[srcId] ?? throw new Exception($"source Bullet missing: {srcId}");
                int dstId = MapBulletId(srcId);
                var dr = NewDefaultRow(p, dstId, "");
                CopyMatchingFields(srcBullet, sr, p, dr);
                int atk = GetSourceInt(sr, "atkId_Bullet", -1);
                if (atk > 0) SetQuiet(dr, "atkId_Bullet", MapAtkId(atk));
                SetQuiet(dr, "HitBulletID", MapBulletRef(GetSourceInt(sr, "HitBulletID", -1)));
                SetQuiet(dr, "intervalCreateBulletId", MapBulletRef(GetSourceInt(sr, "intervalCreateBulletId", -1)));
                for (int i = 0; i <= 4; i++)
                {
                    string fld = "spEffectId" + i;
                    int sp = GetSourceInt(sr, fld, -1);
                    if (sp > 0)
                    {
                        if (!spMap.TryGetValue(sp, out int mapped)) throw new Exception($"unmapped {fld}: {sp}");
                        SetQuiet(dr, fld, mapped);
                    }
                }
                int pen = GetSourceInt(sr, "isPenetrate", 0);
                SetQuiet(dr, "isPenetrateChr", pen);
                SetQuiet(dr, "isPenetrateObj", pen);
                int mat = Math.Max(GetSourceInt(sr, "Material_AttackMaterial_forSfx", 0),
                    GetSourceInt(sr, "Material_AttackMaterial_forSe", 0));
                if (mat > 0) SetQuiet(dr, "Material_AttackMaterial", mat);
                Console.WriteLine($"  + Bullet {dstId} <- {srcId}");
            }
            SaveParam(bnd, "Bullet", p);
        }

        // AtkParam_Npc
        {
            var p = LoadParam(bnd, "AtkParam_Npc", "AtkParam");
            var atkRows = new (int src, int dst)[] { (8, 6390008), (54000270, 6390270), (54000360, 6390360) };
            foreach (var (srcId, dstId) in atkRows)
            {
                var sr = srcAtk[srcId] ?? throw new Exception($"source AtkParam_Npc missing: {srcId}");
                var dr = NewDefaultRow(p, dstId, "");
                CopyMatchingFields(srcAtk, sr, p, dr);
                if (srcId == 54000270)
                {
                    SetQuiet(dr, "guardRangeType", 1);
                    var kb = GetSourceValue(sr, "knockbackDist_DirectHit");
                    if (kb != null) SetQuiet(dr, "knockbackDist", kb);
                }
                // Do not map Sekiro posture/deflect values to NR atkSa_JustGuard;
                // NR poise thresholds are different and 30 breaks Isshin in ~2-3 deflects.
                Console.WriteLine($"  + AtkParam_Npc {dstId} <- {srcId}");
            }
            SaveParam(bnd, "AtkParam_Npc", p);
        }

        // SpEffectParam
        {
            var p = LoadParam(bnd, "SpEffectParam", "SpEffectParam");
            foreach (var kv in spMap)
            {
                var sr = srcSp[kv.Key] ?? throw new Exception($"source SpEffectParam missing: {kv.Key}");
                var dr = NewDefaultRow(p, kv.Value, "");
                CopyMatchingFields(srcSp, sr, p, dr);
                foreach (var fld in new[] { "vfxId", "vfxId1", "vfxId2", "vfxId3", "vfxId4", "vfxId5", "vfxId6", "vfxId7" })
                {
                    int old = GetSourceInt(sr, fld, -1);
                    if (old > 0 && spVfxMap.TryGetValue(old, out int mapped))
                        SetQuiet(dr, fld, mapped);
                }
                Console.WriteLine($"  + SpEffectParam {kv.Value} <- {kv.Key}");
            }
            SaveParam(bnd, "SpEffectParam", p);
        }

        // SpEffectVfxParam
        {
            var p = LoadParam(bnd, "SpEffectVfxParam", "SpEffectVfxParam");
            foreach (var kv in spVfxMap)
            {
                var sr = srcSpVfx[kv.Key] ?? throw new Exception($"source SpEffectVfxParam missing: {kv.Key}");
                var dr = NewDefaultRow(p, kv.Value, "");
                CopyMatchingFields(srcSpVfx, sr, p, dr);
                Console.WriteLine($"  + SpEffectVfxParam {kv.Value} <- {kv.Key}");
            }
            SaveParam(bnd, "SpEffectVfxParam", p);
        }

        SFUtil.EncryptNightreignRegulation(outReg, bnd);
        Console.WriteLine($"wrote {outReg} bytes={new FileInfo(outReg).Length}");
    }

    static void PatchS4B315B(string baseReg, string outReg)
    {
        var bnd = SFUtil.DecryptNightreignRegulation(baseReg);
        const int DebugFx = 30200; // f000030200.fxr exists in NR common effects

        // SpEffectVfxParam: point missing FXR references to existing NR FXR.
        {
            var p = LoadParam(bnd, "SpEffectVfxParam", "SpEffectVfxParam");
            var edits = new (int id, string field)[]
            {
                (639330, "initSfxId"),
                (639332, "midstSfxId"),
                (639333, "initSfxId"),
            };
            foreach (var (id, field) in edits)
            {
                var row = p[id] ?? throw new Exception($"SpEffectVfxParam {id} missing");
                Console.WriteLine($"  SpEffectVfxParam {id}.{field}: {GetSourceValue(row, field)} -> {DebugFx}");
                Set(row, field, DebugFx);
            }
            SaveParam(bnd, "SpEffectVfxParam", p);
        }

        // Bullet: make all self-owned bullets visibly carry the debug FXR.
        {
            var p = LoadParam(bnd, "Bullet", "Bullet");
            int[] ids = { 63900980, 63900981, 63900270, 63900271, 63900272,
                63900273, 63900274, 63900275, 63900360, 63900361, 63900362 };
            foreach (int id in ids)
            {
                var row = p[id] ?? throw new Exception($"Bullet {id} missing");
                foreach (string f in new[] { "sfxId_Bullet", "sfxId_Hit", "sfxId_Flick" })
                {
                    Console.WriteLine($"  Bullet {id}.{f}: {GetSourceValue(row, f)} -> {DebugFx}");
                    Set(row, f, DebugFx);
                }
            }
            SaveParam(bnd, "Bullet", p);
        }

        SFUtil.EncryptNightreignRegulation(outReg, bnd);
        Console.WriteLine($"wrote {outReg} bytes={new FileInfo(outReg).Length}");
    }

    static void PatchS4B315C(string baseReg, string outReg)
    {
        // Dev-only: retarget reachable dummy-bullet judges to real damage bullets
        // for one validation build. 980 (3003/3026) -> judge 270; 981 (3005) -> judge 360.
        var bnd = SFUtil.DecryptNightreignRegulation(baseReg);
        var p = LoadParam(bnd, "BehaviorParam", "BehaviorParam");
        var edits = new (int id, int refId)[]
        {
            (263900980, 63900270),
            (263900981, 63900360),
        };
        foreach (var (id, refId) in edits)
        {
            var row = p[id] ?? throw new Exception($"BehaviorParam {id} missing");
            Console.WriteLine($"  BehaviorParam {id}.refId: {GetSourceValue(row, "refId")} -> {refId}");
            Set(row, "refId", refId);
        }
        SaveParam(bnd, "BehaviorParam", p);
        SFUtil.EncryptNightreignRegulation(outReg, bnd);
        Console.WriteLine($"wrote {outReg} bytes={new FileInfo(outReg).Length}");
    }

    static void ResetRowDefaults(Param p, Param.Row row)
    {
        foreach (var col in p.Columns)
        {
            if (col.Def.ArrayLength > 1) continue;
            var def = col.Def.Default;
            if (def == null || def is string || def is byte[]) continue;
            try { SetCore(row, col.Def.InternalName, def, false); } catch { }
        }
    }

    static void PatchS4B316A(string baseReg, string outReg)
    {
        var bnd = SFUtil.DecryptNightreignRegulation(baseReg);
        var srcBnd = BND4.Read(SdtGameParam);
        var srcAtk = LoadSdtParam(srcBnd, "AtkParam_Npc", "AtkParam");

        // SpEffectVfxParam: restore source VFX via self-owned 900xxx FXRs.
        {
            var p = LoadParam(bnd, "SpEffectVfxParam", "SpEffectVfxParam");
            var edits = new (int id, string field, int val)[]
            {
                (639330, "initSfxId", 900600035),
                (639332, "midstSfxId", 900003012),
                (639333, "initSfxId", 900003013),
            };
            foreach (var (id, field, val) in edits)
            {
                var row = p[id] ?? throw new Exception($"SpEffectVfxParam {id} missing");
                Console.WriteLine($"  SpEffectVfxParam {id}.{field}: {GetSourceValue(row, field)} -> {val}");
                Set(row, field, val);
            }
            SaveParam(bnd, "SpEffectVfxParam", p);
        }

        // Bullet SFX: restore source 654003/4/5 via self-owned 900654xxx FXRs.
        {
            var p = LoadParam(bnd, "Bullet", "Bullet");
            void SetBulletSfx(int id, string field, int val)
            {
                var row = p[id] ?? throw new Exception($"Bullet {id} missing");
                Console.WriteLine($"  Bullet {id}.{field}: {GetSourceValue(row, field)} -> {val}");
                Set(row, field, val);
            }
            SetBulletSfx(63900270, "sfxId_Bullet", 900654003);
            SetBulletSfx(63900271, "sfxId_Bullet", 900654003);
            SetBulletSfx(63900271, "sfxId_Hit", 900654004);
            SetBulletSfx(63900271, "sfxId_Flick", 900654004);
            SetBulletSfx(63900274, "sfxId_Bullet", 900654005);
            SaveParam(bnd, "Bullet", p);
        }

        // AtkParam_Npc 6390240 (3044 Dragon Flash) from source 54000240.
        {
            var p = LoadParam(bnd, "AtkParam_Npc", "AtkParam");
            var dr = p[6390240] ?? throw new Exception("AtkParam_Npc 6390240 missing");
            var sr = srcAtk[54000240] ?? throw new Exception("source AtkParam_Npc 54000240 missing");
            ResetRowDefaults(p, dr);
            CopyMatchingFields(srcAtk, sr, p, dr);
            var kb = GetSourceValue(sr, "knockbackDist_DirectHit");
            if (kb != null) SetQuiet(dr, "knockbackDist", kb);
            // atkSa_JustGuard intentionally left at NR default (do not map source posture).
            Console.WriteLine("  AtkParam_Npc 6390240 <- source 54000240 remapped");
            SaveParam(bnd, "AtkParam_Npc", p);
        }

        SFUtil.EncryptNightreignRegulation(outReg, bnd);
        Console.WriteLine($"wrote {outReg} bytes={new FileInfo(outReg).Length}");
    }

    static void PatchS4B316C(string baseReg, string outReg)
    {
        var bnd = SFUtil.DecryptNightreignRegulation(baseReg);
        var srcBnd = BND4.Read(SdtGameParam);
        var srcAtk = LoadSdtParam(srcBnd, "AtkParam_Npc", "AtkParam");

        // Every AttackBehavior judge present in the current c6390 TAE (47 existing +
        // judge 280 used by 3104 which was missing both BehaviorParam and Atk rows).
        int[] judges = { 10, 11, 12, 13, 14, 15, 16, 20, 30, 31, 40, 41, 42, 50, 51,
            80, 90, 100, 110, 120, 130, 131, 132, 135, 136, 150, 160, 161, 162,
            170, 180, 200, 220, 230, 240, 260, 280, 291, 320, 321, 351, 352,
            390, 400, 511, 710, 711, 940 };

        {
            var bp = LoadParam(bnd, "BehaviorParam", "BehaviorParam");
            if (bp[263900280] == null)
            {
                var row = CloneRow(bp, 263900240, 263900280, "");
                SetQuiet(row, "variationId", 63900);
                SetQuiet(row, "behaviorJudgeId", 280);
                SetQuiet(row, "refId", 6390280);
                Console.WriteLine("  BehaviorParam 263900280 added (clone 263900240)");
            }
            SaveParam(bnd, "BehaviorParam", bp);
        }

        {
            var p = LoadParam(bnd, "AtkParam_Npc", "AtkParam");
            int remapped = 0, added = 0, missingSrc = 0;
            foreach (int judge in judges)
            {
                int srcId = 54000000 + judge;
                int dstId = 6390000 + judge;
                var sr = srcAtk[srcId];
                if (sr == null)
                {
                    Console.WriteLine($"  WARN source AtkParam_Npc {srcId} missing");
                    missingSrc++;
                    continue;
                }
                var dr = p[dstId];
                if (dr == null)
                {
                    dr = NewDefaultRow(p, dstId, "");
                    added++;
                }
                ResetRowDefaults(p, dr);
                CopyMatchingFields(srcAtk, sr, p, dr);
                var kb = GetSourceValue(sr, "knockbackDist_DirectHit");
                if (kb != null) SetQuiet(dr, "knockbackDist", kb);
                // atkSa_JustGuard intentionally left at NR default (do not map source posture).
                remapped++;
            }
            Console.WriteLine($"AtkParam_Npc remapped judges={remapped} added={added} missingSrc={missingSrc}");
            SaveParam(bnd, "AtkParam_Npc", p);
        }

        SFUtil.EncryptNightreignRegulation(outReg, bnd);
        Console.WriteLine($"wrote {outReg} bytes={new FileInfo(outReg).Length}");
    }

    static void PatchS4B316D(string baseReg, string outReg)
    {
        var bnd = SFUtil.DecryptNightreignRegulation(baseReg);
        var p = LoadParam(bnd, "AtkParam_Npc", "AtkParam");
        int total = 0, reset = 0;
        foreach (var row in p.Rows)
        {
            if (row.ID < 6390000 || row.ID >= 6391000) continue;
            total++;
            var cell = row["atkSa_JustGuard"];
            if (cell == null) continue;
            var raw = cell.Value.Value;
            int cur = raw == null ? 0 : Convert.ToInt32(raw);
            if (cur != 0)
            {
                SetQuiet(row, "atkSa_JustGuard", 0);
                reset++;
            }
        }
        Console.WriteLine($"AtkParam_Npc 6390xxx rows={total} atkSa_JustGuard reset_to_0={reset}");
        SaveParam(bnd, "AtkParam_Npc", p);
        SFUtil.EncryptNightreignRegulation(outReg, bnd);
        Console.WriteLine($"wrote {outReg} bytes={new FileInfo(outReg).Length}");
    }

    static void PatchS4B316E(string baseReg, string outReg)
    {
        // Low deflect poise damage (integer 2, s16 cannot hold fractions) and
        // raise Isshin base toughness to 150 so NR poise and Sekiro-like deflect
        // pressure can coexist. Based on B3.16c so the 48 originally-nonzero rows
        // are known; rows with source 0 stay 0.
        var bnd = SFUtil.DecryptNightreignRegulation(baseReg);
        var p = LoadParam(bnd, "AtkParam_Npc", "AtkParam");
        int total = 0, low = 0;
        foreach (var row in p.Rows)
        {
            if (row.ID < 6390000 || row.ID >= 6391000) continue;
            total++;
            var cell = row["atkSa_JustGuard"];
            if (cell == null) continue;
            var raw = cell.Value.Value;
            int cur = raw == null ? 0 : Convert.ToInt32(raw);
            if (cur != 0)
            {
                SetQuiet(row, "atkSa_JustGuard", 2);
                low++;
            }
        }
        Console.WriteLine($"AtkParam_Npc 6390xxx rows={total} atkSa_JustGuard nonzero_to_2={low}");
        SaveParam(bnd, "AtkParam_Npc", p);

        var np = LoadParam(bnd, "NpcParam", "NpcParam");
        var boss = np[63900000] ?? throw new Exception("NpcParam 63900000 missing");
        SetQuiet(boss, "toughness", 150);
        Console.WriteLine("NpcParam 63900000 toughness=150");
        SaveParam(bnd, "NpcParam", np);

        SFUtil.EncryptNightreignRegulation(outReg, bnd);
        Console.WriteLine($"wrote {outReg} bytes={new FileInfo(outReg).Length}");
    }


    static void PatchS4B337(string baseReg, string outReg)
    {
        // P1->P2 phase switch + P2 judge rows + weapon group masks.
        var bnd = SFUtil.DecryptNightreignRegulation(baseReg);
        var srcBnd = BND4.Read(SdtGameParam);
        var srcAtk = LoadSdtParam(srcBnd, "AtkParam_Npc", "AtkParam");
        var srcBeh = LoadSdtParam(srcBnd, "BehaviorParam", "BehaviorParam");
        var srcBullet = LoadSdtParam(srcBnd, "Bullet", "BulletParam");

        // S4-B3.42: source bullet ID mapping.
        // Bullet rows: 54000xxx -> 63900xxx (+9,900,000); source dangling
        // 54010632 (absent from Sekiro gameparam too) -> 63910632.
        int MapBulletId(int v)
        {
            if (v <= 0) return v;
            if (v >= 54000000) return v + 9900000;
            throw new Exception($"unmapped bullet id: {v}");
        }
        // AtkParam_Npc rows referenced by atkId_Bullet: source 8 -> 6390008
        // (existing dummy), 54000xxx -> 6390xxx (same convention as P1 270/360).
        int MapBulletAtk(int v)
        {
            if (v <= 0) return v;
            if (v == 8) return 6390008;
            if (v >= 54000000 && v < 54001000) return 6390000 + (v - 54000000);
            throw new Exception($"unmapped bullet atkId: {v}");
        }
        int MapBulletSfx(int v) => v > 0 ? 900000000 + v : v;
        var bulletSpMap = new Dictionary<int, int>
        {
            { 211000, 639318 }, { 104002, 639320 }, { 100392, 639321 }, { 107623, 639322 }
        };
        // S4-B3.43: AtkParam spEffectId source -> Isshin-owned custom token.
        var atkSpMap = new Dictionary<int, int>
        {
            { 3540081, 639347 }
        };

        // SpEffectParam: 639340 phase switch + 639341..639345 P2 tokens/super armor.
        {
            var p = LoadParam(bnd, "SpEffectParam", "SpEffectParam");
            // 639340 clone of animation-offset row 5401 with source 200031 semantics.
            var sw = CloneRow(p, 5401, 639340, "Isshin P1->P2 Animation Offset 100");
            SetQuiet(sw, "animIdOffset", 100000000);
            SetQuiet(sw, "stateInfo", 271);
            SetQuiet(sw, "spCategory", 100);
            SetQuiet(sw, "categoryPriority", 3);
            SetQuiet(sw, "effectEndurance", -1f);
            Console.WriteLine("  + SpEffectParam 639340 <- 5401 (animIdOffset=100000000)");
            foreach (var (id, name, stateInfo) in new (int, string, int)[]
            {
                (639341, "Isshin P2 Token 3540050", 0),
                (639342, "Isshin P2 Token 3540080", 0),
                (639343, "Isshin P2 Token 3540060", 0),
                (639344, "Isshin P2 Token 400240", 0), // S4-B3.39: 917 triggered NR Event20000 (5s idle) on P2 attacks
                (639346, "Isshin P2 Rebuilt Source 5900 (behaviorRef 1000060 marker)", 0),
            })
            {
                var r = CloneRow(p, 639300, id, name);
                SetQuiet(r, "effectEndurance", 0f);
                SetQuiet(r, "animIdOffset", -1);
                SetQuiet(r, "spCategory", 0);
                SetQuiet(r, "categoryPriority", 0);
                SetQuiet(r, "stateInfo", stateInfo);
                SetQuiet(r, "applyIdOnKillSp", -1);
                Console.WriteLine($"  + SpEffectParam {id} ({name}) stateInfo={stateInfo}");
            }
            {
                // S4-B3.41: rebuild source Sekiro 5900 (blank marker + behaviorRefId 1000060,
                // which NR SpEffectParam lacks) into custom namespace; NR native 5900
                // triggers Event20000/5s on P2 attacks. Keep source target flags.
                var r = p[639346] ?? throw new Exception("639346 missing");
                foreach (var fn in new[] { "effectEndurance", "behaviorId", "animIdOffset", "replaceSpEffectId", "cycleOccurrenceSpEffectId", "atkOccurrenceSpEffectId" })
                    if (fn == "effectEndurance") SetQuiet(r, fn, 0f);
                    else SetQuiet(r, fn, -1);
                foreach (var fn in new[] { "effectTargetSelf", "effectTargetFriend", "effectTargetEnemy", "effectTargetPlayer", "effectTargetAI", "effectTargetLive", "effectTargetGhost", "effectTargetSelfTarget" })
                    SetQuiet(r, fn, 1);
                Console.WriteLine("  + SpEffectParam 639346 rebuilt source 5900 marker (behaviorRefId 1000060 not in NR def)");
            }
            {
                // S4-B3.43: rebuild source 3540081 (blank target marker applied by
                // AtkParam 54000580 / 3015). P2 Lua observes TARGET_ENE_0 639347 and
                // maps it back to source 3540081 to trigger the 3013 follow-up.
                var r = CloneRow(p, 639300, 639347, "Isshin P2 Target Token 3540081");
                SetQuiet(r, "effectEndurance", 0f);
                SetQuiet(r, "animIdOffset", -1);
                SetQuiet(r, "spCategory", 0);
                SetQuiet(r, "categoryPriority", 0);
                SetQuiet(r, "stateInfo", 0);
                SetQuiet(r, "applyIdOnKillSp", -1);
                foreach (var fn in new[] { "effectTargetSelf", "effectTargetFriend", "effectTargetEnemy", "effectTargetPlayer", "effectTargetAI", "effectTargetLive", "effectTargetGhost", "effectTargetAttacker", "effectTargetOpposeTarget", "effectTargetFriendlyTarget", "effectTargetSelfTarget" })
                    SetQuiet(r, fn, 1);
                Console.WriteLine("  + SpEffectParam 639347 (source 3540081 target marker)");
            }
            {
                var r = CloneRow(p, 639300, 639345, "Isshin Transition Super Armor");
                SetQuiet(r, "effectEndurance", 7.6f);
                SetQuiet(r, "animIdOffset", -1);
                SetQuiet(r, "spCategory", 0);
                SetQuiet(r, "categoryPriority", 0);
                SetQuiet(r, "stateInfo", 0);
                SetQuiet(r, "applyIdOnKillSp", -1);
                SetQuiet(r, "changeSuperArmorPoint", 9999f);
                SetQuiet(r, "saReceiveDamageRate", 0f);
                Console.WriteLine("  + SpEffectParam 639345 (transition super armor 7.6s)");
            }
            SaveParam(bnd, "SpEffectParam", p);
        }

        int[] judges = { 500, 501, 502, 503, 510, 511, 512, 520, 521, 530, 542, 543,
            550, 560, 561, 580, 590, 591, 600, 601, 610, 620, 640, 641, 642, 643,
            644, 650, 651, 660, 661, 670, 671, 680, 690, 700, 750, 760, 941 };

        // BehaviorParam rows for P2 judges.
        {
            var bp = LoadParam(bnd, "BehaviorParam", "BehaviorParam");
            foreach (int judge in judges)
            {
                int dstId = 263900000 + judge;
                if (bp[dstId] != null) { Console.WriteLine($"  = BehaviorParam {dstId} exists; skip"); continue; }
                var row = CloneRow(bp, 263900010, dstId, "");
                SetQuiet(row, "variationId", 63900);
                SetQuiet(row, "behaviorJudgeId", judge);
                SetQuiet(row, "refId", 6390000 + judge);
                var sbr = srcBeh[254000000 + judge];
                if (sbr != null) SetQuiet(row, "category", GetSourceInt(sbr, "category", 6));
            }
            SaveParam(bnd, "BehaviorParam", bp);
            Console.WriteLine($"  + BehaviorParam rows={judges.Length}");
        }

        // AtkParam_Npc rows from source 54000judge (same rules as B3.16c/16e).
        {
            var p = LoadParam(bnd, "AtkParam_Npc", "AtkParam");
            int added = 0;
            foreach (int judge in judges)
            {
                int srcId = 54000000 + judge;
                int dstId = 6390000 + judge;
                var sr = srcAtk[srcId] ?? throw new Exception($"source AtkParam_Npc missing: {srcId}");
                if (p[dstId] != null) { Console.WriteLine($"  = AtkParam_Npc {dstId} exists; skip"); continue; }
                var dr = NewDefaultRow(p, dstId, "");
                ResetRowDefaults(p, dr);
                CopyMatchingFields(srcAtk, sr, p, dr);
                var kb = GetSourceValue(sr, "knockbackDist_DirectHit");
                if (kb != null) SetQuiet(dr, "knockbackDist", kb);
                int deflectStam = GetSourceInt(sr, "repelLostStamDamage_Attacker", 0);
                SetQuiet(dr, "atkSa_JustGuard", deflectStam != 0 ? 2 : 0);
                for (int i = 0; i <= 4; i++)
                {
                    string fld = "spEffectId" + i;
                    int sp = GetSourceInt(sr, fld, 0);
                    if (sp > 0 && atkSpMap.TryGetValue(sp, out int mappedSp))
                    {
                        SetQuiet(dr, fld, mappedSp);
                        Console.WriteLine($"  AtkParam_Npc {dstId}.{fld}: {sp} -> {mappedSp}");
                    }
                }
                added++;
            }
            SaveParam(bnd, "AtkParam_Npc", p);
            Console.WriteLine($"  + AtkParam_Npc rows={added}");
        }

        // S4-B3.42: P2 bullet judges -> BehaviorParam rows referencing Bullet rows.
        // 980 already exists from P1; 681 references source Bullet 54000250.
        {
            var bp = LoadParam(bnd, "BehaviorParam", "BehaviorParam");
            var bulletJudges = new (int judge, int srcRef)[]
            {
                (631, 54000631), (681, 54000250),
                (691, 54000691), (692, 54000692), (693, 54000693), (694, 54000694),
                (800, 54000800), (810, 54000810), (811, 54000811),
                (812, 54000812), (813, 54000813),
                (986, 54000986), (987, 54000987),
            };
            int added = 0;
            foreach (var (judge, srcRef) in bulletJudges)
            {
                int dstId = 263900000 + judge;
                if (bp[dstId] != null) { Console.WriteLine($"  = BehaviorParam {dstId} exists; skip"); continue; }
                int srcId = 254000000 + judge;
                var sr = srcBeh[srcId] ?? throw new Exception($"source BehaviorParam missing: {srcId}");
                var dr = NewDefaultRow(bp, dstId, "");
                CopyMatchingFields(srcBeh, sr, bp, dr);
                SetQuiet(dr, "variationId", 63900);
                SetQuiet(dr, "behaviorJudgeId", judge);
                SetQuiet(dr, "ezStateBehaviorType_old", 2);
                SetQuiet(dr, "refType", GetSourceInt(sr, "refType", 1));
                SetQuiet(dr, "refId", MapBulletId(srcRef));
                SetQuiet(dr, "category", GetSourceInt(sr, "category", 6));
                Console.WriteLine($"  + BehaviorParam {dstId} <- {srcId} refId={MapBulletId(srcRef)} category={GetSourceInt(sr, "category", 6)}");
                added++;
            }
            SaveParam(bnd, "BehaviorParam", bp);
            Console.WriteLine($"  + BehaviorParam bullet rows={added}");
        }

        // S4-B3.42: Bullet rows (full HitBulletID/intervalCreateBulletId closure).
        {
            var p = LoadParam(bnd, "Bullet", "Bullet");
            int[] srcIds = { 54000630, 54000631, 54000632, 54000635, 54000639,
                54000250, 54000251, 54000253,
                54000691, 54000692, 54000693, 54000694,
                54000800, 54000801, 54000810, 54000811, 54000812, 54000813,
                54000986, 54000987 };
            int added = 0;
            foreach (int srcId in srcIds)
            {
                int dstId = MapBulletId(srcId);
                if (p[dstId] != null) { Console.WriteLine($"  = Bullet {dstId} exists; skip"); continue; }
                var sr = srcBullet[srcId] ?? throw new Exception($"source Bullet missing: {srcId}");
                var dr = NewDefaultRow(p, dstId, "");
                CopyMatchingFields(srcBullet, sr, p, dr);
                int atk = GetSourceInt(sr, "atkId_Bullet", -1);
                SetQuiet(dr, "atkId_Bullet", MapBulletAtk(atk));
                SetQuiet(dr, "HitBulletID", MapBulletId(GetSourceInt(sr, "HitBulletID", -1)));
                SetQuiet(dr, "intervalCreateBulletId", MapBulletId(GetSourceInt(sr, "intervalCreateBulletId", -1)));
                foreach (string fld in new[] { "sfxId_Bullet", "sfxId_Hit", "sfxId_Flick", "sfxId_ForceErase" })
                    SetQuiet(dr, fld, MapBulletSfx(GetSourceInt(sr, fld, -1)));
                for (int i = 0; i <= 4; i++)
                {
                    string fld = "spEffectId" + i;
                    int sp = GetSourceInt(sr, fld, -1);
                    if (sp > 0)
                    {
                        if (!bulletSpMap.TryGetValue(sp, out int mapped))
                            throw new Exception($"unmapped bullet {srcId}.{fld}: {sp}");
                        SetQuiet(dr, fld, mapped);
                    }
                    else SetQuiet(dr, fld, sp);
                }
                int pen = GetSourceInt(sr, "isPenetrate", 0);
                SetQuiet(dr, "isPenetrateChr", pen);
                SetQuiet(dr, "isPenetrateObj", pen);
                int mat = Math.Max(GetSourceInt(sr, "Material_AttackMaterial_forSfx", 0),
                    GetSourceInt(sr, "Material_AttackMaterial_forSe", 0));
                if (mat > 0) SetQuiet(dr, "Material_AttackMaterial", mat);
                Console.WriteLine($"  + Bullet {dstId} <- {srcId} atk={MapBulletAtk(atk)} hit={MapBulletId(GetSourceInt(sr, "HitBulletID", -1))} interval={MapBulletId(GetSourceInt(sr, "intervalCreateBulletId", -1))}");
                added++;
            }
            SaveParam(bnd, "Bullet", p);
            Console.WriteLine($"  + Bullet rows={added}");
        }

        // S4-B3.42: AtkParam_Npc rows for bullet payloads (54000xxx -> 6390xxx).
        {
            var p = LoadParam(bnd, "AtkParam_Npc", "AtkParam");
            int[] srcIds = { 54000692, 54000800, 54000801, 54000810, 54000811, 54000812, 54000813 };
            int added = 0;
            foreach (int srcId in srcIds)
            {
                int dstId = MapBulletAtk(srcId);
                if (p[dstId] != null) { Console.WriteLine($"  = AtkParam_Npc {dstId} exists; skip"); continue; }
                var sr = srcAtk[srcId] ?? throw new Exception($"source AtkParam_Npc missing: {srcId}");
                var dr = NewDefaultRow(p, dstId, "");
                ResetRowDefaults(p, dr);
                CopyMatchingFields(srcAtk, sr, p, dr);
                var kb = GetSourceValue(sr, "knockbackDist_DirectHit");
                if (kb != null) SetQuiet(dr, "knockbackDist", kb);
                int deflectStam = GetSourceInt(sr, "repelLostStamDamage_Attacker", 0);
                SetQuiet(dr, "atkSa_JustGuard", deflectStam != 0 ? 2 : 0);
                Console.WriteLine($"  + AtkParam_Npc bullet {dstId} <- {srcId}");
                added++;
            }
            SaveParam(bnd, "AtkParam_Npc", p);
            Console.WriteLine($"  + AtkParam_Npc bullet rows={added}");
        }

        // NpcParam modelDispMask alignment with source 54000000: 0=1,1=0,2..11=1,20=1.
        {
            var np = LoadParam(bnd, "NpcParam", "NpcParam");
            var boss = np[63900000] ?? throw new Exception("NpcParam 63900000 missing");
            for (int i = 0; i < 32; i++)
            {
                byte v = (byte)((i == 0 || (i >= 2 && i <= 11) || i == 20) ? 1 : 0);
                SetQuiet(boss, "modelDispMask" + i, v);
            }
            SaveParam(bnd, "NpcParam", np);
            Console.WriteLine("  NpcParam 63900000 modelDispMask aligned (0,2..11,20=1)");
        }

        SFUtil.EncryptNightreignRegulation(outReg, bnd);
        Console.WriteLine($"wrote {outReg} bytes={new FileInfo(outReg).Length}");
    }

    static void PatchS4B320(string baseReg, string outReg)
    {
        // 3045 stage-1 wave: source Bullet 54000270 is a no-damage lead bullet
        // (atkId=-1) whose child 54000271 carries the damage hitbox. In NR the
        // child starts at the parent's expiry position (10m ahead), leaving the
        // first 0..10m of the visual wave without a projectile hitbox. Give
        // Bullet 63900270 the same damage payload as 63900271 so stage 1 hits
        // continuously across 0..10m and child 271 continues 10..32m.
        var bnd = SFUtil.DecryptNightreignRegulation(baseReg);
        var p = LoadParam(bnd, "Bullet", "Bullet");
        var b = p[63900270] ?? throw new Exception("Bullet 63900270 missing");
        SetQuiet(b, "atkId_Bullet", 6390270);
        SetQuiet(b, "atkAttribute", 0);          // match 63900271
        SetQuiet(b, "hitRadius", 0.3f);           // match 63900271
        SetQuiet(b, "sfxId_Hit", 900654004);      // match 63900271
        SetQuiet(b, "sfxId_Flick", 900654004);
        SetQuiet(b, "spEffectId2", 639320);
        SetQuiet(b, "spEffectId3", 639321);
        SetQuiet(b, "spEffectId4", 639322);
        Console.WriteLine("Bullet 63900270 -> damaging stage-1 payload (same as 63900271), hitRadius=0.3");
        SaveParam(bnd, "Bullet", p);
        SFUtil.EncryptNightreignRegulation(outReg, bnd);
        Console.WriteLine($"wrote {outReg} bytes={new FileInfo(outReg).Length}");
    }

    static void PatchS4B320B(string baseReg, string outReg)
    {
        // Source-faithful port fix for 3045 stage-1 (Dragon Flash vacuum wave).
        // Source Bullet 54000270 has atkId_Bullet=-1 and HitBulletID=54000271
        // with launchConditionType=0 (spawn child on impact or expiry). The
        // damaging hitbox is child 54000271 (AtkParam 54000270, atkPhys=64).
        // Wiki/Sekiro data note melee slash and vacuum wave can both hit at
        // close range; the child must therefore be able to spawn on impact.
        // In NR, a bullet with atkId_Bullet=-1 appears not to register the
        // character impact event for HitBulletID; give 63900270 the existing
        // zero-damage dummy AtkParam row 6390008 (source row 8, all damage 0)
        // so collision registers while 270 itself still deals zero damage.
        // Child 63900271 continues to carry the real damage payload unchanged.
        var bnd = SFUtil.DecryptNightreignRegulation(baseReg);
        var p = LoadParam(bnd, "Bullet", "Bullet");
        var b = p[63900270] ?? throw new Exception("Bullet 63900270 missing");
        SetQuiet(b, "atkId_Bullet", 6390008);
        Console.WriteLine("Bullet 63900270 atkId_Bullet=6390008 (zero-damage dummy Atk row, preserves source 270 damage=0 / child 271 damage)");
        SaveParam(bnd, "Bullet", p);
        SFUtil.EncryptNightreignRegulation(outReg, bnd);
        Console.WriteLine($"wrote {outReg} bytes={new FileInfo(outReg).Length}");
    }

    static void PatchS4B321(string baseReg, string outReg)
    {
        // B3.21 base FX fixes: point Isshin AtkParam trace SFX to converted
        // source 401000 (900401000) and SpEffectVfx 639331 (source 4510) to
        // converted source 30200 (900030200).
        var bnd = SFUtil.DecryptNightreignRegulation(baseReg);
        var atk = LoadParam(bnd, "AtkParam_Npc", "AtkParam");
        int atkRows = 0, traceFields = 0;
        foreach (var row in atk.Rows)
        {
            if (row.ID < 6390000 || row.ID >= 6391000) continue;
            atkRows++;
            for (int i = 0; i < 8; i++)
            {
                string f = "traceSfxId" + i;
                var cell = row[f];
                if (cell == null) continue;
                var raw = cell.Value.Value;
                int cur = raw == null ? -1 : Convert.ToInt32(raw);
                if (cur == 401000)
                {
                    SetQuiet(row, f, 900401000);
                    traceFields++;
                }
            }
        }
        Console.WriteLine($"AtkParam_Npc 6390xxx rows={atkRows} traceSfxId 401000->900401000 fields={traceFields}");
        SaveParam(bnd, "AtkParam_Npc", atk);

        var vfx = LoadParam(bnd, "SpEffectVfxParam", "SpEffectVfxParam");
        var row331 = vfx[639331] ?? throw new Exception("SpEffectVfxParam 639331 missing");
        var initCell = row331["initSfxId"];
        var initRaw = initCell.Value.Value;
        int initCur = initRaw == null ? -1 : Convert.ToInt32(initRaw);
        if (initCur != 30200) throw new Exception($"SpEffectVfxParam 639331.initSfxId expected 30200, got {initCur}");
        SetQuiet(row331, "initSfxId", 900030200);
        Console.WriteLine("SpEffectVfxParam 639331.initSfxId 30200->900030200");
        SaveParam(bnd, "SpEffectVfxParam", vfx);

        SFUtil.EncryptNightreignRegulation(outReg, bnd);
        Console.WriteLine($"wrote {outReg} bytes={new FileInfo(outReg).Length}");
    }
    static void PatchS4B321A(string baseReg, string outReg)
    {
        // B3.21a diagnostic: 9-digit custom trace ID -> unused 6-digit ID
        // 401999 whose converted source FXR sits in sfxbnd_c6390.
        var bnd = SFUtil.DecryptNightreignRegulation(baseReg);
        var atk = LoadParam(bnd, "AtkParam_Npc", "AtkParam");
        int atkRows = 0, traceFields = 0;
        foreach (var row in atk.Rows)
        {
            if (row.ID < 6390000 || row.ID >= 6391000) continue;
            atkRows++;
            for (int i = 0; i < 8; i++)
            {
                string f = "traceSfxId" + i;
                var cell = row[f];
                if (cell == null) continue;
                var raw = cell.Value.Value;
                int cur = raw == null ? -1 : Convert.ToInt32(raw);
                if (cur == 900401000)
                {
                    SetQuiet(row, f, 401999);
                    traceFields++;
                }
            }
        }
        if (traceFields != 40) throw new Exception($"expected 40 traceSfxId fields, got {traceFields}");
        Console.WriteLine($"AtkParam_Npc 6390xxx rows={atkRows} traceSfxId 900401000->401999 fields={traceFields}");
        SaveParam(bnd, "AtkParam_Npc", atk);
        SFUtil.EncryptNightreignRegulation(outReg, bnd);
        Console.WriteLine($"wrote {outReg} bytes={new FileInfo(outReg).Length}");
    }
    static void PatchS4B321B(string baseReg, string outReg)
    {
        // B3.21b diagnostic control: point Isshin trace SFX at native 401000
        // (present in sfxbnd_commoneffects) to verify the trace path itself.
        var bnd = SFUtil.DecryptNightreignRegulation(baseReg);
        var atk = LoadParam(bnd, "AtkParam_Npc", "AtkParam");
        int traceFields = 0;
        foreach (var row in atk.Rows)
        {
            if (row.ID < 6390000 || row.ID >= 6391000) continue;
            for (int i = 0; i < 8; i++)
            {
                string f = "traceSfxId" + i;
                var cell = row[f];
                if (cell == null) continue;
                var raw = cell.Value.Value;
                int cur = raw == null ? -1 : Convert.ToInt32(raw);
                if (cur == 900401000) { SetQuiet(row, f, 401000); traceFields++; }
            }
        }
        if (traceFields != 40) throw new Exception($"expected 40 traceSfxId fields, got {traceFields}");
        Console.WriteLine($"AtkParam_Npc 6390xxx traceSfxId 900401000->401000 fields={traceFields}");
        SaveParam(bnd, "AtkParam_Npc", atk);
        SFUtil.EncryptNightreignRegulation(outReg, bnd);
        Console.WriteLine($"wrote {outReg} bytes={new FileInfo(outReg).Length}");
    }
    static void PatchS4B321C(string baseReg, string outReg)
    {
        // B3.21c diagnostic: use a bright native weapon trail (Rivers of Blood's
        // EquipParamWeapon 9040000 traceSfxId0 = 99072110) on Isshin's rows.
        var bnd = SFUtil.DecryptNightreignRegulation(baseReg);
        var atk = LoadParam(bnd, "AtkParam_Npc", "AtkParam");
        int traceFields = 0;
        foreach (var row in atk.Rows)
        {
            if (row.ID < 6390000 || row.ID >= 6391000) continue;
            for (int i = 0; i < 8; i++)
            {
                string f = "traceSfxId" + i;
                var cell = row[f];
                if (cell == null) continue;
                var raw = cell.Value.Value;
                int cur = raw == null ? -1 : Convert.ToInt32(raw);
                if (cur == 900401000) { SetQuiet(row, f, 99072110); traceFields++; }
            }
        }
        if (traceFields != 40) throw new Exception($"expected 40 traceSfxId fields, got {traceFields}");
        Console.WriteLine($"AtkParam_Npc 6390xxx traceSfxId 900401000->99072110 fields={traceFields}");
        SaveParam(bnd, "AtkParam_Npc", atk);
        SFUtil.EncryptNightreignRegulation(outReg, bnd);
        Console.WriteLine($"wrote {outReg} bytes={new FileInfo(outReg).Length}");
    }
    static void PatchS4B323(string baseReg, string outReg)
    {
        // B3.23: align with the proven trail setup:
        //  - NpcParam 63900000.SfxResBankId = 6390
        //  - AtkParam_Npc 6390xxx traceSfxId0 -> 7-digit private ID 6390106
        var bnd = SFUtil.DecryptNightreignRegulation(baseReg);
        var npc = LoadParam(bnd, "NpcParam", "NpcParam");
        var row = npc[63900000] ?? throw new Exception("NpcParam 63900000 missing");
        int before = Convert.ToInt32(row["SfxResBankId"].Value.Value);
        SetQuiet(row, "SfxResBankId", 6390);
        Console.WriteLine($"NpcParam 63900000.SfxResBankId {before} -> 6390");
        SaveParam(bnd, "NpcParam", npc);

        var atk = LoadParam(bnd, "AtkParam_Npc", "AtkParam");
        int traceFields = 0;
        foreach (var ar in atk.Rows)
        {
            if (ar.ID < 6390000 || ar.ID >= 6391000) continue;
            for (int i = 0; i < 8; i++)
            {
                string f = "traceSfxId" + i;
                var cell = ar[f];
                if (cell == null) continue;
                var raw = cell.Value.Value;
                int cur = raw == null ? -1 : Convert.ToInt32(raw);
                if (cur == 900401000) { SetQuiet(ar, f, 6390106); traceFields++; }
            }
        }
        if (traceFields != 40) throw new Exception($"expected 40 traceSfxId fields, got {traceFields}");
        Console.WriteLine($"AtkParam_Npc 6390xxx traceSfxId 900401000->6390106 fields={traceFields}");
        SaveParam(bnd, "AtkParam_Npc", atk);

        SFUtil.EncryptNightreignRegulation(outReg, bnd);
        Console.WriteLine($"wrote {outReg} bytes={new FileInfo(outReg).Length}");
    }
    static void PatchS4B326(string baseReg, string outReg)
    {
        // B3.26: mimic native Gundyr/MMV setup: traceSfxId0 = native 401000,
        // and swap trace dummies 301/300 -> 300/301 (head < tail numeric order)
        // for the 37 normal rows; leave the 3 tail=80 rows' dummies untouched.
        var bnd = SFUtil.DecryptNightreignRegulation(baseReg);
        var atk = LoadParam(bnd, "AtkParam_Npc", "AtkParam");
        int traceFields = 0, swapped = 0;
        foreach (var row in atk.Rows)
        {
            if (row.ID < 6390000 || row.ID >= 6391000) continue;
            for (int i = 0; i < 8; i++)
            {
                string f = "traceSfxId" + i;
                var cell = row[f];
                if (cell == null) continue;
                var raw = cell.Value.Value;
                int cur = raw == null ? -1 : Convert.ToInt32(raw);
                if (cur == 900401000) { SetQuiet(row, f, 401000); traceFields++; }
            }
            int h0 = Convert.ToInt32(row["traceDmyIdHead0"].Value.Value);
            int t0 = Convert.ToInt32(row["traceDmyIdTail0"].Value.Value);
            if (h0 == 301 && t0 == 300)
            {
                SetQuiet(row, "traceDmyIdHead0", 300);
                SetQuiet(row, "traceDmyIdTail0", 301);
                swapped++;
            }
        }
        if (traceFields != 40) throw new Exception($"expected 40 traceSfxId fields, got {traceFields}");
        Console.WriteLine($"AtkParam_Npc 6390xxx traceSfxId 900401000->401000 fields={traceFields}; swapped 301/300->300/301 rows={swapped}");
        SaveParam(bnd, "AtkParam_Npc", atk);
        SFUtil.EncryptNightreignRegulation(outReg, bnd);
        Console.WriteLine($"wrote {outReg} bytes={new FileInfo(outReg).Length}");
    }
    static void PatchS4B327(string baseReg, string outReg)
    {
        // B3.27: B3.23 (SfxResBankId=6390, private source trail 6390106)
        // + Gundyr-style swapped trace dummy order (Head < Tail).
        var bnd = SFUtil.DecryptNightreignRegulation(baseReg);
        var atk = LoadParam(bnd, "AtkParam_Npc", "AtkParam");
        int rows = 0, swappedNormal = 0, swappedFar = 0;
        foreach (var row in atk.Rows)
        {
            if (row.ID < 6390000 || row.ID >= 6391000) continue;
            var cell = row["traceSfxId0"];
            if (cell == null) continue;
            int t = cell.Value.Value == null ? -1 : Convert.ToInt32(cell.Value.Value);
            if (t != 6390106) continue;
            int h0 = Convert.ToInt32(row["traceDmyIdHead0"].Value.Value);
            int t0 = Convert.ToInt32(row["traceDmyIdTail0"].Value.Value);
            if (h0 == 301 && t0 == 300)
            {
                SetQuiet(row, "traceDmyIdHead0", 300);
                SetQuiet(row, "traceDmyIdTail0", 301);
                swappedNormal++;
            }
            else if (h0 == 301 && t0 == 80)
            {
                SetQuiet(row, "traceDmyIdHead0", 80);
                SetQuiet(row, "traceDmyIdTail0", 301);
                swappedFar++;
            }
            rows++;
        }
        if (rows != 40) throw new Exception($"expected 40 trace rows, got {rows}");
        Console.WriteLine($"AtkParam_Npc 6390xxx trace=6390106 rows={rows}; swapped normal={swappedNormal} far={swappedFar}");
        SaveParam(bnd, "AtkParam_Npc", atk);
        SFUtil.EncryptNightreignRegulation(outReg, bnd);
        Console.WriteLine($"wrote {outReg} bytes={new FileInfo(outReg).Length}");
    }
    static void PatchS4B332(string baseReg, string outReg)
    {
        // B3.32: resolve 302xx conflict with base sfxbnd_c0000 MMV FX.
        // Only SpEffectVfxParam 639331.initSfxId points at 900030200 in regulation;
        // rename to unused private ID 63930200 (FXR renamed in sfxbnd_c6390).
        var bnd = SFUtil.DecryptNightreignRegulation(baseReg);
        var vfx = LoadParam(bnd, "SpEffectVfxParam", "SpEffectVfxParam");
        var row = vfx[639331] ?? throw new Exception("SpEffectVfxParam 639331 missing");
        var initCell = row["initSfxId"];
        var initRaw = initCell.Value.Value;
        int cur = initRaw == null ? -1 : Convert.ToInt32(initRaw);
        if (cur != 900030200) throw new Exception($"SpEffectVfxParam 639331.initSfxId expected 900030200, got {cur}");
        SetQuiet(row, "initSfxId", 63930200);
        Console.WriteLine("SpEffectVfxParam 639331.initSfxId 900030200->63930200");
        SaveParam(bnd, "SpEffectVfxParam", vfx);
        SFUtil.EncryptNightreignRegulation(outReg, bnd);
        Console.WriteLine($"wrote {outReg} bytes={new FileInfo(outReg).Length}");
    }
    static void PatchS4B350(string baseReg, string outReg)
    {
        // B3.50: add two private TalkParam rows for P1->P2 Japanese voice +
        // Chinese subtitles (reference t210003590 machine flow copied into the
        // private m10 talk ESD). Existing rows are untouched.
        var bnd = SFUtil.DecryptNightreignRegulation(baseReg);
        var p = LoadParam(bnd, "TalkParam", "TalkParam");
        if (p[63940000] != null || p[63940001] != null)
            throw new Exception("TalkParam 63940000/63940001 already exists");
        if (p[21000100] == null)
            throw new Exception("TalkParam template 21000100 missing");
        int[] ids = { 63940000, 63940001 };
        int[] msgIds = { 639400000, 639400010 };
        string[] names = { "Isshin P1->P2 line1 (zhocn)", "Isshin P1->P2 line2 (zhocn)" };
        for (int i = 0; i < ids.Length; i++)
        {
            var row = CloneRow(p, 21000100, ids[i], names[i]);
            SetQuiet(row, "disableParam_NT", 0);
            SetQuiet(row, "msgId", msgIds[i]);
            SetQuiet(row, "voiceId1", msgIds[i]);
            SetQuiet(row, "isForceDisp", 0);
            SetQuiet(row, "playerTalkTarget", 1);
            Console.WriteLine($"TalkParam {ids[i]}: msgId={msgIds[i]} voiceId1={msgIds[i]}");
        }
        SaveParam(bnd, "TalkParam", p);
        SFUtil.EncryptNightreignRegulation(outReg, bnd);
        Console.WriteLine($"wrote {outReg} bytes={new FileInfo(outReg).Length}");
    }
    static void PatchGateCommon(string baseReg, string outReg, int battleGoalId, int isGuardAct)
    {
        var bnd = SFUtil.DecryptNightreignRegulation(baseReg);

        // NpcParam 63900000: align guard fields with Malenia's deflect setup
        {
            var p = LoadParam(bnd, "NpcParam", "NpcParam");
            var row = p[63900000] ?? throw new Exception("NpcParam 63900000 missing");
            Set(row, "guardLevel", 4);
            Set(row, "physGuardCutRate", 100f);
            Set(row, "magGuardCutRate", 100f);
            Set(row, "fireGuardCutRate", 100f);
            Set(row, "thunGuardCutRate", 100f);
            Set(row, "staminaGuardDef", 100);
            SaveParam(bnd, "NpcParam", p);
        }

        // NpcThinkParam 63900000: use our custom 900900 battle goal, no standard guard
        {
            var p = LoadParam(bnd, "NpcThinkParam", "NpcThinkParam");
            var row = p[63900000] ?? throw new Exception("NpcThinkParam 63900000 missing");
            Set(row, "battleGoalID", battleGoalId);
            Set(row, "isGuard_Act", isGuardAct);
            SaveParam(bnd, "NpcThinkParam", p);
        }

        // BehaviorParam: variation 63900, judge 900 -> refId 6390900
        {
            var p = LoadParam(bnd, "BehaviorParam", "BehaviorParam");
            var row = CloneRow(p, 221200900, 263900900, "");
            Set(row, "variationId", 63900);
            Set(row, "behaviorJudgeId", 900);
            Set(row, "refId", 6390900);
            SaveParam(bnd, "BehaviorParam", p);
        }

        // AtkParam_Npc: clone Malenia's guard judge 900 row to 6390900
        {
            var p = LoadParam(bnd, "AtkParam_Npc", "AtkParam");
            CloneRow(p, 2120900, 6390900, "");
            SaveParam(bnd, "AtkParam_Npc", p);
        }

        // SpEffectParam 639000: deflect damage immunity (all damage taken multipliers 0)
        // Clone a real immunity row (102160) instead of the empty marker row 18480,
        // so effectTargetSelf/AI/Live/Ghost flags are enabled. 18480 has all target
        // flags 0 and therefore never applies to the character.
        {
            var p = LoadParam(bnd, "SpEffectParam", "SpEffectParam");
            var row = CloneRow(p, 102160, 639000, "Isshin Deflect Immune");
            Set(row, "effectEndurance", 2.5f);
            Set(row, "spCategory", 0);
            Set(row, "stateInfo", 0);
            Set(row, "slashDamageCutRate", 0f);
            Set(row, "blowDamageCutRate", 0f);
            Set(row, "thrustDamageCutRate", 0f);
            Set(row, "neutralDamageCutRate", 0f);
            Set(row, "magicDamageCutRate", 0f);
            Set(row, "fireDamageCutRate", 0f);
            Set(row, "thunderDamageCutRate", 0f);
            Set(row, "darkDamageCutRate", 0f);
            SaveParam(bnd, "SpEffectParam", p);
        }

        SFUtil.EncryptNightreignRegulation(outReg, bnd);
        Console.WriteLine($"wrote {outReg} bytes={new FileInfo(outReg).Length}");
    }

    static void PatchGate9(string baseReg, string outReg)
    {
        var bnd = SFUtil.DecryptNightreignRegulation(baseReg);
        int[] judges = { 10, 11, 12, 13, 14, 15, 16, 30, 31, 40, 41, 42, 90, 100, 110, 120, 130, 131, 132, 135, 136, 150, 160, 161, 162, 170, 200, 240, 291, 320, 321, 351, 352, 390, 400, 511, 710, 711, 940 };

        // BehaviorParam: variation 63900, attack judge -> AtkParam_Npc row 6390000+judge
        {
            var p = LoadParam(bnd, "BehaviorParam", "BehaviorParam");
            foreach (int judge in judges)
            {
                int behaviorRowId = 200000000 + 63900 * 1000 + judge;
                int atkRowId = 6390000 + judge;
                var row = CloneRow(p, 260500101, behaviorRowId, "");
                Set(row, "variationId", 63900);
                Set(row, "behaviorJudgeId", judge);
                Set(row, "refId", atkRowId);
            }
            SaveParam(bnd, "BehaviorParam", p);
        }

        // AtkParam_Npc: clone humanoid sword attack 10110100 (R_Katana dummies 11/10 on c6390)
        {
            var p = LoadParam(bnd, "AtkParam_Npc", "AtkParam");
            foreach (int judge in judges)
            {
                int atkRowId = 6390000 + judge;
                CloneRow(p, 6050001, atkRowId, "");
            }
            SaveParam(bnd, "AtkParam_Npc", p);
        }

        SFUtil.EncryptNightreignRegulation(outReg, bnd);
        Console.WriteLine($"wrote {outReg} bytes={new FileInfo(outReg).Length}");
    }

    static void PatchGate10(string baseReg, string outReg)
    {
        var bnd = SFUtil.DecryptNightreignRegulation(baseReg);
        int[] judges = { 10, 11, 12, 13, 14, 15, 16, 30, 31, 40, 41, 42, 90, 100, 110, 120, 130, 131, 132, 135, 136, 150, 160, 161, 162, 170, 200, 240, 291, 320, 321, 351, 352, 390, 400, 511, 710, 711, 940 };

        // AtkParam_Npc: full-blade capsule between katana hilt/tip dummies 11 and 10
        // (D46 ref=10 at z=-1.24 = tip, D47 ref=11 at z=-0.091 = hilt; both on R_Katana).
        {
            var p = LoadParam(bnd, "AtkParam_Npc", "AtkParam");
            foreach (int judge in judges)
            {
                int atkRowId = 6390000 + judge;
                var row = p[atkRowId] ?? throw new Exception($"AtkParam_Npc row missing: {atkRowId}");
                Set(row, "hit0_Radius", 0.5f);
                Set(row, "hit0_DmyPoly1", 10);
                Set(row, "hit0_DmyPoly2", 11);
            }
            SaveParam(bnd, "AtkParam_Npc", p);
        }

        SFUtil.EncryptNightreignRegulation(outReg, bnd);
        Console.WriteLine($"wrote {outReg} bytes={new FileInfo(outReg).Length}");
    }

    static void PatchGate11(string baseReg, string outReg)
    {
        var bnd = SFUtil.DecryptNightreignRegulation(baseReg);
        {
            var p = LoadParam(bnd, "NpcParam", "NpcParam");
            var row = p[63900000] ?? throw new Exception("NpcParam 63900000 missing");
            var refRow = p[10110000];
            if (refRow != null)
            {
                Console.WriteLine($"ref 10110000: SoundBankId={refRow["SoundBankId"].Value.Value} SoundAddBankId={refRow["SoundAddBankId"].Value.Value} SfxResBankId={refRow["SfxResBankId"].Value.Value}");
            }
            Console.WriteLine($"before 63900000: SoundBankId={row["SoundBankId"].Value.Value} SoundAddBankId={row["SoundAddBankId"].Value.Value} SfxResBankId={row["SfxResBankId"].Value.Value}");
            Set(row, "SoundBankId", 6390);
            Console.WriteLine($"after 63900000: SoundBankId={row["SoundBankId"].Value.Value} SoundAddBankId={row["SoundAddBankId"].Value.Value} SfxResBankId={row["SfxResBankId"].Value.Value}");
            SaveParam(bnd, "NpcParam", p);
        }
        SFUtil.EncryptNightreignRegulation(outReg, bnd);
        Console.WriteLine($"wrote {outReg} bytes={new FileInfo(outReg).Length}");
    }

    static void PatchGate12(string baseReg, string outReg)
    {
        var bnd = SFUtil.DecryptNightreignRegulation(baseReg);
        {
            var p = LoadParam(bnd, "NpcParam", "NpcParam");
            var row = p[63900000] ?? throw new Exception("NpcParam 63900000 missing");
            // Isshin katana material mask groups: #00# sword+saya, #09# stored katana, #10# sheath.
            Set(row, "modelDispMask0", 1);
            Set(row, "modelDispMask1", 0);
            Set(row, "modelDispMask9", 1);
            Set(row, "modelDispMask10", 1);
            Set(row, "modelDispMask20", 1);
            SaveParam(bnd, "NpcParam", p);
        }
        SFUtil.EncryptNightreignRegulation(outReg, bnd);
        Console.WriteLine($"wrote {outReg} bytes={new FileInfo(outReg).Length}");
    }

    static void PatchGateS3(string baseReg, string outReg)
    {
        // Dev-only S3 debug package: point the boss at the 900900 debug battle
        // goal (shipped 101100 logic + panel override). All other values stay
        // exactly as in the base (Gate14) regulation.
        var bnd = SFUtil.DecryptNightreignRegulation(baseReg);
        {
            var p = LoadParam(bnd, "NpcThinkParam", "NpcThinkParam");
            var row = p[63900000] ?? throw new Exception("NpcThinkParam 63900000 missing");
            Console.WriteLine($"before: battleGoalID={row["battleGoalID"].Value.Value} isGuard_Act={row["isGuard_Act"].Value.Value}");
            Set(row, "battleGoalID", 900900);
            Console.WriteLine($"after:  battleGoalID={row["battleGoalID"].Value.Value} isGuard_Act={row["isGuard_Act"].Value.Value}");
            SaveParam(bnd, "NpcThinkParam", p);
        }
        SFUtil.EncryptNightreignRegulation(outReg, bnd);
        Console.WriteLine($"wrote {outReg} bytes={new FileInfo(outReg).Length}");
    }

    static void PatchGuardBreakRate(string baseReg, string outReg, int guardBreakRate)
    {
        var bnd = SFUtil.DecryptNightreignRegulation(baseReg);
        var p = LoadParam(bnd, "AtkParam_Npc", "AtkParam");
        var row = p[6390900] ?? throw new Exception("AtkParam_Npc 6390900 missing");
        Console.WriteLine($"before: guardBreakRate={row["guardBreakRate"].Value.Value} guardAtkRate={row["guardAtkRate"].Value.Value} atkAttribute={row["atkAttribute"].Value.Value}");
        Set(row, "guardBreakRate", guardBreakRate);
        SaveParam(bnd, "AtkParam_Npc", p);
        SFUtil.EncryptNightreignRegulation(outReg, bnd);
        Console.WriteLine($"wrote {outReg} bytes={new FileInfo(outReg).Length}");
    }

    static void PatchS4B2SignalSpEffects(string baseReg, string outReg)
    {
        var bnd = SFUtil.DecryptNightreignRegulation(baseReg);
        var p = LoadParam(bnd, "SpEffectParam", "SpEffectParam");
        int[] ids = { 3540010, 3540020, 3540040, 3540041, 205032, 400200, 200050, 200051 };
        foreach (var id in ids)
        {
            if (p[id] != null) { Console.WriteLine($"  SpEffectParam {id} exists, keep"); continue; }
            var row = CloneRow(p, 5353, id, "");
            Set(row, "effectEndurance", 0f);
            Console.WriteLine($"  + SpEffectParam {id} (clone 5353 marker)");
        }
        SaveParam(bnd, "SpEffectParam", p);

        // New attack judges used by the 17 S4-B2 clips (missing from Gate9 set).
        int[] newJudges = { 20, 50, 51, 80, 180, 220, 230, 260 };
        {
            var bp = LoadParam(bnd, "BehaviorParam", "BehaviorParam");
            var ap = LoadParam(bnd, "AtkParam_Npc", "AtkParam");
            foreach (var judge in newJudges)
            {
                int behaviorRowId = 200000000 + 63900 * 1000 + judge;
                int atkRowId = 6390000 + judge;
                if (bp[behaviorRowId] == null)
                {
                    var row = CloneRow(bp, 263900010, behaviorRowId, "");
                    Set(row, "variationId", 63900);
                    Set(row, "behaviorJudgeId", judge);
                    Set(row, "refId", atkRowId);
                    Console.WriteLine($"  + BehaviorParam {behaviorRowId} judge={judge}");
                }
                if (ap[atkRowId] == null)
                {
                    CloneRow(ap, 6390010, atkRowId, "");
                    Console.WriteLine($"  + AtkParam_Npc {atkRowId} (clone 6390010 capsule)");
                }
            }
            SaveParam(bnd, "BehaviorParam", bp);
            SaveParam(bnd, "AtkParam_Npc", ap);
        }

        SFUtil.EncryptNightreignRegulation(outReg, bnd);
        Console.WriteLine($"wrote {outReg} bytes={new FileInfo(outReg).Length}");
    }

    static void PatchS4B310F(string baseReg, string outReg)
    {
        // Stage B-1 dev: add empty marker rows for Isshin defense branch and
        // attach ParryReady marker to NpcParam 63900000.spEffectID4.
        var bnd = SFUtil.DecryptNightreignRegulation(baseReg);

        {
            var p = LoadParam(bnd, "SpEffectParam", "SpEffectParam");
            void SetupMarker(Param.Row row, float endurance)
            {
                Set(row, "effectEndurance", endurance);
                Set(row, "motionInterval", 0f);
                Set(row, "behaviorId", -1);
                Set(row, "animIdOffset", -1);
                Set(row, "spCategory", 0);
                Set(row, "stateInfo", 0);
                Set(row, "slashDamageCutRate", 1f);
                Set(row, "blowDamageCutRate", 1f);
                Set(row, "thrustDamageCutRate", 1f);
                Set(row, "neutralDamageCutRate", 1f);
                Set(row, "magicDamageCutRate", 1f);
                Set(row, "fireDamageCutRate", 1f);
                Set(row, "thunderDamageCutRate", 1f);
                Set(row, "darkDamageCutRate", 1f);
                Set(row, "saReceiveDamageRate", 1f);
                Set(row, "defEnemyDmgCorrectRate_Physics", 1f);
                Set(row, "defEnemyDmgCorrectRate_Magic", 1f);
                Set(row, "defEnemyDmgCorrectRate_Fire", 1f);
                Set(row, "defEnemyDmgCorrectRate_Thunder", 1f);
                Set(row, "defEnemyDmgCorrectRate_Dark", 1f);
                Set(row, "effectTargetSelf", 1);
                Set(row, "effectTargetFriend", 0);
                Set(row, "effectTargetEnemy", 0);
                Set(row, "effectTargetPlayer", 0);
                Set(row, "effectTargetAI", 1);
                Set(row, "effectTargetLive", 0);
                Set(row, "effectTargetGhost", 0);
                Set(row, "effectTargetAttacker", 0);
                Set(row, "effectTargetOpposeTarget", 0);
                Set(row, "effectTargetFriendlyTarget", 0);
                Set(row, "effectTargetSelfTarget", 1);
                Set(row, "effectTargetPcHorse", 0);
                Set(row, "effectTargetPcDeceased", 0);
                Set(row, "dmypolyId", -1);
                Set(row, "vfxId", -1);
                Set(row, "vfxId1", -1);
                Set(row, "vfxId2", -1);
                Set(row, "vfxId3", -1);
                Set(row, "vfxId4", -1);
                Set(row, "vfxId5", -1);
                Set(row, "vfxId6", -1);
                Set(row, "vfxId7", -1);
            }

            if (p[639100] == null)
            {
                var row = CloneRow(p, 200216, 639100, "Isshin JustGuard Marker");
                SetupMarker(row, 0f);
                Console.WriteLine("  + SpEffectParam 639100 (JustGuard marker, clone 200216)");
            }
            else
            {
                Console.WriteLine("  SpEffectParam 639100 exists, keep");
            }
            if (p[639101] == null)
            {
                var row = CloneRow(p, 200216, 639101, "Isshin Parry Ready Marker");
                SetupMarker(row, -1f);
                Console.WriteLine("  + SpEffectParam 639101 (ParryReady marker, clone 200216)");
            }
            else
            {
                Console.WriteLine("  SpEffectParam 639101 exists, keep");
            }
            SaveParam(bnd, "SpEffectParam", p);
        }

        {
            var p = LoadParam(bnd, "NpcParam", "NpcParam");
            var row = p[63900000] ?? throw new Exception("NpcParam 63900000 missing");
            Console.WriteLine($"before 63900000.spEffectID4={row["spEffectID4"].Value.Value}");
            Set(row, "spEffectID4", 639101);
            Console.WriteLine($"after  63900000.spEffectID4={row["spEffectID4"].Value.Value}");
            SaveParam(bnd, "NpcParam", p);
        }

        SFUtil.EncryptNightreignRegulation(outReg, bnd);
        Console.WriteLine($"wrote {outReg} bytes={new FileInfo(outReg).Length}");
    }

    static void SetupEmptyMarker(Param.Row row)
    {
        Set(row, "effectEndurance", 0f);
        Set(row, "motionInterval", 0f);
        Set(row, "behaviorId", -1);
        Set(row, "animIdOffset", -1);
        Set(row, "spCategory", 0);
        Set(row, "stateInfo", 0);
        Set(row, "slashDamageCutRate", 1f);
        Set(row, "blowDamageCutRate", 1f);
        Set(row, "thrustDamageCutRate", 1f);
        Set(row, "neutralDamageCutRate", 1f);
        Set(row, "magicDamageCutRate", 1f);
        Set(row, "fireDamageCutRate", 1f);
        Set(row, "thunderDamageCutRate", 1f);
        Set(row, "darkDamageCutRate", 1f);
        Set(row, "saReceiveDamageRate", 1f);
        Set(row, "defEnemyDmgCorrectRate_Physics", 1f);
        Set(row, "defEnemyDmgCorrectRate_Magic", 1f);
        Set(row, "defEnemyDmgCorrectRate_Fire", 1f);
        Set(row, "defEnemyDmgCorrectRate_Thunder", 1f);
        Set(row, "defEnemyDmgCorrectRate_Dark", 1f);
        Set(row, "effectTargetSelf", 1);
        Set(row, "effectTargetFriend", 0);
        Set(row, "effectTargetEnemy", 0);
        Set(row, "effectTargetPlayer", 0);
        Set(row, "effectTargetAI", 1);
        Set(row, "effectTargetLive", 0);
        Set(row, "effectTargetGhost", 0);
        Set(row, "effectTargetAttacker", 0);
        Set(row, "effectTargetOpposeTarget", 0);
        Set(row, "effectTargetFriendlyTarget", 0);
        Set(row, "effectTargetSelfTarget", 1);
        Set(row, "effectTargetPcHorse", 0);
        Set(row, "effectTargetPcDeceased", 0);
        Set(row, "dmypolyId", -1);
        Set(row, "vfxId", -1);
        Set(row, "vfxId1", -1);
        Set(row, "vfxId2", -1);
        Set(row, "vfxId3", -1);
        Set(row, "vfxId4", -1);
        Set(row, "vfxId5", -1);
        Set(row, "vfxId6", -1);
        Set(row, "vfxId7", -1);
    }

    static void PatchS4B312A(string baseReg, string outReg)
    {
        // S4-B3.12a: add Isshin-owned empty SpEffect rows 639300..639317
        // for remaining P1 AI/TAE tokens (5028-5039, 3540010/20/40/41, 200050/51).
        var bnd = SFUtil.DecryptNightreignRegulation(baseReg);
        {
            var p = LoadParam(bnd, "SpEffectParam", "SpEffectParam");
            var specs = new (int id, string name)[]
            {
                (639300, "Isshin P1 Signal 5028"),
                (639301, "Isshin P1 Signal 5029"),
                (639302, "Isshin P1 Signal 5030"),
                (639303, "Isshin P1 Signal 5031"),
                (639304, "Isshin P1 Signal 5032"),
                (639305, "Isshin P1 Signal 5033"),
                (639306, "Isshin P1 Signal 5034"),
                (639307, "Isshin P1 Signal 5035"),
                (639308, "Isshin P1 Signal 5036"),
                (639309, "Isshin P1 Signal 5037"),
                (639310, "Isshin P1 Signal 5038"),
                (639311, "Isshin P1 Signal 5039"),
                (639312, "Isshin P1 Signal 3540010"),
                (639313, "Isshin P1 Signal 3540020"),
                (639314, "Isshin P1 Signal 3540040"),
                (639315, "Isshin P1 Signal 3540041"),
                (639316, "Isshin P1 Signal 200050"),
                (639317, "Isshin P1 Signal 200051"),
            };
            foreach (var (id, name) in specs)
            {
                if (p[id] != null)
                {
                    Console.WriteLine($"  SpEffectParam {id} exists, keep");
                    continue;
                }
                var cloneSrc = p[639100] ?? p[639300 - 100] ?? throw new Exception("marker clone source 639100 missing");
                var row = CloneRow(p, cloneSrc.ID, id, name);
                SetupEmptyMarker(row);
                Console.WriteLine($"  + SpEffectParam {id} '{name}' (empty marker, clone {cloneSrc.ID})");
            }
            SaveParam(bnd, "SpEffectParam", p);
        }
        SFUtil.EncryptNightreignRegulation(outReg, bnd);
        Console.WriteLine($"wrote {outReg} bytes={new FileInfo(outReg).Length}");
    }

    static void PatchS4B346(string baseReg, string outReg)
    {
        // S4-B3.46: reduce 3015 pull distance -5 -> -2.0 so the target stops
        // in front of Isshin instead of overshooting behind him (Godskin 3012
        // second hit uses -2.055 in NR).
        var bnd = SFUtil.DecryptNightreignRegulation(baseReg);
        {
            var p = LoadParam(bnd, "AtkParam_Npc", "AtkParam");
            var row = p[6390580] ?? throw new Exception("AtkParam_Npc 6390580 missing");
            var cellVal = GetSourceValue(row, "knockbackDist") ?? throw new Exception("knockbackDist missing");
            float cur = Convert.ToSingle(cellVal);
            if (Math.Abs(cur - (-5f)) > 0.001f)
                throw new Exception($"AtkParam_Npc 6390580.knockbackDist expected -5, got {cur}");
            Set(row, "knockbackDist", -2.0f);
            SaveParam(bnd, "AtkParam_Npc", p);
        }
        SFUtil.EncryptNightreignRegulation(outReg, bnd);
        Console.WriteLine($"wrote {outReg} bytes={new FileInfo(outReg).Length}");
    }

    static void PatchS4B345(string baseReg, string outReg)
    {
        // S4-B3.45: rebuild missing P2 source resource chain (full dependency closure):
        //   SpEffect 9493  -> 639348 (cycle 9413->639349, vfx 6000->639351)
        //   SpEffect 9413  -> 639349 (cycle 9433->639352)
        //   SpEffect 9433  -> 639352 (replace 9445->639353, cycle 9450->639354,
        //                            vfx 40040->639358, vfx1 48040->639359)
        //   SpEffect 9445  -> 639353 (cycle 9507->639355)
        //   SpEffect 9450  -> 639354 (blank, behaviorRefId 593 missing in NR)
        //   SpEffect 9507  -> 639355 (replace 9440->639356, cycle 9500->639357)
        //   SpEffect 9440  -> 639356
        //   SpEffect 9500  -> 639357
        //   SpEffect 104000-> 639350 (blank marker)
        //   SpEffectVfx 6000  -> 639351 (midstSfxId 404041->900404041)
        //   SpEffectVfx 40040 -> 639358
        //   SpEffectVfx 48040 -> 639359 (initSfxId 7013->900007013)
        //   AtkParam 6390750/6390760.spEffectId1 9493->639348
        //   AtkParam 6390600/6390601.spEffectId4 104000->639350
        // Source behaviorRefId fields have no NR field and are dropped.
        var bnd = SFUtil.DecryptNightreignRegulation(baseReg);
        var srcBnd = BND4.Read(SdtGameParam);
        var srcSp = LoadSdtParam(srcBnd, "SpEffectParam", "SpEffect");
        var srcSpVfx = LoadSdtParam(srcBnd, "SpEffectVfxParam", "SpEffectVfx");
        {
            var p = LoadParam(bnd, "SpEffectParam", "SpEffectParam");
            int AddSp(int srcId, int dstId, string name,
                (string fld, int from, int to)[] fieldMaps)
            {
                var sr = srcSp[srcId] ?? throw new Exception($"source SpEffect {srcId} missing");
                var dr = NewDefaultRow(p, dstId, name);
                CopyMatchingFields(srcSp, sr, p, dr);
                foreach (var m in fieldMaps)
                {
                    int cur = GetSourceInt(dr, m.fld, -999);
                    if (cur != m.from)
                        throw new Exception($"SpEffect {dstId}.{m.fld} expected {m.from}, got {cur}");
                    SetQuiet(dr, m.fld, m.to);
                }
                Console.WriteLine($"  + SpEffectParam {dstId} <- source {srcId}");
                return dstId;
            }
            AddSp(9493, 639348, "Isshin P2 Rebuilt Source 9493", new[]
            {
                ("cycleOccurrenceSpEffectId", 9413, 639349),
                ("vfxId", 6000, 639351),
            });
            AddSp(9413, 639349, "Isshin P2 Rebuilt Source 9413", new[]
            {
                ("cycleOccurrenceSpEffectId", 9433, 639352),
            });
            AddSp(9433, 639352, "Isshin P2 Rebuilt Source 9433", new[]
            {
                ("replaceSpEffectId", 9445, 639353),
                ("cycleOccurrenceSpEffectId", 9450, 639354),
                ("vfxId", 40040, 639358),
                ("vfxId1", 48040, 639359),
            });
            AddSp(9445, 639353, "Isshin P2 Rebuilt Source 9445", new[]
            {
                ("cycleOccurrenceSpEffectId", 9507, 639355),
            });
            AddSp(9450, 639354, "Isshin P2 Rebuilt Source 9450", Array.Empty<(string, int, int)>());
            AddSp(9507, 639355, "Isshin P2 Rebuilt Source 9507", new[]
            {
                ("replaceSpEffectId", 9440, 639356),
                ("cycleOccurrenceSpEffectId", 9500, 639357),
            });
            AddSp(9440, 639356, "Isshin P2 Rebuilt Source 9440", Array.Empty<(string, int, int)>());
            AddSp(9500, 639357, "Isshin P2 Rebuilt Source 9500", Array.Empty<(string, int, int)>());
            AddSp(104000, 639350, "Isshin P2 Rebuilt Source 104000", Array.Empty<(string, int, int)>());
            SaveParam(bnd, "SpEffectParam", p);
        }
        {
            var p = LoadParam(bnd, "SpEffectVfxParam", "SpEffectVfxParam");
            void AddVfx(int srcId, int dstId, string name, string? field, int? from, int? to)
            {
                var sr = srcSpVfx[srcId] ?? throw new Exception($"source SpEffectVfxParam {srcId} missing");
                var dr = NewDefaultRow(p, dstId, name);
                CopyMatchingFields(srcSpVfx, sr, p, dr);
                if (field != null)
                {
                    int cur = GetSourceInt(dr, field, -999);
                    if (cur != from) throw new Exception($"SpEffectVfx {dstId}.{field} expected {from}, got {cur}");
                    SetQuiet(dr, field, to.Value);
                }
                Console.WriteLine($"  + SpEffectVfxParam {dstId} <- source {srcId}");
            }
            AddVfx(6000, 639351, "Isshin P2 Rebuilt Source VFX 6000", "midstSfxId", 404041, 900404041);
            AddVfx(40040, 639358, "Isshin P2 Rebuilt Source VFX 40040", null, null, null);
            AddVfx(48040, 639359, "Isshin P2 Rebuilt Source VFX 48040", "initSfxId", 7013, 900007013);
            SaveParam(bnd, "SpEffectVfxParam", p);
        }
        {
            var p = LoadParam(bnd, "AtkParam_Npc", "AtkParam");
            var maps = new (int id, string fld, int from, int to)[]
            {
                (6390750, "spEffectId1", 9493, 639348),
                (6390760, "spEffectId1", 9493, 639348),
                (6390600, "spEffectId4", 104000, 639350),
                (6390601, "spEffectId4", 104000, 639350),
            };
            foreach (var m in maps)
            {
                var row = p[m.id] ?? throw new Exception($"AtkParam_Npc {m.id} missing");
                int cur = GetSourceInt(row, m.fld, 0);
                if (cur != m.from) throw new Exception($"AtkParam_Npc {m.id}.{m.fld} expected {m.from}, got {cur}");
                Set(row, m.fld, m.to);
            }
            SaveParam(bnd, "AtkParam_Npc", p);
        }
        SFUtil.EncryptNightreignRegulation(outReg, bnd);
        Console.WriteLine($"wrote {outReg} bytes={new FileInfo(outReg).Length}");
    }

    static void PatchS4B344(string baseReg, string outReg)
    {
        // S4-B3.44: 3015 pull + target marker fix (reference Godskin Apostle
        // 3012 second hit / AtkParam_Npc 3560201).
        //  - 639347 was cloned with all effectTarget* flags = 1, including
        //    effectTargetAttacker=1. NR applies such an attack-delivered
        //    SpEffect to the attacker instead of the hit target, so the
        //    player never received the marker and the P2 Lua TARGET_ENE_0
        //    observe never fired. Match source 3540081 and native target
        //    SpEffects (e.g. 18420): only relation flags Oppose/Friendly/
        //    SelfTarget = 1, every category/attacker flag = 0.
        //  - 6390580 negative knockback (-5) needed NR's Push damage reaction
        //    (dmgLevel=5, atkSuperArmor=5, guardRangeType=1) as on Godskin
        //    3560201; source dmgLevel=3 maps to Long Stagger and does not
        //    enter the knockback/Push displacement reaction in NR.
        var bnd = SFUtil.DecryptNightreignRegulation(baseReg);
        {
            var p = LoadParam(bnd, "SpEffectParam", "SpEffectParam");
            var row = p[639347] ?? throw new Exception("SpEffectParam 639347 missing");
            foreach (var fn in new[] { "effectTargetSelf", "effectTargetFriend", "effectTargetEnemy", "effectTargetPlayer", "effectTargetAI", "effectTargetLive", "effectTargetGhost", "effectTargetAttacker", "effectTargetPcHorse", "effectTargetPcDeceased" })
                Set(row, fn, 0);
            Set(row, "effectTargetOpposeTarget", 1);
            Set(row, "effectTargetFriendlyTarget", 1);
            Set(row, "effectTargetSelfTarget", 1);
            SaveParam(bnd, "SpEffectParam", p);
        }
        {
            var p = LoadParam(bnd, "AtkParam_Npc", "AtkParam");
            var row = p[6390580] ?? throw new Exception("AtkParam_Npc 6390580 missing");
            Set(row, "dmgLevel", 5);
            Set(row, "atkSuperArmor", 5);
            Set(row, "guardRangeType", 1);
            SaveParam(bnd, "AtkParam_Npc", p);
        }
        SFUtil.EncryptNightreignRegulation(outReg, bnd);
        Console.WriteLine($"wrote {outReg} bytes={new FileInfo(outReg).Length}");
    }

    static void PatchS4B313A(string baseReg, string outReg)
    {
        // S4-B3.13a: source NpcParam 54000000 has spEffectID19=200050
        // (Behavior pattern change 0, effectEndurance=-1).  Make our
        // rebuilt 639316 persistent and attach it to an empty NpcParam slot
        // so Interrupt 5034 (3011 -> 3012/3023) becomes source-reachable.
        var bnd = SFUtil.DecryptNightreignRegulation(baseReg);
        {
            var p = LoadParam(bnd, "SpEffectParam", "SpEffectParam");
            var row = p[639316] ?? throw new Exception("SpEffectParam 639316 missing");
            Set(row, "effectEndurance", -1f);
            SaveParam(bnd, "SpEffectParam", p);
        }
        {
            var p = LoadParam(bnd, "NpcParam", "NpcParam");
            var row = p[63900000] ?? throw new Exception("NpcParam 63900000 missing");
            var slotCell = row["spEffectID20"];
            if (slotCell == null) throw new Exception("NpcParam spEffectID20 missing");
            var slotValue = slotCell.Value.Value;
            if (Convert.ToInt32(slotValue) != -1)
                throw new Exception($"NpcParam 63900000 spEffectID20 occupied: {slotValue}");
            Set(row, "spEffectID20", 639316);
            SaveParam(bnd, "NpcParam", p);
        }
        SFUtil.EncryptNightreignRegulation(outReg, bnd);
        Console.WriteLine($"wrote {outReg} bytes={new FileInfo(outReg).Length}");
    }

    static void PatchS4B311A(string baseReg, string outReg)
    {
        // Step 2 dev: add Isshin-owned empty SpEffect token rows 639200..639212.
        // These replace Sekiro source signal IDs in c6390.tae and 900900 Lua so
        // defense tokens never reuse NR/MMV SpEffect rows.
        var bnd = SFUtil.DecryptNightreignRegulation(baseReg);
        {
            var p = LoadParam(bnd, "SpEffectParam", "SpEffectParam");
            void SetupMarker(Param.Row row)
            {
                Set(row, "effectEndurance", 0f);
                Set(row, "motionInterval", 0f);
                Set(row, "behaviorId", -1);
                Set(row, "animIdOffset", -1);
                Set(row, "spCategory", 0);
                Set(row, "stateInfo", 0);
                Set(row, "slashDamageCutRate", 1f);
                Set(row, "blowDamageCutRate", 1f);
                Set(row, "thrustDamageCutRate", 1f);
                Set(row, "neutralDamageCutRate", 1f);
                Set(row, "magicDamageCutRate", 1f);
                Set(row, "fireDamageCutRate", 1f);
                Set(row, "thunderDamageCutRate", 1f);
                Set(row, "darkDamageCutRate", 1f);
                Set(row, "saReceiveDamageRate", 1f);
                Set(row, "defEnemyDmgCorrectRate_Physics", 1f);
                Set(row, "defEnemyDmgCorrectRate_Magic", 1f);
                Set(row, "defEnemyDmgCorrectRate_Fire", 1f);
                Set(row, "defEnemyDmgCorrectRate_Thunder", 1f);
                Set(row, "defEnemyDmgCorrectRate_Dark", 1f);
                Set(row, "effectTargetSelf", 1);
                Set(row, "effectTargetFriend", 0);
                Set(row, "effectTargetEnemy", 0);
                Set(row, "effectTargetPlayer", 0);
                Set(row, "effectTargetAI", 1);
                Set(row, "effectTargetLive", 0);
                Set(row, "effectTargetGhost", 0);
                Set(row, "effectTargetAttacker", 0);
                Set(row, "effectTargetOpposeTarget", 0);
                Set(row, "effectTargetFriendlyTarget", 0);
                Set(row, "effectTargetSelfTarget", 1);
                Set(row, "effectTargetPcHorse", 0);
                Set(row, "effectTargetPcDeceased", 0);
                Set(row, "dmypolyId", -1);
                Set(row, "vfxId", -1);
                Set(row, "vfxId1", -1);
                Set(row, "vfxId2", -1);
                Set(row, "vfxId3", -1);
                Set(row, "vfxId4", -1);
                Set(row, "vfxId5", -1);
                Set(row, "vfxId6", -1);
                Set(row, "vfxId7", -1);
            }

            var specs = new (int id, string name)[]
            {
                (639200, "Isshin Guard Signal 200216 Small RtoL"),
                (639201, "Isshin Guard Signal 200215 Small LtoR"),
                (639202, "Isshin Guard Signal 200210 JustGuard RtoL"),
                (639203, "Isshin Guard Signal 200211 JustGuard Clear"),
                (639204, "Isshin Guard Signal 200226 Special"),
                (639205, "Isshin Guard Signal 200229 Special2"),
                (639206, "Isshin Guard Signal 200231 Special2 3102"),
                (639207, "Isshin Guard Signal 400210 GuardStance"),
                (639208, "Isshin Guard Signal 200220 GuardAttack3101"),
                (639209, "Isshin Guard Signal 5025 CounterToken"),
                (639210, "Isshin Guard Signal 5027 AttackToken"),
                (639211, "Isshin Guard Signal 200250 Kengeki"),
                (639212, "Isshin Guard Signal 5026 ObserveToken"),
            };
            foreach (var (id, name) in specs)
            {
                if (p[id] != null)
                {
                    Console.WriteLine($"  SpEffectParam {id} exists, keep");
                    continue;
                }
                var row = CloneRow(p, 639100, id, name);
                SetupMarker(row);
                Console.WriteLine($"  + SpEffectParam {id} '{name}' (empty marker, clone 639100)");
            }
            SaveParam(bnd, "SpEffectParam", p);
        }
        SFUtil.EncryptNightreignRegulation(outReg, bnd);
        Console.WriteLine($"wrote {outReg} bytes={new FileInfo(outReg).Length}");
    }


    static void PatchS4B356(string baseReg, string outReg)
    {
        var bnd = SFUtil.DecryptNightreignRegulation(baseReg);
        var p = LoadParam(bnd, "LotResultPlayAreaParam", "LotResultPlayAreaParam");
        var row = p[196] ?? throw new Exception("LotResultPlayAreaParam row 196 missing");
        Console.WriteLine($"before 196: patternId={GetSourceInt(row,"patternId")} bossId1={GetSourceInt(row,"bossId1")} bossId2={GetSourceInt(row,"bossId2")} bossModifier1={GetSourceInt(row,"bossModifier1")}");
        // Night 1 watch boss arena: SmallBaseMapVariationParam 4924 "Night Boss - Bell-bearing Hunter (Elemer)".
        // Content override map/mapstudio/m49_24_00_00.msb.dcx replaces its boss part with Isshin c6390.
        SetQuiet(row, "bossId1", 4924);
        SaveParam(bnd, "LotResultPlayAreaParam", p);
        SFUtil.EncryptNightreignRegulation(outReg, bnd);
        var bnd2 = SFUtil.DecryptNightreignRegulation(outReg);
        var p2 = LoadParam(bnd2, "LotResultPlayAreaParam", "LotResultPlayAreaParam");
        var r2 = p2[196] ?? throw new Exception("readback row 196 missing");
        Console.WriteLine($"after 196: patternId={GetSourceInt(r2,"patternId")} bossId1={GetSourceInt(r2,"bossId1")} bossId2={GetSourceInt(r2,"bossId2")} bossModifier1={GetSourceInt(r2,"bossModifier1")}");
        Console.WriteLine($"wrote {outReg} bytes={new FileInfo(outReg).Length}");
    }

    static void PatchS4B359(string baseReg, string outReg)
    {
        var bnd = SFUtil.DecryptNightreignRegulation(baseReg);
        var p = LoadParam(bnd, "LotResultPlayAreaParam", "LotResultPlayAreaParam");
        var row = p[196] ?? throw new Exception("LotResultPlayAreaParam row 196 missing");
        Console.WriteLine($"before 196: patternId={GetSourceInt(row,"patternId")} bossId1={GetSourceInt(row,"bossId1")} bossId2={GetSourceInt(row,"bossId2")} bossModifier1={GetSourceInt(row,"bossModifier1")} bossModifier2={GetSourceInt(row,"bossModifier2")}");
        // S4-B3.59 night-2 test: restore Night 1 original (4971 Black knights)
        // and move Isshin (4924 m49_24) to Night 2 (bossId2).
        SetQuiet(row, "bossId1", 4971);
        SetQuiet(row, "bossId2", 4924);
        SaveParam(bnd, "LotResultPlayAreaParam", p);
        SFUtil.EncryptNightreignRegulation(outReg, bnd);
        var bnd2 = SFUtil.DecryptNightreignRegulation(outReg);
        var p2 = LoadParam(bnd2, "LotResultPlayAreaParam", "LotResultPlayAreaParam");
        var r2 = p2[196] ?? throw new Exception("readback row 196 missing");
        Console.WriteLine($"after 196: patternId={GetSourceInt(r2,"patternId")} bossId1={GetSourceInt(r2,"bossId1")} bossId2={GetSourceInt(r2,"bossId2")} bossModifier1={GetSourceInt(r2,"bossModifier1")} bossModifier2={GetSourceInt(r2,"bossModifier2")}");
        Console.WriteLine($"wrote {outReg} bytes={new FileInfo(outReg).Length}");
    }

    static void PatchS4B361(string baseReg, string outReg)
    {
        var bnd = SFUtil.DecryptNightreignRegulation(baseReg);
        var p = LoadParam(bnd, "SpEffectParam", "SpEffectParam");
        if (p[639360] != null) throw new Exception("SpEffectParam 639360 already exists");
        var row = CloneRow(p, 639300, 639360, "Isshin P1->P2 HP Phase Marker");
        SetupEmptyMarker(row);
        Set(row, "effectEndurance", -1f);
        SaveParam(bnd, "SpEffectParam", p);
        SFUtil.EncryptNightreignRegulation(outReg, bnd);
        var bnd2 = SFUtil.DecryptNightreignRegulation(outReg);
        var p2 = LoadParam(bnd2, "SpEffectParam", "SpEffectParam");
        var r2 = p2[639360] ?? throw new Exception("readback row 639360 missing");
        Console.WriteLine($"after 639360: name='{r2.Name}' effectEndurance={r2["effectEndurance"].Value.Value} spCategory={r2["spCategory"].Value.Value} vfxId={r2["vfxId"].Value.Value} behaviorId={r2["behaviorId"].Value.Value}");
        Console.WriteLine($"wrote {outReg} bytes={new FileInfo(outReg).Length}");
    }

    static void PatchS4B378(string baseReg, string outReg)
    {
        var bnd = SFUtil.DecryptNightreignRegulation(baseReg);
        var p = LoadParam(bnd, "SpEffectParam", "SpEffectParam");
        if (p[639361] != null) throw new Exception("SpEffectParam 639361 already exists");
        var row = CloneRow(p, 639300, 639361, "Isshin P1->P2 Transition Complete Marker");
        SetupEmptyMarker(row);
        Set(row, "effectEndurance", -1f);
        SaveParam(bnd, "SpEffectParam", p);
        SFUtil.EncryptNightreignRegulation(outReg, bnd);
        var bnd2 = SFUtil.DecryptNightreignRegulation(outReg);
        var p2 = LoadParam(bnd2, "SpEffectParam", "SpEffectParam");
        var r2 = p2[639361] ?? throw new Exception("readback row 639361 missing");
        if (Convert.ToSingle(r2["effectEndurance"].Value.Value) != -1f) throw new Exception("639361 effectEndurance != -1");
        if (GetSourceInt(r2, "animIdOffset") != -1) throw new Exception("639361 animIdOffset != -1");
        if (GetSourceInt(r2, "spCategory") != 0) throw new Exception("639361 spCategory != 0");
        if (GetSourceInt(r2, "stateInfo") != 0) throw new Exception("639361 stateInfo != 0");
        if (GetSourceInt(r2, "behaviorId") != -1) throw new Exception("639361 behaviorId != -1");
        Console.WriteLine($"after 639361: name='{r2.Name}' effectEndurance={r2["effectEndurance"].Value.Value} spCategory={r2["spCategory"].Value.Value} stateInfo={r2["stateInfo"].Value.Value} animIdOffset={r2["animIdOffset"].Value.Value} behaviorId={r2["behaviorId"].Value.Value}");
        Console.WriteLine($"wrote {outReg} bytes={new FileInfo(outReg).Length}");
    }

    static void PatchS4B365(string baseReg, string outReg)
    {
        var bnd = SFUtil.DecryptNightreignRegulation(baseReg);
        var p = LoadParam(bnd, "NpcThinkParam", "NpcThinkParam");
        var src = p[63900000] ?? throw new Exception("NpcThinkParam 63900000 missing");
        if (p[63900100] != null) throw new Exception("NpcThinkParam 63900100 already exists");
        if (GetSourceInt(src, "battleGoalID") != 900900)
            throw new Exception($"unexpected 63900000 battleGoalID={GetSourceInt(src, "battleGoalID")}, expected 900900");
        var row = CloneRow(p, 63900000, 63900100, "Isshin, the Sword Saint (P2 900901)");
        Set(row, "battleGoalID", 900901);
        SaveParam(bnd, "NpcThinkParam", p);
        SFUtil.EncryptNightreignRegulation(outReg, bnd);
        var bnd2 = SFUtil.DecryptNightreignRegulation(outReg);
        var p2 = LoadParam(bnd2, "NpcThinkParam", "NpcThinkParam");
        var r1 = p2[63900000] ?? throw new Exception("readback row 63900000 missing");
        var r2 = p2[63900100] ?? throw new Exception("readback row 63900100 missing");
        if (GetSourceInt(r2, "battleGoalID") != 900901) throw new Exception("readback 63900100 battleGoalID mismatch");
        if (GetSourceInt(r1, "battleGoalID") != 900900) throw new Exception("readback 63900000 battleGoalID changed");
        Console.WriteLine($"after 63900100: name='{r2.Name}' logicId={GetSourceInt(r2,"logicId")} battleGoalID={GetSourceInt(r2,"battleGoalID")} isGuard_Act={GetSourceInt(r2,"isGuard_Act")}");
        Console.WriteLine($"after 63900000: name='{r1.Name}' battleGoalID={GetSourceInt(r1,"battleGoalID")}");
        Console.WriteLine($"wrote {outReg} bytes={new FileInfo(outReg).Length}");
    }

    static void PatchS4B366(string baseReg, string outReg)
    {
        // S4-B3.66: 900901 is NR goal_list's VaristorTest AfterAttackAct goal.
        // Point the P2 NpcThinkParam at a clean custom battleGoalID 639900.
        var bnd = SFUtil.DecryptNightreignRegulation(baseReg);
        var p = LoadParam(bnd, "NpcThinkParam", "NpcThinkParam");
        var r1 = p[63900000] ?? throw new Exception("NpcThinkParam 63900000 missing");
        var r2 = p[63900100] ?? throw new Exception("NpcThinkParam 63900100 missing");
        if (GetSourceInt(r1, "battleGoalID") != 900900)
            throw new Exception($"unexpected 63900000 battleGoalID={GetSourceInt(r1, "battleGoalID")}, expected 900900");
        if (GetSourceInt(r2, "battleGoalID") != 900901)
            throw new Exception($"unexpected 63900100 battleGoalID={GetSourceInt(r2, "battleGoalID")}, expected 900901");
        Set(r2, "battleGoalID", 639900);
        r2.Name = "Isshin, the Sword Saint (P2 639900)";
        SaveParam(bnd, "NpcThinkParam", p);
        SFUtil.EncryptNightreignRegulation(outReg, bnd);
        var bnd2 = SFUtil.DecryptNightreignRegulation(outReg);
        var p2 = LoadParam(bnd2, "NpcThinkParam", "NpcThinkParam");
        var a = p2[63900000] ?? throw new Exception("readback row 63900000 missing");
        var b = p2[63900100] ?? throw new Exception("readback row 63900100 missing");
        if (GetSourceInt(a, "battleGoalID") != 900900) throw new Exception("readback 63900000 battleGoalID changed");
        if (GetSourceInt(b, "battleGoalID") != 639900) throw new Exception("readback 63900100 battleGoalID mismatch");
        Console.WriteLine($"after 63900100: name='{b.Name}' logicId={GetSourceInt(b,"logicId")} battleGoalID={GetSourceInt(b,"battleGoalID")} isGuard_Act={GetSourceInt(b,"isGuard_Act")}");
        Console.WriteLine($"after 63900000: name='{a.Name}' battleGoalID={GetSourceInt(a,"battleGoalID")}");
        Console.WriteLine($"wrote {outReg} bytes={new FileInfo(outReg).Length}");
    }


    static void PatchS4B367(string baseReg, string outReg)
    {
        // S4-B3.67: add private TalkParam 63940002 for the source battle cry
        // (24260100 "哼，喝啊啊啊啊！") while preserving 63940000/63940001.
        var bnd = SFUtil.DecryptNightreignRegulation(baseReg);
        var p = LoadParam(bnd, "TalkParam", "TalkParam");
        if (p[63940002] != null)
            throw new Exception("TalkParam 63940002 already exists");
        if (p[63940000] == null || p[63940001] == null)
            throw new Exception("expected existing TalkParam 63940000/63940001");
        if (p[21000100] == null)
            throw new Exception("TalkParam template 21000100 missing");
        var row = CloneRow(p, 21000100, 63940002, "Isshin P1->P2 battle cry (zhocn)");
        SetQuiet(row, "disableParam_NT", 0);
        SetQuiet(row, "msgId", 639400020);
        SetQuiet(row, "voiceId1", 639400020);
        SetQuiet(row, "isForceDisp", 0);
        SetQuiet(row, "playerTalkTarget", 1);
        Console.WriteLine("TalkParam 63940002: msgId=639400020 voiceId1=639400020");
        SaveParam(bnd, "TalkParam", p);
        SFUtil.EncryptNightreignRegulation(outReg, bnd);

        var bnd2 = SFUtil.DecryptNightreignRegulation(outReg);
        var p2 = LoadParam(bnd2, "TalkParam", "TalkParam");
        var a = p2[63940000] ?? throw new Exception("readback TalkParam 63940000 missing");
        var b = p2[63940001] ?? throw new Exception("readback TalkParam 63940001 missing");
        var c = p2[63940002] ?? throw new Exception("readback TalkParam 63940002 missing");
        if (GetSourceInt(a, "msgId") != 639400000 || GetSourceInt(a, "voiceId1") != 639400000)
            throw new Exception("readback TalkParam 63940000 changed");
        if (GetSourceInt(b, "msgId") != 639400010 || GetSourceInt(b, "voiceId1") != 639400010)
            throw new Exception("readback TalkParam 63940001 changed");
        if (GetSourceInt(c, "msgId") != 639400020 || GetSourceInt(c, "voiceId1") != 639400020
            || GetSourceInt(c, "disableParam_NT") != 0 || GetSourceInt(c, "playerTalkTarget") != 1)
            throw new Exception("readback TalkParam 63940002 fields mismatch");
        Console.WriteLine($"after 63940002: name='{c.Name}' msgId={GetSourceInt(c, "msgId")} voiceId1={GetSourceInt(c, "voiceId1")} playerTalkTarget={GetSourceInt(c, "playerTalkTarget")}");
        Console.WriteLine($"wrote {outReg} bytes={new FileInfo(outReg).Length}");
    }


    static void PatchS4B368(string baseReg, string outReg)
    {
        // S4-B3.68: delete the third dialogue line "要上了，只狼" (TalkParam 63940001).
        // Keep 63940000 (line1) and 63940002 (battle cry).
        var bnd = SFUtil.DecryptNightreignRegulation(baseReg);
        var p = LoadParam(bnd, "TalkParam", "TalkParam");
        var row = p[63940001] ?? throw new Exception("TalkParam 63940001 missing (expected B3.67)");
        if (p[63940000] == null || p[63940002] == null)
            throw new Exception("expected TalkParam 63940000/63940002 to remain");
        if (GetSourceInt(row, "msgId") != 639400010 || GetSourceInt(row, "voiceId1") != 639400010)
            throw new Exception("TalkParam 63940001 fields mismatch");
        if (!p.RemoveRow(row)) throw new Exception("failed to remove TalkParam 63940001");
        SaveParam(bnd, "TalkParam", p);
        SFUtil.EncryptNightreignRegulation(outReg, bnd);

        var bnd2 = SFUtil.DecryptNightreignRegulation(outReg);
        var p2 = LoadParam(bnd2, "TalkParam", "TalkParam");
        if (p2[63940001] != null) throw new Exception("readback TalkParam 63940001 still exists");
        var a = p2[63940000] ?? throw new Exception("readback TalkParam 63940000 missing");
        var c = p2[63940002] ?? throw new Exception("readback TalkParam 63940002 missing");
        if (GetSourceInt(a, "msgId") != 639400000 || GetSourceInt(a, "voiceId1") != 639400000)
            throw new Exception("readback TalkParam 63940000 changed");
        if (GetSourceInt(c, "msgId") != 639400020 || GetSourceInt(c, "voiceId1") != 639400020)
            throw new Exception("readback TalkParam 63940002 changed");
        Console.WriteLine($"after delete 63940001: rows={p2.Rows.Count}; 63940000 msgId={GetSourceInt(a, "msgId")}; 63940002 msgId={GetSourceInt(c, "msgId")}");
        Console.WriteLine($"wrote {outReg} bytes={new FileInfo(outReg).Length}");
    }


    static void PatchS4B369(string baseReg, string outReg)
    {
        // S4-B3.69: restore third dialogue line "要上了，只狼" (TalkParam 63940001).
        var bnd = SFUtil.DecryptNightreignRegulation(baseReg);
        var p = LoadParam(bnd, "TalkParam", "TalkParam");
        if (p[63940001] != null) throw new Exception("TalkParam 63940001 already exists");
        if (p[63940000] == null || p[63940002] == null)
            throw new Exception("expected TalkParam 63940000/63940002");
        if (p[21000100] == null) throw new Exception("TalkParam template 21000100 missing");
        var row = CloneRow(p, 21000100, 63940001, "Isshin P1->P2 line2 (zhocn)");
        SetQuiet(row, "disableParam_NT", 0);
        SetQuiet(row, "msgId", 639400010);
        SetQuiet(row, "voiceId1", 639400010);
        SetQuiet(row, "isForceDisp", 0);
        SetQuiet(row, "playerTalkTarget", 1);
        SaveParam(bnd, "TalkParam", p);
        SFUtil.EncryptNightreignRegulation(outReg, bnd);
        var bnd2 = SFUtil.DecryptNightreignRegulation(outReg);
        var p2 = LoadParam(bnd2, "TalkParam", "TalkParam");
        var r = p2[63940001] ?? throw new Exception("readback TalkParam 63940001 missing");
        if (GetSourceInt(r, "msgId") != 639400010 || GetSourceInt(r, "voiceId1") != 639400010
            || GetSourceInt(r, "disableParam_NT") != 0 || GetSourceInt(r, "playerTalkTarget") != 1)
            throw new Exception("readback TalkParam 63940001 fields mismatch");
        Console.WriteLine($"restored 63940001: name='{r.Name}' msgId={GetSourceInt(r,"msgId")} voiceId1={GetSourceInt(r,"voiceId1")} rows={p2.Rows.Count}");
        Console.WriteLine($"wrote {outReg} bytes={new FileInfo(outReg).Length}");
    }


    static void PatchS4B372(string baseReg, string outReg)
    {
        // S4-B3.72: revert dialogue to B3.68 two-line chain (remove TalkParam 63940001),
        // keep B3.71 AI (900900 only, no 63900100) and B3.70 Night1 row196.
        var bnd = SFUtil.DecryptNightreignRegulation(baseReg);
        var p = LoadParam(bnd, "TalkParam", "TalkParam");
        var row = p[63940001] ?? throw new Exception("TalkParam 63940001 missing (expected B3.71)");
        if (p[63940000] == null || p[63940002] == null)
            throw new Exception("expected TalkParam 63940000/63940002 to remain");
        if (GetSourceInt(row, "msgId") != 639400010 || GetSourceInt(row, "voiceId1") != 639400010)
            throw new Exception("TalkParam 63940001 fields mismatch");
        if (!p.RemoveRow(row)) throw new Exception("failed to remove TalkParam 63940001");
        SaveParam(bnd, "TalkParam", p);
        SFUtil.EncryptNightreignRegulation(outReg, bnd);
        var bnd2 = SFUtil.DecryptNightreignRegulation(outReg);
        var p2 = LoadParam(bnd2, "TalkParam", "TalkParam");
        if (p2[63940001] != null) throw new Exception("readback TalkParam 63940001 still exists");
        var a = p2[63940000] ?? throw new Exception("readback TalkParam 63940000 missing");
        var c = p2[63940002] ?? throw new Exception("readback TalkParam 63940002 missing");
        if (GetSourceInt(a, "msgId") != 639400000 || GetSourceInt(a, "voiceId1") != 639400000)
            throw new Exception("readback TalkParam 63940000 changed");
        if (GetSourceInt(c, "msgId") != 639400020 || GetSourceInt(c, "voiceId1") != 639400020)
            throw new Exception("readback TalkParam 63940002 changed");
        var nt = LoadParam(bnd2, "NpcThinkParam", "NpcThinkParam");
        if (nt[63900100] != null) throw new Exception("readback NpcThinkParam 63900100 should be absent");
        var m = nt[63900000] ?? throw new Exception("readback NpcThinkParam 63900000 missing");
        if (GetSourceInt(m, "battleGoalID") != 900900) throw new Exception("readback NpcThinkParam 63900000 changed");
        Console.WriteLine($"B3.72 talk rows={p2.Rows.Count}; 63940000 msgId={GetSourceInt(a,"msgId")}; 63940002 msgId={GetSourceInt(c,"msgId")}; battleGoalID={GetSourceInt(m,"battleGoalID")}");
        Console.WriteLine($"wrote {outReg} bytes={new FileInfo(outReg).Length}");
    }

    static void PatchS4B371(string baseReg, string outReg)
    {
        // S4-B3.71: remove B3.65 P2 NpcThinkParam 63900100; back to single
        // 900900 script (Fulghor-style same-script phase switch).
        var bnd = SFUtil.DecryptNightreignRegulation(baseReg);
        var p = LoadParam(bnd, "NpcThinkParam", "NpcThinkParam");
        var row = p[63900100] ?? throw new Exception("NpcThinkParam 63900100 missing (expected B3.70)");
        if (GetSourceInt(row, "battleGoalID") != 639900)
            throw new Exception($"unexpected NpcThinkParam 63900100 battleGoalID={GetSourceInt(row,"battleGoalID")}");
        var main = p[63900000] ?? throw new Exception("NpcThinkParam 63900000 missing");
        if (GetSourceInt(main, "battleGoalID") != 900900)
            throw new Exception($"unexpected NpcThinkParam 63900000 battleGoalID={GetSourceInt(main,"battleGoalID")}");
        if (!p.RemoveRow(row)) throw new Exception("failed to remove NpcThinkParam 63900100");
        SaveParam(bnd, "NpcThinkParam", p);
        SFUtil.EncryptNightreignRegulation(outReg, bnd);

        var bnd2 = SFUtil.DecryptNightreignRegulation(outReg);
        var p2 = LoadParam(bnd2, "NpcThinkParam", "NpcThinkParam");
        if (p2[63900100] != null) throw new Exception("readback NpcThinkParam 63900100 still exists");
        var m2 = p2[63900000] ?? throw new Exception("readback NpcThinkParam 63900000 missing");
        if (GetSourceInt(m2, "battleGoalID") != 900900)
            throw new Exception("readback NpcThinkParam 63900000 battleGoalID changed");
        Console.WriteLine($"removed 63900100; 63900000 battleGoalID={GetSourceInt(m2,"battleGoalID")}; rows={p2.Rows.Count}");
        Console.WriteLine($"wrote {outReg} bytes={new FileInfo(outReg).Length}");
    }

    static void PatchS4B370(string baseReg, string outReg)
    {
        // S4-B3.70: move Isshin back to Night1 watch boss:
        // LotResultPlayAreaParam 196 bossId1 4971 -> 4924, bossId2 4924 -> 4967.
        var bnd = SFUtil.DecryptNightreignRegulation(baseReg);
        var p = LoadParam(bnd, "LotResultPlayAreaParam", "LotResultPlayAreaParam");
        var r = p[196] ?? throw new Exception("LotResultPlayAreaParam 196 missing");
        if (GetSourceInt(r, "bossId1") != 4971 || GetSourceInt(r, "bossId2") != 4924)
            throw new Exception($"unexpected row196 bossId1={GetSourceInt(r,"bossId1")} bossId2={GetSourceInt(r,"bossId2")}");
        if (GetSourceInt(r, "patternId") != 196 || GetSourceInt(r, "playArea1") != 1011 || GetSourceInt(r, "playArea2") != 1005
            || GetSourceInt(r, "bossModifier1") != 440 || GetSourceInt(r, "bossModifier2") != 447)
            throw new Exception("row196 other fields mismatch");
        Set(r, "bossId1", 4924);
        Set(r, "bossId2", 4967);
        SaveParam(bnd, "LotResultPlayAreaParam", p);
        SFUtil.EncryptNightreignRegulation(outReg, bnd);
        var bnd2 = SFUtil.DecryptNightreignRegulation(outReg);
        var p2 = LoadParam(bnd2, "LotResultPlayAreaParam", "LotResultPlayAreaParam");
        var r2 = p2[196] ?? throw new Exception("readback row196 missing");
        if (GetSourceInt(r2, "bossId1") != 4924 || GetSourceInt(r2, "bossId2") != 4967)
            throw new Exception("readback row196 mismatch");
        Console.WriteLine($"after row196: patternId={GetSourceInt(r2,"patternId")} bossId1={GetSourceInt(r2,"bossId1")} bossId2={GetSourceInt(r2,"bossId2")} bossModifier1={GetSourceInt(r2,"bossModifier1")} bossModifier2={GetSourceInt(r2,"bossModifier2")}");
        Console.WriteLine($"wrote {outReg} bytes={new FileInfo(outReg).Length}");
    }

    static void Main(string[] args)
    {
        Console.OutputEncoding = Encoding.UTF8;
        if (args.Length >= 3 && args[0] == "s4b372")
        {
            PatchS4B372(args[1], args[2]);
            return;
        }
        if (args.Length >= 3 && args[0] == "s4b371")
        {
            PatchS4B371(args[1], args[2]);
            return;
        }
        if (args.Length >= 3 && args[0] == "s4b370")
        {
            PatchS4B370(args[1], args[2]);
            return;
        }
        if (args.Length >= 3 && args[0] == "s4b369")
        {
            PatchS4B369(args[1], args[2]);
            return;
        }
        if (args.Length >= 3 && args[0] == "s4b368")
        {
            PatchS4B368(args[1], args[2]);
            return;
        }
        if (args.Length >= 3 && args[0] == "s4b367")
        {
            PatchS4B367(args[1], args[2]);
            return;
        }
        if (args.Length >= 3 && args[0] == "s4b366")
        {
            PatchS4B366(args[1], args[2]);
            return;
        }
        if (args.Length >= 3 && args[0] == "s4b378")
        {
            PatchS4B378(args[1], args[2]);
            return;
        }
        if (args.Length >= 3 && args[0] == "s4b365")
        {
            PatchS4B365(args[1], args[2]);
            return;
        }
        if (args.Length >= 3 && args[0] == "s4b361")
        {
            PatchS4B361(args[1], args[2]);
            return;
        }
        if (args.Length >= 3 && args[0] == "s4b356")
        {
            PatchS4B356(args[1], args[2]);
            return;
        }
        if (args.Length >= 3 && args[0] == "s4b359")
        {
            PatchS4B359(args[1], args[2]);
            return;
        }
        if (args.Length >= 3 && args[0] == "gate7")
        {
            PatchGateCommon(args[1], args[2], 900900, 0);
            return;
        }
        if (args.Length >= 3 && args[0] == "gate8")
        {
            PatchGateCommon(args[1], args[2], 250000, 1);
            return;
        }
        if (args.Length >= 3 && args[0] == "gate8b")
        {
            PatchGateCommon(args[1], args[2], 900900, 1);
            return;
        }
        if (args.Length >= 3 && args[0] == "gate9")
        {
            PatchGate9(args[1], args[2]);
            return;
        }
        if (args.Length >= 3 && args[0] == "gate10")
        {
            PatchGate10(args[1], args[2]);
            return;
        }
        if (args.Length >= 3 && args[0] == "gate11")
        {
            PatchGate11(args[1], args[2]);
            return;
        }
        if (args.Length >= 3 && args[0] == "gate12")
        {
            PatchGate12(args[1], args[2]);
            return;
        }
        if (args.Length >= 3 && args[0] == "s4b2sps")
        {
            PatchS4B2SignalSpEffects(args[1], args[2]);
            return;
        }
        if (args.Length >= 3 && args[0] == "s4b310f")
        {
            PatchS4B310F(args[1], args[2]);
            return;
        }
        if (args.Length >= 3 && args[0] == "s4b311a")
        {
            PatchS4B311A(args[1], args[2]);
            return;
        }
        if (args.Length >= 3 && args[0] == "s4b312a")
        {
            PatchS4B312A(args[1], args[2]);
            return;
        }
        if (args.Length >= 3 && args[0] == "s4b313a")
        {
            PatchS4B313A(args[1], args[2]);
            return;
        }
        if (args.Length >= 3 && args[0] == "s4b315a")
        {
            PatchS4B315A(args[1], args[2]);
            return;
        }
        if (args.Length >= 3 && args[0] == "s4b315b")
        {
            PatchS4B315B(args[1], args[2]);
            return;
        }
        if (args.Length >= 3 && args[0] == "s4b315c")
        {
            PatchS4B315C(args[1], args[2]);
            return;
        }
        if (args.Length >= 3 && args[0] == "s4b316a")
        {
            PatchS4B316A(args[1], args[2]);
            return;
        }
        if (args.Length >= 3 && args[0] == "s4b316c")
        {
            PatchS4B316C(args[1], args[2]);
            return;
        }
        if (args.Length >= 3 && args[0] == "s4b316d")
        {
            PatchS4B316D(args[1], args[2]);
            return;
        }
        if (args.Length >= 3 && args[0] == "s4b316e")
        {
            PatchS4B316E(args[1], args[2]);
            return;
        }
        if (args.Length >= 3 && args[0] == "s4b337")
        {
            PatchS4B337(args[1], args[2]);
            return;
        }
        if (args.Length >= 3 && args[0] == "s4b344")
        {
            PatchS4B344(args[1], args[2]);
            return;
        }
        if (args.Length >= 3 && args[0] == "s4b346")
        {
            PatchS4B346(args[1], args[2]);
            return;
        }
        if (args.Length >= 3 && args[0] == "s4b345")
        {
            PatchS4B345(args[1], args[2]);
            return;
        }
        if (args.Length >= 3 && args[0] == "s4b320")
        {
            PatchS4B320(args[1], args[2]);
            return;
        }
        if (args.Length >= 3 && args[0] == "s4b320b")
        {
            PatchS4B320B(args[1], args[2]);
            return;
        }
        if (args.Length >= 3 && args[0] == "s4b321")
        {
            PatchS4B321(args[1], args[2]);
            return;
        }
        if (args.Length >= 3 && args[0] == "s4b321a")
        {
            PatchS4B321A(args[1], args[2]);
            return;
        }
        if (args.Length >= 3 && args[0] == "s4b321b")
        {
            PatchS4B321B(args[1], args[2]);
            return;
        }
        if (args.Length >= 3 && args[0] == "s4b321c")
        {
            PatchS4B321C(args[1], args[2]);
            return;
        }
        if (args.Length >= 3 && args[0] == "s4b323")
        {
            PatchS4B323(args[1], args[2]);
            return;
        }
        if (args.Length >= 3 && args[0] == "s4b326")
        {
            PatchS4B326(args[1], args[2]);
            return;
        }
        if (args.Length >= 3 && args[0] == "s4b327")
        {
            PatchS4B327(args[1], args[2]);
            return;
        }
        if (args.Length >= 3 && args[0] == "s4b350")
        {
            PatchS4B350(args[1], args[2]);
            return;
        }
        if (args.Length >= 3 && args[0] == "s4b332")
        {
            PatchS4B332(args[1], args[2]);
            return;
        }
        if (args.Length >= 4 && args[0] == "guardbreak")
        {
            PatchGuardBreakRate(args[1], args[2], int.Parse(args[3]));
            return;
        }
        if (args.Length >= 3 && args[0] == "gateS3")
        {
            PatchGateS3(args[1], args[2]);
            return;
        }
        if (args.Length < 2)
        {
            Console.WriteLine("usage: ParamPatch <base_regulation.bin> <out_regulation.bin>");
            return;
        }
        string baseReg = args[0];
        string outReg = args[1];
        var bnd = SFUtil.DecryptNightreignRegulation(baseReg);

        // 1. ChrModelParam 2130 -> 6390
        {
            var p = LoadParam(bnd, "ChrModelParam", "ChrModelParam");
            var row = CloneRow(p, 2130, 6390, "Isshin, the Sword Saint");
            Set(row, "disableParam_NT", 0);
            Set(row, "modelMemoryType", 4);
            Set(row, "texMemoryType", 4);
            Set(row, "cameraDitherFadeId", 110);
            SaveParam(bnd, "ChrModelParam", p);
        }

        // 2. NpcParam 10110000 (human-sized Sekiro port) -> 63900000
        {
            var p = LoadParam(bnd, "NpcParam", "NpcParam");
            var row = CloneRow(p, 10110000, 63900000, "Isshin, the Sword Saint");
            Set(row, "disableParam_NT", 0);
            Set(row, "behaviorVariationId", 63900);
            Set(row, "nameId", 0);
            Set(row, "hitHeight", 1.8f);
            Set(row, "hitRadius", 0.8f);
            Set(row, "chrHitHeight", 1.7f);
            Set(row, "chrHitRadius", 0.4f);
            Set(row, "hp", 99999);
            Set(row, "teamType", 6);
            Set(row, "spEffectID0", 5400);   // Animation Offset: None -> a000_* clips
            Set(row, "spEffectID2", 5319);
            Set(row, "spEffectID3", 7700);
            Set(row, "SoundBankId", -1);
            Set(row, "SfxResBankId", -1);
            Set(row, "lockCameraParamId", -1);
            float sa = args.Length > 2 ? float.Parse(args[2], System.Globalization.CultureInfo.InvariantCulture) : 80f;
            Set(row, "superArmorDurability", sa);
            SaveParam(bnd, "NpcParam", p);
        }

        // 3. NpcThinkParam 10110000 -> 63900000, Show Build do-nothing goal 11000
        {
            var p = LoadParam(bnd, "NpcThinkParam", "NpcThinkParam");
            var row = CloneRow(p, 10110000, 63900000, "Isshin, the Sword Saint");
            Set(row, "logicId", 10000);
            int battleGoal = args.Length > 3 ? int.Parse(args[3]) : 11000;
            Set(row, "battleGoalID", battleGoal);
            Set(row, "searchEye_dist", 9999);
            Set(row, "searchTargetLv1ForgetTime", 9999f);
            Set(row, "searchTargetLv2ForgetTime", 9999f);
            Set(row, "SightTargetForgetTime", 9999f);
            Set(row, "eye_dist", 9999);
            Set(row, "maxBackhomeDist", 9999);
            Set(row, "backhomeDist", 9999);
            Set(row, "backhomeBattleDist", 9999);
            Set(row, "BattleStartDist", 60);
            Set(row, "disablePathMove", 1);
            Set(row, "enableWeaponOnOff", 0);
            Set(row, "thinkAttr_doAdmirer", 0);
            SaveParam(bnd, "NpcThinkParam", p);
        }

        // 4. ScratchedPartsParam 213000 -> 639000
        {
            var p = LoadParam(bnd, "ScratchedPartsParam", "ScratchedPartsParam");
            var row = CloneRow(p, 213000, 639000, "[c6390] Isshin, the Sword Saint");
            Set(row, "characterId", 6390);
            SaveParam(bnd, "ScratchedPartsParam", p);
        }

        SFUtil.EncryptNightreignRegulation(outReg, bnd);
        Console.WriteLine($"wrote {outReg} bytes={new FileInfo(outReg).Length}");
    }
}
