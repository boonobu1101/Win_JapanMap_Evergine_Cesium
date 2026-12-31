using System.IO.MemoryMappedFiles;
using System.Numerics;
using Vortice.Direct3D11;
using Vortice.D3DCompiler;
using Vortice.DXGI;

namespace CommonGeoRenderer.Native;

public sealed partial class TileRenderer
{
    private volatile AircraftMotion motion = new();
    public uint AircraftMask => terrain?.AircraftMask ?? 0;
    public Vector2 AircraftCentre => terrain?.AircraftCentre ?? default;
    public int MovingInstances => terrain?.MovingInstances ?? 0;
    public int AircraftPixels => terrain?.AircraftPixels ?? 0;
    public int AircraftInstances => terrain?.AircraftInstances ?? 0;
    public int AircraftDrawCalls => terrain?.AircraftDrawCalls ?? 0;
    public long AircraftUploadBytes => terrain?.AircraftUploadBytes ?? 0;
    public long AircraftPaletteBytes => terrain?.AircraftPaletteBytes ?? 0;
    public long AircraftBatchBuilds => terrain?.AircraftBatchBuilds ?? 0;
    public bool IsInterpolating(double seconds) { var snapshot = motion; return snapshot.Elapsed(seconds) < snapshot.Duration; }
    public AircraftPose? SampleAircraft(string key,double seconds) => motion.Sample(key,seconds);
    public void UpdateAircraft(AircraftPose[] snapshot) => motion = motion.Retarget(snapshot, 0, 0);
    public void TransitionAircraft(AircraftPose[] snapshot, double seconds, double interval)
    => motion = motion.Retarget(snapshot, seconds, interval);
}

