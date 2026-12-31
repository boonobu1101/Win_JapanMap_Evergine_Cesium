using Himawari.Link;
using System.Numerics;
using Vortice.D3DCompiler;
using Vortice.Direct3D11;
using Vortice.DXGI;

namespace CommonGeoRenderer.Native;

internal sealed record CloudLayer(HimawariClouds Patch, float Opacity, bool AnimateWeather, float WeatherStrength);

public sealed partial class TileRenderer
{
    // The UI only publishes immutable data. The render thread owns D3D resources.
    private volatile CloudLayer? cloudLayer;

    public static bool CanAnimateWeather(float tilt, float lookUp, float distance) =>
        tilt - lookUp < 1.38f && distance < 80000 && distance * MathF.Sin(tilt) < 8000;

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
    private ID3D11ShaderResourceView? cloudTexture, weatherTexture;
    internal volatile bool AnimatingWeather;
    private ID3D11PixelShader? cloudPs;
    private ID3D11VertexShader? cloudVs;
    private ID3D11BlendState? cloudBlend;
    private ID3D11Buffer? cloudConstants;
    private readonly Vector4[] cloudCamera = new Vector4[HimawariGpu.CloudConstantCount];

    internal void BindClouds(CloudLayer? next)
    {
        if (ReferenceEquals(appliedClouds, next)) return;
        var patch = next?.Patch;
        var previous = appliedClouds?.Patch;
        void Upload(ref ID3D11ShaderResourceView? view, byte[]? before, byte[]? pixels)
        {
            if (ReferenceEquals(before, pixels) && (pixels == null || view != null &&
                previous!.Width == patch!.Width && previous.Height == patch.Height)) return;
            view?.Dispose();
            view = null;
            if (pixels != null)
            {
                uint w = (uint)patch!.Width, h = (uint)patch.Height;
                using var texture = device.CreateTexture2D(PhotoDescription(Format.R8G8B8A8_UNorm, w, h, true));
                dc.UpdateSubresource(pixels, texture, 0, w * 4);
                view = device.CreateShaderResourceView(texture);
                dc.GenerateMips(view);
            }
        }
        Upload(ref cloudTexture, previous?.Rgba, next?.Opacity > 0 ? patch!.Rgba : null);
        Upload(ref weatherTexture, previous?.Weather, next?.WeatherStrength > 0 ? patch!.Weather : null);
        if (weatherTexture != null)
            constants[17] = new((float)patch!.West, (float)patch.North,
                (float)(1 / (patch.East - patch.West)), (float)(1 / (patch.South - patch.North)));
        constants[18].X = next?.WeatherStrength ?? 0;
        weatherProbe = null;
        rainPose = null;
        if (next == null && !Style.CacheBackground) ReleaseBackground();
        if (!ReferenceEquals(previous,patch) || appliedClouds?.Opacity != next?.Opacity)
            dirtyAircraft = true;
        appliedClouds = next;
        InvalidateBackground();
    }

    // Match TerrainMesh's tangent frame. Rotate the ECEF basis to the mesh's
    // central meridian and scale the polar axis so WGS84 becomes a sphere.
    private void DrawClouds(Vector3 eye, Matrix4x4 matrix, Matrix4x4 projection)
    {
        if (cloudVs == null)
        {
            cloudPs = Keep(device.CreatePixelShader(Compiler.Compile(CoastShader+"\n"+HimawariGpu.CloudShader, "PS", "Himawari", "ps_5_0").Span));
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
