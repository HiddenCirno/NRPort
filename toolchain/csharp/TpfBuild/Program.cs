using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using BCnEncoder.Decoder;
using BCnEncoder.Encoder;
using BCnEncoder.Shared;
using SoulsFormats;

class Program
{
    // new base -> (albedo source, metallic source or null=zero BC4, normal source, alphaTested)
    static readonly (string baseName, string a, string m, string n, bool alphaTested)[] Mapping =
    {
        ("helmet",    "c5409_helmet_a",    "c5409_helmet_m", "c5409_helmet_n",    false),
        // body/head 1m is a Mask1 map for the SSS shader, not a metallic map.
        ("body",      "c5409_body_a",      null,             "c5409_body_n",      false),
        ("head",      "c5409_head_a",      null,             "c5409_head_n",      false),
        ("eyeshadow", "c5409_eyeshadow_a", null,             "c5409_eyeshadow_n", true),
        ("helfur",    "c5409_helfur_a",    null,             "c5409_helfur_n",    true),
        ("hair",      "FC_A_0000_common_hair_a", null,       "FC_A_0000_common_hair_n", true),
        ("kimono",    "c5409_kimono_a",    "c5409_kimono_m", "c5409_kimono_n",    false),
        ("hoture",    "c5409_hoture_a",    null,             "c5409_hoture_n",    true),
        ("weapon00",    "c5409_weapon00_a",    "c5409_weapon00_m",    "c5409_weapon00_n",    false),
        ("weapon00_02", "c5409_weapon00_02_a", "c5409_weapon00_02_m", "c5409_weapon00_02_n", false),
        ("yari",       "c5409_weapon_a",    "c5409_weapon_m",    "c5409_weapon_n",    false),
        ("weapon01",   "c5409_weapon01_a",  "c5409_weapon01_m",  "c5409_weapon01_n",  false),
    };

    const string PrefixTag = "c6390";

    static void Main(string[] args)
    {
        if (args.Length < 3)
        {
            Console.WriteLine("usage: TpfBuild <c5408.tpf> <c5409.tpf> <out_dir> [prefix]");
            return;
        }
        string prefix = args.Length > 3 ? args[3] : PrefixTag;
        var src = new Dictionary<string, TPF.Texture>(StringComparer.OrdinalIgnoreCase);
        var inputs = new List<string> { args[0], args[1] };
        if (args.Length > 4 && !string.IsNullOrEmpty(args[4])) inputs.Add(args[4]);
        foreach (var p in inputs)
        {
            var tpf = TPF.Read(p);
            foreach (var t in tpf.Textures) src[t.Name] = t;
        }
        Console.WriteLine($"source textures={src.Count} (inputs={inputs.Count})");

        var decoder = new BcDecoder();
        var pixelCache = new Dictionary<string, ColorRgba32[,]>(StringComparer.OrdinalIgnoreCase);
        ColorRgba32[,] Pixels(string name)
        {
            if (!pixelCache.TryGetValue(name, out var px))
            {
                if (!src.TryGetValue(name, out var st))
                    throw new Exception($"missing source texture {name}");
                using var ms = new MemoryStream(st.Bytes);
                px = decoder.Decode2D(ms).ToArray();
                pixelCache[name] = px;
            }
            return px;
        }

        var hi = new TPF();
        var lo = new TPF();
        foreach (var spec in Mapping)
        {
            string b = spec.baseName;
            BuildAlbedo(src, Pixels, hi, lo, spec.a, $"{prefix}_{b}_a", spec.alphaTested);
            BuildNormal(src, Pixels, hi, lo, spec.n, $"{prefix}_{b}_n");
            BuildMetal(src, Pixels, hi, lo, spec.m, $"{prefix}_{b}_m");
        }
        BuildKimonoBlend(Pixels, hi, lo, prefix);

        Directory.CreateDirectory(args[2]);
        var outPath = Path.Combine(args[2], $"{prefix}_h.tpf");
        hi.Write(outPath);
        Console.WriteLine($"wrote {outPath} textures={hi.Textures.Count} bytes={new FileInfo(outPath).Length}");
        var lowPath = Path.Combine(args[2], $"{prefix}_l.tpf");
        lo.Write(lowPath);
        Console.WriteLine($"wrote {lowPath} textures={lo.Textures.Count} bytes={new FileInfo(lowPath).Length}");

        Validate(hi, "high");
        Validate(lo, "low");
    }

