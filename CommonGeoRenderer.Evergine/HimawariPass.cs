using Himawari.Link;
using System.Numerics;
using System.Runtime.InteropServices;
using Vortice.D3DCompiler;
using Vortice.Direct3D11;
using Vortice.DXGI;

namespace CommonGeoRenderer.Native;

internal sealed record CloudLayer(HimawariClouds Patch, float Opacity, bool AnimateWeather, float WeatherStrength);

public sealed partial class TileRenderer
{
    // The UI only publishes immutable data. The render thread owns D3D resources.
    private volatile CloudLayer? cloudLayer;
    internal (long Allocations, long Uploads, long Bytes) HimawariTransfers
    {
        get { lock (renderGate) return terrain?.HimawariTransfers ?? default; }
    }

    // Estimate for a sea-level focus. Rendering uses the final camera position
    // instead, including the altitude of a tracked aircraft or elevated airport.
    public static bool CanAnimateWeather(float tilt, float lookUp, float distance) =>
        WeatherAnimationFactor(tilt, lookUp, distance, new(0, distance * MathF.Cos(tilt), distance * MathF.Sin(tilt))) > 0;

    internal static float WeatherAnimationFactor(float tilt, float lookUp, float distance, Vector3 eye)
    {
        // Match the range of curtain tops in Precipitation.hlsl. The radar
        // surface tint remains visible independently of the falling particles.
        const float lower = 1200, upper = 3100;
        if (tilt - lookUp >= 1.38f || distance >= 80000 || eye.Z >= upper) return 0;
        // Recover radial height from local tangent coordinates even with the
        // atmosphere disabled. Avoid subtracting two planet-sized floats.
        var relative = eye + new Vector3(0, 0, AtmosphereState.PlanetRadiusMetres);
        float altitude = eye.Z + (eye.X * eye.X + eye.Y * eye.Y) / (relative.Length() + relative.Z);
        return FlightLighting.Smooth((upper - altitude) / (upper - lower));
    }

    public bool IsAnimatingWeather => cloudLayer is { AnimateWeather: true } && terrain?.AnimatingWeather == true;

    public void SetHimawariClouds(HimawariClouds? clouds, float opacity,
        bool animateWeather = false, float weatherStrength = 1)
    {
        if (clouds == null || opacity <= 0 && (clouds.Weather == null || weatherStrength <= 0))
        {
            if (cloudLayer == null) return;
            cloudLayer = null;
            // A hidden pane might not draw again. Release its textures even if
            // there is no next frame, without waiting for a GPU frame on the UI.
            ThreadPool.QueueUserWorkItem(static renderer =>
            {
                lock (renderer.renderGate)
                    if (renderer.cloudLayer == null) renderer.terrain?.BindClouds(null);
            }, this, preferLocal: false);
            return;
        }
        if (!float.IsFinite(opacity + weatherStrength) || clouds.Width is < 1 or > 8192 || clouds.Height is < 1 or > 8192 ||
            (clouds.Rgba?.Length != clouds.Width * clouds.Height * 4 && !(opacity <= 0 && clouds.Rgba is { Length: 0 })) ||
            clouds.Weather is { } weather && weather.Length != clouds.Width * clouds.Height * 4 ||
            !(clouds.West >= -180 && clouds.West < clouds.East && clouds.East <= 180 &&
              clouds.South >= -90 && clouds.South < clouds.North && clouds.North <= 90))
            throw new ArgumentException("Invalid Himawari patch.", nameof(clouds));
        opacity = Math.Clamp(opacity, 0, 1);
        weatherStrength = clouds.Weather == null ? 0 : Math.Clamp(weatherStrength, 0, 2);
        animateWeather &= weatherStrength > 0;
        var current = cloudLayer;
        if (ReferenceEquals(current?.Patch, clouds) && current.Opacity == opacity &&
            current.AnimateWeather == animateWeather && current.WeatherStrength == weatherStrength) return;
        cloudLayer = new(clouds, opacity, animateWeather, weatherStrength);
    }
}

internal sealed partial class TerrainPass
{
    private CloudLayer? appliedClouds;
    private PhotoTexture? cloudSurface, weatherSurface;
    private ID3D11ShaderResourceView? cloudTexture => cloudSurface?.View;
    private ID3D11ShaderResourceView? weatherTexture => weatherSurface?.View;
    internal (long Allocations, long Uploads, long Bytes) HimawariTransfers;
    internal volatile bool AnimatingWeather;
    private ID3D11PixelShader? cloudPs;
    private ID3D11VertexShader? cloudVs;
    private ID3D11BlendState? cloudBlend;
    private ID3D11Buffer? cloudConstants;
    private readonly Vector4[] cloudCamera = new Vector4[HimawariGpu.CloudConstantCount];

    // A transparent field contributes neither extinction nor a coastline pass.
    // RGBA8 bytes are little-endian here; no CPU alpha plane or copy is required.
    private static bool HasCloudAlpha(byte[] rgba)
    {
        var pixels = MemoryMarshal.Cast<byte, uint>(rgba);
        var alpha = new Vector<uint>(0xff000000u);
        int i = 0;
        for (; i <= pixels.Length - Vector<uint>.Count; i += Vector<uint>.Count)
            if ((new Vector<uint>(pixels.Slice(i, Vector<uint>.Count)) & alpha) != Vector<uint>.Zero) return true;
        for (; i < pixels.Length; i++)
            if ((pixels[i] & 0xff000000u) != 0) return true;
        return false;
    }

