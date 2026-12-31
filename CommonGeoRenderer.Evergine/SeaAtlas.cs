using System.IO.Compression;
using Vortice.Direct3D11;
using Vortice.DXGI;

namespace CommonGeoRenderer.Native;

internal sealed partial class TerrainPass
{
    // Win_Hima_Air's Japan map, independent of the cloud feed. Upload only when
    // the D3D device is created. Camera and tile changes reuse both mip chains.
    private void BindSeaAtlas()
    {
        using var source = typeof(TerrainPass).Assembly.GetManifestResourceStream("JapanMap.SeaAtlas.gz")
            ?? throw new InvalidDataException("Sea atlas missing");
        using var data = new GZipStream(source, CompressionMode.Decompress);
        var buffer = GC.AllocateUninitializedArray<byte>(4096 * 3320);
        void Upload(uint slot, uint w, uint h)
        {
            data.ReadExactly(buffer.AsSpan(0, checked((int)(w*h))));
            using var texture = device.CreateTexture2D(PhotoDescription(Format.R8_UNorm,w,h,true));
            dc.UpdateSubresource(buffer,texture,0,w);
            var view = Keep(device.CreateShaderResourceView(texture));
            dc.GenerateMips(view);
            dc.PSSetShaderResource(slot,view);
        }
        Upload(37,4096,3320);
        Upload(38,2048,1660);
        if (data.ReadByte() != -1) throw new InvalidDataException("Sea atlas size");
    }

    private const string CoastShader = """
        #define JAPAN_COAST 1
        Texture2D<float> landAtlas : register(t37);
        float2 JapanUv(float2 ll) { return (ll-float2(118,50))/float2(37,-30); }
        // Same filtered land crossing as Cloud.hlsl. Return land fraction,
        // wide edge for the coloured rim and a narrow line for thick clouds.
        float3 Coast(float2 uv, float footprint, SamplerState s) {
            float lod=max(0,log2(max(.001,footprint))-.58);
            float land=landAtlas.SampleLevel(s,uv,lod);
            float broad=landAtlas.SampleLevel(s,uv,lod+1.2);
            float edge=saturate(4*broad*(1-broad));
            float keyline=1-smoothstep(0,clamp(footprint,.012,.5),abs(land-.5));
            float filter=smoothstep(.35,1,footprint);
            return float3(land,lerp(keyline,edge,filter),lerp(keyline,smoothstep(.38,.97,edge),filter));
        }
        """;

    private const string SeaShader = """
        Texture2D<float> seaDepth : register(t38);
        float3 JapanSea(float3 surface, float2 ll, float metres, float pavement, out float rim) {
            rim=0;
            float2 uv=JapanUv(ll);
            float2 grid=uv*float2(4096,3320);
            float footprint=max(length(ddx(grid)),length(ddy(grid)));
            float fade=smoothstep(0,.008,min(min(uv.x,1-uv.x),min(uv.y,1-uv.y)));
            if(fade<=0 || pavement>0 || balance.w<=0) return surface;
            float3 coast=Coast(uv,footprint,linearClamp);
            // The local elevation mesh can resolve piers and reclaimed land
            // smaller than one cell of the 2015 land mask.
            float elevated=smoothstep(.05,1.2,abs(metres))*(1-smoothstep(.10,.65,footprint));
            float sea=(1-coast.x)*(1-elevated);
            if(sea>0) {
                float d=seaDepth.SampleLevel(linearClamp,uv,max(0,log2(max(.001,footprint)) - 1))*255;
                // Surface.Colour.cs uses depth as a brightness index, not metres.
                float3 water=(float3(7,27,62)+float3(.11,.48,.61)*d)/255;
                surface=lerp(surface,water*min(1.08,tone.x)*balance.rgb,sea*fade);
            }
            rim=coast.y*fade*(1-elevated);
            return surface;
        }
        """;
}