internal sealed partial class TerrainPass
{
    private const string AircraftShader = """
        cbuffer Camera : register(b0) { row_major float4x4 vp; float4 settings; float4 sky; float4 gain; float4 night; float4 spread; float4 eye; float4 detail; float4 layers; float4 shadow; float4 balance; float4 sunLight; float4 options; float4 orbit; float4 reservedCamera[4]; float4 bank; }
        """ + BankShader + OrbitProjection + AtmosphereShader + OpacityShader + """
        cbuffer MotionData : register(b1) { float4 poses[384]; }
        cbuffer Paint : register(b2) { float4 colors[1024]; }
        Texture2D<float4> mesh : register(t2);
        Texture2D<float4> paintAtlas : register(t30);
        SamplerState paintSampler : register(s0);
        struct V { float2 paintUV:TEXCOORD1; nointerpolation float4 limits:TEXCOORD2; nointerpolation float glow:TEXCOORD3; float4 pos:SV_Position; float3 local:POSITION; float3 color:COLOR; float opacity:TEXCOORD0; };
        V ModelVertex(uint id, uint instance, bool projectShadow) {
            uint start = instance * 3;
            float4 a = poses[start], b = poses[start+1], angles = poses[start+2];
            float t = saturate(settings.w * angles.z);
            bool tracked = a.w < 0;
            a.w = abs(a.w);
            float4 center = lerp(a,b,t);
            float2 dir;
            sincos(angles.x + angles.y*t, dir.x, dir.y);
            float2 right = float2(dir.y,-dir.x);
            float4 p = mesh.Load(int3(id % 256, id / 256, 0));
            if (projectShadow) p.y=0;
            V v;
            v.local = float3(right*p.x + dir*p.z, p.y) * center.w;
            if (tracked && bank.w>0) {
                float2 rolled=BankOffset(p.xy*center.w);
                v.local=float3(right*rolled.x+dir*(p.z*center.w),rolled.y);
            }
            v.pos = ProjectOrbit(center.xyz + v.local);
            v.opacity=MotionOpacity(angles.w,t);
            uint packed = (uint)p.w;
            uint material = packed & 7;
            v.color = colors[instance * 8 + (material==7 ? 5 : material)].rgb;
            v.glow = material==2 ? -orbit.w : 0;
            if (material==7) {
                // The eighth palette slot holds the livery tile. Use an inline
                // fan colour or the dark glazing colour, never the tile address.
                if (packed==7) v.color=float3(.231,.271,.310);
                else v.glow = orbit.w*(.48+.52*frac((packed>>3)*.618034));
                packed=0;
            }
            float4 tile = colors[instance * 8 + 7];
            float2 texel = float2((packed >> 3) & 2047, packed >> 14) * .25;
            v.limits = float4(0,0,1,1);
            if ((packed & 7) == 2 && packed >= 8) {
                float side = texel.x >= 256 ? 1 : 0;
                float2 origin = tile.xy + float2(side * 160,128);
                v.limits = float4((origin + 2) * tile.zw, (origin + float2(158,126)) * tile.zw);
                v.paintUV = (origin + float2((texel.x - 256 * side - 80) * 2, texel.y - 64)) * tile.zw;
            } else {
                v.paintUV = packed < 8 ? 0 : (tile.xy + texel) * tile.zw;
            }
            return v;
        }
        V VS(uint id:SV_VertexID, uint instance:SV_InstanceID) {
            return ModelVertex(id,instance,false);
        }
        // Restrict the signature so the compiler drops paint, cabin lighting and UV
        // work in the shadow, outline and mask passes.
        struct Silhouette { float4 pos:SV_Position; float opacity:TEXCOORD0; };
        float4 VSMask(uint id:SV_VertexID,uint instance:SV_InstanceID):SV_Position {
            return ModelVertex(id,instance,false).pos;
        }
        Silhouette VSShadow(uint id:SV_VertexID,uint instance:SV_InstanceID) {
            V model=ModelVertex(id,instance,true);
            Silhouette v;
            v.pos=model.pos;
            v.opacity=model.opacity;
            return v;
        }
        Silhouette VSOutline(uint id:SV_VertexID,uint instance:SV_InstanceID) {
            Silhouette v=VSShadow(id,instance);
            uint start=instance*3;
            float4 a=poses[start], b=poses[start+1], angles=poses[start+2];
            float4 center=ProjectOrbit(lerp(a,b,saturate(settings.w*angles.z)).xyz);
            float2 screen=float2(spread.w,abs(settings.z));
            float2 delta=(v.pos.xy/v.pos.w-center.xy/center.w)*screen;
            v.pos.xy+=normalize(delta+float2(.00001,0))*1.6/screen*v.pos.w;
            v.pos.z-=options.z*.000002*v.pos.w;
            return v;
        }
        float4 PSMask():SV_Target {return 0;}
        float4 PSOutline(Silhouette v):SV_Target {
            return float4(.48,.485,.5,saturate(v.opacity/.68));
        }
        float4 PSShadow(Silhouette v):SV_Target {
            return float4(0,0,0,saturate(v.opacity));
        }
        // Reflect the apparent sun and the surrounding warm sky in the paint.
        // The camera ray and the mesh derivatives are both in the local ENU frame.
        float3 AircraftSolarLight(float3 lit, float3 paint, float3 n, float2 pixel) {
            float3 ray = AtmosphereRay(pixel);
            // Some panels are double-sided. Orient the visible face towards the eye.
            if (dot(n,ray) > 0) n = -n;
            float3 sun = atmosphereDisc.xyz;
            float3 reflected = reflect(ray,n);
            float3 delta = reflected - sun;
            float d2 = dot(delta,delta);
            float up = dot(n,atmosphereUp.xyz);
            float toward = dot(n,sun);
            float dawn = solarPalette.x;
            float radius = solarPalette.z;
            float visible = smoothstep(-radius,radius,solarPalette.y);
            float3 amber = lerp(float3(1,.43,.14),float3(1,.60,.39),dawn);
            float3 gold = lerp(float3(1,.75,.36),float3(1,.86,.62),dawn);
            float3 sunlight = lerp(amber,gold,smoothstep(-.015,.060,solarPalette.y));

            // A wide sky reflection plus a tighter glint on grazing surfaces.
            // Broaden the solar disc for the roughness of painted metal.
            float sky = exp2(-5*d2) * smoothstep(-.15,.55,up);
            float sheen = exp2(-22*d2) * smoothstep(-.38,.03,toward);
            float glint = exp2(-95*d2) * smoothstep(-.24,.015,toward);
            // Curved panels also pick up the rose horizon and the brighter
            // upper sky. Keep the underside and the livery in shadow.
            float3 rose = lerp(float3(1,.29,.115),float3(1,.47,.39),dawn);
            float skyHeight = dot(reflected,atmosphereUp.xyz);
            float wrap = smoothstep(-.10,.82,skyHeight)*smoothstep(-.2,.68,up);
            float shoulder = smoothstep(.42,.99,up);
            float3 bounce = lerp(rose,amber,shoulder) *
                (.19*wrap + .31*shoulder + .23*sky) * (.38+.62*paint);
            float rim = (1-smoothstep(.14,.62,-dot(n,ray))) * smoothstep(-.25,.8,up) * smoothstep(-.65,.05,toward);
            float3 direct = sunlight * (.68*paint*saturate(toward) + .29*sheen + .32*rim);
            float3 shine = lerp(gold,float3(1,.97,.80),.56) * (.29*glint);
            return lit + (1-lit) * atmosphereFactors.z *
                   saturate(bounce*(.46+.54*visible) + visible*(direct + shine));
        }
        float4 PS(V v):SV_Target {
            float2 dx = ddx(v.paintUV), dy = ddy(v.paintUV);
            if (v.paintUV.y != 0)
                v.color = paintAtlas.SampleGrad(paintSampler,clamp(v.paintUV,v.limits.xy,v.limits.zw),dx,dy).rgb;
            clip(v.opacity-frac(dot(floor(v.pos.xy),float2(.75487766,.56984029)))-.0001);
            float3 n = normalize(cross(ddy(v.local),ddx(v.local)));
            float light = sunLight.w * (.65 + .35 * abs(dot(n, normalize(sunLight.xyz))));
            float3 lit = v.color * AtmosphereSurfaceLight(n,light.xxx);
            [branch] if (atmosphereFactors.z > 0)
                lit = AircraftSolarLight(lit,v.color,n,v.pos.xy);
            if (v.glow>0) lit=lerp(lit,float3(1,.854,.656),v.glow);
            if (v.glow<0) lit+=v.color*(-v.glow)*.37;
            return float4(lit, settings.z > 0 ? 253.0/255.0 : 1);
        }
        """;

