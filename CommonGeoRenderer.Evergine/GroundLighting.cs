using System.Numerics;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;
using Vortice.D3DCompiler;

namespace CommonGeoRenderer.Native;

public sealed partial class TileRenderer
{
    public int GroundLightCount=>terrain?.GroundCount??0;
    public bool ApproachActive=>terrain?.ApproachActive??false;
}

internal sealed partial class TerrainPass
{
    internal int GroundCount {get;private set;}
    private int steadyLamps;
    internal bool ApproachActive=>steadyLamps<GroundCount && constants[5].W>0 && Style.Airport>0;
    private ID3D11ShaderResourceView? lampView,lampGroundView;
    private ID3D11VertexShader? lampVs;
    private ID3D11SamplerState? wetLampSampler;
    private ID3D11Buffer? lampBatchOffset;
    private readonly record struct LampBatch(uint Offset,float Spread,float Dimming,uint TaxiwayEnabled);
    private readonly LampBatch[] lampOffsetData=new LampBatch[1];
    private ID3D11PixelShader lampPs=null!;
    // NL01 colour and diameter, distance scale and half-speed sequence from JapanMap/night-lighting.js.
    private const string GroundShader=SurfaceCamera + """
        cbuffer LampBatch:register(b5){uint lampOffset; float taxiwaySpread,taxiwayDimming; uint taxiwayEnabled;}
        cbuffer MapQuality:register(b9){float4 mapQuality;}
        Texture2D<float4> lampWeather:register(t35);
        SamplerState weatherSampler:register(s0);
        Buffer<uint4> lights:register(t7);
        Buffer<float> ground:register(t17);
        Texture2D<float4> protection:register(t15);
        static const uint palette[23]={0xd9ad68,0xcdb67c,0xddd8ce,0xd2bb85,0xddd8ce,0x6eaec8,0xed718f,
            0xfff8ee,0x69ff9d,0xff5347,0x245bff,0x38ef93,0xffdf9c,0xfff9ef,0x6eaec8,0xed718f,0xcdb67c,
            0xf0d5a3,0xfff8ee,0xfff8ee,0xffce86,0xfff6e3,0xcee5ff};
        static const float diameter[23]={4500,17,17,12,12,22,22,15,18,18,16,14,27,60,22,22,32,22,16,17,5,8,6};
        static const float limit[23]={700,130,125,95,95,100,100,140,100,100,70,70,165,155,100,100,650,550,145,150,12,18,13};
        struct V {float4 pos:SV_Position;float2 uv:TEXCOORD;float4 color:COLOR; float2 falloff:TEXCOORD1; nointerpolation float wet:TEXCOORD2;};
        V VS(uint id:SV_VertexID,uint instance:SV_InstanceID){
            instance+=lampOffset;
            uint4 data=lights[instance];
            float3 world=asfloat(data.xyz);
            if(settings.y!=1)world.z+=(settings.y-1)*ground[instance];
            float4 p=ProjectOrbit(world);
            V v=(V)0;
            if(p.w<=0 || any(abs(p.xy)>p.w*1.06))return v;
            if(HorizonMargin(world)<0)return v;
            uint k=data.w&255, phase=data.w>>16, rgb=palette[k];
            bool city=k<7 || (k>=14 && k<=17);
            float3 color=float3(rgb>>16,(rgb>>8)&255,rgb&255)/255.;
            float mpp=max(.01,p.w*1.15470054/effects.w);
            bool taxiway=taxiwayEnabled!=0 && (k==10 || k==11);
            float dimming=taxiway?taxiwayDimming:night.w;
            float gain=sky.w*(city?night.y:night.z)*float((data.w>>8)&255)/255.;
            gain*=(1-smoothstep(.45,1,mpp/limit[k]))*(1-dimming*smoothstep(0,.45,mpp/limit[k]));
            if(k==13) gain*=eye.w<500 ? 1-smoothstep(22,65,fmod(eye.w+500-(phase%500),500)) : 0;
            if(((k==8||k==9)&&phase>0&&phase<=3600)||k==19){
                float bearing=radians(k==19?float(phase&511):(float(phase)-1)*.1);
                float3 dir=normalize(eye.xyz-world);
                float side=dot(dir.xy,float2(sin(bearing),cos(bearing)));
                if(k==19){
                    float angle=degrees(asin(clamp(dir.z,-1,1)));
                    float threshold=(phase>>9)/16.;
                    color=lerp(float3(1,.08,.04),color,smoothstep(-.025,.025,angle-threshold));
                    gain*=smoothstep(.9397,.9848,-side/max(.01,length(dir.xy)))*smoothstep(-.3,.3,angle);
                }else gain*=smoothstep(-.08,.08,k==8?-side:side);
            }
            float range=length(eye.xyz-world);
            float distanceFade=smoothstep(25000,120000,range);
            if(city) gain*=1-.25*distanceFade;
            else gain*=1-smoothstep(25000,60000,range);
            gain*=1-dimming*distanceFade;
            if(gain<.003)return v;
            bool white=k==7||k==18;
            float minimum=white?2.25:(taxiway && k==11?2.9:2.8);
            float spread=taxiway?taxiwaySpread:(city?effects.x:effects.y);
            float size=clamp(diameter[k]/mpp,minimum,white?5.5:(k==13?11:7))*spread;
            float2 uv=float2(id & 1,id >> 1)*2-1;
            float haloSize=city?min(52.,80*effects.x/mpp):size;
            float halo=city && haloSize>size?.45*(1-smoothstep(6,24,mpp)):0;
            if(halo>0 && layers.y>0){
                float2 gps=layers.zw+world.xy/float2(111320*cos(radians(layers.w)),111320);
                float2 uvProtect=(gps-float2(121,22))/float2(27,26);
                halo*=1-protection.Load(int3(float2(uvProtect.x,1-uvProtect.y)*4096,0)).b;
            }
            float extent=k==13?2.25:(halo>0?haloSize/max(.01,size):1);
            v.falloff=float2(extent*extent,k==13?.65:halo);
            // Only nearby runway and taxiway lamps gain a downward reflection.
            // Stretch the existing quad below the light, retaining its core,
            // depth test, colour, beam direction and brightness settings.
            [branch] if(weatherStyle.y>0 && range<5000 && ((k>=7 && k<=11) || k==18)) {
                float2 gps=layers.zw+world.xy/float2(111320*cos(radians(layers.w)),111320);
                float2 st=(gps-weatherBounds.xy)*weatherBounds.zw;
                if(all(st>=0) && all(st<=1)) {
                    float rain=saturate(lampWeather.SampleLevel(weatherSampler,st,0).r*weatherStyle.x);
                    float incidence=(eye.z-world.z)/max(1,range);
                    float grazing=smoothstep(0,.025,incidence)*(1-smoothstep(.25,.84,incidence));
                    v.wet=smoothstep(0,.13,rain)*sqrt(rain)*grazing*(1-smoothstep(1000,5000,range));
                    if(uv.y>0 && v.wet>0) {
                        uv.y+=3*v.wet;
                        // At grazing angles a constant-depth sprite would disappear
                        // behind the pavement. Project its lower edge onto the local
                        // horizontal plane. The projection offset carries the sign
                        // for both forward and reverse depth.
                        float3 axis=float3(vp[0][1],vp[1][1],vp[2][1]);
                        float drop=uv.y*size*p.w*axis.z/(abs(settings.z)*dot(axis,axis));
                        float offset=ProjectOrbit(eye.xyz).z;
                        p.z+=offset*drop/max(.5,eye.z-world.z)*smoothstep(0,.18,v.wet);
                    }
                }
            }
            p.xy+=uv*size*float2(1/effects.w,-1/abs(settings.z))*p.w*extent;
            p.z-=options.z*p.w*.000001;
            v.pos=p; v.uv=uv; v.color=float4(color,gain);
            return v;
        }
        float4 PS(V v):SV_Target{
            float r=dot(v.uv,v.uv);
            float radius=r*v.falloff.x;
            // Convolve the two Gaussian lobes with a pixel-sized kernel of
            // variance 1/12. Scale the peak by the inverse area increase so
            // a lamp moving between pixel centres keeps its integrated light.
            // UV gradients already account for supersampling and halo extent.
            float2 dx=ddx(v.uv);
            float variance=mapQuality.x>0?dot(dx,dx)*v.falloff.x/6:0;
            float2 norm=rcp(1+float2(15,4.8)*variance);
            float core=norm.x*exp(-15*radius*norm.x);
            float halo=norm.y*exp(-4.8*radius*norm.y)*(1-smoothstep(.72,1,radius));
            // The outer taper cuts off some of the broadened halo. Approximate
            // its support at the midpoint of the taper (squared radius .86).
            if(mapQuality.x>0)
                halo*=(1-exp(-4.8*.86))/max(.01,1-exp(-4.8*.86*norm.y));
            float intensity=saturate(v.color.a*(.72*halo+.28*core));
            intensity+=(1-intensity)*saturate(v.color.a*v.falloff.y*exp(-2.8*r)*(1-smoothstep(.45,1,r)));
            [branch] if(v.wet>0 && v.uv.y>0) {
                float t=v.uv.y/(1+3*v.wet);
                float streak=exp2(-16*v.uv.x*v.uv.x-3*t);
                streak*=smoothstep(0,.38,v.uv.y)*(1-smoothstep(.72,1,t));
                intensity+=(1-intensity)*saturate(.48*v.color.a*v.wet*streak);
            }
            return float4(lerp(v.color.rgb,1,.24*core)*intensity,intensity);
        }
        """;

