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
    internal TerrainGrid? CompactGrid { get; private init; }

    public static TerrainMesh Build(TerrainView view, float[] heights, int width, CancellationToken token) =>
        Build(view, heights, width, token, false);

    // The tile loader can transfer ownership of its finished DEM. Once uploaded,
    // cameras and ground objects then need only the DEM and two small axes.
    public static TerrainMesh Build(TerrainView view, float[] heights, int width, CancellationToken token, bool takeHeightOwnership)
    {
        if (width != TerrainExtent.Width || heights.Length != checked(width * width))
            throw new ArgumentException(nameof(width));
        token.ThrowIfCancellationRequested();
        var grid = new TerrainGrid(view, heights, width, token);
        var points = GC.AllocateUninitializedArray<Vector4>(heights.Length);
        for (int y = 0; y < width; y++)
        {
            token.ThrowIfCancellationRequested();
            for (int x = 0; x < width; x++)
            {
                int i = y * width + x;
                points[i] = grid.Position(x, y, heights[i]);
            }
        }
        return new(view, points, width, heights.Min(), heights.Max()) { CompactGrid = takeHeightOwnership ? grid : null };
    }
}

// WGS84 is axially symmetric. Keep the native ECEF radius and height for
// each parallel, and the rotation for each meridian. The GPU upload and
// later camera samples use the same double-precision projection.
public sealed class TerrainGrid
{
    internal TerrainView View { get; }
    internal int Width { get; }
    private readonly Vector4[]? vertices;
    private readonly float[]? heights;
    private readonly (double Sin, double Cos)[] columns = [];
    private readonly (double Radius, double Dz)[] rows = [];
    private readonly float[] east, south;
    private readonly double originX, originY, sl, cl, sp, cp;

    // Arbitrary and caller-owned meshes must retain their supplied geometry.
    internal TerrainGrid(TerrainView view, Vector4[] points, int width)
    {
        View = view;
        Width = width;
        vertices = points;
        (east,south) = SampleAxes();
    }

    internal TerrainGrid(TerrainView view, float[] heights, int width, CancellationToken token)
    {
        View = view;
        Width = width;
        this.heights = heights;
        var camera = view.Camera;
        var (left, top) = view.Origin();
        var origin = TileRenderer.Ecef(camera, 0);
        originX = origin.X;
        originY = origin.Y;
        (sl, cl) = Math.SinCos(camera.Longitude * Math.PI / 180);
        (sp, cp) = Math.SinCos(camera.Latitude * Math.PI / 180);
        var earth = Ellipsoid.Wgs84();
        columns = new (double, double)[width];
        rows = new (double, double)[width];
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
            rows[y] = (p.X, p.Z - origin.Z);
        }
        (east,south) = SampleAxes();
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    internal Vector4 Position(int x, int y, float elevation)
    {
        var (radius, dz) = rows[y];
        var (sin, cos) = columns[x];
        double dx = radius * cos - originX, dy = radius * sin - originY;
        double radial = cl * dx + sl * dy;
        return new((float)(cl * dy - sl * dx), (float)(cp * dz - sp * radial),
            (float)(cp * radial + sp * dz), elevation);
    }

    public float Elevation(int i) => heights != null ? heights[i] : vertices![i].W;
    public Vector4 this[int i] => vertices != null ? vertices[i] : Position(i % Width, i / Width, heights![i]);

    // Building foundations are snapped to the nearest vertex using the
    // centre row and column. Project those axes only once per map.
    private (float[],float[]) SampleAxes()
    {
        var x = new float[Width];
        var y = new float[Width];
        for (int i = 0; i < Width; i++)
        {
            x[i] = this[Width/2 * Width + i].X;
            y[i] = -this[i * Width + Width/2].Y;
        }
        return (x,y);
    }

    public float NearestElevation(float x, float y)
    {
        static int Closest(float[] axis, float value)
        {
            int lo=0, hi=axis.Length-1;
            while (hi-lo>1)
            {
                int mid=(lo+hi)/2;
                if (axis[mid]<value) lo=mid; else hi=mid;
            }
            return value-axis[lo]<axis[hi]-value ? lo : hi;
        }
        return Elevation(Closest(south,-y)*Width+Closest(east,x));
    }
}
