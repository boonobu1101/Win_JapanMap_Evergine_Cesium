using System.IO;
using System.Numerics;
using System.Windows.Media.Imaging;
using CommonGeoRenderer.Native;

namespace Win_JapanMap;

internal static partial class HanedaTerminalDetail
{
    private sealed partial class Model
    {
        // One small in-memory atlas feeds the existing scenery shader. No
        // separate material passes, external images or per-frame generation.
        private enum Panel
        {
            Plain, Glass, Curtain, Roof, Solar, Tire, Fan, Caution, Cargo, Gate, Shutter, Steel, Vent,
            Grass, Blocks, Tarmac, Grille,
            Exit16, Exit17, Tokyo, Yokohama, Terminal1, Terminal2, Kanpachi, Etc
        }

        private static class Materials
        {
            private const int W = 128, H = 96, Columns = 4, Rows = 4, SignRows = 4;
            internal static readonly SceneryImage Atlas = Paint();

            internal static Vector2 UV(Panel panel, float u, float v)
            {
                bool sign = panel >= Panel.Exit16;
                int i = sign ? (int)panel - (int)Panel.Exit16 : (int)panel - 1;
                int width = sign ? 2 * W : W, cols = sign ? 2 : Columns;
                int row = i / cols + (sign ? Rows : 0);
                // Sample at texel centres even at the edges of the atlas.
                return new(((i % cols) * width + .5f + u * (width - 1)) / (W * Columns),
                    (row * H + .5f + v * (H - 1)) / (H * (Rows + SignRows)));
            }

            private static SceneryImage Paint()
            {
                var pixels = new byte[W * H * Columns * (Rows + SignRows) * 4];
                for (int tile = 0; tile < Columns * Rows; ++tile)
                {
                    for (int y = 0; y < H; ++y)
                    for (int x = 0; x < W; ++x)
                    {
                        int rgb = Swatch((Panel)(tile + 1), x, y);
                        int at = ((tile / Columns * H + y) * W * Columns + tile % Columns * W + x) * 4;
                        pixels[at] = (byte)rgb;
                        pixels[at + 1] = (byte)(rgb >> 8);
                        pixels[at + 2] = (byte)(rgb >> 16);
                        pixels[at + 3] = 255;
                    }
                }
                // Rasterised once offline, no layout or fonts on the map thread.
                using var stream = File.OpenRead(Path.Combine(AppContext.BaseDirectory, "JapanMap", "scenery",
                    "haneda-detail", "road-signs.png"));
                var frame = BitmapFrame.Create(stream, BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.OnLoad);
                if (frame.PixelWidth != W * Columns || frame.PixelHeight != H * SignRows)
                    throw new InvalidDataException("Haneda road sign atlas");
                var bitmap = new FormatConvertedBitmap(frame, System.Windows.Media.PixelFormats.Bgra32, null, 0);
                bitmap.CopyPixels(pixels, W * Columns * 4, W * H * Columns * Rows * 4);
                return new(W * Columns, H * (Rows + SignRows), pixels);
            }

            private static int Swatch(Panel panel, int x, int y)
            {
                static int Gray(int value) => Math.Clamp(value, 0, 255) * 0x010101;
                static int Chevrons(int x, int y) => ((x + y / 4) / 14 & 1) == 0 ? 0xffbf32 : 0x242832;
                int edge = Math.Min(Math.Min(x, W - 1 - x), Math.Min(y, H - 1 - y));
                int grain = ((x * 13 + y * 19 + x * y * 3) & 7) - 3;
                switch (panel)
                {
                    case Panel.Grass:
                        int flecks = ((x * 631 + y * 1013 + x * y * 423) >> 4 & 31) - 15;
                        return Gray(219 + flecks + (x / 14 % 2) * 9 + grain);
                    case Panel.Blocks:
                        return Gray(x % 16 == 0 || y % 12 == 0 ? 161 : 227 + grain - (x / 16 + y / 12 * 3) % 4 * 6);
                    case Panel.Tarmac:
                        return Gray(221 + grain * 2 + ((x / 4 + y / 7) % 5) - (x % 32 == 0 ? 18 : 0));
                    case Panel.Grille:
                        return Gray(x % 6 < 2 || y % 22 <= 1 ? 90 : 212 + grain);
                    case Panel.Glass:
                    case Panel.Curtain:
                        // Broad sky and floor reflections with a narrow
                        // highlight. The framing is dark on both lit faces.
                        if (edge < 2 || x is 63 or 64 || (panel == Panel.Curtain && (x % 32 == 0 || y % 24 == 0)))
                            return 0x474d53;
                        int diagonal = (x + y / 2) % 64;
                        int glare = 3 * Math.Max(0, 16 - Math.Abs(diagonal - 37));
                        return Gray(204 - y + glare + (x / 32 % 2) * 13 + grain);
                    case Panel.Roof:
                        if (edge < 2) return 0x8a9498;
                        if (y < 7 || y > 88) return 0xb2babd;
                        return Gray(221 + grain + (x % 32 == 1 ? -42 : x % 32 == 2 ? 22 : 0));
                    case Panel.Solar:
                        if (edge < 2 || x % 32 < 2 || y % 24 < 2) return 0x849699;
                        return (x % 8 == 0 || y % 6 == 0) ? 0x436480 : 0x294461;
                    case Panel.Tire:
                    case Panel.Fan:
                    {
                        float a = (x - 63.5f) / 63.5f, b = (y - 47.5f) / 47.5f;
                        float radius = MathF.Sqrt(a * a + b * b);
                        float spoke = MathF.Cos(8 * MathF.Atan2(b, a));
                        if (panel == Panel.Fan)
                            return radius > .92f || radius < .18f ? 0x99a6ab : Gray((int)(82 + 41 * spoke));
                        if (radius > .57f) return Gray((int)(39 - 13 * b + (radius is > .74f and < .81f ? -11 : 0)));
                        if (radius > .47f) return 0xb9c3c9;
                        if (radius < .17f) return 0xb1bbbe;
                        return radius is > .24f and < .37f && spoke > .52f ? 0x293038 : Gray((int)(114 - 54 * b));
                    }
                    case Panel.Caution:
                        return Chevrons(x, y);
                    case Panel.Cargo:
                        if (edge < 5) return 0xc4cbcc;
                        if (Math.Abs(x - 64) <= 3 || y > 85) return 0x8e9da3;
                        if ((x + y) % 26 < 2 || (x - y + 104) % 26 < 2) return Gray(137);
                        return Gray(206 + grain + y / 4);
                    case Panel.Gate:
                        if (edge < 7) return 0x202830;
                        if (y > 83) return Chevrons(x, y);
                        if (y < 16 || x < 22 || x > 105) return 0x697985;
                        if (y < 43 && y > 25 && (x is >= 28 and <= 56 or >= 71 and <= 99))
                            return y < 29 ? 0x192933 : 0x405f74;
                        if (Math.Abs(x - 64) <= 1) return 0x45505a;
                        return Gray(157 + y / 2 + grain + (y % 5 == 0 ? -20 : 0));
                    case Panel.Shutter:
                        if (edge < 3 || Math.Abs(x - 64) < 2) return 0x3a454b;
                        return Gray(y % 7 < 2 ? 139 : 195 + grain);
                    case Panel.Vent:
                        if (edge < 5) return 0x99a6ab;
                        return y % 9 < 3 ? 0x6e838e : 0x323e44;
                    default:
                        return Gray(226 + grain + (x % 16 < 2 ? -27 : 0) - Math.Max(0, 14 - edge) * 3);
                }
            }
        }
    }
}