    internal void BindClouds(CloudLayer? next)
    {
        if (ReferenceEquals(appliedClouds, next)) return;
        var patch = next?.Patch;
        var previous = appliedClouds?.Patch;
        bool sameSize = previous != null && patch != null &&
            previous.Width == patch.Width && previous.Height == patch.Height;
        bool Upload(ref PhotoTexture? surface, byte[]? before, byte[]? pixels, bool clouds)
        {
            if (ReferenceEquals(before, pixels) && (pixels == null || sameSize)) return false;
            // Check only replacement patches, never the per-frame path. Different
            // observations can carry unchanged weather; bound comparisons to the
            // normal 1024x1024 transfer size and reject changed centres cheaply.
            if (sameSize && pixels != null && before != null && pixels.Length <= 4 * 1024 * 1024 &&
                before[before.Length/2] == pixels[pixels.Length/2] && pixels.AsSpan().SequenceEqual(before))
                return false;
            if (pixels == null || (clouds && !HasCloudAlpha(pixels)))
            {
                if (surface == null) return false;
                surface.Dispose();
                surface = null;
                return true;
            }
            if (!sameSize || surface == null)
            {
                surface?.Dispose();
                surface = null;
                using var texture = device.CreateTexture2D(PhotoDescription(Format.R8G8B8A8_UNorm,
                    (uint)patch!.Width, (uint)patch.Height, true));
                surface = new PhotoTexture(device, texture);
                HimawariTransfers.Allocations++;
            }
            surface.Update(dc, pixels);
            HimawariTransfers.Uploads++;
            HimawariTransfers.Bytes += pixels.Length;
            return true;
        }
        bool cloudChanged = Upload(ref cloudSurface, appliedClouds?.Opacity > 0 ? previous!.Rgba : null,
            next?.Opacity > 0 ? patch!.Rgba : null, true);
        bool weatherChanged = Upload(ref weatherSurface, appliedClouds?.WeatherStrength > 0 ? previous!.Weather : null,
            next?.WeatherStrength > 0 ? patch!.Weather : null, false);
        bool moved = !sameSize || previous!.West != patch!.West || previous.East != patch.East ||
            previous.South != patch.South || previous.North != patch.North;
        if (weatherTexture != null)
            constants[17] = new((float)patch!.West, (float)patch.North,
                (float)(1 / (patch.East - patch.West)), (float)(1 / (patch.South - patch.North)));
        constants[18].X = next?.WeatherStrength ?? 0;
        if (weatherChanged || moved || appliedClouds?.AnimateWeather != next?.AnimateWeather)
        {
            weatherProbe = null;
            rainPose = null;
        }
        if (next == null && !Style.CacheBackground) ReleaseBackground();
        if (cloudChanged || (cloudSurface != null && (moved || appliedClouds?.Opacity != next?.Opacity)))
            dirtyAircraft = true;
        if (cloudChanged || weatherChanged || moved || appliedClouds?.Opacity != next?.Opacity ||
            appliedClouds?.WeatherStrength != next?.WeatherStrength)
            InvalidateBackground();
        appliedClouds = next;
    }

    // Match TerrainMesh's tangent frame. Rotate the ECEF basis to the mesh's
    // central meridian and scale the polar axis so WGS84 becomes a sphere.
    private void DrawClouds(Vector3 eye, Matrix4x4 matrix, Matrix4x4 projection)
    {
        if (cloudVs == null)
        {
            cloudPs = Keep(device.CreatePixelShader(Compiler.Compile(AtmosphereShader+"\n#define JAPAN_SOLAR_GLOW 1\n"+CoastShader+"\n"+HimawariGpu.CloudShader, "PS", "Himawari", "ps_5_0").Span));
            cloudVs = Keep(device.CreateVertexShader(Compiler.Compile(HimawariGpu.CloudShader, "VS", "Himawari", "vs_5_0").Span));
            var blend = BlendDescription.AlphaBlend;
            blend.RenderTarget[0].RenderTargetWriteMask = ColorWriteEnable.Red | ColorWriteEnable.Green | ColorWriteEnable.Blue;
            cloudBlend = Keep(device.CreateBlendState(blend));
            cloudConstants = Keep(device.CreateBuffer(cloudCamera, BindFlags.ConstantBuffer));
        }
        var patch = appliedClouds!.Patch;
        HimawariGpu.WriteCloudConstants(cloudCamera, matrix, projection, eye,
            surface.View.Longitude, surface.View.Latitude,
            new(patch.West, patch.South, patch.East, patch.North, patch.Width, patch.Height),
            appliedClouds.Opacity, constants[5].W, MapQualityEnabled, (uint)SceneWidth);
        cloudCamera[6].W = (float)surface.View.Longitude;
        dc.UpdateSubresource(cloudCamera, cloudConstants!);
        dc.OMSetRenderTargets(target, null);
        dc.OMSetBlendState(cloudBlend);
        dc.VSSetConstantBuffer(10, cloudConstants!);
        dc.PSSetConstantBuffer(10, cloudConstants!);
        dc.PSSetShaderResource(33, cloudTexture!);
        dc.PSSetShaderResource(34, sceneDepthRead);
        dc.VSSetShader(cloudVs);
        dc.PSSetShader(cloudPs);
        dc.Draw(3, 0);
        dc.PSSetShaderResource(34, null!);
        dc.PSSetShaderResource(33, null!);
        dc.OMSetBlendState(null);
        dc.OMSetRenderTargets(target, depth);
    }
}
