using System.Numerics;
using Vortice.Direct3D11;
using Vortice.DXGI;
using Vortice.D3DCompiler;

namespace CommonGeoRenderer.Native;
public record SceneryGroup(int Texture,int First,int Count);
public record SceneryImage(int Width,int Height,byte[] Pixels);
public record SceneryMesh(string Id,double Lon,double Lat,Vector4[] Vertices,uint[] Indices,SceneryImage[] Images,SceneryGroup[] Groups)
{
    public bool CastShadow {get;init;}
}
public sealed partial class TileRenderer
{
    public void AddCity(SceneryMesh[] parts)=>terrain?.Append(parts);
    public IReadOnlySet<string>? ResidentScenery()=>terrain?.ResidentIds();
    public int SceneryCount=>terrain?.BuildingCount??0;
}
internal sealed partial class TerrainPass
{
    private const string BuildingShader="""
        cbuffer Camera:register(b0){row_major float4x4 vp;float4 settings;float4 sky;float4 tone;float4 night;float4 effects;float4 eye;}
        cbuffer Origin:register(b4){float4 origin;}
        Texture2D<float4> vertices:register(t5);
        Texture2D<float4> image:register(t6);
        SamplerState repeatSampler:register(s1);
        struct V {float4 p:SV_Position;float3 color:COLOR;float3 uv:TEXCOORD0;float3 local:TEXCOORD1;float3 emission:TEXCOORD2;};
        V VS(uint id:SV_VertexID){
            uint2 at=uint2(id*2%1024,id/512);
            float4 a=vertices.Load(int3(at,0));
            V o;
            float4 props=vertices.Load(int3(at+uint2(1,0),0));
            o.uv=props.xyz;
            o.local=a.xyz;
            uint lamp=(uint)props.w;
            o.emission=float3(lamp>>16,(lamp>>8)&255,lamp&255)/255.;
            uint c=(uint)a.w;
            o.color=float3(c>>16,(c>>8)&255,c&255)/255.;
            float3 world=origin.xyz+a.xyz;
            world.z+=(settings.y-1)*(origin.w+(props.z<-.5?props.y:0));
            o.p=mul(float4(world,1),vp);
            return o;
        }
        float4 PS(V v):SV_Target{
            float3 base=v.color;
            if(v.uv.z>.5) base*=image.SampleLevel(repeatSampler,v.uv.xy,0).rgb;
            float3 n=normalize(cross(ddx(v.local),ddy(v.local)));
            float range=v.p.w>0 ? rcp(v.p.w):30000;
            float wall=1-smoothstep(.25,.85,abs(n.z));
            float3 radiance=0;
            if(v.uv.z<-.5){
                // PLATEAU roofs and walls retain their own face normals even at shared corners.
                base*=.55+.45*abs(dot(n,float3(-.36,.45,.81)));
            }else{
                float grazing=pow(1-saturate(abs(dot(n,normalize(eye.xyz-origin.xyz-v.local)))),3);
                base+=float3(.12,.2,.27)*(.22+grazing)*wall*smoothstep(.16,.48,base.b-base.r*.5)*(1-sky.w);
                float h=v.local.z;
                float tower=smoothstep(36,52,h);
                float wash=wall*smoothstep(0,3,h)*(.75+.25*cos(dot(v.local.xy,float2(.16,-.21))/(1+.018*max(h,0))));
                wash*=lerp(1-.55*smoothstep(6,40,h),.85+.55*smoothstep(80,110,h),tower);
                float3 lamp=v.emission;
                if(lamp.r>.99 && lamp.g<.06 && lamp.b<.03)lamp*=1-smoothstep(45,105,eye.w);
                radiance=(lamp+base*lerp(float3(1,.8,.58),float3(1,.92,.78),tower)*wash*.32)
                    *sky.w*night.z*(1-smoothstep(4000,30000,range));
            }
            float3 shaded=base*lerp(float3(1,1,1),float3(.055,.072,.105),sky.w)*tone.x;
            return float4(lerp(shaded+radiance,sky.rgb,smoothstep(22000,110000,range)*.72),1);
        }
    """;
    private sealed class Resident : IDisposable
    {
        internal ID3D11ShaderResourceView Vertices=null!;
        internal ID3D11Buffer Indices=null!;
        internal ID3D11Buffer Origin=null!;
        internal List<ID3D11ShaderResourceView> Images=[];
        internal SceneryGroup[] Groups=[];
        internal bool CastShadow;
        public void Dispose(){
            Vertices?.Dispose();Indices?.Dispose();Origin?.Dispose();
            foreach(var img in Images)img.Dispose();
        }
    }
    private readonly Dictionary<string,Resident> buildings=[];
    internal HashSet<string> ResidentIds()=>buildings.Keys.ToHashSet();
    internal int BuildingCount=>buildings.Count;
    private ID3D11Buffer terrainIndices=null!;
    private ID3D11VertexShader? buildingVs;
    private ID3D11PixelShader buildingPs=null!;
    internal void Append(SceneryMesh[] parts)=>SetBuildings(surface with{Scenery=parts},true);
    private void SetBuildings(TerrainMesh mesh,bool append=false)
    {
        var required=mesh.Scenery.Select(m=>m.Id).ToHashSet();
        if(!append)shadowDirty=true;
        if(!append)foreach(var key in buildings.Keys.Where(k=>!required.Contains(k)).ToArray()){
            buildings[key].Dispose();buildings.Remove(key);
        }
        if(required.Count==0)return;
        if(buildingVs==null){
            buildingVs=Keep(device.CreateVertexShader(Compiler.Compile(BuildingShader,"VS","Buildings","vs_5_0").Span));
            buildingPs=Keep(device.CreatePixelShader(Compiler.Compile(BuildingShader,"PS","Buildings","ps_5_0").Span));
            dc.PSSetSampler(1,Keep(device.CreateSamplerState(SamplerDescription.LinearWrap)));
        }
        var center=TileRenderer.Ecef(mesh.View.Camera,0);
        var (sl,cl)=Math.SinCos(mesh.View.Longitude*Math.PI/180);
        var (sp,cp)=Math.SinCos(mesh.View.Latitude*Math.PI/180);
        foreach(var m in mesh.Scenery){
            if(!buildings.TryGetValue(m.Id,out var b)){
                b=new Resident{Groups=m.Groups};
                try{
                    using var tex=device.CreateTexture2D<Vector4>(m.Vertices,Format.R32G32B32A32_Float,1024,(uint)(m.Vertices.Length/1024),1,1);
                    b.Vertices=device.CreateShaderResourceView(tex);
                    b.Indices=device.CreateBuffer(m.Indices,BindFlags.IndexBuffer,ResourceUsage.Immutable);
                    b.Origin=device.CreateBuffer(16,BindFlags.ConstantBuffer);
                    foreach(var image in m.Images){
                        using var diffuse=device.CreateTexture2D<byte>(image.Pixels,Format.B8G8R8A8_UNorm,(uint)image.Width,(uint)image.Height,1,1);
                        b.Images.Add(device.CreateShaderResourceView(diffuse));
                    }
                    buildings.Add(m.Id,b);
                }catch{b.Dispose();throw;}
            }
            b.CastShadow=m.CastShadow;
            var (e,n)=TerrainExtent.Offset(mesh.View,new(m.Lon,m.Lat,mesh.View.Level));
            int ix=GridIndex(e),iy=GridIndex(-n);
            float ground=ix>=0&&iy>=0?mesh.Points[iy*mesh.Width+ix].W:0;
            var p=TileRenderer.Ecef(new(m.Lon,m.Lat,mesh.View.Level),ground);
            double x=p.X-center.X,y=p.Y-center.Y,z=p.Z-center.Z,r=cl*x+sl*y;
            Vector4[] offset=[new((float)(cl*y-sl*x),(float)(cp*z-sp*r),(float)(cp*r+sp*z),ground)];
            dc.UpdateSubresource(offset,b.Origin);
        }
    }
    private void DrawBuildings(bool shadow=false){
        if(buildings.Count==0)return;
        dc.VSSetShader(shadow?shadowVs!:buildingVs!);
        dc.PSSetShader(shadow?shadowPs:buildingPs);
        foreach(var b in buildings.Values){
            if(shadow && !b.CastShadow)continue;
            dc.VSSetShaderResource(5,b.Vertices);
            dc.VSSetConstantBuffer(4,b.Origin);
            dc.PSSetConstantBuffer(4,b.Origin);
            dc.IASetIndexBuffer(b.Indices,Format.R32_UInt,0);
            foreach(var group in b.Groups){
                if(!shadow && group.Texture>=0)dc.PSSetShaderResource(6,b.Images[group.Texture]);
                dc.DrawIndexed((uint)group.Count,(uint)group.First,0);
            }
        }
        dc.IASetIndexBuffer(terrainIndices,Format.R32_UInt,0);
    }
}
