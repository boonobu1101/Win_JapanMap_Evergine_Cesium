using System;
using System.IO;
using System.Numerics;

namespace Himawari.Link;

/// <summary>Shader Model 5 sources and the precipitation draw contract. No device dependencies.</summary>
public static class HimawariGpu
{
    private static readonly Lazy<string> Clouds = new(() => Load("Clouds"));
    private static readonly Lazy<string> Fall = new(() => Load("Precipitation"));
    private static readonly Lazy<string> Surface = new(() => Load("Surface"));
    public static string CloudShader => Clouds.Value;
    public static string FallShader => Fall.Value;
    public static string SurfaceShader => Surface.Value;
    public const int FallVertexCount = 6 * (3 * 81 + 3 * 4096);
    public const int NoiseWidth = 128, NoiseHeight = 64;
    public const int FallConstantCount = 7;
    public const int CloudConstantCount = 7;

    private static string Load(string name)
    {
        using var stream = typeof(HimawariGpu).Assembly.GetManifestResourceStream($"Himawari.Link.{name}.hlsl")
            ?? throw new InvalidDataException($"Missing {name}.hlsl");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    public static byte[] CreateStreakNoise()
    {
        var noise = new byte[NoiseWidth * NoiseHeight];
        new Random(1928).NextBytes(noise);
        return noise;
    }

    /// <summary>Local east/north metres to U,V at the scene origin and increments per metre.</summary>
    public static Vector4 WeatherUv(double longitude, double latitude, double west, double south, double east, double north)
    {
        double du = 1 / (east - west), dv = 1 / (south - north);
        return new((float)((longitude - west) * du), (float)((latitude - north) * dv),
            (float)(du / (111320 * Math.Cos(latitude * Math.PI / 180))), (float)(dv / 110950));
    }

    /// <summary>Write b11. Positions are in metres in a common east/north/up coordinate system.</summary>
    public static void WriteFallConstants(Span<Vector4> target, in Matrix4x4 matrix, Vector3 eye,
        double seconds, Vector4 mapUv, uint width, uint height, float strength, float night)
    {
        target[0] = new(matrix.M11, matrix.M12, matrix.M13, matrix.M14);
        target[1] = new(matrix.M21, matrix.M22, matrix.M23, matrix.M24);
        target[2] = new(matrix.M31, matrix.M32, matrix.M33, matrix.M34);
        target[3] = new(matrix.M41, matrix.M42, matrix.M43, matrix.M44);
        target[4] = new(eye, (float)(seconds % 4096));
        target[5] = mapUv;
        target[6] = new(width, height, strength, night);
    }

    /// <summary>Write b10 for a WGS84 east/north/up tangent plane, including normal or reversed depth.</summary>
    public static void WriteCloudConstants(Span<Vector4> cloudCamera, in Matrix4x4 matrix,
        in Matrix4x4 projection, Vector3 eye, double longitude, double latitude, CloudRegion patch,
        float opacity, float night, bool reverseZ, uint sceneWidth)
    {
        const double toDegrees = 180 / Math.PI, a = 6378137, polar = a / 6356752.314245;
        var (sin, cos) = Math.SinCos(latitude / toDegrees);
        double n = a / Math.Sqrt(cos * cos + sin * sin / (polar * polar));
        Vector3 ToEarth(Vector3 v) => new((float)(cos * v.Z - sin * v.Y), v.X,
            (float)((cos * v.Y + sin * v.Z) * polar));
        var eyeEarth = ToEarth(eye) + new Vector3((float)(n * cos), 0, (float)(n * sin / polar));
        var right = new Vector3(matrix.M11, matrix.M21, matrix.M31);
        var up = new Vector3(matrix.M12, matrix.M22, matrix.M32);
        var forward = new Vector3(matrix.M14, matrix.M24, matrix.M34);
        double du = 1 / (patch.East - patch.West), dv = 1 / (patch.North - patch.South);
        double texelsPerMetre = Math.Max(patch.Width * du / cos, patch.Height * dv) * toDegrees / a;
        cloudCamera[0] = new(eyeEarth, opacity);
        cloudCamera[1] = new(ToEarth(forward), night);
        cloudCamera[2] = new(ToEarth(right / right.LengthSquared()), projection.M33);
        cloudCamera[3] = new(ToEarth(up / up.LengthSquared()), projection.M43);
        cloudCamera[4] = new((float)((longitude - patch.West) * du), (float)(patch.North * dv),
            (float)(toDegrees * du), (float)(-toDegrees * dv));
        cloudCamera[5] = new(reverseZ ? 0 : 1, (float)(texelsPerMetre * 2 / (projection.M11 * sceneWidth)),
            (float)polar, (float)a);
        var (sl,cl) = Math.SinCos(longitude / toDegrees);
        cloudCamera[6] = new((float)cl, (float)sl, (float)(2 / (projection.M11 * sceneWidth)), 0);
    }
}
