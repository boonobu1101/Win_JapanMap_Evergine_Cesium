using Vortice.Direct3D11;
using Vortice.D3DCompiler;
using Vortice.DXGI;
namespace CommonGeoRenderer.Native;

public sealed record ScreenOverlay(byte[] Pixels, int Width, int Height, float X, float Y, float W, float H);

public sealed partial class TileRenderer
{
    public IReadOnlyList<ScreenOverlay> ScreenOverlays { get; set; } = [];
}

internal sealed partial class TerrainPass
{
    private ID3D11VertexShader? screenVs;
    private ID3D11PixelShader? screenPs;
    private ID3D11BlendState? screenBlend;
    private ID3D11DepthStencilState? screenDepth;
    private IReadOnlyList<ScreenOverlay>? previousOverlays;
    private readonly List<PhotoTexture> screenTextures = [];

    private PhotoTexture CreateOverlay(ScreenOverlay overlay)
    {
        // Allocate a writable default resource for subsequent clock and caption updates.
        using var texture = device.CreateTexture2D(PhotoDescription(Format.B8G8R8A8_UNorm,
            (uint)overlay.Width, (uint)overlay.Height, false));
        dc.UpdateSubresource(overlay.Pixels, texture, 0, (uint)overlay.Width * 4);
        return new PhotoTexture(device, texture);
    }

    internal void DrawScreenOverlays(IReadOnlyList<ScreenOverlay> overlays)
    {
        if (!ReferenceEquals(previousOverlays, overlays))
        {
            dc.PSSetShaderResource(18, null!);
            // A ticking clock changes the list every second. Preserve the other
            // overlays and update the existing clock surface when it still fits.
            while (screenTextures.Count > overlays.Count)
            {
                screenTextures[^1].Dispose();
                screenTextures.RemoveAt(screenTextures.Count - 1);
            }
            for (int i = 0; i < overlays.Count; i++)
            {
                var overlay = overlays[i];
                if (i < screenTextures.Count)
                {
                    var previous = previousOverlays![i];
                    if (overlay.Width == previous.Width && overlay.Height == previous.Height)
                    {
                        if (!ReferenceEquals(overlay.Pixels, previous.Pixels) &&
                            !overlay.Pixels.AsSpan().SequenceEqual(previous.Pixels))
                            screenTextures[i].Update(dc, overlay.Pixels);
                        continue;
                    }
                    screenTextures[i].Dispose();
                    screenTextures[i] = CreateOverlay(overlay);
                }
                else screenTextures.Add(CreateOverlay(overlay));
            }
            previousOverlays = overlays;
        }
        if (overlays.Count == 0) return;
        if (screenVs == null)
        {
            const string source = """
                Texture2D<float4> overlay : register(t18);
                SamplerState linearClamp : register(s0);
                struct V { float4 pos : SV_Position; float2 uv : TEXCOORD0; };
                V VS(uint id : SV_VertexID) {
                    V v; v.uv=float2(id==1?2:0,id==2?2:0);
                    v.pos=float4(v.uv*float2(2,-2)+float2(-1,1),0,1); return v;
                }
                float4 PS(V v):SV_Target {
                    float4 c=overlay.Sample(linearClamp,v.uv);
                    return float4(c.rgb/max(c.a,0.0001),c.a);
                }
                """;
            screenVs = Keep(device.CreateVertexShader(Compiler.Compile(source,"VS","ScreenOverlay","vs_5_0").Span));
            screenPs = Keep(device.CreatePixelShader(Compiler.Compile(source,"PS","ScreenOverlay","ps_5_0").Span));
            screenBlend = Keep(device.CreateBlendState(BlendDescription.AlphaBlend));
            screenDepth = Keep(device.CreateDepthStencilState(DepthStencilDescription.None));
        }
        dc.VSSetShader(screenVs); dc.PSSetShader(screenPs!);
        dc.OMSetBlendState(screenBlend); dc.OMSetDepthStencilState(screenDepth,0);
        for (int i=0; i<overlays.Count; i++)
        {
            var o=overlays[i];
            dc.RSSetViewport(o.X*size,o.Y*height,o.W*size,o.H*height);
            dc.PSSetShaderResource(18,screenTextures[i].View);
            dc.Draw(3,0);
        }
        dc.PSSetShaderResource(18, null!);
        dc.RSSetViewport(0,0,size,height);
        dc.OMSetBlendState(null); dc.OMSetDepthStencilState(null,0);
    }
}
