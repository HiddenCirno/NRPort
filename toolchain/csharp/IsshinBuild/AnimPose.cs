using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using Havok;
using Havok.Formats.Tagfile;
using StudioCore.Utilities;
using StudioCore.Renderer;

// Diagnostic: compare frame-0 / last-frame poses of hk2016 clips.
static class AnimPoseTool
{
    public static void Run(string[] args)
    {
        // animpose <compendium> <clip hkx>...
        if (args.Length < 3) { Console.WriteLine("usage: animpose <comp> <clip>..."); return; }
        var comp = File.ReadAllBytes(args[1]);
        var poses = new Dictionary<string, (string name, int frames, float dur, List<HavokTransformData> first, List<HavokTransformData> last)>();
        foreach (var path in args.Skip(2))
        {
            var data = File.ReadAllBytes(path);
            var info = HavokFileInfo.Read(data);
            var ser = new HavokTagfileSerializer(Havok.hk2016.ClassSet.For(HavokProfile.SDT), TagfileDialect.Hk2016);
            ser.LoadCompendium(comp);
            var objs = ser.ReadAllObjects(data);
            var anim = objs.OfType<Havok.Shared.IHavokSplineAnimation>().First();
            int tracks = anim.TransformTrackCount, frames = anim.FrameCount, blocks = anim.BlockCount;
            int maxF = anim.MaxFramesPerBlock, floats = anim.FloatTrackCount;
            var blockOffsets = anim.BlockOffsets?.ToArray();
            var dataBytes = anim.Data.ToArray();
            var decoded = SplineCompressedAnimation.ReadSplineCompressedAnimByteBlock(false, dataBytes, tracks, blocks, blockOffsets, floats);
            HavokTransformData Sample(int track, float frame)
            {
                int span = maxF - 1; if (span <= 0) span = 1;
                int block = Math.Clamp((int)(frame / span), 0, decoded.Count - 1);
                float fib = Math.Max(0f, frame - block * span);
                return SampleTrack(decoded[block][track], fib);
            }
            var first = Enumerable.Range(0, tracks).Select(i => Sample(i, 0)).ToList();
            var last = Enumerable.Range(0, tracks).Select(i => Sample(i, frames - 1)).ToList();
            string nm = Path.GetFileNameWithoutExtension(path);
            poses[nm] = (nm, frames, anim.FrameDuration * frames, first, last);
            var deltas = Enumerable.Range(0, tracks).Select(i => (i, ang: 2.0 * Math.Acos(Math.Clamp(Math.Abs(Quaternion.Dot(first[i].Rotation, last[i].Rotation)), 0f, 1f)) * 180.0 / Math.PI)).OrderByDescending(x => x.ang).Take(4).ToList();
            Console.WriteLine($"loaded {nm} frames={frames} dur={anim.FrameDuration * frames:0.###} tracks={tracks} yawTop=" + string.Join(",", deltas.Select(d => $"t{d.i}:{d.ang:0.#}deg")));
            Console.WriteLine($"  rootRot first={first[0].Rotation} last={last[0].Rotation}");
        }
        double PoseDist(List<HavokTransformData> a, List<HavokTransformData> b)
        {
            int n = Math.Min(a.Count, b.Count);
            double sum = 0;
            for (int i = 0; i < n; i++)
            {
                float dot = Math.Abs(Quaternion.Dot(a[i].Rotation, b[i].Rotation));
                dot = Math.Clamp(dot, 0f, 1f);
                double ang = 2.0 * Math.Acos(dot);
                double dt = Vector3.Distance(a[i].Translation, b[i].Translation);
                sum += ang + dt * 10.0;
            }
            return sum / n;
        }
        var names = poses.Keys.ToList();
        foreach (var nm in names)
        {
            var p = poses[nm];
            Console.WriteLine($"== {nm} frames={p.frames} dur={p.dur:0.###}");
            foreach (var refNm in names)
            {
                if (refNm == nm) continue;
                var r = poses[refNm];
                Console.WriteLine($"   vs {refNm}: first-first={PoseDist(p.first, r.first):0.####} last-last={PoseDist(p.last, r.last):0.####} first-last={PoseDist(p.first, r.last):0.####} last-first={PoseDist(p.last, r.first):0.####}");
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
