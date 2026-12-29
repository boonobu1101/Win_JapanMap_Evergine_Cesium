using System.Numerics;
using Vortice.D3DCompiler;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;

namespace CommonGeoRenderer.Native;

internal sealed partial class TerrainPass
{
    // Retain the logical viewport for aircraft, text, and ground-light sizes.
    // Only rasterization uses the supersampled width and height.
    private SupersampledScene? supersampled;
    private ID3D11Buffer? qualityBuffer;
    private ID3D11VertexShader? resolveVs;
    private ID3D11PixelShader? resolvePs;
    private int qualityPercent;
    private bool MapQualityEnabled => qualityPercent != 0;
    // An unbound state is the standard D3D11 less-than depth test.
    private ID3D11DepthStencilState? reverseWrite;
    private ID3D11DepthStencilState? SceneWriteDepth => !MapQualityEnabled ? null :
        reverseWrite ??= Keep(device.CreateDepthStencilState(new DepthStencilDescription {
            DepthEnable = true, DepthWriteMask = DepthWriteMask.All, DepthFunc = ComparisonFunction.Greater
        }));

    private readonly record struct DepthPair(ID3D11DepthStencilState Forward, ID3D11DepthStencilState Reverse);
    private ID3D11DepthStencilState SelectDepth(DepthPair pair) => MapQualityEnabled ? pair.Reverse : pair.Forward;

    private DepthPair CreateReadDepth(DepthStencilDescription desc)
    {
        var forward = Keep(device.CreateDepthStencilState(desc));
        desc.DepthFunc = desc.DepthFunc == ComparisonFunction.Less ? ComparisonFunction.Greater : ComparisonFunction.GreaterEqual;
        return new(forward, Keep(device.CreateDepthStencilState(desc)));
    }

    private uint SceneWidth => supersampled?.Width ?? size;
    private uint SceneHeight => supersampled?.Height ?? height;
    private ID3D11RenderTargetView target => supersampled?.Target ?? nativeTarget;
    private ID3D11DepthStencilView depth => supersampled?.Depth ?? nativeDepth!;

    private ID3D11Texture2D? nativeDepthTexture;
    private ID3D11ShaderResourceView? nativeDepthRead;
    private ID3D11Texture2D sceneDepthTexture => supersampled?.DepthTexture ?? nativeDepthTexture!;
    private ID3D11ShaderResourceView sceneDepthRead => supersampled?.DepthRead ?? nativeDepthRead!;

    private static ID3D11Texture2D CreateSceneDepth(ID3D11Device device, uint w, uint h) =>
        device.CreateTexture2D(new Texture2DDescription(Format.R32G8X24_Typeless,
            w, h, 1, 1, BindFlags.DepthStencil | BindFlags.ShaderResource));
    private static ID3D11DepthStencilView CreateDepthTarget(ID3D11Device device, ID3D11Texture2D source) =>
        device.CreateDepthStencilView(source, new DepthStencilViewDescription(
            DepthStencilViewDimension.Texture2D, Format.D32_Float_S8X24_UInt));
    private static ID3D11ShaderResourceView CreateDepthReader(ID3D11Device device, ID3D11Texture2D source) =>
        device.CreateShaderResourceView(source, new ShaderResourceViewDescription(
            ShaderResourceViewDimension.Texture2D, Format.R32_Float_X8X24_Typeless, 0, 1));

    private sealed class SupersampledScene : IDisposable
    {
        internal readonly uint Width, Height;
        internal readonly ID3D11Texture2D Color, DepthTexture;
        internal readonly ID3D11RenderTargetView Target;
        internal readonly ID3D11DepthStencilView Depth;
        internal readonly ID3D11ShaderResourceView Source, DepthRead;

        internal SupersampledScene(ID3D11Device device, uint w, uint h)
        {
            Width = w;
            Height = h;
            try
            {
                Color = device.CreateTexture2D(new Texture2DDescription(Format.R8G8B8A8_UNorm,
                    w, h, 1, 1, BindFlags.RenderTarget | BindFlags.ShaderResource));
                Target = device.CreateRenderTargetView(Color);
                Source = device.CreateShaderResourceView(Color);
                DepthTexture = CreateSceneDepth(device, w, h);
                Depth = CreateDepthTarget(device, DepthTexture);
                DepthRead = CreateDepthReader(device, DepthTexture);
            }
            catch { Dispose(); throw; }
        }

        public void Dispose()
        {
            DepthRead?.Dispose();
            Depth?.Dispose();
            DepthTexture?.Dispose();
            Source?.Dispose();
            Target?.Dispose();
            Color?.Dispose();
        }
    }

    private void ReleaseSceneQuality()
    {
        supersampled?.Dispose();
        supersampled = null;
        qualityBuffer?.Dispose();
        qualityBuffer = null;
        qualityPercent = 0;
    }

    internal static int SceneQuality(int requested, uint width, uint height)
    {
        if (requested is not (100 or 125 or 150 or 200)) return 0;
        // High-DPI surfaces can exceed D3D11's texture dimension after SSAA.
        // Keep GPU filtering at native resolution in that case.
        return ScaledSize(Math.Max(width, height), requested) <= 16384 ? requested : 100;
    }

