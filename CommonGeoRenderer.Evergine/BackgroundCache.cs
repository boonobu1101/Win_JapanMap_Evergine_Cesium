using System.Numerics;
using SharpGen.Runtime;
using Vortice.Direct3D11;

namespace CommonGeoRenderer.Native;

internal sealed partial class TerrainPass
{
    // Store the pre-resolve scene, including depth and stencil. Live aircraft,
    // headlight beams, flashing lights and screen overlays are never baked in.
    private readonly record struct BackgroundPose(Matrix4x4 Projection, Vector4 Orbit, float Scale);
    private BackgroundPose? lastPose;
    private int weatherWarmup;
    private FlightStyle? cachedStyle;
    private DateTimeOffset cachedSolar;
    private float cachedBeaconPhase;
    private int cachedLampCount;
    private bool cacheUnavailable;
    private ID3D11Texture2D? cachedColor, cachedDepth;
    private ID3D11Texture2D SceneColor => supersampled?.Color ?? back;
    internal long BackgroundHits { get; private set; }
    internal bool HasCachedDepth => cachedDepth != null;

    // A sky/map-only view finishes with a colour resolve and screen overlays.
    // Save depth/stencil only if later passes can use them. New traffic must
    // rebuild a colour-only cache once before drawing any aircraft or shadows.
    private bool NeedsCachedDepth => Motion.Segments.Count != 0 || places.Count != 0 ||
        AnimatingWeather || (constants[5].W > 0 && GroundCount > steadyLamps);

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
        // Falling weather changes every frame even on a stationary empty map.
        // Reuse the opaque scene and clouds, but never force a large SSAA copy.
        // Colour is RGBA8 and the depth/stencil copy can be 8 bytes per pixel.
        bool reuse = Style.CacheBackground ||
            (AnimatingWeather && (ulong)SceneWidth * SceneHeight * 12 <= 128 * 1024 * 1024);
        if (!reuse) cacheUnavailable = false;
        if (!reuse || verify || cacheUnavailable)
        {
            if (lastPose.HasValue) ReleaseBackground();
            return false;
        }
        var pose = new BackgroundPose(matrix, constants[16], scale);
        if (lastPose == pose)
        {
            // Brief pauses between camera updates should not allocate a pair
            // of full-resolution surfaces. Preserve the explicit cache setting.
            if (Style.CacheBackground || weatherWarmup == 0) return true;
            weatherWarmup--;
            return false;
        }
        // Orbit changes the view each frame. Wait for a repeated pose before
        // allocating or copying any textures, and release them when it moves.
        ReleaseBackground();
        lastPose = pose;
        weatherWarmup = Style.CacheBackground ? 0 : 3;
        return false;
    }

    // The building shader flashes red obstruction lights. Reuse the long
    // constant portions of the cycle but redraw each step of the transition.
    private float BeaconPhase => constants[5].W > 0 && buildings.Count != 0
        ? Math.Clamp(constants[9].W % 500, 45, 105) : 0;

    private bool RestoreBackground(int lampCount)
    {
        if (cachedStyle != Style || cachedSolar != lastSolar || cachedBeaconPhase != BeaconPhase ||
            cachedLampCount != lampCount || (cachedDepth == null && NeedsCachedDepth)) return false;
        dc.OMSetRenderTargets(Array.Empty<ID3D11RenderTargetView>(), null);
        dc.CopyResource(SceneColor, cachedColor!);
        if (NeedsCachedDepth) dc.CopyResource(sceneDepthTexture, cachedDepth!);
        dc.OMSetRenderTargets(target, depth);
        BackgroundHits++;
        return true;
    }

    private void SaveBackground(int lampCount)
    {
        try
        {
            // Only used by CopyResource, without render or shader views.
            cachedColor ??= CreateCopy(SceneColor);
            if (NeedsCachedDepth) cachedDepth ??= CreateCopy(sceneDepthTexture);
            else if (cachedDepth != null)
            {
                cachedDepth.Dispose();
                cachedDepth = null;
            }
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
        if (cachedDepth != null) dc.CopyResource(cachedDepth, sceneDepthTexture);
        dc.OMSetRenderTargets(target, depth);
        cachedStyle = Style;
        cachedSolar = lastSolar;
        cachedBeaconPhase = BeaconPhase;
        cachedLampCount = lampCount;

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
    internal bool HasCachedDepth => terrain?.HasCachedDepth == true;
}
