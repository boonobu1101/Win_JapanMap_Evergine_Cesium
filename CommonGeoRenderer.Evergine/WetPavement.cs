using System.Numerics;
using Vortice.Direct3D11;
using Vortice.D3DCompiler;
using Vortice.DXGI;
using Vortice.Mathematics;

namespace CommonGeoRenderer.Native;

internal sealed partial class TerrainPass
{
    // The mirror is a low-resolution pass over the airport buildings only.
    // Background caching also caches the finished puddles, including their ripples.
    private ID3D11VertexShader? mirrorVs;
    private ID3D11RenderTargetView? mirrorTarget;
    private ID3D11ShaderResourceView? mirrorImage;
    private ID3D11DepthStencilView? mirrorDepth;
    private bool? apronRain;

    private static bool RainAtAirport(HimawariClouds patch, PavementLayer apron)
    {
        var uv=Himawari.Link.HimawariGpu.WeatherUv(apron.Longitude,apron.Latitude,
            patch.West,patch.South,patch.East,patch.North);
        int X(int east) => Math.Clamp((int)((uv.X+east*uv.Z)*patch.Width),0,patch.Width);
        int Y(int north) => Math.Clamp((int)((uv.Y+north*uv.W)*patch.Height),0,patch.Height);
        int left=X(apron.Left), right=X(apron.Left+16*apron.Columns)+1;
        int top=Y(apron.Top), bottom=Y(apron.Top-16*apron.Rows)+1;
        for(int y=top;y<Math.Min(bottom,patch.Height);y++)
        for(int x=left;x<Math.Min(right,patch.Width);x++)
            if(patch.Weather![4*(y*patch.Width+x)]>0)return true;
        return false;
    }

    private float ApronMirrorStrength(Vector3 eye, float pitch)
    {
        if (hasRain && CachedPavement is {} apron && buildings.Count>0 && pitch<.85f &&
            eye.Z<180 && (apronRain ??= RainAtAirport(appliedClouds!.Patch,apron)))
        {
            float weight=FlightLighting.Smooth((180-TileRenderer.RadialHeight(eye))/110)
                        *FlightLighting.Smooth((.85f-pitch)/.45f);
            if (weight>0) return weight;
        }
        if (mirrorTarget!=null) ReleaseApronMirror();
        return 0;
    }

    private void RenderApronMirror()
    {
        uint w=Math.Min(size,768u), h=Math.Min(height,432u);
        mirrorVs ??= Keep(device.CreateVertexShader(Compiler.Compile(
            "#define REFLECT_APRON 1\n"+BuildingShader,"VS","ApronMirror","vs_5_0").Span));
        if (mirrorTarget==null)
        {
            try
            {
                using var color=device.CreateTexture2D(new Texture2DDescription(Format.R8G8B8A8_UNorm,
                    w,h,1,1,BindFlags.RenderTarget|BindFlags.ShaderResource));
                using var z=device.CreateTexture2D(new Texture2DDescription(Format.D32_Float,w,h,1,1,BindFlags.DepthStencil));
                mirrorDepth=device.CreateDepthStencilView(z);
                mirrorTarget=device.CreateRenderTargetView(color);
                mirrorImage=device.CreateShaderResourceView(color);
            }
            catch { ReleaseApronMirror(); throw; }
        }
        dc.OMSetRenderTargets(mirrorTarget,mirrorDepth);
        dc.ClearRenderTargetView(mirrorTarget,new Color4(0,0,0,0));
        dc.ClearDepthStencilView(mirrorDepth!,DepthStencilClearFlags.Depth,MapQualityEnabled?0:1,0);
        dc.OMSetDepthStencilState(SceneWriteDepth,0);
        dc.RSSetViewport(0,0,w,h);
        DrawBuildings(reflection:true);
        dc.OMSetRenderTargets(target,depth);
        dc.RSSetViewport(0,0,SceneWidth,SceneHeight);
        dc.PSSetShaderResource(43,mirrorImage!);
    }

    private void ReleaseApronMirror()
    {
        mirrorTarget?.Dispose();
        mirrorTarget=null;
        mirrorDepth?.Dispose();
        mirrorDepth=null;
        mirrorImage?.Dispose();
        mirrorImage=null;
    }

