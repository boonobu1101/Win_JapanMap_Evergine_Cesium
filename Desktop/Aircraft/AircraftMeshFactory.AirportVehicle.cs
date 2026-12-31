using System.Numerics;
using CommonGeoRenderer;

namespace Win_JapanMap.Aircraft;

public static partial class AircraftMeshFactory
{
    // One shared, metre-scale inspection SUV. Local +Z points along the reported track.
    internal static class AirportVehicle
    {
        internal static readonly AircraftGeometry Model = Build();

        private static AircraftGeometry Build()
        {
            const float length = 4.9f;
            const int yellow = 0, metal = 1, red = 2, glass = 3, white = 4, black = 5, amber = 6;
            var mesh = new List<Vector4>(1200);
            void Triangle(Vector3 a, Vector3 b, Vector3 c, int material)
            {
                mesh.Add(new(a,material));
                mesh.Add(new(b,material));
                mesh.Add(new(c,material));
            }
            void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, int material)
            {
                Triangle(a,b,c,material);
                Triangle(a,c,d,material);
            }

            // Taper the cabin in both directions so the windscreen can be
            // distinguished from the more upright rear window in a low view.
            void Body(float bottom,float top,float halfWidth,float rear,float front,int material,
                float inset=0,float backSlope=0,float frontSlope=0)
            {
                float w = halfWidth-inset, r = rear+backSlope, f = front-frontSlope;
                Quad(new(-w,top,r),new(-w,top,f),new(w,top,f),new(w,top,r),material);
                Quad(new(-halfWidth,bottom,rear),new(-w,top,r),new(w,top,r),new(halfWidth,bottom,rear),material);
                Quad(new(halfWidth,bottom,front),new(w,top,f),new(-w,top,f),new(-halfWidth,bottom,front),material);
                for (int side=-1; side<=1; side+=2)
                    Quad(new(side*halfWidth,bottom,rear),new(side*halfWidth,bottom,front),
                        new(side*w,top,f),new(side*w,top,r),material);
            }

            Body(.32f,.52f,.95f,-2.45f,2.45f,black);
            Body(.50f,1.15f,.96f,-2.40f,2.40f,yellow,.025f,.05f,.11f);
            Body(1.15f,1.79f,.93f,-2.34f,1.47f,glass,.12f,.25f,.80f);
            Body(1.79f,1.88f,.82f,-2.10f,.69f,yellow,.05f,.08f,.06f);
            Body(1.88f,1.96f,.55f,.04f,.31f,black);
            Body(1.96f,2.12f,.67f,.02f,.33f,amber);
            Quad(new(-.46f,.70f,2.39f),new(.46f,.70f,2.39f),new(.46f,1.02f,2.33f),new(-.46f,1.02f,2.33f),black);
            Quad(new(-.23f,.62f,-2.41f),new(.23f,.62f,-2.41f),new(.23f,.77f,-2.41f),new(-.23f,.77f,-2.41f),white);
            for (int side=-1; side<=1; side+=2)
            {
                float x = side*.965f;
                for (int i=0; i<14; i++)
                {
                    float z = -2.24f + i*.32f;
                    float h = .79f + (i%2)*.16f;
                    Quad(new(x,h,z),new(x,h+.16f,z),new(x,h+.16f,z+.32f),new(x,h,z+.32f),black);
                }
                foreach (float z in new[] { -1.52f, -.40f })
                    Quad(new(side*.94f,1.15f,z),new(side*.82f,1.79f,z),
                        new(side*.82f,1.79f,z+.10f),new(side*.94f,1.15f,z+.10f),yellow);
                Quad(new(side*.48f,.78f,2.38f),new(side*.88f,.78f,2.38f),
                    new(side*.88f,1.02f,2.34f),new(side*.48f,1.02f,2.34f),white);
                Quad(new(side*.64f,.80f,-2.4f),new(side*.92f,.80f,-2.4f),
                    new(side*.92f,1.10f,-2.38f),new(side*.64f,1.10f,-2.38f),red);

                foreach (float z in new[] { -1.53f, 1.53f })
                {
                    Vector3 outside = new(side*1.00f,.38f,z), inside = outside - Vector3.UnitX*(side*.25f);
                    Vector3 previous = -Vector3.UnitY*.38f;
                    for (int i=1; i<=12; i++)
                    {
                        var (sin,cos) = MathF.SinCos(MathF.Tau*i/12);
                        var next = new Vector3(0,-cos,sin)*.38f;
                        Quad(inside+previous,inside+next,outside+next,outside+previous,black);
                        Quad(outside+previous,outside+next,outside+next*.50f,outside+previous*.50f,black);
                        Triangle(outside,outside+previous*.50f,outside+next*.50f,metal);
                        previous = next;
                    }
                }
            }
            return new(mesh.ToArray(),length,0)
            {
                LengthMetres = length,
                TaxiLampRatio = new Vector3(0,.90f,2.42f)/length,
                RoofBeaconRatio = new Vector3(0,2.12f,.175f)/length
            };
        }
    }
}
