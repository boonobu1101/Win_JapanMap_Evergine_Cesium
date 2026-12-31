using System.Numerics;
using CommonGeoRenderer;
using CommonGeoRenderer.Native;
using Win_AirMap.Models;
using Win_JapanMap.Aircraft;

internal static class HorizonChecks
{
    private static void Check(bool valid, string name)
    {
        if (!valid) throw new InvalidOperationException("Horizon: " + name);
    }

    internal static void Run()
    {
        foreach (double lon in new[] { -180, -120, 0, 139.7856, 180 })
        foreach (double lat in new[] { -85, -45, 0, 35.5536, 85 })
        {
            var native = TileRenderer.Ecef(new(lon, lat, 12), 0);
            var point = Wgs84Surface.Ecef(lon, lat);
            Check(Math.Abs(point.X - native.X) < 1e-6 && Math.Abs(point.Y - native.Y) < 1e-6 &&
                Math.Abs(point.Z - native.Z) < 1e-6, "WGS84 vs Cesium Native");
        }
        // WGS84 equator and meridian, in a local frame centred on the equator.
        const double a = 6378137, b = 6356752.314245;
        static Vector3 East(double metres, double height = 0)
        {
            double angle = metres / a;
            return new((float)(a * Math.Sin(angle)), 0, (float)(a * (Math.Cos(angle) - 1) + height));
        }
        var low = new CameraHorizon(0, new(0, 0, 2));
        Check(low.Visible(East(4500)) && !low.Visible(East(6000)), "2 m camera");
        Check(low.Visible(East(1000, -4)) && !low.Visible(East(6000, -4)), "negative DEM height");
        Check(!low.Visible(East(40000, 20)) && low.Visible(East(40000, 500)), "aircraft height");
        Check(low.Visible(East(150000, 3776)) && !low.Visible(East(150000)), "visible peak, hidden coast");
        var cruise = new CameraHorizon(0, new(0, 0, 10000));
        Check(cruise.Visible(East(300000)) && !cruise.Visible(East(400000)), "cruise altitude");
        Check(cruise.Visible(East(650000, 10000)) && !cruise.Visible(East(800000, 10000)), "two aircraft");
        var panned = new CameraHorizon(0, East(160000, 2));
        Check(panned.Visible(East(164000)) && !panned.Visible(East(166000)), "moving camera");
        var medium = new CameraHorizon(0, new(0, 0, 1000));
        const double arc = 112750;
        var north = new Vector3(0, (float)(b * Math.Sin(arc / b)), (float)(a * (Math.Cos(arc / b) - 1)));
        Check(medium.Visible(East(arc)) && !medium.Visible(north), "ellipsoid axes");
        Console.WriteLine("PASS WGS84 horizon, aircraft heights, mountain peak, moving camera");
    }

    internal static void Render(TileRenderer renderer)
    {
        var view = new TerrainView(139.78, 35.55, 12);
        const int n = TerrainExtent.Width;
        renderer.Upload(TerrainMesh.Build(view, new float[n*n], n, default), new byte[n*n*4]);
        renderer.Style = new() { Labels = true, GroundShadows = false, FarPixels = 40 };
        renderer.Rasterize = _ => new(Enumerable.Repeat((byte)255, 1024).ToArray(), 22);
        renderer.LookUp = 0;
        renderer.FocusHeight = 2;
        void Draw() => renderer.Draw(0, 0, 50, 1, true);
        renderer.UpdateAircraft([]);
        renderer.Places = [new("Near", 35.57, 139.78)];
        Draw();
        Check(renderer.Labels == 1, "near text label");
        renderer.Places = [new("Far", 35.65, 139.78)];
        Draw();
        Check(renderer.Labels == 0, "cosmetic label offset must not lift a hidden city");
        renderer.Places = [];
        var jet = new GeoAircraftAdapter().ConvertFrame([new RenderedAircraft
        {
            Key = "jet", Flight = "ANA793", TypeCode = "B763", Label = "ANA793",
            Lat = 35.91, Lon = 139.78, AltitudeFt = 1600
        }], true, renderer.Style).Single();
        renderer.UpdateAircraft([jet with { HeightMetres = 20 }]);
        Draw();
        Check(renderer.AircraftInstances == 0 && renderer.Labels == 0, "hidden aircraft and label");
        renderer.UpdateAircraft([jet with { HeightMetres = 500 }]);
        Draw();
        Check(renderer.AircraftInstances == 1 && renderer.Labels == 1 && renderer.AircraftPixels > 0,
            "visible aircraft and label");
        renderer.UpdateAircraft([]);
        renderer.FocusHeight = null;
        Console.WriteLine("PASS DX11 horizon with text anchors, B763 and aircraft label");
    }
}