    private const string WetPavementShader = """
        #ifdef AIRFIELD
        Texture2D<float4> apronMirror : register(t43);
        // Interpolate the same lattice in airfield metres for every camera.
        float Basin(float2 p) {
            float2 a=floor(p), f=frac(p);
            f=f*f*(3-2*f);
            return lerp(lerp(Gravel(a),Gravel(a+float2(1,0)),f.x),
                        lerp(Gravel(a+float2(0,1)),Gravel(a+1),f.x),f.y);
        }
        float3 WetPavement(float3 surface, float3 local, float wetness, float4 pavement) {
            float3 delta=local-eye.xyz;
            float distanceM=length(delta);
            float strength=wetness*pavement.w*(1-smoothstep(2500,12000,distanceM));
            [branch] if(strength<=0)return surface;

            // Approximate the film of water as a horizontal rough reflector.
            // Keep the painted markings readable even at grazing angles.
            float3 ray=delta/max(.01,distanceM);
            ray.z=abs(ray.z);
            float grazing=1-saturate(ray.z);
            float fresnel=.065+.29*grazing*grazing*grazing;
            float3 reflection=sky.rgb;
            [branch] if(AtmosphereScatteringEnabled()) {
                // Sky texture coordinates are camera-relative, so use the
                // reflected world direction instead of sampling the screen.
                reflection=AtmosphereScattering(ray);
            }
            float grey=dot(reflection,float3(.299,.587,.114));
            reflection=lerp(reflection,grey.xxx,.34);
            float3 wet=lerp(surface*.90,reflection,fresnel);
            [branch] if(atmosphereRight.w>0) {
                // Rough wet asphalt spreads the low sun into a warm vertical streak.
                float3 diff=ray-atmosphereDisc.xyz;
                float glint=exp2(-100*dot(diff.xy,diff.xy)-21*diff.z*diff.z);
                float low=1-smoothstep(.015,.26,atmosphereDisc.z);
                float3 tint=lerp(atmosphereDirect.rgb,float3(1,.54,.22),low);
                wet+=tint*glint*(.11+.24*low)*smoothstep(-.012,.017,atmosphereDisc.z);
            }
            float footprint=pavement.z;
            float visibility=(1-smoothstep(.6,3.5,footprint))*(1-smoothstep(500,2200,distanceM));
            [branch] if (visibility>0 && wetness>.2) {
                float2 p=pavement.xy;
                float large=Basin(p/float2(6.8,4.4));
                float medium=Basin(p/float2(2.2,1.5)+19);
                float fine=Basin(p/float2(.82,.45)+31)*(1-smoothstep(.17,.68,footprint));
                float level=large+.55*medium+.26*fine-lerp(.60,.078,wetness);
                float width=.045+min(.32,.095*footprint);
                float pool=visibility*smoothstep(.2,.45,wetness)*smoothstep(-width,width,level);
                // Dark, saturated edges remain visible between the wet film
                // and the much smoother specular interior.
                wet*=1-.15*visibility*smoothstep(.2,.45,wetness)*exp2(-abs(level+.04)/(width+.02));
                [branch] if (pool>0) {
                    float ripple=(fine+.15*medium)*(1-smoothstep(.12,.6,footprint));
                    float3 reflected=reflection;
                    float coverage=0;
                    [branch] if (weatherStyle.w>0) {
                        float4 clipPos=ProjectOrbit(local);
                        float2 uv=.5+float2(.5,-.5)*clipPos.xy/clipPos.w;
                        uv+=float2(.003*ripple,.012*ripple);
                        float4 building=apronMirror.SampleLevel(linearClamp,uv,0);
                        coverage=weatherStyle.w*building.a;
                        reflected=reflected*(1-coverage)+building.rgb*weatherStyle.w;
                    }
                    if (atmosphereRight.w>0) {
                        float3 d=ray-atmosphereDisc.xyz;
                        d.z+=.035*ripple;
                        float glint=exp2(-1250*dot(d.xy,d.xy)-190*d.z*d.z);
                        reflected+=float3(1,.76,.4)*glint*(1-coverage)*smoothstep(-.012,.017,atmosphereDisc.z);
                    }
                    float mirror=.20+.69*grazing*grazing;
                    wet=lerp(wet,lerp(surface*.52,reflected,mirror),pool);
                }
            }
            return lerp(surface,wet,strength);
        }
        #endif
        """;
}
