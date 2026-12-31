using System.Numerics;
using Vortice.D3DCompiler;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;

namespace CommonGeoRenderer.Native;

internal static class StarCoordinates
{
    private static readonly DateTimeOffset J2000 = new(2000,1,1,12,0,0,TimeSpan.Zero);
    private const double Rad = Math.PI / 180;

    // Row vectors, J2000 equatorial XYZ to the mesh's east/north/up axes.
    // USNO mean sidereal time (UTC approximates UT1), IAU 1976 precession.
    // Transform directions only; the camera's translation must not move the stars.
    internal static Matrix4x4 EquatorialToLocal(DateTimeOffset time, double latitude, double longitude)
    {
        double days = (time-J2000).TotalDays;
        double t = days/36525;
        double sidereal = (18.697375 + 24.065709824279*days + .0000258*t*t) % 24;
        var (s,c) = Math.SinCos((sidereal*15+longitude)*Rad);
        var (p,q) = Math.SinCos(latitude*Rad);
        var local = new Matrix4x4(
            (float)-s, (float)(-p*c), (float)(q*c), 0,
            (float)c,  (float)(-p*s), (float)(q*s), 0,
            0,         (float)q,      (float)p,     0,
            0,0,0,1);
        double arc = Rad*t/3600;
        float zeta = (float)(arc*(2306.2181 + t*(.30188 + .017998*t)));
        float z = (float)(arc*(2306.2181 + t*(1.09468 + .018203*t)));
        float theta = (float)(arc*(2004.3109 - t*(.42665 + .041833*t)));
        return Matrix4x4.CreateRotationZ(zeta) * Matrix4x4.CreateRotationY(-theta)
            * Matrix4x4.CreateRotationZ(z) * local;
    }

    internal static bool SkyInFrame(Matrix4x4 matrix, Vector3 up, float horizon)
    {
        // Bound the elevation at all four corners of the viewport (including roll).
        var forward = new Vector3(matrix.M14,matrix.M24,matrix.M34);
        var right = new Vector3(matrix.M11,matrix.M21,matrix.M31);
        var top = new Vector3(matrix.M12,matrix.M22,matrix.M32);
        right /= right.LengthSquared();
        top /= top.LengthSquared();
        float peak = Vector3.Dot(forward,up) + Math.Abs(Vector3.Dot(right,up)) + Math.Abs(Vector3.Dot(top,up));
        return peak > horizon * MathF.Sqrt(1 + right.LengthSquared() + top.LengthSquared());
    }
}

public sealed partial class TileRenderer
{
    internal int StarDraws => terrain?.StarDraws ?? 0;
}

internal sealed partial class TerrainPass
{
    // No full-screen star shader. One small, static catalogue is indexed in brightness
    // order. The instance count is the only change when the user moves the slider.
    private const string StarShader = """
        Texture2D<float4> stars : register(t22);
        cbuffer StarFrame : register(b8) {
            float4 projectX, projectY, projectW;
            float4 vertical;
            float4 display; // 2/width, 2/height, far depth, darkness
        }
        struct Star {
            float4 position : SV_Position;
            float2 xy : TEXCOORD0;
            nointerpolation float3 light : COLOR0;
        };
        Star VS(uint corner : SV_VertexID, uint id : SV_InstanceID) {
            float4 entry = stars.Load(int3(id,0,0));
            float3 dir = entry.xyz;
            float w = dot(dir, projectW.xyz);
            float2 xy = float2(dot(dir, projectX.xyz),dot(dir, projectY.xyz));
            float above = dot(dir, vertical.xyz) - vertical.w;
            Star v = (Star)0;
            if (above <= 0 || w <= 0 || any(abs(xy) > 1.04*w)) {
                v.position = float4(2,2,0,1);
                return v;
            }
            uint packed = (uint)round(entry.w*32767);
            float mag = (packed >> 7)*(9.0/255) - 2;
            float bv = (packed & 127)*(2.4/127) - .4;
            float3 white = float3(1,.985,.96);
            float3 tint = lerp(float3(.67,.81,1),white,smoothstep(-.30,.50,bv));
            tint = lerp(tint,float3(1,.68,.43),smoothstep(.5,1.85,bv));
            float bright = saturate((6.6-mag)/6.6);
            float intensity = .22 + .58*bright + .64*bright*bright;
            float radius = (1.55 + 1.95*bright*bright);
            v.xy = float2((corner&1)*2.0-1,(corner>>1)*2.0-1);
            v.position = float4(xy/w + v.xy*display.xy*radius,display.z,1);
            v.light = tint * (display.w * intensity * smoothstep(.002,.105,above));
            return v;
        }
        [earlydepthstencil]
        float4 PS(Star v) : SV_Target {
            float r2 = dot(v.xy,v.xy);
            float falloff = exp2(-10*r2) + .085*saturate(1-r2)*saturate(1-r2);
            return float4(v.light*falloff,0);
        }
        """;