    private static uint ScaledSize(uint value, int percent) => (value * (uint)percent + 50) / 100;

    private void ConfigureSceneQuality(bool verify)
    {
        // Verification encodes exact aircraft and edge IDs in the native alpha
        // channel. Like AirMap, keep that diagnostic pass at native resolution.
        int requested = verify ? 0 : SceneQuality(Style.MapQualityPercent, size, height);
        if (requested != qualityPercent)
        {
            ReleaseBackground();
            ReleaseSceneQuality();
            if (requested != 0)
            {
                if (requested > 100)
                {
                    nativeDepthRead?.Dispose();
                    nativeDepthRead = null;
                    nativeDepthTexture?.Dispose();
                    nativeDepthTexture = null;
                    nativeDepth?.Dispose();
                    nativeDepth = null;
                    supersampled = new SupersampledScene(device, ScaledSize(size, requested), ScaledSize(height, requested));
                }
                // b9 is shared with the pavement, building and light shaders.
                qualityBuffer = device.CreateBuffer(new[] { new Vector4(1, requested / 100f, size, height) },
                    BindFlags.ConstantBuffer);
                qualityPercent = requested;
            }
        }
        if (supersampled == null && nativeDepth == null)
        {
            nativeDepthTexture = CreateSceneDepth(device, size, height);
            nativeDepth = CreateDepthTarget(device, nativeDepthTexture);
            nativeDepthRead = CreateDepthReader(device, nativeDepthTexture);
        }
        // D3D11 reads an unbound constant buffer as zero when filtering is off.
        dc.PSSetConstantBuffer(9, qualityBuffer!);
    }

    private const string ResolveShader = """
        Texture2D<float4> scene : register(t32);
        SamplerState linearClamp : register(s0);
        cbuffer Quality : register(b9) { float4 quality; }
        float4 VS(uint id : SV_VertexID) : SV_Position {
            return float4(id==1 ? 3 : -1, id==2 ? -3 : 1, 0, 1);
        }
        cbuffer Camera : register(b0) { float4 unused[5]; float4 sky; }
        // A 2x bilinear read covers four subpixels. A half-covered pixel
        // already warrants full filtering. Use the same weight in both
        // directions so light removed from one pixel goes to its neighbour.
        float3 Transfer(float4 center, float4 tap) {
            float coverage = saturate(2*(1-min(center.a,tap.a)));
            return (tap.rgb-center.rgb)*coverage;
        }
        float4 ResolveNight(float2 uv, float4 center) {
            // Binomial 3x3 kernel on output pixels. Two source texels
            // per step, no mixing between two unmarked pixels.
            float3 change = 0;
            [unroll] for (int y=-2; y<=2; y+=2) {
                [unroll] for (int x=-2; x<=2; x+=2) {
                    if (x==0 && y==0) continue;
                    float4 tap = scene.SampleLevel(linearClamp,uv,0,int2(x,y));
                    change += Transfer(center,tap) * (x==0 || y==0 ? .125 : .0625);
                }
            }
            return float4(center.rgb+change, 1);
        }
        float4 Resolve(float4 position) {
            float2 uv = position.xy / quality.zw;
            // At exactly 2x the bilinear sample is the mean of four texels.
            if (quality.y == 2) {
                float4 center = scene.SampleLevel(linearClamp, uv, 0);
                [branch] if (sky.w>0) return ResolveNight(uv,center);
                return center;
            }
            uint w, h;
            scene.GetDimensions(w,h);
            float2 dims = float2(w,h);
            float2 scale = dims / quality.zw;
            // A fractional output pixel spans up to three texels on each
            // axis. Combine the first two by their exact overlap weights.
            float2 start = floor(position.xy) * scale;
            float2 first = 1 - frac(start);
            float2 third = max(0, scale - first - 1);
            float2 base = floor(start) + .5;
            float2 pair = (base + 1 - first / (scale - third)) / dims;
            float2 last = (base + 2) / dims;
            float2 t = third / scale;
            float4 a = lerp(scene.SampleLevel(linearClamp,pair,0),
                            scene.SampleLevel(linearClamp,float2(last.x,pair.y),0),t.x);
            float4 b = lerp(scene.SampleLevel(linearClamp,float2(pair.x,last.y),0),
                            scene.SampleLevel(linearClamp,last,0),t.x);
            return lerp(a,b,t.y);
        }
        float4 PS(float4 position : SV_Position) : SV_Target {
            return float4(Resolve(position).rgb, 1);
        }
        """;

    private void ResolveScene()
    {
        if (supersampled is null) return;
        resolveVs ??= Keep(device.CreateVertexShader(Compiler.Compile(ResolveShader,"VS","SSAAResolve","vs_5_0").Span));
        resolvePs ??= Keep(device.CreatePixelShader(Compiler.Compile(ResolveShader,"PS","SSAAResolve","ps_5_0").Span));
        dc.OMSetRenderTargets(nativeTarget, null);
        dc.RSSetViewport(0, 0, size, height);
        dc.OMSetBlendState(null);
        dc.VSSetShader(resolveVs);
        dc.PSSetShader(resolvePs);
        dc.PSSetShaderResource(32, supersampled.Source);
        dc.Draw(3, 0);
        dc.PSSetShaderResource(32, null!);
    }
}