    private const int Capacity = 128;

    private sealed class Page(ID3D11Buffer poses, ID3D11Buffer? colors)
    {
        public readonly ID3D11Buffer Poses = poses;
        public readonly ID3D11Buffer? Colors = colors;
        public readonly Vector4[] MotionData = new Vector4[Capacity * 3];
        public readonly Vector4[] Paint = colors == null ? [] : new Vector4[Capacity * 8];
        public int Count;
        public bool MotionDirty, PaintDirty;
    }

    private sealed class ModelBatch(ID3D11ShaderResourceView vertices, uint vertexCount, bool shadow = false)
    {
        public readonly ID3D11ShaderResourceView Vertices = vertices;
        public readonly uint VertexCount = vertexCount;
        public readonly bool Shadow = shadow;
        public readonly List<Page> Pages = [];
        public int Count;
    }

    private ID3D11VertexShader terrainVs = null!, aircraftVs = null!;
    private ID3D11PixelShader terrainPs = null!, aircraftPs = null!;
    private TerrainMesh surface = null!;
    private ID3D11VertexShader outlineVs=null!, silhouetteVs=null!, maskVs=null!;
    private ID3D11PixelShader outlinePs=null!, aircraftShadowPs=null!, aircraftMaskPs=null!;
    private DepthPair aircraftMaskDepth, aircraftOutlineDepth, aircraftShadowDepth;
    private ID3D11BlendState aircraftMaskBlend=null!, aircraftShadowBlend=null!;
    private readonly Dictionary<AircraftGeometry,AircraftGeometry> shadowModels=new(ReferenceEqualityComparer.Instance);
    private AircraftGeometry ShadowGeometry(AircraftGeometry model)
    {
        if(shadowModels.TryGetValue(model,out var shadow))return shadow;
        // Keep the zero ground offset for projection. The shadow shader flattens
        // the same immutable mesh as the body without a second texture.
        shadow=new(model.Triangles,model.Length,0);
        shadowModels.Add(model,shadow);
        return shadow;
    }
    private readonly Dictionary<AircraftGeometry, ModelBatch> models = new(ReferenceEqualityComparer.Instance);
    private int revision = -1;
    private Matrix4x4 lastCamera;
    private float lastScale;
    private bool dirtyAircraft = true;
    private string? largeOrbitTargetKey;
    private float largeOrbitBaseDistance;
    internal void SetLargeOrbitTarget(string? key, float baseDistance)
    {
        if (largeOrbitTargetKey == key && largeOrbitBaseDistance == baseDistance) return;
        largeOrbitBaseDistance = baseDistance;
        largeOrbitTargetKey = key;
        dirtyAircraft = true;
    }

    public required AircraftMotion Motion { get; set; }
    public uint AircraftMask { get; private set; }
    public Vector2 AircraftCentre { get; private set; }
    public int MovingInstances { get; private set; }
    public int AircraftPixels { get; private set; }
    public int AircraftInstances { get; private set; }
    public int AircraftDrawCalls { get; private set; }
    public long AircraftUploadBytes { get; private set; }
    public long AircraftPaletteBytes { get; private set; }
    public long AircraftBatchBuilds { get; private set; }

