using CommonGeoRenderer;
using System.Numerics;

namespace Win_JapanMap;

// Beyond the last imagery level keep the resident mesh and move only the eye.
// SkyPitch is independent of the orbit pitch, so reversing a descent restores
// the original aerial view. Zero in either direction means the horizon.
internal readonly record struct GroundCamera(double Steps = 0, float SkyPitch = 0)
{
    internal const double MaxSteps = 6;
    internal const float Limit = 88 * MathF.PI / 180;
    internal readonly record struct Pose(float Tilt, float Distance, float Pitch)
    {
        public float Height => Distance * MathF.Sin(Tilt);
        public float Radius => Distance * MathF.Cos(Tilt);

        // The renderer uses 0.001 × orbit distance as its near plane. A 2 mm
        // near plane loses most of the forward-depth precision on distant hills.
        // Lower the virtual pivot instead, preserving the eye and its direction.
        public Pose ForProjection(ref float focus)
        {
            const float minimum = 160;
            if (Distance >= minimum) return this;
            var adjusted = new Pose(MathF.Acos(Radius / minimum), minimum, Pitch);
            focus += Height - adjusted.Height;
            return adjusted;
        }
    }

    internal (TerrainView View, GroundCamera Camera) Zoom(TerrainView view, double delta)
    {
        double zoom = Math.Clamp(view.Zoom + Steps + delta, 4, 14 + MaxSteps);
        return (view with { Zoom = Math.Min(14, zoom) },
            zoom <= 14 ? default : this with { Steps = zoom - 14 });
    }

    internal Pose Resolve(float distance, float tilt, float lookUp)
    {
        if (Steps <= 0) return new(tilt, distance, lookUp - tilt);
        float t = (float)Math.Clamp(Steps / MaxSteps, 0, 1);
        float pitch = Math.Clamp(float.Lerp(lookUp - tilt, SkyPitch, t), -Limit, Limit);
        if (t >= 1) return new(MathF.PI / 2, 2, pitch);
        float height = 2 * MathF.Pow(Math.Max(1, distance * MathF.Sin(tilt) * .5f), 1 - t);
        float horizontal = distance * MathF.Cos(tilt) * MathF.Pow(2, -8 * t) * (1 - t);
        return new(MathF.Atan2(height, horizontal), float.Hypot(height, horizontal), pitch);
    }

    // The orbit stops moving down at its original lower bound. Beyond it
    // rotate just the optical axis instead of moving the eye underground.
    internal (float Tilt, float LookUp, GroundCamera Camera) Rotate(float tilt, float lookUp, float delta)
    {
        if (Steps > 0)
        {
            float t = (float)Math.Min(1, Steps / MaxSteps);
            float sky = Math.Clamp(SkyPitch - delta / t, -Limit, Limit);
            delta += (sky - SkyPitch) * t;
            if (t >= 1 || Math.Abs(delta) < 1e-6f) return (tilt, lookUp, this with { SkyPitch = sky });
            var orbit = default(GroundCamera).Rotate(tilt, lookUp, delta / (1 - t));
            return (orbit.Tilt, orbit.LookUp, this with { SkyPitch = sky });
        }
        float pitch = Math.Clamp(lookUp - tilt - delta, -1.54f, Limit);
        float next = Math.Clamp(tilt + delta, .15f, 1.54f);
        if (lookUp > .15f && delta > 0) next = Math.Clamp(.15f - pitch, .15f, 1.54f);
        return (next, pitch + next, this);
    }

    // Use the triangles already uploaded to DirectX, including the curved Earth
    // and the selected terrain scale. The outer rows have non-uniform spacing.
    internal float Focus(Vector4[] points, Pose pose, int east, int north, float yaw, float scale)
    {
        const int width = TerrainExtent.Width, center = width / 2 * width + width / 2;
        float ground = SurfaceHeight(points, pose.Radius, east, north, yaw, scale);
        return Math.Max(ground + 2 - pose.Height, float.Lerp(points[center].W * scale, ground, (float)Math.Min(1, Steps / MaxSteps)));
    }

    internal static float SurfaceHeight(Vector4[] points, float radius, int east, int north, float yaw, float scale,
        float offsetX = 0, float offsetY = 0)
    {
        const int width = TerrainExtent.Width, mid = width / 2, center = mid * width + mid;
        float spacing = points[center + 1].X - points[center].X;
        float x = east * spacing + MathF.Sin(yaw) * radius + offsetX;
        float y = north * spacing - MathF.Cos(yaw) * radius + offsetY;
        int row = 0, high = width - 1;
        while (high - row > 1)
        {
            int m = (row + high) / 2;
            if (points[m * width + mid].Y > y) row = m; else high = m;
        }
        int col = 0;
        high = width - 1;
        while (high - col > 1)
        {
            int m = (col + high) / 2;
            if (points[row * width + m].X < x) col = m; else high = m;
        }
        int i = row * width + col;
        Vector4 a = points[i], b = points[i + 1], c = points[i + width], d = points[i + width + 1];
        float u = Math.Clamp((x - a.X) / (b.X - a.X), 0, 1);
        float v = Math.Clamp((y - a.Y) / (c.Y - a.Y), 0, 1);
        Vector4 p = u + v <= 1 ? a + (b - a) * u + (c - a) * v : d + (c - d) * (1 - u) + (b - d) * (1 - v);
        return p.Z + p.W * scale;
    }
}

internal sealed partial class GeoPane
{
    private GroundCamera ground;
    // TerrainPass owns the mesh. Camera bookkeeping must not extend its lifetime.
    private WeakReference<Vector4[]>? groundPoints;
    private GroundCamera.Pose CameraPose => ground.Resolve(largeOrbitDistance ?? airportFilmDistance ?? view.Distance, tilt, renderer.LookUp);

    private void AdjustPitch(float delta) =>
        (tilt, renderer.LookUp, ground) = ground.Rotate(tilt, renderer.LookUp, delta);

    internal void SetGroundAngle(float degrees)
    {
        follow.IsChecked = false;
        Orbit = false;
        ground = new(GroundCamera.MaxSteps, degrees * MathF.PI / 180);
        renderer.LookUp = 0;
        tilt = .8f;
        Navigate(view with { Zoom = 14 });
    }

    internal void SetAerial(float angle = 1.54f)
    {
        follow.IsChecked = false;
        ground = default;
        renderer.LookUp = 0;
        tilt = angle;
        Draw();
    }
}
