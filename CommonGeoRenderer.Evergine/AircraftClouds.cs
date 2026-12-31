using System.Numerics;

namespace CommonGeoRenderer.Native;

internal sealed partial class TerrainPass
{
    internal readonly record struct AircraftVisibility(float Body, float Ground)
    {
        // Keep identifiers readable and red flashes visible through dense cloud.
        public float Markings => .25f + .75f * Body;
        public float Beacon => Body + .16f * (1 - Body);
        public float Shadow => Ground * (.6f + .4f * Body);
    }

    // The cloud image belongs to the cached backdrop. Attenuate moving objects
    // at pose endpoints, without rendering the atmosphere again for each frame.
    private AircraftVisibility AircraftTransmission(in AircraftPose pose, float eyeMetres, Vector2 horizontal)
    {
        if ((cloudTexture == null && distantCloudSurface == null) || appliedClouds is not { Opacity: > 0 } layer)
            return new(1, 1);
        var lon = pose.Longitude;
        var lat = pose.Latitude;
        static Vector4 Read(HimawariClouds patch, double longitude, double latitude, out float margin)
        {
            double u = (longitude - patch.West) / (patch.East - patch.West);
            double v = (patch.North - latitude) / (patch.North - patch.South);
            margin = (float)Math.Min(Math.Min(u,1-u),Math.Min(v,1-v));
            if (!(margin > 0)) return default;
            double x = Math.Clamp(u * patch.Width - .5, 0, patch.Width - 1);
            double y = Math.Clamp(v * patch.Height - .5, 0, patch.Height - 1);
            int x0 = (int)x, y0 = (int)y;
            Vector4 At(int ix, int iy)
            {
                int i = (iy * patch.Width + ix) * 4;
                var p = patch.Rgba;
                return new(p[i], p[i+1], p[i+2], p[i+3]);
            }
            Vector4 Row(int iy) => Vector4.Lerp(At(x0,iy), At(Math.Min(x0+1,patch.Width-1),iy), (float)(x-x0));
            return Vector4.Lerp(Row(y0), Row(Math.Min(y0+1,patch.Height-1)), (float)(y-y0)) / 255;
        }
        Vector4 Sample(double longitude, double latitude)
        {
            var value = Read(layer.Patch,longitude,latitude,out float margin);
            if (margin < .08f && distantCloudSurface != null && layer.Patch.Distant is {} distant)
            {
                var wide = Read(distant,longitude,latitude,out float edge);
                if (edge > 0)
                {
                    float weight = FlightLighting.Smooth(margin/.08f);
                    float density = float.Lerp(wide.W,value.W,weight);
                    value = Vector4.Lerp(wide,value,weight*value.W/Math.Max(1e-5f,density)) with { W=density };
                    margin = Math.Max(margin,edge);
                }
            }
            value.W *= FlightLighting.Smooth(margin/.04f);
            return value;
        }

        // Project the physical column back to the satellite's apparent position.
        // The display multiplier changes the model's position, never this comparison.
        var observed = Sample(lon,lat);
        if (observed.X > 0)
        {
            const double rad = Math.PI / 180;
            var (sl,cl) = Math.SinCos(lon*rad);
            var (sp,cp) = Math.SinCos(lat*rad);
            const double sx = -.7738402, sy = .6333818;
            double dot = cp*(cl*sx + sl*sy);
            double k = observed.X*20000 / (6371000 * Math.Max(.25,dot-6371d/42164));
            double x = cl*cp*(1+k*dot) - k*sx, y = sl*cp*(1+k*dot) - k*sy;
            observed = Sample(Math.Atan2(y,x)/rad, Math.Atan2(sp*(1+k*dot),Math.Sqrt(x*x+y*y))/rad);
        }
        if (observed.W < .015f || observed.X <= 0) return new(1, 1);
        float top = observed.X*20000;
        float bottom = Math.Max(0,top-Math.Max(420,observed.Y*12000));
        float column = Math.Clamp(observed.W*(.86f+.39f*observed.Z),0,1);
        float tau = column*(.8f+3.35f*column)*.62f*(layer.Opacity/.65f)*.97f;
        float Fraction(float meters) => Math.Clamp((meters-bottom)/(top-bottom),0,1);
        float eye = Fraction(eyeMetres);
        float altitude = (float)pose.HeightMetres;
        float plane = Fraction(altitude);
        float dz = Math.Abs(eyeMetres-altitude);
        // At equal heights a horizontal sight line can still be inside the layer.
        // Limit grazing paths: this approximation only knows the aircraft's column.
        float span = MathF.Sqrt(horizontal.LengthSquared()+dz*dz);
        float path = dz < 1 && plane is > 0 and < 1
            ? span/(top-bottom) : Math.Abs(eye-plane)*span/Math.Max(1,dz);
        return new(MathF.Exp(-tau*Math.Min(2,path)), MathF.Exp(-tau*eye));
    }

    // Positive values keep the legacy fade unchanged. Negative values carry
    // two exact 12-bit opacities in the existing pose buffer for GPU interpolation.
    private static float PoseOpacity(float start, float end) =>
        start == end ? end : -(1 + (int)MathF.Round(start*4095) + 4096*(int)MathF.Round(end*4095));

    private const string OpacityShader = """
        float MotionOpacity(float alpha, float t) {
            if (alpha >= 0) return alpha;
            uint pair = (uint)(-alpha-1);
            return lerp((float)(pair & 4095), (float)(pair >> 12), t) / 4095;
        }
        """;
}
