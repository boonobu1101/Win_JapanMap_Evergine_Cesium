using System.Numerics;
using Evergine.Bindings.CesiumNative;

namespace CommonGeoRenderer.Native;

// North increases with the row index. The border is dark for clamped sampling.
public sealed record RegionalLightMap(byte[] Intensity, int Width, int Height, Vector4 UvTransform);

public sealed record TerrainMesh(TerrainView View, Vector4[] Points, int Width, float Min, float Max)
{
    public SceneryMesh[] Scenery {get;init;}=[];
    public PavementLayer? Pavement {get;init;}
    public byte[]? MidPhoto {get;init;}
    public byte[]? FarPhoto {get;init;}
    public float[] LampGround {get;init;}=[];
    public Vector4[] Lamps { get; init; }=[];
    public byte[]? Emission { get; init; }
    public RegionalLightMap? RegionalLights { get; init; }
    public static TerrainMesh Build(TerrainView view, float[] heights, int width, CancellationToken token)
    {
        if (width != TerrainExtent.Width || heights.Length != checked(width * width))
            throw new ArgumentException(nameof(width));
        var camera = view.Camera;
        var (left, top) = view.Origin();
        var origin = TileRenderer.Ecef(camera, 0);
        var (sl, cl) = Math.SinCos(camera.Longitude * Math.PI / 180);
        var (sp, cp) = Math.SinCos(camera.Latitude * Math.PI / 180);
        var points = new Vector4[heights.Length];
        var earth = Ellipsoid.Wgs84();
        // WGS84 is axially symmetric. Rotate one native ECEF sample per parallel.
        var columns = new (double Sin, double Cos)[width];
        for (int x = 0; x < width; x++)
        {
            int pixel = left + TerrainExtent.Sample(x, camera.Zoom);
            var lon = GsiDem.Pixel(0, 0, camera.Zoom, pixel, top).Longitude;
            columns[x] = Math.SinCos(lon * Math.PI / 180);
        }
        for (int y = 0; y < width; y++)
        {
            token.ThrowIfCancellationRequested();
            int pixel = top + TerrainExtent.Sample(y, camera.Zoom);
            var lat = GsiDem.Pixel(0, 0, camera.Zoom, left, pixel).Latitude;
            var p = earth.CartographicToCartesian(Cartographic.FromDegrees(0, lat, 0));
            for (int x = 0; x < width; x++)
            {
                double dx = p.X * columns[x].Cos - origin.X, dy = p.X * columns[x].Sin - origin.Y, dz = p.Z - origin.Z;
                double radial = cl * dx + sl * dy;
                int i = y * width + x;
                points[i] = new((float)(cl * dy - sl * dx), (float)(cp * dz - sp * radial),
                    (float)(cp * radial + sp * dz), heights[i]);
            }
        }
        return new(view, points, width, heights.Min(), heights.Max());
    }
}
