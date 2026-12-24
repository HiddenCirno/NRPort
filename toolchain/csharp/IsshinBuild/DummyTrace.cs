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

static class DummyTraceTool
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
        // dummytrace <skeleton.hkx> <compendium> <dx> <dy> <dz> <timesCsv> <clips...>
        if (args.Length < 8) { Console.WriteLine("usage: dummytrace <skel> <comp> <dx> <dy> <dz> <timesCsv> <clip>..."); return; }
        var comp = File.ReadAllBytes(args[2]);
        var skelData = File.ReadAllBytes(args[1]);
        var skelSer = new HavokTagfileSerializer(Havok.hk2016.ClassSet.For(HavokProfile.SDT), TagfileDialect.Hk2016);
        skelSer.LoadCompendium(comp);
        var skelObjs = skelSer.ReadAllObjects(skelData);
        var skel = skelObjs.OfType<IHavokSkeleton>().First();
        int n = skel.BoneCount;
        var parents = Enumerable.Range(0, n).Select(i => (int)skel.GetParent(i)).ToArray();
        var bindLocal = Enumerable.Range(0, n).Select(i =>
        {
            var p = skel.GetReferencePose(i);
            return new TRS { T = p.Translation, R = p.Rotation, S = p.Scale };
        }).ToArray();
        var bindWorld = new Matrix4x4[n]; var bindDone = new bool[n];
        for (int i = 0; i < n; i++) WorldRec(i, bindLocal, parents, bindWorld, bindDone);
        var dummy = new Vector3(float.Parse(args[3], CultureInfo.InvariantCulture), float.Parse(args[4], CultureInfo.InvariantCulture), float.Parse(args[5], CultureInfo.InvariantCulture));
        var times = args[6].Split(',', StringSplitOptions.RemoveEmptyEntries).Select(s => float.Parse(s, CultureInfo.InvariantCulture)).ToArray();
        int bone = -1;
        int rootBone = -1;
        for (int i = 0; i < n; i++)
        {
            if (skel.GetBoneName(i) == "R_Katana") bone = i;
            if (skel.GetBoneName(i) == "Root") rootBone = i;
        }
        Console.WriteLine($"skel bones={n} R_Katana={bone} Root={rootBone} dummy={dummy}");
        if (bone < 0) return;
        foreach (var clipPath in args.Skip(7))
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
            string name = Path.GetFileNameWithoutExtension(clipPath);
            Console.WriteLine($"== {name} dur={anim.Duration:0.###} frames={frames} tracks={tracks} bindTracks={trackToBone?.Length ?? -1}");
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
                var skin = Matrix4x4.Invert(bindWorld[bone], out var invBind) ? invBind * w[bone] : w[bone];
                var p = Vector3.Transform(dummy, skin);
                Vector3 rootP = Vector3.Zero;
                if (rootBone >= 0) rootP = new Vector3(w[rootBone].M41, w[rootBone].M42, w[rootBone].M43);
                Console.WriteLine($"  t={t:0.###} f={frame:0.##} dummy=({p.X:0.###},{p.Y:0.###},{p.Z:0.###}) root=({rootP.X:0.###},{rootP.Y:0.###},{rootP.Z:0.###}) horiz={MathF.Sqrt(p.X*p.X+p.Z*p.Z):0.###}");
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
