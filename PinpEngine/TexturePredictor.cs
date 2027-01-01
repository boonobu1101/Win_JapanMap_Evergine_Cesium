using System.Numerics;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;

namespace PinpEngine;

// Each strip starts with zero neighbours. All residuals wrap modulo 256.
internal static class TexturePredictor
{
    private static void Validate(ReadOnlySpan<byte> pixels, ReadOnlySpan<byte> planes, int width, int channels)
    {
        if (channels is not (1 or 4) || width <= 0 || pixels.Length != planes.Length ||
            pixels.Length % channels != 0 || pixels.Length / channels % width != 0)
            throw new ArgumentException("Invalid texture strip dimensions.");
    }

    // Consumes the residual buffer as scratch. R8 can decode in place.
    public static void Decode(Span<byte> planes, Span<byte> pixels, int width, int channels)
    {
        Validate(pixels, planes, width, channels);
        if (channels == 4 && pixels.Overlaps(planes)) throw new ArgumentException("RGBA requires separate buffers.");
        int size = planes.Length / channels;
        for (int row = 0; row < planes.Length; row += width)
        {
            bool above = channels == 4 && row % size != 0;
            int i = row, end = row + width;
            byte delta = 0;
            if (Ssse3.IsSupported)
            {
                // Prefix sum of 16 differences. Carry the last vertical delta
                // across lanes before adding pixels from the previous row.
                var carry = Vector128<byte>.Zero;
                for (; i <= end - 16; i += 16)
                {
                    var v = Vector128.LoadUnsafe(ref planes[i]);
                    v += Sse2.ShiftLeftLogical128BitLane(v, 1);
                    v += Sse2.ShiftLeftLogical128BitLane(v, 2);
                    v += Sse2.ShiftLeftLogical128BitLane(v, 4);
                    v += Sse2.ShiftLeftLogical128BitLane(v, 8);
                    v += carry;
                    carry = Ssse3.Shuffle(v, Vector128.Create((byte)15));
                    if (above) v += Vector128.LoadUnsafe(ref planes[i-width]);
                    v.StoreUnsafe(ref planes[i]);
                }
                delta = carry.GetElement(0);
            }
            for (; i < end; i++)
            {
                delta = unchecked((byte)(delta + planes[i]));
                planes[i] = unchecked((byte)(delta + (above ? planes[i-width] : 0)));
            }
        }
        if (channels == 1) planes.CopyTo(pixels);
        else Interleave(planes, pixels, size);
    }

    private static void Interleave(ReadOnlySpan<byte> planes, Span<byte> pixels, int size)
    {
        int i = 0;
        if (Sse2.IsSupported)
        {
            for (; i <= size - 16; i += 16)
            {
                var r = Vector128.LoadUnsafe(in planes[i]);
                var g = Vector128.LoadUnsafe(in planes[i + size]);
                var b = Vector128.LoadUnsafe(in planes[i + size*2]);
                var a = Vector128.LoadUnsafe(in planes[i + size*3]);
                var rg0 = Sse2.UnpackLow(r, g).AsUInt16();
                var rg1 = Sse2.UnpackHigh(r, g).AsUInt16();
                var ba0 = Sse2.UnpackLow(b, a).AsUInt16();
                var ba1 = Sse2.UnpackHigh(b, a).AsUInt16();
                Sse2.UnpackLow(rg0, ba0).AsByte().StoreUnsafe(ref pixels[4*i]);
                Sse2.UnpackHigh(rg0, ba0).AsByte().StoreUnsafe(ref pixels[4*i+16]);
                Sse2.UnpackLow(rg1, ba1).AsByte().StoreUnsafe(ref pixels[4*i+32]);
                Sse2.UnpackHigh(rg1, ba1).AsByte().StoreUnsafe(ref pixels[4*i+48]);
            }
        }
        for (; i < size; i++)
            for (int channel = 0; channel < 4; channel++)
                pixels[4*i + channel] = planes[i + channel*size];
    }
}
