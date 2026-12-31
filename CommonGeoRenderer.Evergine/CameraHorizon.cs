using System.Numerics;

namespace CommonGeoRenderer.Native;

internal static class Wgs84Surface
{
    internal const double Radius = 6378137;
    private const double Flattening = 1 / 298.257223563;
    internal const double EccentricitySquared = Flattening * (2 - Flattening);

    // Aircraft and trail samples lie on the ellipsoid before their display
    // height is added. Keep the hot loop in managed code and in double precision.
    internal static (double X, double Y, double Z) Ecef(double longitude, double latitude)
    {
        var (sl, cl) = Math.SinCos(longitude * Math.PI / 180);
        var (sp, cp) = Math.SinCos(latitude * Math.PI / 180);
        double n = Radius / Math.Sqrt(1 - EccentricitySquared * sp * sp);
        return (n * cp * cl, n * cp * sl, n * (1 - EccentricitySquared) * sp);
    }
}

// WGS84 in the terrain's east/north/up frame. Scaling the polar ECEF
// coordinate by a/b makes the ellipsoid a sphere. In that space a point
// is visible if the segment is no longer than the sum of both tangent
// lengths. Expand about the mesh origin to avoid subtracting Earth radii
// at metre-scale camera heights. All local positions include display gain.
internal readonly struct CameraHorizon
{
    internal readonly Vector4 Plane;
    internal readonly Vector4 Axis;

    internal CameraHorizon(double latitude, Vector3 eye)
    {
        const double a = Wgs84Surface.Radius;
        const double e2 = Wgs84Surface.EccentricitySquared;
        var (sin, cos) = Math.SinCos(latitude * Math.PI / 180);
        double inverseN = Math.Sqrt(1 - e2 * sin * sin) / a;
        double polar = Math.Sqrt(e2 / (1 - e2));
        Axis = new((float)(cos * polar), (float)(sin * polar), (float)(inverseN * .5), 0);
        float height = TangentSquared(eye, Axis);
        // A camera just below the ellipsoid (e.g. a negative DEM sample)
        // must still see its immediate surroundings.
        if (height < 0) eye.Z -= height;
        Axis = Axis with { W = 4 * Math.Max(0, height) };
        float z = Vector2.Dot(new(eye.Y, eye.Z), new(Axis.X, Axis.Y));
        var normal = (eye + z * new Vector3(0, Axis.X, Axis.Y)) * (2 * Axis.Z);
        Plane = new(normal + Vector3.UnitZ, eye.Z + .005f);
    }

    // Squared tangent length divided by twice the prime vertical radius N.
    private static float TangentSquared(Vector3 p, Vector4 axis)
    {
        float z = p.Y * axis.X + p.Z * axis.Y;
        return p.Z + (p.LengthSquared() + z * z) * axis.Z;
    }

    internal bool Visible(Vector3 p)
    {
        float margin = Vector4.Dot(new(p, 1), Plane);
        if (margin >= 0) return true;
        float tangent = TangentSquared(p, Axis);
        // Clamp negative DEM heights to sea level for occlusion only. Otherwise
        // low cameras can see holes in nearby terrain below the ellipsoid.
        return tangent < 0 ? margin >= tangent : margin * margin <= Axis.W * tangent;
    }
}

internal sealed partial class TerrainPass
{
    private CameraHorizon horizon;

    // Cull only wholly hidden triangles. The regular depth buffer handles
    // partially visible ridges, avoiding cuts through coarse terrain cells.
    private const string SurfaceCamera = """
        cbuffer Camera : register(b0) {
            row_major float4x4 vp;
            float4 settings,sky,tone,night,effects,eye,detail,layers,shadow,balance,sunLight,options,orbit;
            float4 weatherBounds,weatherStyle,horizonPlane,horizonAxis;
        }
        float HorizonMargin(float3 world) {
            float z=dot(world.yz,horizonAxis.xy);
            float tangent=world.z+(dot(world,world)+z*z)*horizonAxis.z;
            float margin=dot(float4(world,1),horizonPlane);
            // Only the sign is needed by SV_CullDistance; no square root.
            return max(margin-min(tangent,0),tangent*horizonAxis.w-margin*margin);
        }
        """ + OrbitProjection;
}
