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

    // Coastlines lie at sea level. Use the final eye position, including orbit and camera offsets.
    internal static float CoastVisibility(System.Numerics.Vector3 eye) =>
        FlightLighting.Smooth((TileRenderer.RadialHeight(eye) - 1500) / 1500);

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
        // Interpolate the four corners of a wave cell in sun-relative coordinates.
        // No screen pixels, frame number or tile origin enter the pattern.
        float SeaWave(float2 p) {
            uint2 cell = asuint((int2)floor(p));
            uint4 bits = cell.x + cell.y * 173u + uint4(0,1,173,174);
            bits = (bits ^ (bits >> 16)) * 0x7feb352du;
            bits = (bits ^ (bits >> 15)) * 0x846ca68bu;
            float4 wave = float4(bits) * (1.0 / 4294967296.0);
            float2 f = frac(p);
            f = f*f*(3-2*f);
            float2 rows = lerp(wave.xz,wave.yw,f.x);
            return lerp(rows.x,rows.y,f.y)-.5;
        }

        float3 SolarSea(float3 surface, float3 delta, float mask) {
            float3 ray = normalize(delta);
            float3 up = atmosphereUp.xyz;
            float3 side = normalize(cross(atmosphereDisc.xyz,up));
            float facing = dot(ray,cross(up,side));
            float down = max(0,atmosphereUp.w-dot(ray,up));
            // Use the local horizon at any altitude. Keep a faint sky tint after
            // the direct reflection has faded out, then return to the sea colour.
            float tint = lerp(.82,.20,smoothstep(0,.37,down)) * (1-smoothstep(.34,.73,down));
            float strength = mask * atmosphereFactors.z * smoothstep(.25,.84,facing) * tint;
            [branch] if (strength <= 0) return surface;

            // Perspective compresses the horizontal ripples near the horizon.
            // Attenuate each octave before its spacing becomes subpixel.
            float across = dot(ray,side)/max(.25,facing);
            float2 p = float2(across,sqrt(down+.006));
            float footprint = length(atmosphereScreenUp.xyz)*atmosphereFrame.x/p.y;
            float3 band = 1-smoothstep(.32,1,footprint*float3(78,254,690));
            float swell = SeaWave(p*float2(5,78))*band.x;
            float ripple = SeaWave(p*float2(26,254)+swell*1.1)*band.y;
            float fine = SeaWave(p*float2(118,690)+ripple*.79)*band.z;
            float facets = SeaWave(float2(across*213,p.y*516+across*26)+fine*.7)*band.z;
            float slope = .45*swell+.41*ripple+.36*fine+.25*facets;

            float morning = solarPalette.x;
            float3 trough = lerp(float3(.20,.063,.15),float3(.225,.123,.294),morning);
            float3 copper = lerp(float3(.83,.346,.255),float3(.89,.442,.413),morning);
            float3 peach = lerp(float3(1,.664,.49),float3(1,.764,.639),morning);
            float glancing = smoothstep(.005,.19,down);
            float3 water = lerp(trough,copper,smoothstep(-.46,.01,slope+.09*glancing));
            water = lerp(water,peach,smoothstep(-.12,.29,slope+.13*glancing));
            water *= .69+.31*glancing;

            // The glitter path fans out towards the viewer and recedes as the
            // disc sinks below the local horizon, leaving the rose sky reflection.
            float radius = max(.004,solarPalette.z);
            float width = radius*1.38+.13*down;
            float x = (across+.063*swell+.041*ripple+.04*fine)/width;
            float glint = exp2(-x*x)*smoothstep(-radius,radius,solarPalette.y);
            glint *= 1-smoothstep(.055,.24,down);
            float crest = smoothstep(-.24,.14,slope+.2*fine);
            water = lerp(water,float3(1,.878,.513),glint*(.16+.62*crest));
            return lerp(surface,water,strength);
        }

        float3 JapanSea(float3 surface, float2 ll, float metres, float pavement, out float rim, out float ocean) {
            ocean=0;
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
            float edge=coast.y*hazeRanges.w;
            rim=edge*fade*(1-elevated);
            ocean=sea*fade*(1-edge);
            return surface;
        }
        """;
}
