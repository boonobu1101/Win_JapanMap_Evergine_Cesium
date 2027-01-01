using System.Buffers;
using System.Buffers.Binary;
using System.IO.Compression;
using System.Security.Cryptography;

namespace PinpEngine;

/// <summary>Read an original gzip or a losslessly compacted observation, one strip at a time.</summary>
internal static class FrameTexture
{
    // HBR1: dimensions, channel count, exact file size, SHA-256 of the original pixels.
    // Each strip is an independent length-prefixed Brotli stream of predictor residuals.
    private const int HeaderSize = 56, Rows = 128;
    internal const string Extension = ".hbr";
    private static ReadOnlySpan<byte> Magic => "HBR1"u8;

    private static FileStream Open(string root, string name, int channels, bool headerOnly = false)
    {
        string suffix = channels == 4 ? ".rgba" : ".r8";
        if (string.IsNullOrEmpty(name) || Path.GetFileName(name) != name ||
            !(name.EndsWith(suffix + ".gz", StringComparison.Ordinal) ||
              name.EndsWith(suffix + Extension, StringComparison.Ordinal)))
            throw new InvalidDataException("観測画像のファイル名が不正です。");
        string path = Path.Combine(root, "frames", name);
        FileStream Read(string p) => new(p, FileMode.Open, FileAccess.Read,
            FileShare.Read | FileShare.Delete, headerOnly ? 1 : 65536,
            headerOnly ? FileOptions.None : FileOptions.SequentialScan);
        try { return Read(path); }
        // A timeline or an export can still hold the manifest from just before compression.
        catch (FileNotFoundException) when (name.EndsWith(".gz", StringComparison.Ordinal))
        { return Read(Path.ChangeExtension(path, Extension)); }
    }

    internal static Stream OpenRead(string root, string name, int width, int height, int channels)
    {
        var file = Open(root, name, channels);
        try
        {
            if (file.Name.EndsWith(Extension, StringComparison.Ordinal))
                return new PackedReader(file, width, height, channels);
            return new GZipStream(file, CompressionMode.Decompress);
        }
        catch { file.Dispose(); throw; }
    }

    internal static bool Complete(string root, string name, int width, int height, int channels)
    {
        using var file = Open(root, name, channels, headerOnly: true);
        if (file.Name.EndsWith(Extension, StringComparison.Ordinal))
        {
            Span<byte> header = stackalloc byte[HeaderSize];
            return CheckHeader(file, width, height, channels, header);
        }
        if (file.Length < 18) return false;
        file.Seek(-4, SeekOrigin.End);
        Span<byte> size = stackalloc byte[4];
        file.ReadExactly(size);
        return BinaryPrimitives.ReadInt32LittleEndian(size) == checked(width * height * channels);
    }

    private static bool CheckHeader(FileStream file, int width, int height, int channels, Span<byte> h)
    {
        if (file.Length <= HeaderSize) return false;
        file.ReadExactly(h);
        return h[..4].SequenceEqual(Magic) &&
            BinaryPrimitives.ReadInt32LittleEndian(h[4..]) == width &&
            BinaryPrimitives.ReadInt32LittleEndian(h[8..]) == height &&
            BinaryPrimitives.ReadInt32LittleEndian(h[12..]) == channels &&
            BinaryPrimitives.ReadInt64LittleEndian(h[16..]) == file.Length;
    }

    private sealed class Strip(int capacity) : IDisposable
    {
        public readonly byte[] Pixels = ArrayPool<byte>.Shared.Rent(capacity);
        public readonly byte[] Planes = ArrayPool<byte>.Shared.Rent(capacity);
        public readonly byte[] Packed = ArrayPool<byte>.Shared.Rent(BrotliEncoder.GetMaxCompressedLength(capacity));
        public void Dispose()
        {
            ArrayPool<byte>.Shared.Return(Pixels);
            ArrayPool<byte>.Shared.Return(Planes);
            ArrayPool<byte>.Shared.Return(Packed);
        }
    }

    private sealed class PackedReader : Stream
    {
        private readonly FileStream _file;
        private readonly int _width, _height, _channels;
        private readonly byte[] _header = new byte[HeaderSize];
        private readonly IncrementalHash _digest;
        private readonly Strip _buffers;
        private int _row, _offset, _available;
        private bool _disposed;

        public PackedReader(FileStream file, int width, int height, int channels)
        {
            if (!CheckHeader(file, width, height, channels, _header))
                throw new InvalidDataException("圧縮した観測画像のヘッダーが不正です。");
            (_file, _width, _height, _channels) = (file, width, height, channels);
            _buffers = new Strip(checked(width * Math.Min(height, Rows) * channels));
            _digest = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        }

        internal bool DecodeStrip()
        {
            if (_row == _height) return false;
            int rows = Math.Min(Rows, _height - _row);
            int count = rows * _width * _channels;
            Span<byte> length = stackalloc byte[4];
            _file.ReadExactly(length);
            int size = BinaryPrimitives.ReadInt32LittleEndian(length);
            if (size <= 0 || size > BrotliEncoder.GetMaxCompressedLength(count))
                throw new InvalidDataException("圧縮ブロックの長さが不正です。");
            var packed = _buffers.Packed.AsSpan(0, size);
            var planes = _buffers.Planes.AsSpan(0, count);
            var pixels = _buffers.Pixels.AsSpan(0, count);
            _file.ReadExactly(packed);
            using var decoder = new BrotliDecoder();
            if (decoder.Decompress(packed, planes, out int consumed, out int written) != OperationStatus.Done ||
                consumed != size || written != count)
                throw new InvalidDataException("圧縮した観測画像を復元できません。");
            TexturePredictor.Decode(planes, pixels, _width, _channels);
            _digest.AppendData(pixels);
            _row += rows;
            if (_row == _height && (_file.Position != _file.Length ||
                !_header.AsSpan(24).SequenceEqual(_digest.GetHashAndReset())))
                throw new InvalidDataException("観測画像の照合に失敗しました。");
            _available = count;
            _offset = 0;
            return true;
        }

        public override int Read(Span<byte> buffer)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (buffer.IsEmpty || (_available == 0 && !DecodeStrip())) return 0;
            int count = Math.Min(_available, buffer.Length);
            _buffers.Pixels.AsSpan(_offset, count).CopyTo(buffer);
            _offset += count;
            _available -= count;
            return count;
        }
        public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));
        protected override void Dispose(bool disposing)
        {
            if (disposing && !_disposed)
            {
                _disposed = true;
                _digest.Dispose();
                _buffers.Dispose();
                _file.Dispose();
            }
            base.Dispose(disposing);
        }
        public override bool CanRead => !_disposed;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => (long)_width * _height * _channels;
        public override long Position
        {
            get => (long)_row * _width * _channels - _available;
            set => throw new NotSupportedException();
        }
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