    private void DrawAircraft(Matrix4x4 matrix, float scale, double seconds)
    {
        AircraftInstances = AircraftDrawCalls = 0;
        if ((!Style.AirlineLivery || !Style.Models) && liveryView != null)
        {
            liveryView.Dispose();
            liveryView = null;
        }
        if (Motion.Segments.Count == 0 && places.Count == 0) { MovingInstances = 0; ResetOverlays(); return; }
        if (aircraftVs == null)
        {
            aircraftVs = Keep(device.CreateVertexShader(Compiler.Compile(AircraftShader, "VS", "Aircraft", "vs_5_0").Span));
            aircraftPs = Keep(device.CreatePixelShader(Compiler.Compile(AircraftShader, "PS", "Aircraft", "ps_5_0").Span));
            outlineVs=Keep(device.CreateVertexShader(Compiler.Compile(AircraftShader,"VSOutline","Aircraft","vs_5_0").Span));
            silhouetteVs=Keep(device.CreateVertexShader(Compiler.Compile(AircraftShader,"VSShadow","Aircraft","vs_5_0").Span));
            maskVs=Keep(device.CreateVertexShader(Compiler.Compile(AircraftShader,"VSMask","Aircraft","vs_5_0").Span));
            outlinePs=Keep(device.CreatePixelShader(Compiler.Compile(AircraftShader,"PSOutline","Aircraft","ps_5_0").Span));
            aircraftShadowPs=Keep(device.CreatePixelShader(Compiler.Compile(AircraftShader,"PSShadow","Aircraft","ps_5_0").Span));
            aircraftMaskPs=Keep(device.CreatePixelShader(Compiler.Compile(AircraftShader,"PSMask","Aircraft","ps_5_0").Span));
            var maskOp=new DepthStencilOperationDescription(StencilOperation.Keep,StencilOperation.Keep,StencilOperation.Replace,ComparisonFunction.Always);
            var outlineOp=new DepthStencilOperationDescription(StencilOperation.Keep,StencilOperation.Keep,StencilOperation.Keep,ComparisonFunction.Equal);
            aircraftMaskDepth=CreateReadDepth(new DepthStencilDescription{
                DepthEnable=true,DepthWriteMask=DepthWriteMask.Zero,DepthFunc=ComparisonFunction.LessEqual,
                StencilEnable=true,StencilReadMask=255,StencilWriteMask=255,FrontFace=maskOp,BackFace=maskOp});
            aircraftOutlineDepth=CreateReadDepth(new DepthStencilDescription{
                DepthEnable=true,DepthWriteMask=DepthWriteMask.Zero,DepthFunc=ComparisonFunction.LessEqual,
                StencilEnable=true,StencilReadMask=255,StencilWriteMask=0,FrontFace=outlineOp,BackFace=outlineOp});
            var maskBlend=BlendDescription.Opaque;
            maskBlend.RenderTarget[0].RenderTargetWriteMask=ColorWriteEnable.None;
            aircraftMaskBlend=Keep(device.CreateBlendState(maskBlend));
            var shadowBlend=BlendDescription.AlphaBlend;
            shadowBlend.RenderTarget[0].RenderTargetWriteMask=ColorWriteEnable.Red|ColorWriteEnable.Green|ColorWriteEnable.Blue;
            aircraftShadowBlend=Keep(device.CreateBlendState(shadowBlend));
            // Each flattened silhouette blends once, even where its original mesh
            // contains overlapping triangles. Increment marks this pixel for the outline.
            var shadowOp=new DepthStencilOperationDescription(StencilOperation.Keep,StencilOperation.Keep,StencilOperation.IncrementSaturate,ComparisonFunction.Equal);
            aircraftShadowDepth=CreateReadDepth(new DepthStencilDescription{
                DepthEnable=true,DepthWriteMask=DepthWriteMask.Zero,DepthFunc=ComparisonFunction.LessEqual,
                StencilEnable=true,StencilReadMask=255,StencilWriteMask=255,FrontFace=shadowOp,BackFace=shadowOp});
        }
        if (dirtyAircraft || revision != Motion.Revision || lastCamera != matrix || lastScale != scale)
        {
            BuildBatches(matrix, scale);
            revision = Motion.Revision;
            lastCamera = matrix;
            lastScale = scale;
            dirtyAircraft = false;
            AircraftBatchBuilds++;
        }
        void DrawModels(bool shadows,bool outline,bool mask=false)
        {
            dc.VSSetShader(outline?outlineVs:shadows?silhouetteVs:mask?maskVs:aircraftVs);
            dc.PSSetShader(mask?aircraftMaskPs:outline?outlinePs:shadows?aircraftShadowPs:aircraftPs);
            foreach(var model in models.Values)
            {
                if(model.Count==0 || model.Shadow!=shadows)continue;
                dc.VSSetShaderResource(2,model.Vertices);
                for(int i=0;i*Capacity<model.Count;i++)
                {
                    var page=model.Pages[i];
                    dc.VSSetConstantBuffer(1,page.Poses);
                    if (!mask && !shadows) dc.VSSetConstantBuffer(2,page.Colors!);
                    dc.DrawInstanced(model.VertexCount,(uint)page.Count,0,0);
                    if(!shadows&&!outline&&!mask)AircraftInstances+=page.Count;
                    AircraftDrawCalls++;
                }
            }
        }
        dc.OMSetBlendState(aircraftShadowBlend);
        dc.OMSetDepthStencilState(SelectDepth(aircraftShadowDepth),0);
        DrawModels(true,false);
        dc.OMSetBlendState(null);
        dc.OMSetDepthStencilState(null,0);
        DrawForwardBeams(matrix);
        DrawContrails(seconds);
        Paint(tracks,true);
        // In close tracking views the opaque model must cover labels and leader lines.
        // Keep text independent of terrain depth so place names remain visible on the map.
        if (largeOrbitTargetKey != null) Paint(text,false);
        if (liveryView != null) dc.PSSetShaderResource(30, liveryView);
        dc.OMSetDepthStencilState(SceneWriteDepth,0);
        DrawModels(false,false);
        if (liveryView != null) dc.PSSetShaderResource(30, null!);
        // Mark the full visible silhouettes before adding an outline. Dithered holes
        // in translucent aircraft and ground shadows must not expose white pixels.
        dc.OMSetBlendState(aircraftMaskBlend);
        dc.OMSetDepthStencilState(SelectDepth(aircraftMaskDepth),1);
        DrawModels(true,false,true);
        DrawModels(false,false,true);
        dc.OMSetBlendState(null);
        dc.OMSetBlendState(aircraftShadowBlend);
        dc.OMSetDepthStencilState(SelectDepth(aircraftOutlineDepth),0);
        DrawModels(true,true);
        dc.OMSetDepthStencilState(null,0);
        dc.OMSetBlendState(null);
        Paint(lamps,true);
        if (largeOrbitTargetKey == null) Paint(text,false);
    }

