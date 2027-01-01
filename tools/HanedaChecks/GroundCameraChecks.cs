using System.Numerics;
using System.Text.Json;
using System.Windows.Interop;
using CommonGeoRenderer;
using CommonGeoRenderer.Native;
using Win_JapanMap;

internal static partial class Program
{
    private static void TestGroundCamera()
    {
        foreach (float tilt in new[] { .15f, .55f, 1.54f })
        {
            var start = new TerrainView(139.78, 35.55, 12.75);
            var view = start;
            GroundCamera camera = default;
            float previous = float.MaxValue;
            for (int i = 0; i < 29; i++)
            {
                (view, camera) = camera.Zoom(view, .25);
                var pose = camera.Resolve(view.Distance, tilt, .1f);
                Check(view.Level <= 14 && pose.Height >= 1.999f && pose.Height < previous,
                    "Ground zoom must descend without requesting higher resolution tiles");
                previous = pose.Height;
            }
            var level = camera.Resolve(view.Distance, tilt, .1f);
            Check(level.Height == 2 && level.Pitch == 0 && Math.Abs(level.Radius) < .001,
                "The zoom limit must place the eye on the horizon, 2 m above the selected location");
            var sky = camera.Rotate(tilt, .1f, -MathF.PI / 6).Camera;
            Check(Math.Abs(sky.Resolve(view.Distance, tilt, .1f).Pitch - MathF.PI / 6) < .0001f &&
                sky.Rotate(tilt, .1f, -10).Camera.SkyPitch == GroundCamera.Limit &&
                sky.Rotate(tilt, .1f, 10).Camera.SkyPitch == -GroundCamera.Limit, "Ground free look limits");
            Check(JsonSerializer.Deserialize<GroundCamera>(JsonSerializer.Serialize(sky)) == sky, "Ground bookmark");
            for (int i = 0; i < 29; i++) (view, camera) = camera.Zoom(view, -.25);
            Check(view == start && camera == default, "Ground zoom reversal");
        }
        var upward = default(GroundCamera).Rotate(.3f, 0, -.8f);
        Check(upward.Tilt >= .15f && Math.Abs(upward.LookUp - upward.Tilt - .5f) < .0001f, "Look above horizon");
        var ground = new GroundCamera(GroundCamera.MaxSteps);
        var horizon = ground.Resolve(4500, .55f, 0);
        const int n = TerrainExtent.Width;
        var vertices = new Vector4[n*n];
        // A sloping DEM with nonzero offsets puts the camera between samples.
        for (int j = 0; j < n; j++)
        for (int i = 0; i < n; i++)
        {
            float x = i - n/2 + .25f, y = n/2 - j + .25f;
            vertices[j*n+i] = new(x, y, -.5f, 100 + x + y);
        }
        float focus = ground.Focus(new TerrainGrid(default,vertices,n), horizon, 10, -3, 1.2f, 3);
        Check(Math.Abs(focus - 320.5f) < .001f, "Scaled terrain beneath the moving eye");
        var projected = horizon.ForProjection(ref focus);
        Check(projected.Distance >= 160 && Math.Abs(projected.Height + focus - 322.5f) < .001f &&
            Math.Abs(projected.Radius) < .001f && projected.Pitch == 0, "Horizon depth precision");
        TestGroundProjection();
        Console.WriteLine("PASS ground descent, reversal, horizon, sky, terrain scale and camera persistence");
    }

    private static void TestGroundProjection()
    {
        using var surface = new HwndSource(new HwndSourceParameters("GroundCamera",640,360){ WindowStyle=0 });
        using var renderer = new TileRenderer();
        renderer.Initialize(surface.Handle, 640, 360);
        renderer.SolarTime = DateTimeOffset.UnixEpoch;
        const int width = TerrainExtent.Width;
        var view = new TerrainView(135.24,34.43,14);
        var pixels = Enumerable.Repeat((byte)84,width*width*4).ToArray();
        renderer.Upload(TerrainMesh.Build(view, Enumerable.Repeat(40f,width*width).ToArray(), width, default), pixels);
        uint[] Frame(float degrees)
        {
            var camera = new GroundCamera(GroundCamera.MaxSteps, degrees * MathF.PI / 180);
            var pose = camera.Resolve(view.Distance, .8f, 0);
            float pivot = camera.Focus(renderer.Ground!, pose, 0, 0, .25f, 3);
            pose = pose.ForProjection(ref pivot);
            renderer.FocusHeight = pivot;
            renderer.LookUp = pose.Tilt + pose.Pitch;
            renderer.CaptureResolved(.25f, pose.Tilt, pose.Distance, 3);
            return renderer.VerifiedPixels.ToArray();
        }
        var level = Frame(0);
        var sky = Frame(30);
        int different = level.Zip(sky).Count(pair => pair.First != pair.Second);
        Check(different > level.Length/3 && different < level.Length * 2/3, "DX11 ground and sky proportions");
        Check(level.SequenceEqual(Frame(0)), "DX11 horizon did not restore");
        Console.WriteLine($"PASS DX11 eye 2 m above 3x DEM, horizon to +30 degrees changed {different}/{level.Length} pixels");

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        static WeakReference UploadCompact(TileRenderer renderer, TerrainView view, byte[] pixels)
        {
            var dem = Enumerable.Repeat(40f,width*width).ToArray();
            var mesh = TerrainMesh.Build(view, dem, width, default, takeHeightOwnership:true);
            renderer.Upload(mesh, pixels);
            return new(mesh.Points);
        }
        var uploaded = UploadCompact(renderer, view, pixels);
        GC.Collect();
        Check(!uploaded.IsAlive, "Terrain upload retained full CPU vertices");
        Check(level.SequenceEqual(Frame(0)) && sky.SequenceEqual(Frame(30)), "Compact DEM changed ground frames");
        Console.WriteLine("PASS DX11 compressed ground samples release uploaded vertices and preserve camera pixels");
    }
}
