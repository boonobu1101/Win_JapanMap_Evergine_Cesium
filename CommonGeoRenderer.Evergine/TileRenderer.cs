using Evergine.Common.Graphics;
using Evergine.Bindings.CesiumNative;
using Evergine.DirectX11;

namespace CommonGeoRenderer.Native;

public sealed partial class TileRenderer : IGeoMapRenderer
{
    private GraphicsContext? context;
    private SwapChain? chain;
    private uint side, renderHeight;
    public float Aspect {get;set;} = 1;

    public static (double X, double Y, double Z) Ecef(GeoCamera camera, double ellipsoidHeight)
    {
        var p = Ellipsoid.Wgs84().CartographicToCartesian(
            Cartographic.FromDegrees(camera.Longitude, camera.Latitude, ellipsoidHeight));
        return (p.X, p.Y, p.Z);
    }

    public void Initialize(nint hwnd, uint size) => Initialize(hwnd,size,size);
    public void Initialize(nint hwnd,uint size,uint height)
    {
        renderHeight=height;
        Aspect=(float)size/height;
        if (context != null) throw new InvalidOperationException();
        side = size;
        context = new DX11GraphicsContext();
        context.CreateDevice();
        chain = context.CreateSwapChain(new SwapChainDescription
        {
            SurfaceInfo = new SurfaceInfo(hwnd, SurfaceInfo.SurfaceTypes.Forms),
            Width = size, Height = height,
            ColorTargetFormat = PixelFormat.R8G8B8A8_UNorm,
            ColorTargetFlags = TextureFlags.RenderTarget | TextureFlags.ShaderResource,
            DepthStencilTargetFormat = PixelFormat.D32_Float_S8X24_UInt,
            DepthStencilTargetFlags = TextureFlags.DepthStencil,
            SampleCount = TextureSampleCount.None, IsWindowed = true, RefreshRate = 60
        });
    }

    public void Present(byte[] rgba)
    {
        if (chain == null || context == null) throw new InvalidOperationException();
        if (rgba.Length != checked(side * renderHeight * 4)) throw new ArgumentException(nameof(rgba));
        chain.InitFrame();
        context.UpdateTextureData<byte>(chain.GetCurrentFramebufferTexture(), rgba, 0);
        chain.Present();
    }

    public void Dispose()
    {
        StopRenderWorker();
        lock (renderGate)
        {
        terrain?.Dispose();
        terrain = null;
        cloudLayer = null;
        lock (frameGate)
        {
            motion = new();
            spareMotion = null;
        }
        chain?.Dispose();
        chain = null;
        context?.Dispose();
        context = null;
        }
    }
}
