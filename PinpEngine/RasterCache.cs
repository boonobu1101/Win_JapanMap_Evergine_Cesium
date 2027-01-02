using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace PinpEngine;

// The recorder publishes immutable, content-keyed names. Cache the first mip
// nationwide, independent of location, viewing angle and playback speed.
internal sealed class RasterCache(string directory)
{
    private const long Budget = 2L * 1024 * 1024 * 1024;
    private byte[]? cloudBuffer;

    internal readonly record struct Raster(int Width, int Height, byte[] Data);

    internal static bool Halve(int width, int height) => width >= 2048 && (width | height) % 2 == 0;

    internal Raster Read(string root, string name, int width, int height, bool cloud, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        bool halve = Halve(width, height);
        int w = halve ? width / 2 : width, h = halve ? height / 2 : height;
        int bytes = checked(w * h * 4);
        var pixels = cloud && cloudBuffer?.Length == bytes ? cloudBuffer : GC.AllocateUninitializedArray<byte>(bytes);
        if (cloud) cloudBuffer = pixels;
        var result = new Raster(w, h, pixels);
        // The recorder can repackage an immutable gzip as lossless HBR
        // while the same observation is still in the playback window.
        var stem = Path.GetFileNameWithoutExtension(name);
        var id = SHA256.HashData(Encoding.UTF8.GetBytes($"{root}|{stem}|{width}x{height}"));
        string path = Path.Combine(directory, $"pinp-{Convert.ToHexString(id)}.rgba");
        try
        {
            using var cache = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            if (cache.Length == bytes)
            {
                cache.ReadExactly(pixels);
                return result;
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }

        using var src = FrameTexture.OpenRead(root, name, width, height, 4);
        if (halve)
        {
            Span<byte> rows = stackalloc byte[8192 * 8];
            var pair = rows[..(width * 8)];
            var words = MemoryMarshal.Cast<byte, uint>(pair);
            var output = MemoryMarshal.Cast<byte, uint>(pixels.AsSpan());
            for (int y = 0; y < h; y++)
            {
                token.ThrowIfCancellationRequested();
                src.ReadExactly(pair);
                for (int x = 0; x < width; x += 2)
                {
                    uint a = words[x], b = words[x+1], c = words[x+width], d = words[x+width+1];
                    output[y*w + x/2] = Average(a,b,c,d) | (Average(a>>8,b>>8,c>>8,d>>8) << 8);
                }
            }
        }
        else src.ReadExactly(pixels);
        if (src.ReadByte() != -1) throw new InvalidDataException("観測画像のサイズが不正です。");
        token.ThrowIfCancellationRequested();
        Save(path, pixels);
        return result;
    }

    private static uint Average(uint a, uint b, uint c, uint d)
    {
        const uint mask = 0x00ff00ff;
        return (((a & mask) + (b & mask) + (c & mask) + (d & mask) + 0x00020002) >> 2) & mask;
    }

    private void Save(string path, byte[] pixels)
    {
        // Always write to JapanMap's own directory, never the selected recorder.
        // Read-only disks, full drives or concurrent writers must not interrupt playback.
        try
        {
            var folder = Directory.CreateDirectory(directory);
            if (new DriveInfo(folder.Root.FullName).AvailableFreeSpace < pixels.Length + 512L * 1024 * 1024) return;
            long total = pixels.Length;
            foreach (var file in folder.EnumerateFiles("pinp-*.rgba").OrderByDescending(f => f.LastWriteTimeUtc))
            {
                if (file.Name.Length != 74 || file.Name.AsSpan(5, 64).ContainsAnyExcept("0123456789ABCDEF")) continue;
                total += file.Length;
                if (total > Budget) file.Delete();
            }
            var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllBytes(temp, pixels);
                File.Move(temp, path, overwrite: true);
            }
            finally { File.Delete(temp); }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { }
    }
}
