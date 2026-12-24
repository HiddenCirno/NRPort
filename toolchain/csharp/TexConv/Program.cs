using System;
using System.Diagnostics;
using System.IO;
using BCnEncoder.Decoder;
using BCnEncoder.Encoder;
using BCnEncoder.Shared;
class Program {
  static void Main(string[] args) {
    var dec = new BcDecoder();
    using var fs = File.OpenRead(args[1]);
    var sw = Stopwatch.StartNew();
    var arr = dec.Decode2D(fs).ToArray();
    Console.WriteLine($"decode {sw.ElapsedMilliseconds}ms {arr.GetLength(1)}x{arr.GetLength(0)} first={arr[0,0]}");
    var fmt = args[2] switch { "bc1" => CompressionFormat.Bc1, "bc7" => CompressionFormat.Bc7, "bc4" => CompressionFormat.Bc4, _ => throw new Exception() };
    var enc = new BcEncoder(fmt);
    enc.OutputOptions.GenerateMipMaps = true;
    enc.OutputOptions.DdsPreferDxt10Header = true;
    enc.OutputOptions.Quality = CompressionQuality.Balanced;
    sw.Restart();
    var dds = enc.EncodeToDds(arr);
    using var ms = new MemoryStream(); dds.Write(ms);
    var data = ms.ToArray();
    Console.WriteLine($"encode {fmt} {sw.ElapsedMilliseconds}ms bytes={data.Length} magic={System.Text.Encoding.ASCII.GetString(data,0,4)} mips={BitConverter.ToInt32(data,28)} dxgi={(data.Length>148?BitConverter.ToInt32(data,128):0)}");
  }
}