    static void BuildAlbedo(Dictionary<string, TPF.Texture> src, Func<string, ColorRgba32[,]> pixels, TPF hi, TPF lo,
        string srcName, string newName, bool alphaTested)
    {
        var st = src[srcName];
        var px = pixels(srcName);
        int h = px.GetLength(0), w = px.GetLength(1);
        byte[] hiBytes; byte hiFmt; string mode;
        if (!alphaTested && (st.Format == 0 || st.Format == 102))
        {
            // Source opaque albedo already in the target format family (BC1 sRGB / BC7 sRGB).
            hiBytes = CloneBytes(st.Bytes);
            hiFmt = st.Format == 0 ? (byte)0 : (byte)102;
            mode = $"copy fmt={hiFmt}";
        }
        else
        {
            var t = TransformAlbedo(px, alphaTested, out _);
            hiBytes = EncodeDds(t, CompressionFormat.Bc7, 99, CompressionQuality.Balanced); // BC7 sRGB
            hiFmt = 102;
            mode = alphaTested ? "BC7 sRGB alpha-binarized" : "BC7 sRGB";
        }
        hi.Textures.Add(new TPF.Texture(newName, hiFmt, 0, hiBytes, TPF.TPFPlatform.PC));
        Console.WriteLine($"[hi] {newName,-26} {w}x{h} fmt={hiFmt} {mode} bytes={hiBytes.Length}");

        var lowSrc = TransformAlbedo(px, alphaTested, out _);
        var lowPx = Downsample(lowSrc, 4, alphaTested);
        bool bc1 = hiFmt == 0;
        var lowBytes = EncodeDds(lowPx, bc1 ? CompressionFormat.Bc1 : CompressionFormat.Bc7, bc1 ? 72 : 99, CompressionQuality.Balanced);
        byte lowFmt = bc1 ? (byte)0 : (byte)102;
        lo.Textures.Add(new TPF.Texture(newName, lowFmt, 0, lowBytes, TPF.TPFPlatform.PC));
        Console.WriteLine($"[lo] {newName,-26} {lowPx.GetLength(1)}x{lowPx.GetLength(0)} fmt={lowFmt} bytes={lowBytes.Length}");
    }

