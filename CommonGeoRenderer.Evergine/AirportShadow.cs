using System.Numerics;
using Vortice.Direct3D11;
using Vortice.DXGI;
using Vortice.D3DCompiler;
using Vortice.Mathematics;

namespace CommonGeoRenderer.Native;

internal sealed partial class TerrainPass
{
    // Airports are locally flat. Cache the projected GLB silhouettes in terrain
    // coordinates so a camera orbit never rebuilds the shadow texture.
    private bool shadowDirty=true,hasCasters;
    private ID3D11RenderTargetView shadowTarget=null!;
    private ID3D11ShaderResourceView shadowMap=null!;
    private ID3D11VertexShader? shadowVs;
    private ID3D11PixelShader shadowPs=null!;
    private const string ShadowShader="""
        cbuffer Camera:register(b0){float4 other[12]; float4 shadow;}
        cbuffer Origin:register(b4){float4 origin;}
        Texture2D<float4> vertices:register(t5);
        float4 VS(uint id:SV_VertexID):SV_Position {
            float3 p=vertices.Load(int3(id*2%1024,id/512,0)).xyz;
            float2 projected=origin.xy+p.xy+max(0,p.z)*shadow.xy;
            return float4(projected*shadow.z*float2(2,-2),.5,1);
        }
        float PS():SV_Target{return 1;}
        """;

    private void PrepareShadow()
    {
        if(!shadowDirty && hasCasters && constants[12].W==0 && constants[5].W<.8f && elevation>0)shadowDirty=true;
        if(shadowDirty){
            hasCasters=false;
            foreach(var b in buildings.Values)if(b.CastShadow){hasCasters=true;break;}
            if(!hasCasters || constants[5].W>=.8f || elevation<=0)shadowDirty=false;
        }
        float night=constants[5].W;
        float amount=hasCasters && elevation>0 && night<.8f ? 1-night : 0;
        constants[12]=new(-sunDirection/Math.Max(.18f,(float)Math.Sin(elevation*Math.PI/180)),1/10000f,amount);
    }

    private void RenderShadow()
    {
        if(shadowVs==null){
            using var tex=device.CreateTexture2D(new Texture2DDescription(Format.R8_UNorm,4096,4096,1,1,
                BindFlags.RenderTarget|BindFlags.ShaderResource));
            shadowTarget=Keep(device.CreateRenderTargetView(tex));
            shadowMap=Keep(device.CreateShaderResourceView(tex));
            shadowVs=Keep(device.CreateVertexShader(Compiler.Compile(ShadowShader,"VS","ApronShadow","vs_5_0").Span));
            shadowPs=Keep(device.CreatePixelShader(Compiler.Compile(ShadowShader,"PS","ApronShadow","ps_5_0").Span));
        }
        dc.PSSetShaderResource(16,null!);
        dc.OMSetRenderTargets(shadowTarget,null);
        dc.ClearRenderTargetView(shadowTarget,new Color4(0,0,0,0));
        dc.RSSetViewport(0,0,4096,4096);
        DrawBuildings(true);
        dc.OMSetRenderTargets(target,depth);
        dc.RSSetViewport(0,0,SceneWidth,SceneHeight);
        dc.PSSetShaderResource(16,shadowMap);
        shadowDirty=false;
    }
}