    private void UploadGround(Vector4[] points,float[] elevations)
    {
        GroundCount=points.Length;
        // Only the approach sequence (kind 13) depends on time. Bake the
        // preceding steady lamps into a reusable background in original order.
        int firstFlash=Array.FindIndex(points,p=>(BitConverter.SingleToUInt32Bits(p.W)&255)==13);
        steadyLamps=firstFlash<0 ? GroundCount : firstFlash;
        lampGroundView?.Dispose();
        lampGroundView=null;
        dc.VSSetShaderResource(17,null!);
        lampView?.Dispose();
        lampView=null;
        dc.VSSetShaderResource(7,null!);
        if(GroundCount==0)return;
        if(lampVs==null){
            lampVs=Keep(device.CreateVertexShader(Compiler.Compile(GroundShader,"VS","NL01","vs_5_0").Span));
            lampPs=Keep(device.CreatePixelShader(Compiler.Compile(GroundShader,"PS","NL01","ps_5_0").Span));
            UploadOverlays();
        }
        // Typed buffers can use the source arrays directly. No padded 1024-wide
        // texture copies on a map change. Absent elevations read as zero.
        using var lights=device.CreateBuffer(points,BindFlags.ShaderResource,ResourceUsage.Immutable);
        lampView=device.CreateShaderResourceView(lights,new ShaderResourceViewDescription(
            lights,Format.R32G32B32A32_UInt,0,(uint)points.Length));
        if(elevations.Length>0){
            using var ground=device.CreateBuffer(elevations,BindFlags.ShaderResource,ResourceUsage.Immutable);
            lampGroundView=device.CreateShaderResourceView(ground,new ShaderResourceViewDescription(
                ground,Format.R32_Float,0,(uint)elevations.Length));
            dc.VSSetShaderResource(17,lampGroundView);
        }
    }

