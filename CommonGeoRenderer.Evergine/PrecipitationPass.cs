using Himawari.Link;
using System.Numerics;
using Vortice.D3DCompiler;
using Vortice.Direct3D11;
using Vortice.DXGI;

namespace CommonGeoRenderer.Native;

internal sealed partial class TerrainPass
{
    private ID3D11VertexShader? fallVs;
    private ID3D11PixelShader? fallPs;
    private ID3D11Buffer? fallUniforms;
    private ID3D11BlendState? fallBlend;
    private ID3D11SamplerState? fallSampler, streakSampler;
    private ID3D11ShaderResourceView? streaks;
    private DepthPair fallDepth;
    private readonly Vector4[] fallCamera = new Vector4[HimawariGpu.FallConstantCount];
    private (int Left, int Top, int Right, int Bottom)? weatherProbe;
    private bool localPrecipitation;
    private float fallOpacity;
    private BackgroundPose? rainPose;
    private ID3D11Query? rainVisibility;
    private bool queryPending, measureRain;
    private int dryFrames;

    // A wet cell within range might be behind a hill or outside the frustum.
    // Query only a stationary view. Never wait for the GPU; test twice before
    // sleeping so the occasional gap between flakes doesn't stop a shower.
    private bool VisiblePrecipitation(Matrix4x4 matrix, Vector3 eye, float scale)
    {
        if (!HasLocalPrecipitation(eye)) return false;
        var pose = new BackgroundPose(matrix, constants[16], scale);
        measureRain = false;
        if (rainPose != pose)
        {
            rainPose = pose;
            queryPending = false;
            dryFrames = 0;
            return true;
        }
        if (queryPending && dc.GetData(rainVisibility!, AsyncGetDataFlags.DoNotFlush, out ulong visible))
        {
            queryPending = false;
            dryFrames = visible == 0 ? dryFrames + 1 : -1;
        }
        measureRain = !queryPending && dryFrames is 0 or 1;
        return dryFrames < 2;
    }

    // The three fields of particles and curtains use the terrain's local ENU
    // axes. Over their short range a first-order WGS84 projection suffices.
    // Scan only when the camera moves to a new source pixel, never per particle.
    private bool HasLocalPrecipitation(Vector3 eye)
    {
        var patch = appliedClouds!.Patch;
        var origin = surface.View;
        var uv = HimawariGpu.WeatherUv(origin.Longitude, origin.Latitude, patch.West, patch.South, patch.East, patch.North);
        fallCamera[5] = uv;
        double u = uv.X, v = uv.Y, east = uv.Z, north = uv.W;
        double cx = (u + eye.X * east) * patch.Width, cy = (v + eye.Y * north) * patch.Height;
        const double radius = 18000;
        double rx = radius * east * patch.Width, ry = -radius * north * patch.Height;
        if (cx + rx < 0 || cy + ry < 0 || cx - rx >= patch.Width || cy - ry >= patch.Height) return false;
        int x0 = (int)Math.Clamp(Math.Floor(cx - rx) - 1, 0, patch.Width - 1);
        int x1 = (int)Math.Clamp(Math.Ceiling(cx + rx) + 1, 0, patch.Width);
        int y0 = (int)Math.Clamp(Math.Floor(cy - ry) - 1, 0, patch.Height - 1);
        int y1 = (int)Math.Clamp(Math.Ceiling(cy + ry) + 1, 0, patch.Height);
        if (weatherProbe == (x0,y0,x1,y1)) return localPrecipitation;
        weatherProbe = (x0,y0,x1,y1);
        var pixels = patch.Weather!;
        for (int y = y0; y < y1; y++)
        for (int i = 4 * (y * patch.Width + x0), end = i + 4 * (x1 - x0); i < end; i += 4)
            if ((pixels[i] | pixels[i+1]) != 0) return localPrecipitation = true;
        return localPrecipitation = false;
    }

    // One procedural draw, no particle list, texture readback or vertex upload.
    // Draw after Save/RestoreBackground so a fixed map doesn't need re-shading.
    private void DrawPrecipitation(Matrix4x4 matrix, Vector3 eye, double seconds)
    {
        if (fallVs == null)
        {
            fallPs = Keep(device.CreatePixelShader(Compiler.Compile(HimawariGpu.FallShader, "PS", "Precipitation", "ps_5_0").Span));
            fallVs = Keep(device.CreateVertexShader(Compiler.Compile(HimawariGpu.FallShader, "VS", "Precipitation", "vs_5_0").Span));
            fallUniforms = Keep(device.CreateBuffer(fallCamera, BindFlags.ConstantBuffer));
            fallSampler = Keep(device.CreateSamplerState(SamplerDescription.LinearClamp));
            // A fixed 8 KiB density field moves down the tilted rain sheets.
            // Independent columns prevent artificial sideways flow in calm air.
            using var texture = device.CreateTexture2D<byte>(HimawariGpu.CreateStreakNoise(),
                Format.R8_UNorm, HimawariGpu.NoiseWidth, HimawariGpu.NoiseHeight, 1, 1);
            streaks = Keep(device.CreateShaderResourceView(texture));
            streakSampler = Keep(device.CreateSamplerState(SamplerDescription.LinearWrap));
            var blend = BlendDescription.AlphaBlend;
            blend.RenderTarget[0].RenderTargetWriteMask = ColorWriteEnable.Red | ColorWriteEnable.Green | ColorWriteEnable.Blue;
            fallBlend = Keep(device.CreateBlendState(blend));
            fallDepth = CreateReadDepth(DepthStencilDescription.DepthRead);
        }

        HimawariGpu.WriteFallConstants(fallCamera, matrix, eye, seconds, fallCamera[5],
            size, height, appliedClouds!.WeatherStrength * fallOpacity, constants[5].W);
        dc.UpdateSubresource(fallCamera, fallUniforms!);
        dc.VSSetConstantBuffer(11, fallUniforms!);
        dc.VSSetSampler(0, fallSampler!);
        dc.VSSetShaderResource(35, weatherTexture!);
        dc.PSSetShaderResource(36, streaks!);
        dc.PSSetSampler(4, streakSampler!);
        dc.VSSetShader(fallVs);
        dc.PSSetShader(fallPs);
        dc.OMSetDepthStencilState(SelectDepth(fallDepth), 0);
        dc.OMSetBlendState(fallBlend);
        if (measureRain)
        {
            rainVisibility ??= Keep(device.CreateQuery(QueryType.Occlusion));
            dc.Begin(rainVisibility);
        }
        dc.Draw(HimawariGpu.FallVertexCount, 0);
        if (measureRain)
        {
            dc.End(rainVisibility!);
            queryPending = true;
        }
        dc.OMSetBlendState(null);
        dc.OMSetDepthStencilState(null, 0);
        dc.VSSetShaderResource(35, null!);
        dc.PSSetShaderResource(36, null!);
    }
}
