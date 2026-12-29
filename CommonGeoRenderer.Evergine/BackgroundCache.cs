using System.Numerics;
using SharpGen.Runtime;
using Vortice.Direct3D11;

namespace CommonGeoRenderer.Native;

internal sealed partial class TerrainPass
{
    // Store the pre-resolve scene, including depth and stencil. Live aircraft,
    // headlight beams, airport lights and screen overlays are never baked in.
    private readonly record struct BackgroundPose(Matrix4x4 Projection, Vector4 Orbit, float Scale);
    private BackgroundPose? lastPose;
    private FlightStyle? cachedStyle;
    private DateTimeOffset cachedSolar;
    private float cachedBeaconPhase;
    private bool cacheUnavailable;
    private ID3D11Texture2D? cachedColor, cachedDepth;
    private ID3D11Texture2D SceneColor => supersampled?.Color ?? back;
    internal long BackgroundHits { get; private set; }

    private void InvalidateBackground() => cachedStyle = null;

    private void ReleaseBackground()
    {
        InvalidateBackground();
        cachedColor?.Dispose();
        cachedDepth?.Dispose();
        cachedColor = cachedDepth = null;
        lastPose = null;
    }

    private bool CanCacheBackground(Matrix4x4 matrix, float scale, bool verify)
    {
        if (!Style.CacheBackground) cacheUnavailable = false;
        if (!Style.CacheBackground || verify || cacheUnavailable)
        {
            if (lastPose.HasValue) ReleaseBackground();
            return false;
        }
        var pose = new BackgroundPose(matrix, constants[16], scale);
        if (lastPose == pose)
            return true;
        // Orbit changes the view each frame. Wait for a repeated pose before
        // allocating or copying any textures, and release them when it moves.
        ReleaseBackground();
        lastPose = pose;
        return false;
    }

    // The building shader flashes red obstruction lights. Reuse the long
    // constant portions of the cycle but redraw each step of the transition.
    private float BeaconPhase => constants[5].W > 0 && buildings.Count != 0
        ? Math.Clamp(constants[9].W % 500, 45, 105) : 0;

    private bool RestoreBackground()
    {
        if (cachedStyle != Style || cachedSolar != lastSolar || cachedBeaconPhase != BeaconPhase) return false;
        dc.OMSetRenderTargets(Array.Empty<ID3D11RenderTargetView>(), null);
        dc.CopyResource(SceneColor, cachedColor!);
        dc.CopyResource(sceneDepthTexture, cachedDepth!);
        dc.OMSetRenderTargets(target, depth);
        BackgroundHits++;
        return true;
    }

    private void SaveBackground()
    {
        try
        {
            // Only used by CopyResource, without render or shader views.
            cachedColor ??= CreateCopy(SceneColor);
            cachedDepth ??= CreateCopy(sceneDepthTexture);
        }
        catch (SharpGenException ex) when (ex.ResultCode.Code == unchecked((int)0x8007000E))
        {
            // A large SSAA surface may leave too little VRAM for a second copy.
            // Keep rendering at the selected resolution until the option is reset.
            ReleaseBackground();
            cacheUnavailable = true;
            return;
        }
        dc.OMSetRenderTargets(Array.Empty<ID3D11RenderTargetView>(), null);
        dc.CopyResource(cachedColor, SceneColor);
        dc.CopyResource(cachedDepth, sceneDepthTexture);
        dc.OMSetRenderTargets(target, depth);
        cachedStyle = Style;
        cachedSolar = lastSolar;
        cachedBeaconPhase = BeaconPhase;

        ID3D11Texture2D CreateCopy(ID3D11Texture2D source)
        {
            var desc = source.Description;
            desc.BindFlags = BindFlags.None;
            desc.MiscFlags = ResourceOptionFlags.None;
            return device.CreateTexture2D(desc);
        }
    }
}

public sealed partial class TileRenderer
{
    internal long BackgroundHits => terrain?.BackgroundHits ?? 0;
}
