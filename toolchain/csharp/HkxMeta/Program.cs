using System.Globalization;
using System.Numerics;
using System.Text;
using System.Text.Json;
using Havok;
using Havok.Formats.Tagfile;
using Havok.Shared;
using Hk2016 = Havok.hk2016;

static class N
{
    public static string F(float v) => v.ToString("0.####", CultureInfo.InvariantCulture);
}

class Program
{
    static void Main(string[] args)
    {
        if (args.Length < 1)
        {
            Console.WriteLine("usage: HkxMeta <hkx_dir> [compendium] [out_json] [out_csv]");
            return;
        }
        var dir = args[0];
        var compPath = args.Length > 1 ? args[1] : Directory.EnumerateFiles(dir, "*.compendium").FirstOrDefault();
        var outJson = args.Length > 2 ? args[2] : Path.Combine(dir, "hkx_meta.json");
        var outCsv = args.Length > 3 ? args[3] : Path.Combine(dir, "hkx_meta.csv");

        var serializer = new HavokTagfileSerializer(Hk2016.ClassSet.For(HavokProfile.SDT), TagfileDialect.Hk2016);
        HavokCompendium? compendium = null;
        if (compPath != null && File.Exists(compPath))
        {
            try
            {
                compendium = serializer.ReadCompendium(File.ReadAllBytes(compPath));
                serializer.LoadCompendium(compendium);
                Console.WriteLine($"compendium: {Path.GetFileName(compPath)} sdk={compendium.Sdk}");
            }
            catch (Exception e)
            {
                Console.Error.WriteLine("compendium failed: " + e.Message);
            }
        }

        var records = new List<Dictionary<string, object?>>();
        foreach (var path in Directory.GetFiles(dir, "*.hkx").OrderBy(p => p, StringComparer.OrdinalIgnoreCase))
        {
            var rec = new Dictionary<string, object?>
            {
                ["file"] = Path.GetFileName(path),
                ["size"] = new FileInfo(path).Length
            };
            try
            {
                var data = File.ReadAllBytes(path);
                var info = HavokFileInfo.Read(data);
                rec["sdk"] = info.Sdk.ToString();
                rec["container"] = info.Container.ToString();
                rec["uses_compendium"] = info.UsesCompendium;

                var objects = serializer.ReadAllObjects(data);
                var types = objects.GroupBy(o => o.GetType().Name).ToDictionary(g => g.Key, g => g.Count());
                rec["types"] = types;

                var anim = objects.OfType<IHavokAnimation>().FirstOrDefault();
                var spline = anim as IHavokSplineAnimation;
                var inter = anim as IHavokInterleavedAnimation;
                if (anim != null)
                {
                    rec["duration"] = anim.Duration;
                    rec["transform_tracks"] = anim.TransformTrackCount;
                    rec["float_tracks"] = anim.FloatTrackCount;
                }
                if (spline != null)
                {
                    rec["frames"] = spline.FrameCount;
                    rec["blocks"] = spline.BlockCount;
                    rec["max_frames_per_block"] = spline.MaxFramesPerBlock;
                    rec["frame_duration"] = spline.FrameDuration;
                    rec["data_bytes"] = spline.Data.Count;
                }
                if (inter != null)
                {
                    rec["interleaved_transforms"] = inter.TransformCount;
                }
                if (anim is IHavokQuantizedAnimation q)
                {
                    rec["quantized_poses"] = q.PoseCount;
                }
                var binding = objects.OfType<IHavokAnimationBinding>().FirstOrDefault();
                if (binding != null)
                {
                    rec["blend_hint"] = binding.BlendHint;
                    rec["original_skeleton_name"] = binding.OriginalSkeletonName;
                    rec["binding_tracks"] = binding.TransformTrackToBoneIndices.Count;
                    rec["binding_float_tracks"] = binding.FloatTrackToFloatSlotIndices.Count;
                }
                var skel = objects.OfType<IHavokSkeleton>().FirstOrDefault();
                if (skel != null)
                {
                    rec["skeleton_name"] = skel.Name;
                    rec["bones"] = skel.BoneCount;
                    if (skel.BoneCount > 0)
                    {
                        var names = new List<string>();
                        var parents = new List<short>();
                        for (int i = 0; i < skel.BoneCount; i++)
                        {
                            names.Add(skel.GetBoneName(i) ?? "");
                            parents.Add(skel.GetParent(i));
                        }
                        rec["bone_names"] = names;
                        rec["bone_parents"] = parents;
                    }
                }
                var rf = objects.OfType<IHavokReferenceFrame>().FirstOrDefault();
                if (rf != null && rf.SampleCount > 0)
                {
                    rec["ref_up"] = new[] { rf.Up.X, rf.Up.Y, rf.Up.Z };
                    rec["ref_forward"] = new[] { rf.Forward.X, rf.Forward.Y, rf.Forward.Z };
                    rec["ref_duration"] = rf.Duration;
                    rec["ref_samples"] = rf.SampleCount;
                    var first = rf.GetSample(0);
                    var last = rf.GetSample(rf.SampleCount - 1);
                    rec["ref_first"] = new[] { first.X, first.Y, first.Z, first.W };
                    rec["ref_last"] = new[] { last.X, last.Y, last.Z, last.W };
                    float maxDisp = 0;
                    Vector3 start = new(first.X, first.Y, first.Z);
                    for (int i = 0; i < rf.SampleCount; i++)
                    {
                        var s = rf.GetSample(i);
                        var d = Vector3.Distance(start, new Vector3(s.X, s.Y, s.Z));
                        if (d > maxDisp) maxDisp = d;
                    }
                    rec["ref_max_disp"] = maxDisp;
                    rec["root_end_dx"] = last.X - first.X;
                    rec["root_end_dy"] = last.Y - first.Y;
                    rec["root_end_dz"] = last.Z - first.Z;
                    rec["root_end_yaw_deg"] = (last.W - first.W) * 180.0 / Math.PI;
                    rec["root_end_dist"] = Math.Sqrt(Math.Pow(last.X - first.X, 2) + Math.Pow(last.Z - first.Z, 2));
                }
            }
            catch (Exception e)
            {
                rec["error"] = e.GetType().Name + ": " + e.Message;
            }
            records.Add(rec);
            Console.WriteLine($"{rec["file"]}: {(rec.ContainsKey("error") ? rec["error"] : $"dur={rec.GetValueOrDefault("duration")} frames={rec.GetValueOrDefault("frames")} rf={rec.GetValueOrDefault("ref_samples")}")}");
        }

        File.WriteAllText(outJson, JsonSerializer.Serialize(records, new JsonSerializerOptions { WriteIndented = true }),
            new UTF8Encoding(false));

        var cols = new[]
        {
            "file", "size", "sdk", "duration", "frame_duration", "frames", "blocks", "transform_tracks",
            "float_tracks", "blend_hint", "ref_samples", "root_end_dx", "root_end_dy", "root_end_dz",
            "root_end_yaw_deg", "root_end_dist", "ref_max_disp", "original_skeleton_name", "error"
        };
        var sb = new StringBuilder();
        sb.AppendLine(string.Join(",", cols));
        foreach (var r in records)
        {
            var vals = cols.Select(c =>
            {
                if (!r.TryGetValue(c, out var v) || v == null) return "";
                if (v is double d) return d.ToString("0.####", CultureInfo.InvariantCulture);
                if (v is float f) return N.F(f);
                return v.ToString()!.Replace(",", ";");
            });
            sb.AppendLine(string.Join(",", vals));
        }
        File.WriteAllText(outCsv, sb.ToString(), new UTF8Encoding(false));
        Console.WriteLine($"Wrote {records.Count} records to {outJson} and {outCsv}");
    }
}
