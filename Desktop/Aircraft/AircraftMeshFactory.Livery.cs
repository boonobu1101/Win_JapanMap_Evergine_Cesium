using System.Numerics;

namespace Win_JapanMap.Aircraft;

public static partial class AircraftMeshFactory
{
    // 512 x 256 tile. The upper half contains the two 512 x 64 body projections,
    // the lower half two 160 x 128 fins. Keep both sides of each triangle in one
    // projection, including triangles with a vertex on the aircraft centreline.
    private static Vector2[] LiveryCoordinates(Vector4[] vertices, AircraftShapeProfile shape,
        float length, float nose, AircraftMeshLevel level)
    {
        var result = new Vector2[vertices.Length];
        bool specific = shape.Length > 0;
        bool high = level == AircraftMeshLevel.HighPrecision;
        float scale = specific ? length / shape.Length : 1;
        float height = specific ? shape.BodyHeight * scale : high ? .70f : .64f;
        float center = specific ? height * .52f : .34f;
        float finTop = specific ? center + shape.FinHeight * scale * .93f : high ? 1.70f : 1.48f;
        float finBase = center + height * .45f;
        float finFront = specific ? nose - length * .820f : high ? -3.39f : -2.90f;
        float finBack = specific ? nose - length * .968f : high ? -3.98f : -3.51f;

        if (shape.Family != WidebodyFamily.None)
        {
            // Keep logos at the same station on each family's common fin.
            finFront = nose - length + 10.15f * scale;
            finBack = nose - length + 1.50f * scale;
        }

        else if (shape.Airliner != AirlinerFamily.None)
        {
            var fin = AirlinerTail(shape.Airliner);
            finFront = nose - length + fin.Root * .89f * scale;
            finBack = nose - length + (fin.Trail + .27f) * scale;
        }

        for (int i = 0; i < vertices.Length; i += 3)
        {
            var mid = (vertices[i] + vertices[i + 1] + vertices[i + 2]) / 3;
            bool right = mid.X > 0;
            bool fin = mid.W == 2;
            // The legacy accent strips share the engine material. Only the inboard
            // strips receive the body projection, leaving the nacelles solid.
            bool strip = mid.W == 3 && MathF.Abs(mid.X) < height * .7f;
            if (!fin && mid.W != 0 && !strip) continue;
            bool radome = shape.Family != WidebodyFamily.None && nose - mid.Z < scale * 1.6f
                || shape.IsCivil && nose - mid.Z < scale * shape.Diameter * .30f;
            for (int j = i; j < i + 3; j++)
            {
                var p = vertices[j];
                if (fin)
                {
                    float u = (finFront - p.Z) / (finFront - finBack);
                    float v = (finTop - p.Y) / (finTop - finBase);
                    // Allow the fin vertices to extend beyond the logo rectangle.
                    // Clamp after interpolation so even triangular fins show all of the mark.
                    result[j] = new((right ? 256 : 0) + Math.Clamp(80 + u * 80, 1, 255),
                        Math.Clamp(64 + v * 128, 1, 255));
                }
                else
                {
                    float u = (nose - p.Z) / length;
                    float v = .5f - (p.Y - center) / height;
                    if (shape.Family != WidebodyFamily.None || shape.IsCivil)
                    {
                        // Compress the painted belt around the window line towards
                        // the radome. The existing atlas is shared by all airlines.
                        float distance = u * shape.Length;
                        float taper = shape.IsCivil
                            ? Math.Clamp((distance / shape.Diameter - .29f) / 1.15f, .07f, 1f)
                            : Math.Clamp((distance - 1.5f) / 6.5f, .07f, 1f);
                        v = radome ? .2f : .60f + (v - .60f) / taper;
                    }
                    result[j] = new(Math.Clamp(u * 512, 2, 510), (right ? 64 : 0) + Math.Clamp(v * 64, 2, 62));
                }
            }
        }
        return result;
    }
}
