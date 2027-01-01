using System.Numerics;
using System.Runtime.InteropServices;
using Vortice.Direct3D11;
using Vortice.DXGI;
using Vortice.D3DCompiler;

namespace CommonGeoRenderer.Native;
public record SceneryGroup(int Texture,int First,int Count);
public record SceneryImage(int Width,int Height,byte[] Pixels);
public record SceneryMesh(string Id,double Lon,double Lat,Vector4[] Vertices,uint[] Indices,SceneryImage[] Images,SceneryGroup[] Groups)
{
    internal TerrainPass.BuildingBatch[]? Batches { get; init; }
    // Build bounds on the loading thread, before the CPU arrays are released.
    public SceneryMesh WithVisibilityBounds() => Vertices.Length == 0 ? this
        : this with { Batches=TerrainPass.BuildingBatch.Capture(this, Vertices) };
    public bool SceneLocal {get;init;}
    public bool CastShadow {get;init;}
    public bool ReflectInPuddles {get;init;}
}
public sealed partial class TileRenderer
{
    public void AddCity(SceneryMesh[] parts) { lock (renderGate) terrain?.Append(parts); }
    public IReadOnlySet<string>? ResidentScenery(bool requireBounds=false) { lock (renderGate) return terrain?.ResidentIds(requireBounds); }
    public int SceneryCount=>terrain?.BuildingCount??0;
}
internal sealed partial class TerrainPass
{
    private const string BuildingShader=SurfaceCamera + AtmosphereShader + MapFiltering + """
        cbuffer Origin:register(b4){float4 origin;}
        Texture2D<float4> vertices:register(t5);
        Texture2D<float4> image:register(t6);
        SamplerState repeatSampler:register(s1);
        struct V {float4 p:SV_Position;float horizon:SV_CullDistance0;float3 color:COLOR;float3 uv:TEXCOORD0;float3 local:TEXCOORD1;float3 emission:TEXCOORD2; nointerpolation float feature:TEXCOORD3;};
        V VS(uint id:SV_VertexID){
            uint2 at=uint2(id*2%1024,id/512);
            float4 a=vertices.Load(int3(at,0));
            V o;
            float4 props=vertices.Load(int3(at+uint2(1,0),0));
            o.uv=props.xyz;
            o.feature=props.w;
            o.local=a.xyz;
            // Airport signs use scene-local coordinates. For modes 3/4/5
            // (lit face, frame, unlit face), w stores the local DEM elevation.
            bool signVertex=props.z>2.5;
            if(signVertex)o.uv.z=props.z==4 ? 0 : 2;
            uint lamp=signVertex ? (props.z==3 ? 0x777777 : 0) : (uint)props.w;
            o.emission=float3(lamp>>16,(lamp>>8)&255,lamp&255)/255.;
            uint c=(uint)a.w;
            o.color=float3(c>>16,(c>>8)&255,c&255)/255.;
            float3 world=origin.xyz+a.xyz;
            world.z+=(settings.y-1)*(signVertex ? props.w : origin.w+(props.z<-.5?props.y:0));
            #ifdef REFLECT_APRON
            // Reflect about the local apron height, preserving the building's DEM anchor.
            world.z-=2*a.z;
            o.horizon=a.z;
            #else
            o.horizon=HorizonMargin(world);
            #endif
            o.p=ProjectOrbit(world);
            return o;
        }
        // Port of the old ota-scenery.js facade shader. Geometry remains unchanged.
        float WardRandom(float2 cell) {
            float3 h=frac(cell.xyx*float3(.1031,.11369,.13787));
            h+=dot(h,h.yzx+19.19);
            return frac((h.x+h.y)*h.z);
        }
        void WardFacade(V v,float3 n,float range,out float3 color,out float3 emission) {
            float3 p=v.local;
            float detailWeight=1-smoothstep(380,2600,range);
            float seed=WardRandom(float2(v.feature,21.7));
            float toneSeed=WardRandom(float2(v.feature,12.4));
            // Use height above the building foundation, independent of terrain height.
            float elevation=max(0,v.uv.x*2);
            float office=smoothstep(43,78,elevation);
            bool depot=office<.05 && seed<.17;
            float2 roofUV=p.xy/float2(.94,7.4);
            float2 roofAA=min(fwidth(roofUV),.4);
            float2 tangent=normalize(float2(-n.y,n.x)+.00001);
            float2 uv=float2(dot(p.xy,tangent)/(depot?4.8:2.3+seed*.65),
                (p.z-v.uv.y)/(depot?5.6:3.05+toneSeed*.36));
            uv.x+=seed*7;
            float2 footprint=fwidth(uv);
            float resolved=1-smoothstep(.30,.92,max(footprint.x,footprint.y));
            float2 aa=clamp(footprint*.52,.002,.45);
            emission=0;
            if(abs(n.z)>.65) {
                float3 slate=lerp(float3(.09,.125,.17),float3(.32,.355,.38),seed);
                float3 concrete=lerp(float3(.38,.40,.42),float3(.78,.76,.70),seed);
                color=lerp(slate,concrete,depot?.85:smoothstep(.40,.62,toneSeed));
                if(!depot && toneSeed<.09)color=lerp(color,float3(.34,.155,.11),.58);
                float2 seam=smoothstep(.435-roofAA,.48+roofAA,abs(frac(roofUV)-.5));
                // At subpixel periods converge to mean seam coverage instead
                // of showing a moving stripe at the sampler's beat frequency.
                if(mapQuality.x>0)seam=lerp(seam,.085,smoothstep(.18,.65,fwidth(roofUV)));
                color*=1-detailWeight*.23*max(seam.x,seam.y);
                float noiseWeight=mapQuality.x>0 ? 1-smoothstep(.6,2.4,max(fwidth(p.x),fwidth(p.y))) : 1;
                color*=1+.035*detailWeight*(WardRandom(floor(p.xy/3))-.5)*noiseWeight;
            } else {
                float3 paint=lerp(float3(.38,.405,.435),float3(.88,.86,.79),seed);
                if(toneSeed<.19)paint*=float3(1,.78,.63);
                if(depot)paint=lerp(paint,float3(.78,.81,.82),.56);
                float2 edge=abs(frac(uv)-.5);
                float2 paneSize=lerp(float2(.31,depot?.105:.255),float2(.44,.365),office);
                float2 glass=1-smoothstep(paneSize-aa,paneSize+aa,edge);
                float coverage=4*paneSize.x*paneSize.y;
                float pane=lerp(coverage,glass.x*glass.y,resolved);
                float mullion=(1-smoothstep(.009,.024+aa.x,edge.x))*detailWeight;
                float lintel=smoothstep(.38-aa.y,.45+aa.y,edge.y);
                if(mapQuality.x>0) {
                    mullion=lerp(mullion,.033*detailWeight,smoothstep(.025,.25,footprint.x));
                    lintel=lerp(lintel,.17,smoothstep(.12,.62,footprint.y));
                }
                float3 towardCamera=normalize(eye.xyz-origin.xyz-p);
                float3 reflection=reflect(-towardCamera,dot(n,towardCamera)>=0?n:-n);
                float skyReflection=smoothstep(-.2,.42,reflection.z);
                float3 tint=lerp(float3(.055,.093,.14),float3(.25,.39,.50),skyReflection);
                float room=WardRandom(floor(uv)+floor(seed*113));
                tint*=.8+.38*(mapQuality.x>0 ? lerp(.5,room,resolved) : room);
                color=lerp(paint,tint,pane*(1-.50*mullion));
                color*=1-.23*lintel*detailWeight;
                color*=lerp(.64,.93,smoothstep(36,68,elevation));
                float on=smoothstep(.55,.60,room);
                float cluster=WardRandom(floor(uv/float2(4,2))+floor(seed*57));
                float intensity=(.22+.60*room)*lerp(.23,1,smoothstep(.18,.45,cluster));
                float3 bulb=lerp(float3(1,.65,.34),float3(.78,.9,1),depot?.95:.22*seed+.62*office);
                emission=bulb*lerp(.085,on*intensity,resolved)*pane*(1-.66*mullion);
                // Integrate lit floors at long range to avoid shimmering subpixel windows.
                float farMix=smoothstep(1800,5400,range);
                float band=.5+.5*cos(uv.y*1.57+6.28*seed);
                band=lerp(band,.5,smoothstep(.65,2,footprint.y));
                float occupancy=lerp(.22,1.65,toneSeed)*(.28+1.44*band);
                float2 block=uv/float2(7,4)+float2(seed,toneSeed);
                float2 cell=floor(block), blend=smoothstep(.28,.72,frac(block));
                float row=lerp(WardRandom(cell),WardRandom(cell+float2(1,0)),blend.x);
                float nextRow=lerp(WardRandom(cell+float2(0,1)),WardRandom(cell+1),blend.x);
                float group=lerp(row,nextRow,blend.y);
                float contrast=1-smoothstep(2,6,max(footprint.x,footprint.y));
                occupancy*=lerp(1,.15+2.05*smoothstep(.24,.76,group),contrast);
                float3 farBulb=lerp(bulb,float3(1,.66,.32),.55*seed);
                emission=lerp(emission,farBulb*coverage*occupancy*lerp(.12,.29,office),farMix);
                emission*=(1-.32*smoothstep(1200,11000,range))*(1-smoothstep(12000,32000,range));
                emission*=sky.w*night.z*options.y*1.8;
            }
            float roof=smoothstep(.60,.72,abs(n.z));
            float3 finish=lerp(float3(.74,.77,.79),float3(.64,.70,.74),roof);
            finish*=lerp(1,lerp(.58,.74,smoothstep(-.08,.34,sunLight.z)),roof);
            color*=finish*(.76+.24*abs(dot(n,normalize(sunLight.xyz))));
        }
        float4 PS(V v):SV_Target{
            float3 base=v.color;
            float2 dx=ddx(v.uv.xy),dy=ddy(v.uv.xy);
            if(v.uv.z>.5) {
                [branch] if(mapQuality.x>0)base*=image.SampleGrad(photoWrap,v.uv.xy,dx,dy).rgb;
                else base*=image.SampleLevel(repeatSampler,v.uv.xy,0).rgb;
            }
            float3 n=normalize(cross(ddx(v.local),ddy(v.local)));
            float range=length(origin.xyz+v.local-eye.xyz);
            float wall=1-smoothstep(.25,.85,abs(n.z));
            float3 radiance=0;
            float filter=0;
            if(v.uv.z<-.5){
                WardFacade(v,n,range,base,radiance);
            }else{
                float grazing=pow(1-saturate(abs(dot(n,normalize(eye.xyz-origin.xyz-v.local)))),3);
                base+=float3(.12,.2,.27)*(.22+grazing)*wall*smoothstep(.16,.48,base.b-base.r*.5)*(1-sky.w);
                float h=v.local.z;
                float tower=smoothstep(36,52,h);
                float wash=wall*smoothstep(0,3,h)*(.75+.25*cos(dot(v.local.xy,float2(.16,-.21))/(1+.018*max(h,0))));
                wash*=lerp(1-.55*smoothstep(6,40,h),.85+.55*smoothstep(80,110,h),tower);
                float3 lamp=v.emission;
                if(v.uv.z>1.5) lamp*=base;
                if(lamp.r>.99 && lamp.g<.06 && lamp.b<.03) {
                    lamp*=1-smoothstep(45,105,fmod(eye.w,500));
                } else if(mapQuality.y==2 && sky.w>0) {
                    // Inverse alpha tags steady lights for the 2x resolve.
                    // 2*tan(30 degrees) across the longer viewport dimension.
                    // Stand-number strokes are about 0.4 m wide at double height.
                    float metresPerPixel=range*1.15470054/max(mapQuality.z,mapQuality.w);
                    float peak=sky.w*night.z*1.8*max(lamp.r,max(lamp.g,lamp.b));
                    filter=smoothstep(.18,.55,metresPerPixel)*smoothstep(.1,.5,peak);
                }
                radiance=(lamp+base*lerp(float3(1,.8,.58),float3(1,.92,.78),tower)*wash*.32)
                    *sky.w*night.z*1.8*(1-smoothstep(4000,30000,range));
            }
            float3 shaded=base*lerp(float3(1,1,1),float3(.055,.072,.105),sky.w)*tone.x;
            float3 ray=origin.xyz+v.local-eye.xyz;
            shaded=AtmosphereSurfaceLight(dot(n,ray)>0?-n:n,shaded);
            return float4(lerp(shaded+radiance,AtmosphereHaze(ray,sky.rgb),HazeAmount(ray)),1-filter);
        }
    """;
    private sealed class Resident : IDisposable
    {
        internal ID3D11ShaderResourceView Vertices=null!;
        internal ID3D11Buffer Indices=null!;
        internal ID3D11Buffer Origin=null!;
        internal List<PhotoTexture> Images=[];
        internal SceneryGroup[] Groups=[];
        internal BuildingBatch[]? Batches;
        internal Vector4 Offset;
        internal bool CastShadow, ReflectInPuddles;
        public void Dispose(){
            Vertices?.Dispose();Indices?.Dispose();Origin?.Dispose();
            foreach(var img in Images)img.Dispose();
        }
    }
    private readonly Dictionary<string,Resident> buildings=[];
    internal HashSet<string> ResidentIds(bool requireBounds)=>requireBounds
        ? buildings.Where(pair=>pair.Value.Batches!=null).Select(pair=>pair.Key).ToHashSet()
        : buildings.Keys.ToHashSet();
    internal int BuildingCount=>buildings.Count;
    private ID3D11VertexShader? buildingVs;
    private ID3D11PixelShader buildingPs=null!;
    internal void Append(SceneryMesh[] parts)=>SetBuildings(parts,true);
    private void SetBuildings(SceneryMesh[] parts,bool append=false)
    {
        InvalidateBackground();
        if(!append || parts.Any(m=>m.CastShadow))shadowDirty=true;
        if(!append && buildings.Count > 0){
            var required=parts.Select(m=>m.Id).ToHashSet();
            foreach(var key in buildings.Keys.Where(k=>!required.Contains(k)).ToArray()){
                buildings[key].Dispose();buildings.Remove(key);
            }
        }
        if(parts.Length==0)return;
        if(buildingVs==null){
            buildingVs=Keep(device.CreateVertexShader(Compiler.Compile(BuildingShader,"VS","Buildings","vs_5_0").Span));
            buildingPs=Keep(device.CreatePixelShader(Compiler.Compile(BuildingShader,"PS","Buildings","ps_5_0").Span));
            dc.PSSetSampler(1,Keep(device.CreateSamplerState(SamplerDescription.LinearWrap)));
        }
        var center=TileRenderer.Ecef(surface.View.Camera,0);
        var (left,top)=surface.View.Origin();
        var (sl,cl)=Math.SinCos(surface.View.Longitude*Math.PI/180);
        var (sp,cp)=Math.SinCos(surface.View.Latitude*Math.PI/180);
        foreach(var m in parts){
            if(!buildings.TryGetValue(m.Id,out var b)){
                b=new Resident{Groups=m.Groups};
                try{
                    using var tex=device.CreateTexture2D<Vector4>(m.Vertices,Format.R32G32B32A32_Float,1024,(uint)(m.Vertices.Length/1024),1,1);
                    b.Vertices=device.CreateShaderResourceView(tex);
                    b.Indices=device.CreateBuffer(m.Indices,BindFlags.IndexBuffer,ResourceUsage.Immutable);
                    b.Origin=device.CreateBuffer(16,BindFlags.ConstantBuffer);
                    foreach(var image in m.Images){
                        b.Images.Add(UploadPhoto(image.Pixels,(uint)image.Width,(uint)image.Height,Format.B8G8R8A8_UNorm));
                    }
                    buildings.Add(m.Id,b);
                }catch{b.Dispose();throw;}
            }
            b.Batches ??= m.Batches;
            b.CastShadow=m.CastShadow;
            b.ReflectInPuddles=m.ReflectInPuddles;
            if(m.SceneLocal){
                dc.UpdateSubresource(new[]{Vector4.Zero},b.Origin);
                continue;
            }
            var (x0,y0)=new TerrainView(m.Lon,m.Lat,surface.View.Level).Origin();
            int ix=GridIndex(x0-left),iy=GridIndex(y0-top);
            float ground=ix>=0&&iy>=0?surface.Elevation(iy*surface.Width+ix):0;
            var p=TileRenderer.Ecef(new(m.Lon,m.Lat,surface.View.Level),ground);
            double x=p.X-center.X,y=p.Y-center.Y,z=p.Z-center.Z,r=cl*x+sl*y;
            Vector4[] offset=[new((float)(cl*y-sl*x),(float)(cp*z-sp*r),(float)(cp*r+sp*z),ground)];
            b.Offset=offset[0];
            dc.UpdateSubresource(offset,b.Origin);
        }
    }
    private void DrawBuildings(bool shadow=false, bool reflection=false){
        if(buildings.Count==0)return;
        dc.VSSetShader(shadow?shadowVs!:reflection?mirrorVs!:buildingVs!);
        dc.PSSetShader(shadow?shadowPs:buildingPs);
        // Shadow casters outside the camera can still affect the visible ground.
        bool cull = Style.BuildingCulling && !shadow && !reflection;
        var view = cull ? new BuildingView(MemoryMarshal.Read<Matrix4x4>(
            MemoryMarshal.AsBytes(constants.AsSpan())), constants[4].Y, constants[16]) : default;
        foreach(var b in buildings.Values){
            if(shadow && !b.CastShadow)continue;
            if(reflection && !b.ReflectInPuddles)continue;
            int index=0, first=0, count=0, texture=0;
            var batches = cull ? b.Batches : null;
            if (batches != null && !view.Next(batches,b.Offset,ref index,out first,out count,out texture)) continue;
            dc.VSSetShaderResource(5,b.Vertices);
            dc.VSSetConstantBuffer(4,b.Origin);
            dc.PSSetConstantBuffer(4,b.Origin);
            dc.IASetIndexBuffer(b.Indices,Format.R32_UInt,0);
            if (batches != null)
            {
                do
                {
                    if (texture >= 0) dc.PSSetShaderResource(6,b.Images[texture].ForFrame(this));
                    dc.DrawIndexed((uint)count,(uint)first,0);
                } while (view.Next(batches,b.Offset,ref index,out first,out count,out texture));
                continue;
            }
            foreach(var group in b.Groups){
                if(!shadow && group.Texture>=0)dc.PSSetShaderResource(6,b.Images[group.Texture].ForFrame(this));
                dc.DrawIndexed((uint)group.Count,(uint)group.First,0);
            }
        }
        dc.IASetIndexBuffer(terrainIndices,Format.R16_UInt,0);
    }
}