    private void DrawGround(int first,int end)
    {
        if(first>=end || lampView==null)return;
        dc.OMSetBlendState(alpha);
        dc.OMSetDepthStencilState(SelectDepth(readDepth),0);
        dc.VSSetShader(lampVs!);
        dc.PSSetShader(lampPs);
        dc.VSSetShaderResource(7,lampView);
        bool wetLights=constants[18].Y>0 && weatherTexture!=null;
        if(wetLights)
        {
            wetLampSampler??=Keep(device.CreateSamplerState(SamplerDescription.LinearClamp));
            dc.VSSetSampler(0,wetLampSampler);
            dc.VSSetShaderResource(35,weatherTexture!);
        }
        lampBatchOffset??=Keep(device.CreateBuffer(lampOffsetData,BindFlags.ConstantBuffer));
        dc.VSSetConstantBuffer(5,lampBatchOffset);
        int batch=Style.BatchGroundLights?end-first:4096;
        dc.IASetPrimitiveTopology(PrimitiveTopology.TriangleStrip);
        for(int offset=first;offset<end;offset+=batch)
        {
            var data=Style.TaxiwayLights
                ? new LampBatch((uint)offset,Style.TaxiwaySpread,Style.TaxiwayDimming,1)
                : new LampBatch((uint)offset,0,0,0);
            if(lampOffsetData[0]!=data){
                lampOffsetData[0]=data;
                dc.UpdateSubresource(lampOffsetData,lampBatchOffset);
            }
            dc.DrawInstanced(4,(uint)Math.Min(batch,end-offset),0,0);
        }
        dc.IASetPrimitiveTopology(PrimitiveTopology.TriangleList);
        if(wetLights)dc.VSSetShaderResource(35,null!);
        dc.OMSetBlendState(null!);
        dc.OMSetDepthStencilState(null!,0);
    }
}