    // Camera and model must share the same local frame, including curvature and height gain.
    private readonly struct AircraftFrame(TerrainView view)
    {
        private readonly (double X,double Y,double Z) origin = Wgs84Surface.Ecef(view.Longitude, view.Latitude);
        private readonly (double Sin,double Cos) longitude = Math.SinCos(view.Longitude*Math.PI/180);
        private readonly (double Sin,double Cos) latitude = Math.SinCos(view.Latitude*Math.PI/180);

        public bool TryPosition(TerrainPass pass, in AircraftPose a, float scale, out Vector3 local)
        {
            var (sl,cl)=longitude;
            var (sp,cp)=latitude;
            var p = Wgs84Surface.Ecef(a.Longitude, a.Latitude);
            double x = p.X-origin.X, y = p.Y-origin.Y, z = p.Z-origin.Z;
            double radial = cl*x + sl*y;
            local = new Vector3((float)(cl*y-sl*x), (float)(cp*z-sp*radial), (float)(cp*radial+sp*z));
            // Keep recorded heights unscaled. Apply the display gain once, before
            // packing the two endpoints for GPU interpolation. Ground follows DEM.
            float altitude=(float)a.HeightMetres;
            float height=Math.Clamp(altitude*pass.Style.AltitudeScale,20,400000);
            float runway=(float)(a.RunwayMetres??double.NaN);
            float clearance=Math.Max(0,altitude-runway);
            if (a.Ground || clearance<45)
            {
                var (e,n) = TerrainExtent.Offset(view, new(a.Longitude, a.Latitude, view.Level));
                int ix = pass.GridIndex(e), iy = pass.GridIndex(-n);
                if (ix < 0 || iy < 0) return false;
                float ground=scale>0?pass.surface.Points[iy*pass.surface.Width+ix].W*scale+3:8;
                height=a.Ground ? ground : clearance*pass.Style.AltitudeScale+
                    float.Lerp(ground,runway*pass.Style.AltitudeScale,FlightLighting.Smooth(clearance/45));
            }
            // Gear clearance is measured at the lowest tyre, not the model centre.
            if (a.Ground && a.GroundOffset is double offset) height += (float)offset - (scale>0 ? 3 : 8);
            local.Z += height;
            return true;
        }
    }

    private Vector3 LargeOrbitFocus(Vector3 fallback, float scale, double seconds)
    {
        if (largeOrbitTargetKey == null || !Motion.TryGetSegment(largeOrbitTargetKey,out var path))
            return fallback;
        var frame = new AircraftFrame(surface.View);
        if (!frame.TryPosition(this,path.End,scale,out var end)) return fallback;
        if (Motion.Duration <= 0 || !frame.TryPosition(this,path.Start,scale,out var start)) return end;
        // Interpolate the projected endpoints at the same instant as the aircraft vertex shader.
        float t = Math.Clamp((float)Motion.Elapsed(seconds) * (float)(1 / Motion.Duration),0f,1f);
        return Vector3.Lerp(start,end,t);
    }

