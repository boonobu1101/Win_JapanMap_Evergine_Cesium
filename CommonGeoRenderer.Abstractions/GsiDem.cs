using System.Globalization;

namespace CommonGeoRenderer;

public static class GsiDem
{
    public static float[] Parse(string text)
    {
        var result = new float[256 * 256];
        using var reader = new StringReader(text);
        for (int y = 0; y < 256; y++)
        {
            var row = reader.ReadLine()?.Split(',');
            if (row?.Length != 256) throw new InvalidDataException($"DEM row {y}");
            for (int x = 0; x < 256; x++)
            {
                var token = row[x].Trim();
                if (token is "" or "e") continue;
                if (!float.TryParse(token, NumberStyles.Float, CultureInfo.InvariantCulture, out float h)
                    || !float.IsFinite(h)) throw new InvalidDataException($"DEM {x},{y}");
                result[y * 256 + x] = h;
            }
        }
        if (!string.IsNullOrWhiteSpace(reader.ReadToEnd())) throw new InvalidDataException("DEM size");
        return result;
    }

    public static GeoCamera Pixel(int tileX, int tileY, int zoom, int x, int y)
    {
        var scale = 256d * (1 << zoom);
        return new GeoCamera((tileX * 256d + x + .5) / scale * 360 - 180,
            Math.Atan(Math.Sinh(Math.PI * (1 - 2 * (tileY * 256d + y + .5) / scale))) * 180 / Math.PI, zoom);
    }
}
