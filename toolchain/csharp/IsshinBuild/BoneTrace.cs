using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Numerics;
using Havok;
using Havok.Formats.Tagfile;
using Havok.Shared;
using StudioCore.Utilities;
using StudioCore.Renderer;

static class BoneTraceTool
{
    static Matrix4x4 Local(TRS x)
        => Matrix4x4.CreateScale(x.S) * Matrix4x4.CreateFromQuaternion(x.R) * Matrix4x4.CreateTranslation(x.T);

    struct TRS { public Vector3 T; public Quaternion R; public Vector3 S; }

    static Matrix4x4 WorldRec(int i, TRS[] local, int[] parents, Matrix4x4[] cache, bool[] done)
    {
        if (done[i]) return cache[i];
        var m = Local(local[i]);
        if (parents[i] >= 0) m *= WorldRec(parents[i], local, parents, cache, done);
        cache[i] = m; done[i] = true; return m;
    }

    public static void Run(string[] args)
    {
        // bonetrace <skeleton.hkx> <compendium> <boneNamesCsv> <timesCsv> <clips...>
        if (args.Length < 7)
        {
            Console.WriteLine("usage: bonetrace <skel> <comp> <boneNamesCsv> <timesCsv> <clip>...");
            return;
        }
        var comp = File.ReadAllBytes(args[2]);
        var skelSer = new HavokTagfileSerializer(Havok.hk2016.ClassSet.For(HavokProfile.SDT), TagfileDialect.Hk2016);
        skelSer.LoadCompendium(comp);
        var skel = skelSer.ReadAllObjects(File.ReadAllBytes(args[1])).OfType<IHavokSkeleton>().First();
        int n = skel.BoneCount;
        var parents = Enumerable.Range(0, n).Select(i => (int)skel.GetParent(i)).ToArray();
        var bindLocal = Enumerable.Range(0, n).Select(i =>
        {
            var p = skel.GetReferencePose(i);
            return new TRS { T = p.Translation, R = p.Rotation, S = p.Scale };
        }).ToArray();
        var bindWorld = new Matrix4x4[n]; var bindDone = new bool[n];
        for (int i = 0; i < n; i++) WorldRec(i, bindLocal, parents, bindWorld, bindDone);
        var names = Enumerable.Range(0, n).Select(i => skel.GetBoneName(i)).ToArray();
        var wantedNames = args[3].Split(',', StringSplitOptions.RemoveEmptyEntries);
        Console.Write($"skel bones={n} bones=[");
        var wanted = new List<int>();
        foreach (var wn in wantedNames)
        {
            int idx = -1;
            for (int i = 0; i < n; i++) if (string.Equals(names[i], wn, StringComparison.OrdinalIgnoreCase)) { idx = i; break; }
            if (idx >= 0) wanted.Add(idx);
            Console.Write($"{wn}:{idx} ");
        }
        Console.WriteLine("]");
        var times = args[4].Split(',', StringSplitOptions.RemoveEmptyEntries).Select(s => float.Parse(s, CultureInfo.InvariantCulture)).ToArray();
        foreach (var clipPath in args.Skip(5))
        {
            var data = File.ReadAllBytes(clipPath);
            var ser = new HavokTagfileSerializer(Havok.hk2016.ClassSet.For(HavokProfile.SDT), TagfileDialect.Hk2016);
            ser.LoadCompendium(comp);
            var objs = ser.ReadAllObjects(data);
            var anim = objs.OfType<IHavokSplineAnimation>().First();
            var binding = objs.OfType<IHavokAnimationBinding>().FirstOrDefault();
            var trackToBone = binding?.TransformTrackToBoneIndices?.ToArray();
            int tracks = anim.TransformTrackCount;
            int frames = anim.FrameCount;
            int blocks = anim.BlockCount;
            int maxF = anim.MaxFramesPerBlock;
            var blockOffsets = anim.BlockOffsets?.ToArray();
            int floatTracks = anim.FloatTrackCount;
            var decoded = SplineCompressedAnimation.ReadSplineCompressedAnimByteBlock(false, anim.Data.ToArray(), tracks, blocks, blockOffsets, floatTracks);
            HavokTransformData Sample(int track, float frame)
            {
                int span = maxF - 1; if (span <= 0) span = 1;
                int block = Math.Clamp((int)(frame / span), 0, decoded.Count - 1);
                float fib = Math.Max(0f, frame - block * span);
                return SampleTrack(decoded[block][track], fib);
            }
            Console.WriteLine($"== {Path.GetFileNameWithoutExtension(clipPath)} dur={anim.Duration:0.###} frames={frames} tracks={tracks}");
            foreach (var t in times)
            {
                float frame = Math.Clamp(t / anim.FrameDuration, 0f, frames - 1);
                var local = new TRS[n];
                for (int b = 0; b < n; b++) local[b] = bindLocal[b];
                for (int tr = 0; tr < tracks; tr++)
                {
                    int b = trackToBone != null && tr < trackToBone.Length ? trackToBone[tr] : tr;
                    if (b < 0 || b >= n) continue;
                    var s = Sample(tr, frame);
                    local[b] = new TRS { T = s.Translation, R = s.Rotation, S = s.Scale };
                }
                var w = new Matrix4x4[n]; var done = new bool[n];
                for (int b = 0; b < n; b++) WorldRec(b, local, parents, w, done);
                Console.Write($"  t={t:0.###}:");
                foreach (var bi in wanted)
                {
                    var p = new Vector3(w[bi].M41, w[bi].M42, w[bi].M43);
                    // scale approx from basis lengths
                    float sx = new Vector3(w[bi].M11, w[bi].M12, w[bi].M13).Length();
                    float sy = new Vector3(w[bi].M21, w[bi].M22, w[bi].M23).Length();
                    float sz = new Vector3(w[bi].M31, w[bi].M32, w[bi].M33).Length();
                    Console.Write($" {names[bi]}=({p.X:0.##},{p.Y:0.##},{p.Z:0.##})s({sx:0.##},{sy:0.##},{sz:0.##})");
                }
                Console.WriteLine();
            }
        }
    }

    static HavokTransformData SampleTrack(SplineCompressedAnimation.TransformTrack t, float frameInBlock)
    {
        var x = new HavokTransformData();
        if (t.SplineScale != null)
            x.Scale = new Vector3(t.SplineScale.GetValueX(frameInBlock) ?? 1f, t.SplineScale.GetValueY(frameInBlock) ?? 1f, t.SplineScale.GetValueZ(frameInBlock) ?? 1f);
        else x.Scale = t.StaticScale;
        if (t.SplineRotation != null) x.Rotation = t.SplineRotation.GetValue(frameInBlock);
        else if (t.HasStaticRotation) x.Rotation = t.StaticRotation;
        else x.Rotation = Quaternion.Identity;
        if (t.SplinePosition != null)
            x.Translation = new Vector3(t.SplinePosition.GetValueX(frameInBlock) ?? 0f, t.SplinePosition.GetValueY(frameInBlock) ?? 0f, t.SplinePosition.GetValueZ(frameInBlock) ?? 0f);
        else x.Translation = t.StaticPosition;
        return x;
    }
}