    private void BuildBatches(Matrix4x4 matrix, float scale)
    {
        MovingInstances = 0;
        exhaustSource=default;
        ResetOverlays();
        foreach (var model in models.Values) model.Count = 0;
        var frame = new AircraftFrame(surface.View);
        float rate = Motion.Duration > 0 ? (float)(1 / Motion.Duration) : 0;
        // Same WGS84-scaled eye and radius as the atmospheric shader.
        var earthEye = cloudCamera[0];
        float eyeMetres = new Vector3(earthEye.X,earthEye.Y,earthEye.Z).Length() - cloudCamera[5].W;

        bool Project(in AircraftPose a, out Vector4 state, out Vector4 clip)
        {
            state = clip = default;
            if (!frame.TryPosition(this,a,scale,out var local)) return false;
            // Cull by the physical anchor, before screen-space enlargement.
            // This also applies to labels, shadows and individual trail samples.
            if (!horizon.Visible(local)) return false;
            clip = Vector4.Transform(new Vector4(local, 1), matrix);
            float realSize=58*(a.Ground?Style.GroundSize:Style.AircraftSize);
            float length=Math.Max(realSize,clip.W*1.03f*(a.Ground?10*Style.GroundSize:Style.FarPixels)/size);
            if (!a.Ground && a.Key==largeOrbitTargetKey)
            {
                // Limit the enlarged far-view model to fit a 500 m pass, including at low resolutions.
                float floor=Math.Max(length,largeOrbitBaseDistance*1.03f*Style.FarPixels/size);
                length=Math.Min(floor,210f+.11f*Math.Max(0,clip.W-500f));
            }
            float factor=length/a.Model.Length;
            if (a.Ground) local.Z += Math.Max(0,-a.Model.Bottom) * factor + (a.GroundOffset.HasValue ? 0 : .5f);
            state = new(local, factor);
            return true;
        }

        void Trail(ITrail? trail, AircraftPose pose, Vector4 source, Vector4 to, float speed, bool connect,
            float fromAlpha, float toAlpha)
        {
            if (trail == null || trail.Count == 0) return;
            Vector4 previous=default, previousClip=default, color=default;
            bool have=false;
            float stroke=Style.TrailWidth;
            for (int i=0;i<trail.Count;i++)
            {
                var p=trail[i];
                if (!double.IsFinite(p.Latitude+p.Longitude+p.Metres) || Math.Abs(p.Latitude)>85 || Math.Abs(p.Longitude)>180)
                { have=false; continue; }
                var sample=pose with { Longitude=p.Longitude, Latitude=p.Latitude, HeightMetres=p.Metres, Ground=p.Ground, RunwayMetres=null };
                if (!Project(sample,out var pos,out var clip) || clip.W<=0) { have=false; continue; }
                color=p.Colour;
                color.W=PoseOpacity(color.W*fromAlpha,color.W*toAlpha);
                stroke=(p.Ground ? 1.5f : 2f)*Style.TrailWidth;
                if (have && !Outside(previousClip,clip))
                    tracks.Add(pos with { W=0 },pos with { W=speed },color,new(0,0,stroke,0),previous);
                previous=pos;
                previousClip=clip;
                have=true;
            }
            if (connect && have)
                tracks.Add(source with { W=0 },to with { W=speed },color,new(0,0,stroke,0),previous);
        }

        // Allocate the tracked label first, regardless of the input order.
        if (largeOrbitTargetKey != null && Motion.TryGetSegment(largeOrbitTargetKey,out var subject))
            AddSegment(subject);
        foreach (var path in Motion.Segments)
            if (largeOrbitTargetKey == null || path.End.Key != largeOrbitTargetKey) AddSegment(path);

        void AddSegment(in AircraftSegment path)
        {
            var a = path.Start;
            var b = path.End;
            bool deployed = Style.AircraftGear && b.Model.TaxiLampRatio.HasValue;
            if (deployed)
            {
                a=a with { GroundOffset=.10 };
                b=b with { GroundOffset=.10 };
            }
            if (!Project(b, out var end, out var clipB)) return;
            var start = end;
            var clipA = clipB;
            if (a.Latitude != b.Latitude || a.Longitude != b.Longitude ||
                a.HeightMetres != b.HeightMetres || a.Ground != b.Ground)
            {
                if (!Project(a, out start, out clipA)) { start = end; clipA = clipB; }
            }
            if (Outside(clipA, clipB)) return;
            var cameraEye=new Vector3(constants[9].X,constants[9].Y,constants[9].Z);
            float opacity=Style.Haze.Transmission(new Vector3(end.X,end.Y,end.Z) - cameraEye);
            // Keep distance fading for trails, altitude lines, lights and shadows.
            bool tracked = largeOrbitTargetKey != null && b.Key == largeOrbitTargetKey;
            if(opacity<=0 && !tracked)return;
            var turn = AircraftSegment.Turn(a.TrackDegrees, b.TrackDegrees);
            bool changes = start != end || turn != 0;
            var last = AircraftTransmission(b,eyeMetres,new(end.X-cameraEye.X,end.Y-cameraEye.Y));
            var first = changes && rate > 0
                ? AircraftTransmission(a,eyeMetres,new(start.X-cameraEye.X,start.Y-cameraEye.Y)) : last;
            if (changes && rate > 0) MovingInstances++;
            var angles = new Vector4((float)(a.TrackDegrees * Math.PI / 180), (float)(turn * Math.PI / 180),
                changes ? rate : 0, tracked ? 1f : PoseOpacity(opacity*first.Body,opacity*last.Body));
            // A negative starting scale marks only the tracked body and lamp
            // offsets. Labels, shadows, flight history and camera keep the real pose.
            var displayStart = tracked && !b.Ground ? start with { W=-start.W } : start;
            if (b.Decoration is { } info)
            {
                float alpha=info.Opacity*opacity;
                float fromAlpha=alpha*first.Markings, toAlpha=alpha*last.Markings;
                if (Style.Trails && opacity>0)
                {
                    Trail(info.History,b,start,end,angles.Z,true,fromAlpha,toAlpha);
                    Trail(info.Pattern,b,start,end,angles.Z,false,fromAlpha,toAlpha);
                }
                if(opacity>0 && Style.AltitudeLines && !b.Ground && Project(b with{Ground=true,HeightMetres=0},out var foot,out var baseClip) && baseClip.W>0)
                    tracks.Add(start with{W=0},end with{W=angles.Z},new(.8f,.92f,1,PoseOpacity(.36f*fromAlpha,.36f*toAlpha)),new(0,0,1,0),foot);
                // The orbit subject stays opaque at both endpoints, even inside clouds.
                if (Style.Labels)
                {
                    float gap = 14;
                    if (tracked && Style.Models && !info.LabelOnly && clipB.W > 0)
                    {
                        float projectedLength = end.W*b.Model.Length*size/(1.15470054f*clipB.W);
                        gap = Math.Clamp(10 + .42f*projectedLength,14,height*.34f);
                    }
                    AddLabel(b.Key,info,start,end,angles.Z,clipB,tracked ? 1f : fromAlpha,tracked ? 1f : toAlpha, gap:gap);
                }
                if (info.LabelOnly) return;
                float beacon=PoseOpacity(alpha*first.Beacon,alpha*last.Beacon);
                info=info with {Opacity=PoseOpacity(alpha*first.Body,alpha*last.Body)};
                if (opacity>0 && Style.Models && Style.Lights) AddLights(info,displayStart,end,angles,b.Model,beacon);
                if (opacity>0 && Style.Models && Style.AircraftHeadlights) AddForwardLights(b,info,displayStart,end,angles,beacon);
            }
            if (Style.Models)
            {
                if (tracked && !b.Ground && b.Model.Exhausts.Length>0)
                    exhaustSource=new(start,end,angles,b.Model,(float)a.HeightMetres,(float)b.HeightMetres);
                var body = AddInstance(b.Model,displayStart,end,angles,b.Palette,Style.AirlineLivery ? b.Livery : null);
                var shadow = opacity>0 && Style.GroundShadows ? ShadowGeometry(b.Model) : null;
                double? shadowOffset = deployed ? .025 : null;
                if(shadow != null && Project(b with{Ground=true,GroundOffset=shadowOffset,HeightMetres=0,Model=shadow},out var shadowEnd,out _))
                {
                    var shadowStart=shadowEnd;
                    if(Project(a with{Ground=true,GroundOffset=shadowOffset,HeightMetres=0,Model=shadow},out var from,out _))shadowStart=from;
                    shadowStart.W=start.W*.9f;shadowEnd.W=end.W*.9f;
                    AddInstance(shadow,shadowStart,shadowEnd,
                        angles with{W=PoseOpacity(opacity*.68f*first.Shadow,opacity*.68f*last.Shadow)},null,null,body);
                }
            }
        }
        AddPlaces(matrix,scale);
        UploadOverlays();
        foreach (var model in models.Values)
        for (int index = 0; index * Capacity < model.Count; index++)
        {
            var page = model.Pages[index];
            int count = Math.Min(Capacity, model.Count - index * Capacity);
            if (page.MotionDirty || count > page.Count)
                AircraftUploadBytes += UploadVectors(page.Poses, page.MotionData, count * 3);
            if (page.Colors != null && (page.PaintDirty || count > page.Count))
                AircraftPaletteBytes += UploadVectors(page.Colors, page.Paint, count * 8);
            page.MotionDirty = page.PaintDirty = false;
            page.Count = count;
        }
    }