    private ID3D11VertexShader? starVs;
    private ID3D11PixelShader? starPs;
    private ID3D11BlendState? starBlend;
    private ID3D11ShaderResourceView? starCatalog;
    private ID3D11Buffer? starBuffer;
    private Vector4[]? starFrame;
    private Matrix4x4 starBasis;
    private (long Second, double Lat, double Lon) starEpoch = (long.MinValue,0,0);
    internal int StarDraws { get; private set; }

    private void EnsureStars()
    {
        if (starVs != null) return;
        using var file = typeof(TerrainPass).Assembly.GetManifestResourceStream("JapanMap.HYG-stars.bin")!;
        var data = new byte[FlightStyle.MaximumStarCount*8];
        file.ReadExactly(data);
        using var texture = device.CreateTexture2D<byte>(data,Format.R16G16B16A16_SNorm,FlightStyle.MaximumStarCount,1,1,1);
        starCatalog = Keep(device.CreateShaderResourceView(texture));
        var blend = BlendDescription.AlphaBlend;
        blend.RenderTarget[0].SourceBlend = Blend.One;
        blend.RenderTarget[0].DestinationBlend = Blend.One;
        blend.RenderTarget[0].RenderTargetWriteMask = ColorWriteEnable.Red | ColorWriteEnable.Green | ColorWriteEnable.Blue;
        starBlend = Keep(device.CreateBlendState(blend));
        EnsureSkyDepth();
        starFrame = new Vector4[5];
        starBuffer = Keep(device.CreateBuffer(starFrame,BindFlags.ConstantBuffer));
        starPs = Keep(device.CreatePixelShader(Compiler.Compile(StarShader,"PS","Stars","ps_5_0").Span));
        starVs = Keep(device.CreateVertexShader(Compiler.Compile(StarShader,"VS","Stars","vs_5_0").Span));
    }

    private float PrepareStars(Vector3 eye, out Vector4 skyHorizon)
    {
        skyHorizon = drawSky ? localHorizon : CameraSkyHorizon(eye, out _);
        if (Style.Night && Style.ForceNight) return 1;
        var up = new Vector3(skyHorizon.X,skyHorizon.Y,skyHorizon.Z);
        var sun = new Vector3(sunDirection,(float)Math.Sin(elevation*Math.PI/180));
        float below = skyHorizon.W - Vector3.Dot(sun,up);
        float darkness = FlightLighting.Smooth((below-.063)/.145);
        // With neither scattering nor automatic brightness, the default background
        // stays daylight blue all night. Fade only the sky and its haze to night.
        if (darkness > 0 && !drawSky && !Style.Auto)
        {
            float brightness = float.Lerp(skyBrightness,Math.Min(skyBrightness,Style.NightSky),darkness);
            constants[5] = new(Vector3.Clamp(Style.Sky*brightness,Vector3.Zero,Vector3.One),constants[5].W);
        }
        return darkness;
    }

    private void DrawStars(Matrix4x4 matrix, Vector4 skyHorizon, float darkness, DateTimeOffset time)
    {
        var up = new Vector3(skyHorizon.X,skyHorizon.Y,skyHorizon.Z);
        if (!StarCoordinates.SkyInFrame(matrix,up,skyHorizon.W)) return;
        EnsureStars();
        var epoch = (time.ToUnixTimeSeconds(),surface.View.Latitude,surface.View.Longitude);
        if (starEpoch!=epoch)
        {
            starBasis=StarCoordinates.EquatorialToLocal(time,epoch.Latitude,epoch.Longitude);
            starEpoch=epoch;
        }
        var clip=starBasis*matrix;
        var localUp=Vector3.TransformNormal(up,Matrix4x4.Transpose(starBasis));
        var frame=starFrame!;
        frame[0]=new(clip.M11,clip.M21,clip.M31,0);
        frame[1]=new(clip.M12,clip.M22,clip.M32,0);
        frame[2]=new(clip.M14,clip.M24,clip.M34,0);
        frame[3]=new(localUp,skyHorizon.W);
        float pixelScale=Math.Clamp((float)height/1080,1,2);
        frame[4]=new(2f*pixelScale/size,2f*pixelScale/height,MapQualityEnabled?0:1,darkness);
        dc.UpdateSubresource(frame,starBuffer!);
        dc.VSSetConstantBuffer(8,starBuffer!);
        dc.VSSetShaderResource(22,starCatalog!);
        dc.VSSetShader(starVs!);
        dc.PSSetShader(starPs!);
        dc.IASetPrimitiveTopology(PrimitiveTopology.TriangleStrip);
        dc.OMSetBlendState(starBlend!);
        dc.OMSetDepthStencilState(skyDepth!,0);
        dc.DrawInstanced(4,(uint)Math.Min(Style.StarCount,FlightStyle.MaximumStarCount),0,0);
        StarDraws++;
        dc.OMSetDepthStencilState(SceneWriteDepth,0);
        dc.OMSetBlendState(null);
        dc.IASetPrimitiveTopology(PrimitiveTopology.TriangleList);
        dc.VSSetShaderResource(22,null!);
        dc.VSSetConstantBuffer(8,null!);
    }
}
