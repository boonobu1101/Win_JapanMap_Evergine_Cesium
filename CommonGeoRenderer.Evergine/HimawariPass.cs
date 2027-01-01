using Himawari.Link;
using System.Numerics;
using System.Runtime.InteropServices;
using Vortice.D3DCompiler;
using Vortice.Direct3D11;
using Vortice.DXGI;

namespace CommonGeoRenderer.Native;

internal sealed record CloudLayer(HimawariClouds Patch, float Opacity, bool AnimateWeather, float WeatherStrength, bool RealisticRain);

public sealed partial class TileRenderer
{
    // The UI only publishes immutable data. The render thread owns D3D resources.
    private volatile CloudLayer? cloudLayer;
    internal int CloudDraws => terrain?.CloudDraws ?? 0;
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
        return FlightLighting.Smooth((upper - RadialHeight(eye)) / (upper - lower));
    }

    internal static float RadialHeight(Vector3 eye)
    {
        var relative = eye + new Vector3(0, 0, AtmosphereState.PlanetRadiusMetres);
        return eye.Z + (eye.X * eye.X + eye.Y * eye.Y) / (relative.Length() + relative.Z);
    }

    public bool IsAnimatingWeather => cloudLayer is { AnimateWeather: true } && terrain?.AnimatingWeather == true;

    public void SetHimawariClouds(HimawariClouds? clouds, float opacity,
        bool animateWeather = false, float weatherStrength = 1, bool realisticRain = false)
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
        static bool Valid(HimawariClouds image, bool allowEmpty) =>
            image.Width is >= 1 and <= 8192 && image.Height is >= 1 and <= 8192 &&
            (image.Rgba?.Length == image.Width * image.Height * 4 || allowEmpty && image.Rgba is { Length: 0 }) &&
            (image.Weather == null || image.Weather.Length == image.Width * image.Height * 4) &&
            image.West >= -180 && image.West < image.East && image.East <= 180 &&
            image.South >= -90 && image.South < image.North && image.North <= 90;
        if (!float.IsFinite(opacity + weatherStrength) || !Valid(clouds, opacity <= 0) ||
            clouds.Distant is {} distant && (!Valid(distant,false) || distant.ObservedAt != clouds.ObservedAt))
            throw new ArgumentException("Invalid Himawari patch.", nameof(clouds));
        opacity = Math.Clamp(opacity, 0, 1);
        weatherStrength = clouds.Weather == null ? 0 : Math.Clamp(weatherStrength, 0, 2);
        animateWeather &= weatherStrength > 0;
        realisticRain &= weatherStrength > 0;
        var current = cloudLayer;
        if (ReferenceEquals(current?.Patch, clouds) && current.Opacity == opacity &&
            current.AnimateWeather == animateWeather && current.WeatherStrength == weatherStrength &&
            current.RealisticRain == realisticRain) return;
        cloudLayer = new(clouds, opacity, animateWeather, weatherStrength, realisticRain);
    }
}

internal sealed partial class TerrainPass
{
    private CloudLayer? appliedClouds;
    private int localTop, distantTop;
    internal int CloudDraws { get; private set; }

    // Conservative upper bound for filtered cloud tops, in metres. Include
    // transparent texels too, since their R can enter a bilinear sample.
    // Vector.Max reduces all four channels in one pass on observation changes.
    internal static int CloudCeiling(ReadOnlySpan<byte> rgba)
    {
        var peak = Vector<byte>.Zero;
        while (rgba.Length >= Vector<byte>.Count)
        {
            peak = Vector.Max(peak,new Vector<byte>(rgba));
            rgba = rgba[Vector<byte>.Count..];
        }
        int top=0, alpha=0;
        for (int i=0;i<Vector<byte>.Count;i+=4)
        {
            top=Math.Max(top,peak[i]);
            alpha|=peak[i+3];
        }
        for (int i=0;i<rgba.Length;i+=4)
        {
            top=Math.Max(top,rgba[i]);
            alpha|=rgba[i+3];
        }
        // An RGBA8 mip cannot exceed the maximum source code. Leave a
        // code of headroom plus a margin for radial arithmetic at Earth scale.
        return alpha==0 ? 0 : (top+1)*20000/255 + 128;
    }
    private PhotoTexture? cloudSurface, distantCloudSurface, weatherSurface;
    private ID3D11ShaderResourceView? cloudTexture => cloudSurface?.View;
    private ID3D11ShaderResourceView? weatherTexture => weatherSurface?.View;
    internal (long Allocations, long Uploads, long Bytes) HimawariTransfers;
    internal volatile bool AnimatingWeather;
    private ID3D11PixelShader? cloudPs;
    private ID3D11VertexShader? cloudVs;
    private ID3D11BlendState? cloudBlend;
    private ID3D11Buffer? cloudConstants;
    private readonly Vector4[] cloudCamera = new Vector4[HimawariGpu.CloudConstantCount + 2];

