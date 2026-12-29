using System.IO;
using System.IO.Compression;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using CommonGeoRenderer.Native;

namespace Win_JapanMap;

internal static partial class HanedaTerminalDetail
{
    private sealed record PackedDetail(SceneryMesh Header, PackedBuffer<Vector4> Vertices, PackedBuffer<uint> Indices)
    {
        internal SceneryMesh ForUpload(bool shadows, CancellationToken token) => Header with
        {
            Vertices = Vertices.ForUpload(token),
            Indices = Indices.ForUpload(token),
            CastShadow = shadows
        };
    }

    // Build compressed blocks as geometry is generated. Only the final GPU
    // upload needs contiguous arrays. Concurrent loads can share those arrays
    // while a consumer holds them, without keeping them alive after upload.
    internal sealed class PackedBuffer<T> where T : unmanaged
    {
        private static readonly int BlockSize = 1024 * 1024 / Unsafe.SizeOf<T>();
        private readonly byte[][] blocks;
        private readonly int count;
        private WeakReference<T[]>? upload;

        private PackedBuffer(byte[][] blocks, int count) => (this.blocks, this.count) = (blocks, count);

        internal T[] ForUpload(CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            if (upload != null && upload.TryGetTarget(out var cached)) return cached;
            var data = GC.AllocateUninitializedArray<T>(count);
            var target = data.AsSpan();
            foreach (var block in blocks)
            {
                token.ThrowIfCancellationRequested();
                using var source = new MemoryStream(block, writable: false);
                using var decoder = new DeflateStream(source, CompressionMode.Decompress);
                int length = Math.Min(target.Length, BlockSize);
                decoder.ReadExactly(MemoryMarshal.AsBytes(target[..length]));
                target = target[length..];
            }
            upload = new(data);
            return data;
        }

        internal sealed class Builder(CancellationToken token)
        {
            private readonly List<byte[]> blocks = [];
            private readonly T[] pending = GC.AllocateUninitializedArray<T>(BlockSize);
            private readonly MemoryStream scratch = new();
            private int used;
            internal int Count { get; private set; }

            internal void Add(T item)
            {
                pending[used++] = item;
                Count++;
                if (used == pending.Length) Flush();
            }

            private void Flush()
            {
                token.ThrowIfCancellationRequested();
                scratch.SetLength(0);
                using (var compressor = new DeflateStream(scratch, CompressionLevel.Fastest, leaveOpen: true))
                    compressor.Write(MemoryMarshal.AsBytes(pending.AsSpan(0, used)));
                blocks.Add(scratch.ToArray());
                used = 0;
            }

            internal PackedBuffer<T> Finish()
            {
                token.ThrowIfCancellationRequested();
                if (used > 0) Flush();
                return new(blocks.ToArray(), Count);
            }
        }
    }
}
