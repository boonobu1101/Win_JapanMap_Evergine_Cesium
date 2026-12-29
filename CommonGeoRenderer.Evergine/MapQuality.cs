using System.Numerics;
using Vortice.D3DCompiler;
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
    private uint SceneWidth => supersampled?.Width ?? size;
    private uint SceneHeight => supersampled?.Height ?? height;
    private ID3D11RenderTargetView target => supersampled?.Target ?? nativeTarget;
    private ID3D11DepthStencilView depth => supersampled?.Depth ?? nativeDepth!;

    private sealed class SupersampledScene : IDisposable
    {
        internal readonly uint Width, Height;
        internal readonly ID3D11Texture2D Color, DepthTexture;
        internal readonly ID3D11RenderTargetView Target;
        internal readonly ID3D11DepthStencilView Depth;
        internal readonly ID3D11ShaderResourceView Source;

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
                DepthTexture = device.CreateTexture2D(new Texture2DDescription(Format.D32_Float_S8X24_UInt,
                    w, h, 1, 1, BindFlags.DepthStencil));
                Depth = device.CreateDepthStencilView(DepthTexture);
            }
            catch { Dispose(); throw; }
        }

        public void Dispose()
        {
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
            ReleaseSceneQuality();
            if (requested != 0)
            {
                if (requested > 100)
                {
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
            using var z = device.CreateTexture2D(new Texture2DDescription(Format.D32_Float_S8X24_UInt,
                size, height, 1, 1, BindFlags.DepthStencil));
            nativeDepth = device.CreateDepthStencilView(z);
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
        float4 Resolve(float4 position) {
            float2 uv = position.xy / quality.zw;
            // At exactly 2x the bilinear sample is the mean of four texels.
            if (quality.y == 2) return scene.SampleLevel(linearClamp, uv, 0);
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