    // Reject only when both endpoints lie outside the same expanded frustum plane.
    private static bool Outside(Vector4 a, Vector4 b) =>
        (a.Z < 0 && b.Z < 0) || (a.Z > a.W && b.Z > b.W) ||
        (a.X < -1.1f*a.W && b.X < -1.1f*b.W) || (a.X > 1.1f*a.W && b.X > 1.1f*b.W) ||
        (a.Y < -1.1f*a.W && b.Y < -1.1f*b.W) || (a.Y > 1.1f*a.W && b.Y > 1.1f*b.W);

    private int UploadVectors(ID3D11Buffer buffer, Vector4[] data, int count)
    {
        var mapped = dc.Map(buffer, MapMode.WriteDiscard, Vortice.Direct3D11.MapFlags.None);
        try { data.AsSpan(0,count).CopyTo(mapped.AsSpan<Vector4>(count)); }
        finally { dc.Unmap(buffer, 0); }
        return count * 16;
    }

    private ID3D11Buffer CreatePageBuffer(uint vectors) =>
        Keep(device.CreateBuffer(vectors * 16, BindFlags.ConstantBuffer, ResourceUsage.Dynamic, CpuAccessFlags.Write));

    private ID3D11ShaderResourceView? liveryView;

    private unsafe void UploadPaint(AircraftPaintAtlas atlas, ID3D11Texture2D texture)
    {
        uint pitch = checked((uint)atlas.Width * 4);
        if (atlas.BgraPath is not { } path)
        {
            dc.UpdateSubresource(atlas.Pixels, texture, 0, pitch);
            return;
        }

        // UpdateSubresource copies the source before returning. Do not retain
        // a mapping or copy a 24 MiB upload buffer into every scene.
        using var file = MemoryMappedFile.CreateFromFile(path, FileMode.Open, null, 0, MemoryMappedFileAccess.Read);
        using var view = file.CreateViewAccessor(0, checked((long)pitch * atlas.Height), MemoryMappedFileAccess.Read);
        byte* pixels = null;
        view.SafeMemoryMappedViewHandle.AcquirePointer(ref pixels);
        try { dc.UpdateSubresource(texture, 0, null, (nint)(pixels + view.PointerOffset), pitch, 0); }
        finally { view.SafeMemoryMappedViewHandle.ReleasePointer(); }
    }