    static ColorRgba32[,] TransformAlbedo(ColorRgba32[,] px, bool alphaTested, out int alphaCovered)
    {
        int h = px.GetLength(0), w = px.GetLength(1);
        var o = new ColorRgba32[h, w];
        int covered = 0;
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                var p = px[y, x];
                if (alphaTested)
                {
                    byte a = p.a >= 128 ? (byte)255 : (byte)0;
                    if (a != 0) covered++;
                    p.a = a;
                }
                else
                {
                    p.a = 255;
                }
                o[y, x] = p;
            }
        alphaCovered = covered;
        return o;
    }

    static void BuildNormal(Dictionary<string, TPF.Texture> src, Func<string, ColorRgba32[,]> pixels, TPF hi, TPF lo,
        string srcName, string newName)
    {
        var st = src[srcName];
        var px = pixels(srcName);
        int h = px.GetLength(0), w = px.GetLength(1);
        bool alphaOk = true;
        for (int y = 0; y < h && alphaOk; y++)
            for (int x = 0; x < w; x++)
                if (px[y, x].a < 250) { alphaOk = false; break; }

        byte[] hiBytes; string mode;
        if (st.Format == 106 && alphaOk)
        {
            hiBytes = CloneBytes(st.Bytes);
            mode = "copy fmt=106";
        }
        else
        {
            var t = ForceNormalAlpha(px);
            hiBytes = EncodeDds(t, CompressionFormat.Bc7, 98, CompressionQuality.Balanced); // BC7 UNORM
            mode = $"BC7 from fmt={st.Format} alphaFixed";
        }
        hi.Textures.Add(new TPF.Texture(newName, 106, 0, hiBytes, TPF.TPFPlatform.PC));
        Console.WriteLine($"[hi] {newName,-26} {w}x{h} fmt=106 {mode} bytes={hiBytes.Length}");

        var lowPx = Downsample(ForceNormalAlpha(px), 4, false);
        var lowBytes = EncodeDds(lowPx, CompressionFormat.Bc7, 98, CompressionQuality.Fast);
        lo.Textures.Add(new TPF.Texture(newName, 106, 0, lowBytes, TPF.TPFPlatform.PC));
        Console.WriteLine($"[lo] {newName,-26} {lowPx.GetLength(1)}x{lowPx.GetLength(0)} fmt=106 bytes={lowBytes.Length}");
    }

    static ColorRgba32[,] ForceNormalAlpha(ColorRgba32[,] px)
    {
        int h = px.GetLength(0), w = px.GetLength(1);
        var o = new ColorRgba32[h, w];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                var p = px[y, x];
                p.a = 255;
                o[y, x] = p;
            }
        return o;
    }

    static void BuildMetal(Dictionary<string, TPF.Texture> src, Func<string, ColorRgba32[,]> pixels, TPF hi, TPF lo,
        string srcName, string newName)
    {
        if (string.IsNullOrEmpty(srcName))
        {
            var zeroHi = EncodeDds(ZeroImage(64, 64), CompressionFormat.Bc4, 80, CompressionQuality.Fast);
            hi.Textures.Add(new TPF.Texture(newName, 103, 0, zeroHi, TPF.TPFPlatform.PC));
            var zeroLo = EncodeDds(ZeroImage(16, 16), CompressionFormat.Bc4, 80, CompressionQuality.Fast);
            lo.Textures.Add(new TPF.Texture(newName, 103, 0, zeroLo, TPF.TPFPlatform.PC));
            Console.WriteLine($"[hi] {newName,-26} 64x64 fmt=103 zero BC4 bytes={zeroHi.Length}");
            Console.WriteLine($"[lo] {newName,-26} 16x16 fmt=103 zero BC4 bytes={zeroLo.Length}");
            return;
        }
        var st = src[srcName];
        var px = pixels(srcName);
        int h = px.GetLength(0), w = px.GetLength(1);
        byte[] hiBytes = st.Format == 103 ? CloneBytes(st.Bytes) : EncodeDds(px, CompressionFormat.Bc4, 80, CompressionQuality.Balanced);
        string mode = st.Format == 103 ? "copy fmt=103" : $"BC4 from fmt={st.Format}";
        hi.Textures.Add(new TPF.Texture(newName, 103, 0, hiBytes, TPF.TPFPlatform.PC));
        Console.WriteLine($"[hi] {newName,-26} {w}x{h} fmt=103 {mode} bytes={hiBytes.Length}");

        var lowPx = Downsample(px, 4, false);
        var lowBytes = EncodeDds(lowPx, CompressionFormat.Bc4, 80, CompressionQuality.Fast);
        lo.Textures.Add(new TPF.Texture(newName, 103, 0, lowBytes, TPF.TPFPlatform.PC));
        Console.WriteLine($"[lo] {newName,-26} {lowPx.GetLength(1)}x{lowPx.GetLength(0)} fmt=103 bytes={lowBytes.Length}");
    }

    static ColorRgba32[,] ZeroImage(int w, int h)
    {
        var a = new ColorRgba32[h, w];
        var p = new ColorRgba32(0, 0, 0, 255);
        for (int y = 0; y < h; y++) for (int x = 0; x < w; x++) a[y, x] = p;
        return a;
    }

    static ColorRgba32[,] Downsample(ColorRgba32[,] src, int factor, bool thresholdAlpha)
    {
        int h = src.GetLength(0), w = src.GetLength(1);
        int nh = Math.Max(1, h / factor), nw = Math.Max(1, w / factor);
        var dst = new ColorRgba32[nh, nw];
        for (int y = 0; y < nh; y++)
            for (int x = 0; x < nw; x++)
            {
                long r = 0, g = 0, b = 0, a = 0; int n = 0;
                for (int yy = 0; yy < factor; yy++)
                    for (int xx = 0; xx < factor; xx++)
                    {
                        int sy = y * factor + yy, sx = x * factor + xx;
                        if (sy >= h) sy = h - 1;
                        if (sx >= w) sx = w - 1;
                        var p = src[sy, sx];
                        r += p.r; g += p.g; b += p.b; a += p.a; n++;
                    }
                byte aa = (byte)(a / n);
                if (thresholdAlpha) aa = aa >= 128 ? (byte)255 : (byte)0;
                dst[y, x] = new ColorRgba32((byte)(r / n), (byte)(g / n), (byte)(b / n), aa);
            }
        return dst;
    }

    static byte[] EncodeDds(ColorRgba32[,] img, CompressionFormat fmt, int dxgi, CompressionQuality quality)
    {
        var enc = new BcEncoder(fmt);
        enc.OutputOptions.GenerateMipMaps = true;
        enc.OutputOptions.DdsPreferDxt10Header = true;
        enc.OutputOptions.Quality = quality;
        var dds = enc.EncodeToDds(img);
        using var ms = new MemoryStream();
        dds.Write(ms);
        var bytes = ms.ToArray();
        if (bytes.Length >= 148 && bytes[84] == 'D' && bytes[85] == 'X' && bytes[86] == '1' && bytes[87] == '0')
            BitConverter.GetBytes(dxgi).CopyTo(bytes, 128);
        else
            Console.WriteLine($"WARN: DDS output does not have DX10 header (fmt={fmt})");
        return bytes;
    }

    // Bake Sekiro's Character_AMSN_[Tiling_MaskColorTint_Lining] layers into the
    // single-layer NR C[AMSN] maps (materials 6 / 21 in c5400.flver):
    //   base albedo * (color0 outer / color2 lining via 1m mask)
    //   + patternA albedo/normal tiled 8x8 overlaid by its alpha
    //   + patternA metal map (also tiled 8x8).
    static void BuildKimonoBlend(Func<string, ColorRgba32[,]> pixels, TPF hi, TPF lo, string prefix)
    {
        var baseA = pixels("c5409_kimono_a");
        var mask1 = pixels("c5409_kimono_1m");
        var patA = pixels("c5409_kimono_patternA_a");
        var patM = pixels("c5409_kimono_patternA_m");
        var patN = pixels("c5409_kimono_patternA_n");
        var baseN = pixels("c5409_kimono_n");

        int W = baseA.GetLength(1), H = baseA.GetLength(0);
        const float outer = 0.7607844f;
        const float linR = 0.33333334f, linG = 0.2627451f, linB = 0.2627451f;

        var albedo = new ColorRgba32[H, W];
        for (int y = 0; y < H; y++)
        {
            double v = (y + 0.5) / H;
            for (int x = 0; x < W; x++)
            {
                double u = (x + 0.5) / W;
                var b = baseA[y, x];
                var m = SampleClamp(mask1, u, v);
                var pa = SampleWrap(patA, u * 8.0, v * 8.0);
                // 1m is a mostly binary mask: dark = lining, bright = outer fabric.
                float mv = m.r / 255f;
                float lining = Math.Clamp((0.5f - mv) / 0.4f, 0f, 1f);
                float tr = outer * (1 - lining) + linR * lining;
                float tg = outer * (1 - lining) + linG * lining;
                float tb = outer * (1 - lining) + linB * lining;
                float br = b.r * tr, bg = b.g * tg, bb = b.b * tb;
                float a = pa.a / 255f;
                albedo[y, x] = new ColorRgba32(
                    ToByte(br * (1 - a) + pa.r * a),
                    ToByte(bg * (1 - a) + pa.g * a),
                    ToByte(bb * (1 - a) + pa.b * a),
                    255);
            }
        }

        int MW = 1024, MH = 1024;
        var metal = new ColorRgba32[MH, MW];
        for (int y = 0; y < MH; y++)
        {
            double v = (y + 0.5) / MH;
            for (int x = 0; x < MW; x++)
            {
                double u = (x + 0.5) / MW;
                var pm = SampleWrap(patM, u * 8.0, v * 8.0);
                byte val = pm.r;
                metal[y, x] = new ColorRgba32(val, val, val, 255);
            }
        }

        int NW = baseN.GetLength(1), NH = baseN.GetLength(0);
        var normal = new ColorRgba32[NH, NW];
        for (int y = 0; y < NH; y++)
        {
            double v = (y + 0.5) / NH;
            for (int x = 0; x < NW; x++)
            {
                double u = (x + 0.5) / NW;
                var bn = SampleClamp(baseN, u, v);
                var pa = SampleWrap(patA, u * 8.0, v * 8.0);
                var pn = SampleWrap(patN, u * 8.0, v * 8.0);
                float w = (pa.a / 255f) * 0.8f;
                normal[y, x] = new ColorRgba32(
                    ToByte(bn.r * (1 - w) + pn.r * w),
                    ToByte(bn.g * (1 - w) + pn.g * w),
                    ToByte(bn.b * (1 - w) + pn.b * w),
                    255);
            }
        }

        string nameA = $"{prefix}_kimono_blend_a";
        string nameN = $"{prefix}_kimono_blend_n";
        string nameM = $"{prefix}_kimono_blend_m";

        var hiA = EncodeDds(albedo, CompressionFormat.Bc7, 99, CompressionQuality.Balanced);
        hi.Textures.Add(new TPF.Texture(nameA, 102, 0, hiA, TPF.TPFPlatform.PC));
        Console.WriteLine($"[hi] {nameA,-26} {W}x{H} fmt=102 BC7 sRGB baked layered kimono bytes={hiA.Length}");

        var loA = Downsample(albedo, 4, false);
        var loAB = EncodeDds(loA, CompressionFormat.Bc7, 99, CompressionQuality.Balanced);
        lo.Textures.Add(new TPF.Texture(nameA, 102, 0, loAB, TPF.TPFPlatform.PC));
        Console.WriteLine($"[lo] {nameA,-26} {loA.GetLength(1)}x{loA.GetLength(0)} fmt=102 bytes={loAB.Length}");

        var hiN = EncodeDds(normal, CompressionFormat.Bc7, 98, CompressionQuality.Balanced);
        hi.Textures.Add(new TPF.Texture(nameN, 106, 0, hiN, TPF.TPFPlatform.PC));
        Console.WriteLine($"[hi] {nameN,-26} {NW}x{NH} fmt=106 BC7 baked layered kimono bytes={hiN.Length}");

        var loN = Downsample(normal, 4, false);
        var loNB = EncodeDds(loN, CompressionFormat.Bc7, 98, CompressionQuality.Fast);
        lo.Textures.Add(new TPF.Texture(nameN, 106, 0, loNB, TPF.TPFPlatform.PC));
        Console.WriteLine($"[lo] {nameN,-26} {loN.GetLength(1)}x{loN.GetLength(0)} fmt=106 bytes={loNB.Length}");

        var hiM = EncodeDds(metal, CompressionFormat.Bc4, 80, CompressionQuality.Balanced);
        hi.Textures.Add(new TPF.Texture(nameM, 103, 0, hiM, TPF.TPFPlatform.PC));
        Console.WriteLine($"[hi] {nameM,-26} {MW}x{MH} fmt=103 baked pattern metal bytes={hiM.Length}");

        var loM = Downsample(metal, 4, false);
        var loMB = EncodeDds(loM, CompressionFormat.Bc4, 80, CompressionQuality.Fast);
        lo.Textures.Add(new TPF.Texture(nameM, 103, 0, loMB, TPF.TPFPlatform.PC));
        Console.WriteLine($"[lo] {nameM,-26} {loM.GetLength(1)}x{loM.GetLength(0)} fmt=103 bytes={loMB.Length}");
    }

    static byte ToByte(float v) => (byte)Math.Clamp((int)Math.Round(v), 0, 255);

    static ColorRgba32 SampleClamp(ColorRgba32[,] px, double u, double v)
    {
        int h = px.GetLength(0), w = px.GetLength(1);
        double fx = u * w - 0.5, fy = v * h - 0.5;
        int x0 = (int)Math.Floor(fx), y0 = (int)Math.Floor(fy);
        double tx = fx - x0, ty = fy - y0;
        int x1 = Math.Clamp(x0 + 1, 0, w - 1), y1 = Math.Clamp(y0 + 1, 0, h - 1);
        x0 = Math.Clamp(x0, 0, w - 1); y0 = Math.Clamp(y0, 0, h - 1);
        return Blend4(px[y0, x0], px[y0, x1], px[y1, x0], px[y1, x1], tx, ty);
    }

    static ColorRgba32 SampleWrap(ColorRgba32[,] px, double u, double v)
    {
        int h = px.GetLength(0), w = px.GetLength(1);
        u -= Math.Floor(u); v -= Math.Floor(v);
        double fx = u * w - 0.5, fy = v * h - 0.5;
        int x0 = (int)Math.Floor(fx), y0 = (int)Math.Floor(fy);
        double tx = fx - x0, ty = fy - y0;
        int x1 = ((x0 + 1) % w + w) % w, y1 = ((y0 + 1) % h + h) % h;
        x0 = ((x0 % w) + w) % w; y0 = ((y0 % h) + h) % h;
        return Blend4(px[y0, x0], px[y0, x1], px[y1, x0], px[y1, x1], tx, ty);
    }

    static ColorRgba32 Blend4(ColorRgba32 p00, ColorRgba32 p10, ColorRgba32 p01, ColorRgba32 p11, double tx, double ty)
    {
        double w00 = (1 - tx) * (1 - ty), w10 = tx * (1 - ty), w01 = (1 - tx) * ty, w11 = tx * ty;
        return new ColorRgba32(
            ToByte((float)(p00.r * w00 + p10.r * w10 + p01.r * w01 + p11.r * w11)),
            ToByte((float)(p00.g * w00 + p10.g * w10 + p01.g * w01 + p11.g * w11)),
            ToByte((float)(p00.b * w00 + p10.b * w10 + p01.b * w01 + p11.b * w11)),
            ToByte((float)(p00.a * w00 + p10.a * w10 + p01.a * w01 + p11.a * w11)));
    }

    static byte[] CloneBytes(byte[] b) => (byte[])b.Clone();

    static void Validate(TPF tpf, string label)
    {
        var dec = new BcDecoder();
        int ok = 0, bad = 0;
        foreach (var t in tpf.Textures)
        {
            try
            {
                using var ms = new MemoryStream(t.Bytes);
                var arr = dec.Decode2D(ms).ToArray();
                int w = arr.GetLength(1), h = arr.GetLength(0);
                long r = 0, g = 0, b = 0, a = 0; int n = w * h;
                for (int y = 0; y < h; y++) for (int x = 0; x < w; x++) { var p = arr[y, x]; r += p.r; g += p.g; b += p.b; a += p.a; }
                Console.WriteLine($"[val-{label}] {t.Name,-26} {w}x{h} fmt={t.Format} mips={t.Mipmaps} mean=({r / (double)n:0.0},{g / (double)n:0.0},{b / (double)n:0.0},{a / (double)n:0.0})");
                ok++;
            }
            catch (Exception e)
            {
                Console.WriteLine($"[val-{label}] {t.Name} DECODE FAILED: {e.Message}");
                bad++;
            }
        }
        Console.WriteLine($"[val-{label}] decoded ok={ok} bad={bad}");
    }
}
