using Vortice.Direct3D11;
using Vortice.D3DCompiler;
namespace CommonGeoRenderer.Native;

internal sealed partial class TerrainPass
{
    internal float Fade;
    private ID3D11VertexShader? fadeVs;
    private ID3D11PixelShader? fadePs;
    private ID3D11BlendState? fadeBlend;
    private ID3D11DepthStencilState? fadeDepth;
    private void DrawFade()
    {
        if(Fade<=0)return;
        if(fadeVs==null)
        {
            const string source="""
                cbuffer Camera:register(b0){float4 other[15];float4 fade;}
                float4 VS(uint id:SV_VertexID):SV_Position {
                    return float4(id==1?3:-1,id==2?-3:1,0,1);
                }
                float4 PS():SV_Target{return float4(0,0,0,saturate(fade.x));}
                """;
            fadeVs=Keep(device.CreateVertexShader(Compiler.Compile(source,"VS","Fade","vs_5_0").Span));
            fadePs=Keep(device.CreatePixelShader(Compiler.Compile(source,"PS","Fade","ps_5_0").Span));
            fadeBlend=Keep(device.CreateBlendState(BlendDescription.AlphaBlend));
            fadeDepth=Keep(device.CreateDepthStencilState(DepthStencilDescription.None));
        }
        dc.VSSetShader(fadeVs);dc.PSSetShader(fadePs!);
        dc.OMSetBlendState(fadeBlend);
        dc.OMSetDepthStencilState(fadeDepth,0);
        dc.Draw(3,0);
        dc.OMSetBlendState(null);
        dc.OMSetDepthStencilState(null,0);
    }
}