    private Vector4 PaintTile(AircraftLivery? paint)
    {
        if (paint == null) return Vector4.Zero;
        var atlas = paint.Atlas;
        if (liveryView == null)
        {
            // Three mip levels keep distant lettering stable without sampling adjacent tiles.
            var desc = new Texture2DDescription(Format.B8G8R8A8_UNorm, (uint)atlas.Width,
                (uint)atlas.Height, 1, 3, BindFlags.ShaderResource | BindFlags.RenderTarget)
                { MiscFlags = ResourceOptionFlags.GenerateMips };
            using var texture = device.CreateTexture2D(desc);
            UploadPaint(atlas, texture);
            liveryView = device.CreateShaderResourceView(texture);
            dc.GenerateMips(liveryView);
        }
        return new(paint.Offset, 1f / atlas.Width, 1f / atlas.Height);
    }

    private static Vector4[] AircraftUploadVertices(AircraftGeometry model)
    {
        var source = model.Triangles;
        var points = new Vector4[(source.Length + 255) / 256 * 256];
        source.CopyTo(points, 0);
        // Mark only the cabin glazing on upload. Keep the original legacy
        // palette, UVs and all cockpit/engine triangles unmodified.
        var cabin = model.CabinWindows;
        if (cabin.Stride > 0)
            for (int i=cabin.Start; i<cabin.End; i++)
                points[i].W = 15 + 8*((i-cabin.Start)/cabin.Stride);
        if (model.PaintTexels is { } uv)
        {
            // The 24 exact integer bits in float W hold material (3 bits) and
            // quarter-texel coordinates (11 + 10). No extra vertex fetch or batch.
            for (int i = 0; i < uv.Length; i++)
                points[i].W += ((int)MathF.Round(uv[i].X * 4) << 3) | ((int)MathF.Round(uv[i].Y * 4) << 14);
        }
        return points;
    }

    private ModelBatch AddInstance(AircraftGeometry model, Vector4 start, Vector4 end, Vector4 angles,
        Vector4[]? palette, AircraftLivery? livery, ModelBatch? body = null)
    {
        if (!models.TryGetValue(model, out var batch))
        {
            if (body != null)
                models[model] = batch = new(body.Vertices, body.VertexCount, shadow: true);
            else
            {
                var points = AircraftUploadVertices(model);
                int rows = points.Length / 256;
                var texture = Keep(device.CreateTexture2D<Vector4>(points, Format.R32G32B32A32_Float, 256, (uint)rows, 1, 1));
                models[model] = batch = new(Keep(device.CreateShaderResourceView(texture)), (uint)model.Triangles.Length);
            }
        }
        int index = batch.Count / Capacity;
        int slot = batch.Count++ % Capacity;
        if (index == batch.Pages.Count)
            batch.Pages.Add(new(CreatePageBuffer(Capacity * 3), batch.Shadow ? null : CreatePageBuffer(Capacity * 8)));
        var page = batch.Pages[index];
        var poses = page.MotionData.AsSpan(slot * 3, 3);
        if (poses[0] != start || poses[1] != end || poses[2] != angles)
        {
            page.MotionDirty = true;
            poses[0] = start;
            poses[1] = end;
            poses[2] = angles;
        }
        if (palette == null) return batch;
        var tile = PaintTile(livery);
        var paint = page.Paint.AsSpan(slot * 8, 7);
        if (!paint.SequenceEqual(palette) || page.Paint[slot * 8 + 7] != tile)
        {
            page.PaintDirty = true;
            palette.CopyTo(paint);
            page.Paint[slot * 8 + 7] = tile;
        }
        return batch;
    }

    private int GridIndex(int offset)
    {
        int lo = 0, hi = surface.Width, pixel = offset + TerrainView.Size / 2;
        while (lo < hi)
        {
            int m = (lo+hi)/2;
            if (TerrainExtent.Sample(m, surface.View.Level) < pixel) lo = m+1;
            else hi = m;
        }
        return lo == 0 || lo >= surface.Width ? -1 : lo;
    }

}