    // Check rain on upload, without scanning the grid per frame.
    // RGBA8 bytes are little-endian here; no CPU alpha plane or copy is required.
    private static bool HasChannel(byte[] rgba, uint mask)
    {
        var pixels = MemoryMarshal.Cast<byte, uint>(rgba);
        var channel = new Vector<uint>(mask);
        int i = 0;
        for (; i <= pixels.Length - Vector<uint>.Count; i += Vector<uint>.Count)
            if ((new Vector<uint>(pixels.Slice(i, Vector<uint>.Count)) & channel) != Vector<uint>.Zero) return true;
        for (; i < pixels.Length; i++)
            if ((pixels[i] & mask) != 0) return true;
        return false;
    }

    internal void BindClouds(CloudLayer? next)
    {
        if (ReferenceEquals(appliedClouds, next)) return;
        var patch = next?.Patch;
        var previous = appliedClouds?.Patch;
        static bool SameSize(HimawariClouds? a, HimawariClouds? b) =>
            a != null && b != null && a.Width == b.Width && a.Height == b.Height;
        bool Upload(ref PhotoTexture? surface, HimawariClouds? old, HimawariClouds? image, bool clouds, bool distant=false)
        {
            bool sameSize = SameSize(old, image);
            var before = clouds ? old?.Rgba : old?.Weather;
            var pixels = clouds ? image?.Rgba : image?.Weather;
            if (ReferenceEquals(before, pixels) && (pixels == null || sameSize)) return false;
            // Check only replacement patches, never the per-frame path. Different
            // observations can carry unchanged weather; bound comparisons to the
            // normal 1024x1024 transfer size and reject changed centres cheaply.
            if (sameSize && pixels != null && before != null && pixels.Length <= 4 * 1024 * 1024 &&
                before[before.Length/2] == pixels[pixels.Length/2] && pixels.AsSpan().SequenceEqual(before))
                return false;
            int ceiling = 0;
            if (clouds)
            {
                if (pixels != null) ceiling = CloudCeiling(pixels);
                if (distant) distantTop = ceiling;
                else localTop = ceiling;
            }
            // R/G hold rain/snow. Wind in B/A alone has no visible effect.
            if (pixels == null || (clouds ? ceiling == 0 : !HasChannel(pixels,0xffffu)))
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
                    (uint)image!.Width, (uint)image.Height, true));
                surface = new PhotoTexture(device, texture);
                HimawariTransfers.Allocations++;
            }
            surface.Update(dc, pixels);
            HimawariTransfers.Uploads++;
            HimawariTransfers.Bytes += pixels.Length;
            return true;
        }
        var oldClouds = appliedClouds?.Opacity > 0 ? previous : null;
        var newClouds = next?.Opacity > 0 ? patch : null;
        bool cloudChanged = Upload(ref cloudSurface, oldClouds, newClouds, true);
        cloudChanged |= Upload(ref distantCloudSurface, oldClouds?.Distant, newClouds?.Distant, true, distant:true);
        bool weatherChanged = Upload(ref weatherSurface, appliedClouds?.WeatherStrength > 0 ? previous : null,
            next?.WeatherStrength > 0 ? patch : null, false);
        bool moved = !SameSize(previous, patch) || previous!.West != patch!.West || previous.East != patch.East ||
            previous.South != patch.South || previous.North != patch.North;
        if (weatherTexture != null)
            constants[17] = new((float)patch!.West, (float)patch.North,
                (float)(1 / (patch.East - patch.West)), (float)(1 / (patch.South - patch.North)));
        constants[18].X = weatherTexture == null ? 0 : next!.WeatherStrength;
        bool modeChanged = appliedClouds?.RealisticRain != next?.RealisticRain;
        if (weatherChanged || moved || modeChanged) apronRain=null;
        if (weatherChanged || modeChanged)
            hasRain = next?.RealisticRain == true && patch?.Weather is {} data && HasChannel(data,0xffu);
        bool animationChanged = appliedClouds?.AnimateWeather != next?.AnimateWeather;
        bool strengthChanged = appliedClouds?.WeatherStrength != next?.WeatherStrength;
        bool opacityChanged = appliedClouds?.Opacity != next?.Opacity;
        if (weatherChanged || moved || modeChanged || animationChanged || strengthChanged ||
            (hasRain && (cloudChanged || opacityChanged)))
        {
            weatherProbe = null;
            rainPose = null;
        }
        if (next == null && !Style.CacheBackground) ReleaseBackground();
        cloudChanged |= distantCloudSurface != null && !ReferenceEquals(oldClouds?.Distant,newClouds?.Distant);
        if (cloudChanged || ((cloudSurface != null || distantCloudSurface != null) && (moved || opacityChanged)))
            dirtyAircraft = true;
        if (modeChanged || cloudChanged || weatherChanged || moved || opacityChanged ||
            strengthChanged || (hasRain && animationChanged))
            InvalidateBackground();
        appliedClouds = next;
    }

    // Match TerrainMesh's tangent frame. Rotate the ECEF basis to the mesh's
    // central meridian and scale the polar axis so WGS84 becomes a sphere.
    private void DrawClouds(Vector3 eye, Matrix4x4 matrix, Matrix4x4 projection)
    {
        var patch = appliedClouds!.Patch;
        HimawariGpu.WriteCloudConstants(cloudCamera, matrix, projection, eye,
            surface.View.Longitude, surface.View.Latitude,
            new(patch.West, patch.South, patch.East, patch.North, patch.Width, patch.Height),
            appliedClouds.Opacity, constants[5].W, MapQualityEnabled, (uint)SceneWidth);
        cloudCamera[6].W = (float)surface.View.Longitude;
        cloudCamera[7] = cloudCamera[8] = default;
        if (distantCloudSurface != null && patch.Distant is {} distant)
        {
            // Transform the already parallax-corrected local coordinates. The
            // regional texture has a different texel footprint and mip level.
            double dx = distant.East - distant.West, dy = distant.North - distant.South;
            cloudCamera[7] = new((float)((patch.West-distant.West)/dx), (float)((distant.North-patch.North)/dy),
                (float)((patch.East-patch.West)/dx), (float)((patch.North-patch.South)/dy));
            double cos = Math.Cos(surface.View.Latitude*Math.PI/180);
            double density = Math.Max(distant.Width/(dx*cos),distant.Height/dy) * (180/Math.PI)/6378137;
            cloudCamera[8] = new((float)(density*cloudCamera[6].Z), cloudSurface == null ? 0 : 1, 0, 0);
        }
        // Same scaled WGS84 ray basis as Clouds.hlsl. The four corner
        // dot products bound every ray even with a rolled camera.
        static Vector3 Xyz(Vector4 v) => new(v.X,v.Y,v.Z);
        var origin=Xyz(cloudCamera[0]);
        int ceiling=Math.Max(localTop,distantTop);
        float radius=cloudCamera[5].W+ceiling;
        bool above=origin.LengthSquared()>radius*radius;
        if (above && Vector3.Dot(origin,Xyz(cloudCamera[1])) >
            Math.Abs(Vector3.Dot(origin,Xyz(cloudCamera[2]))) + Math.Abs(Vector3.Dot(origin,Xyz(cloudCamera[3]))) + 8)
            return;
        cloudCamera[8].Z=ceiling;
        cloudCamera[8].W=above ? 1 : 0;
        if (cloudVs == null)
        {
            cloudPs = Keep(device.CreatePixelShader(Compiler.Compile(AtmosphereShader+"\n#define JAPAN_SOLAR_GLOW 1\n#define JAPAN_DISTANT_CLOUDS 1\n"+CoastShader+"\n"+HimawariGpu.CloudShader, "PS", "Himawari", "ps_5_0").Span));
            cloudVs = Keep(device.CreateVertexShader(Compiler.Compile(HimawariGpu.CloudShader, "VS", "Himawari", "vs_5_0").Span));
            var blend = BlendDescription.AlphaBlend;
            blend.RenderTarget[0].RenderTargetWriteMask = ColorWriteEnable.Red | ColorWriteEnable.Green | ColorWriteEnable.Blue;
            cloudBlend = Keep(device.CreateBlendState(blend));
            cloudConstants = Keep(device.CreateBuffer(cloudCamera, BindFlags.ConstantBuffer));
        }
        CloudDraws++;
        dc.UpdateSubresource(cloudCamera, cloudConstants!);
        dc.OMSetRenderTargets(target, null);
        dc.OMSetBlendState(cloudBlend);
        dc.VSSetConstantBuffer(10, cloudConstants!);
        dc.PSSetConstantBuffer(10, cloudConstants!);
        dc.PSSetShaderResource(33, cloudTexture!);
        dc.PSSetShaderResource(34, sceneDepthRead);
        if (distantCloudSurface != null) dc.PSSetShaderResource(42, distantCloudSurface.View);
        dc.VSSetShader(cloudVs);
        dc.PSSetShader(cloudPs);
        dc.Draw(3, 0);
        if (distantCloudSurface != null) dc.PSSetShaderResource(42, null!);
        dc.PSSetShaderResource(34, null!);
        dc.PSSetShaderResource(33, null!);
        dc.OMSetBlendState(null);
        dc.OMSetRenderTargets(target, depth);
    }
}
