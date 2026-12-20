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
        cbuffer Camera : register(b0) { row_major float4x4 vp; float4 settings; float4 sky; float4 gain; float4 night; float4 spread; float4 eye; float4 detail; float4 layers; float4 shadow; float4 balance; float4 sunLight; float4 options; float4 orbit; }
        """ + OrbitProjection + """
        cbuffer MotionData : register(b1) { float4 poses[384]; }
        cbuffer Paint : register(b2) { float4 colors[896]; }
        Texture2D<float4> mesh : register(t2);
        struct V { float4 pos:SV_Position; float3 local:POSITION; float3 color:COLOR; float opacity:TEXCOORD0; };
        V VS(uint id:SV_VertexID, uint instance:SV_InstanceID) {
            uint start = instance * 3;
            float4 a = poses[start], b = poses[start+1], angles = poses[start+2];
            float t = saturate(settings.w * angles.z);
            float4 center = lerp(a,b,t);
            float2 dir;
            sincos(angles.x + angles.y*t, dir.x, dir.y);
            float2 right = float2(dir.y,-dir.x);
            float4 p = mesh.Load(int3(id % 256, id / 256, 0));
            V v;
            v.local = float3(right*p.x + dir*p.z, p.y) * center.w;
            v.pos = ProjectOrbit(center.xyz + v.local);
            v.opacity=angles.w;
            v.color = colors[instance * 7 + (uint)p.w].rgb;
            return v;
        }
        V VSOutline(uint id:SV_VertexID,uint instance:SV_InstanceID) {
            V v=VS(id,instance);
            uint start=instance*3;
            float4 a=poses[start], b=poses[start+1], angles=poses[start+2];
            float4 center=ProjectOrbit(lerp(a,b,saturate(settings.w*angles.z)).xyz);
            float2 screen=float2(spread.w,abs(settings.z));
            float2 delta=(v.pos.xy/v.pos.w-center.xy/center.w)*screen;
            v.pos.xy+=normalize(delta+float2(.00001,0))*1.6/screen*v.pos.w;
            v.pos.z-=.000002*v.pos.w;
            return v;
        }
        float4 PSMask(V v):SV_Target {return 0;}
        float4 PSOutline(V v):SV_Target {
            return float4(.48,.485,.5,saturate(v.opacity/.68));
        }
        float4 PSShadow(V v):SV_Target {
            return float4(0,0,0,saturate(v.opacity));
        }
        float4 PS(V v):SV_Target {
            clip(v.opacity-frac(dot(floor(v.pos.xy),float2(.75487766,.56984029)))-.0001);
            float3 n = normalize(cross(ddy(v.local),ddx(v.local)));
            float light = sunLight.w * (.65 + .35 * abs(dot(n, normalize(sunLight.xyz))));
            return float4(v.color * light, settings.z > 0 ? 253.0/255.0 : 1);
        }
        """;

    private const int Capacity = 128;

    private sealed class Page(ID3D11Buffer poses, ID3D11Buffer colors)
    {
        public readonly ID3D11Buffer Poses = poses, Colors = colors;
        public readonly Vector4[] MotionData = new Vector4[Capacity * 3];
        public readonly Vector4[] Paint = new Vector4[Capacity * 7];
        public int Count;
        public bool MotionDirty, PaintDirty;
    }

    private sealed class ModelBatch(ID3D11ShaderResourceView vertices, uint vertexCount)
    {
        public readonly ID3D11ShaderResourceView Vertices = vertices;
        public readonly uint VertexCount = vertexCount;
        public readonly List<Page> Pages = [];
        public int Count;
    }

    private ID3D11VertexShader terrainVs = null!, aircraftVs = null!;
    private ID3D11PixelShader terrainPs = null!, aircraftPs = null!;
    private TerrainMesh surface = null!;
    private ID3D11VertexShader outlineVs=null!;
    private ID3D11PixelShader outlinePs=null!, aircraftShadowPs=null!, aircraftMaskPs=null!;
    private ID3D11DepthStencilState aircraftMaskDepth=null!, aircraftOutlineDepth=null!;
    private ID3D11BlendState aircraftMaskBlend=null!, aircraftShadowBlend=null!;
    private ID3D11DepthStencilState aircraftShadowDepth=null!;
    private readonly Dictionary<AircraftGeometry,AircraftGeometry> flattenedShadows=new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<AircraftGeometry> shadowShapes=new(ReferenceEqualityComparer.Instance);
    private static readonly Vector4[] shadowPalette=new Vector4[7];
    private AircraftGeometry ShadowGeometry(AircraftGeometry model)
    {
        if(flattenedShadows.TryGetValue(model,out var shadow))return shadow;
        shadow=new(model.Triangles.Select(v=>v with{Y=0}).ToArray(),model.Length,0);
        flattenedShadows.Add(model,shadow);
        shadowShapes.Add(shadow);
        return shadow;
    }
    private readonly Dictionary<AircraftGeometry, ModelBatch> models = new(ReferenceEqualityComparer.Instance);
    private int revision = -1;
    private Matrix4x4 lastCamera;
    private float lastScale;
    private bool dirtyAircraft = true;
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

    private void DrawAircraft(Matrix4x4 matrix, float scale)
    {
        AircraftInstances = AircraftDrawCalls = 0;
        if (Motion.Segments.Count == 0 && places.Count == 0) { MovingInstances = 0; ResetOverlays(); return; }
        if (aircraftVs == null)
        {
            aircraftVs = Keep(device.CreateVertexShader(Compiler.Compile(AircraftShader, "VS", "Aircraft", "vs_5_0").Span));
            aircraftPs = Keep(device.CreatePixelShader(Compiler.Compile(AircraftShader, "PS", "Aircraft", "ps_5_0").Span));
            outlineVs=Keep(device.CreateVertexShader(Compiler.Compile(AircraftShader,"VSOutline","Aircraft","vs_5_0").Span));
            outlinePs=Keep(device.CreatePixelShader(Compiler.Compile(AircraftShader,"PSOutline","Aircraft","ps_5_0").Span));
            aircraftShadowPs=Keep(device.CreatePixelShader(Compiler.Compile(AircraftShader,"PSShadow","Aircraft","ps_5_0").Span));
            aircraftMaskPs=Keep(device.CreatePixelShader(Compiler.Compile(AircraftShader,"PSMask","Aircraft","ps_5_0").Span));
            var maskOp=new DepthStencilOperationDescription(StencilOperation.Keep,StencilOperation.Keep,StencilOperation.Replace,ComparisonFunction.Always);
            var outlineOp=new DepthStencilOperationDescription(StencilOperation.Keep,StencilOperation.Keep,StencilOperation.Keep,ComparisonFunction.Equal);
            aircraftMaskDepth=Keep(device.CreateDepthStencilState(new DepthStencilDescription{
                DepthEnable=true,DepthWriteMask=DepthWriteMask.Zero,DepthFunc=ComparisonFunction.LessEqual,
                StencilEnable=true,StencilReadMask=255,StencilWriteMask=255,FrontFace=maskOp,BackFace=maskOp}));
            aircraftOutlineDepth=Keep(device.CreateDepthStencilState(new DepthStencilDescription{
                DepthEnable=true,DepthWriteMask=DepthWriteMask.Zero,DepthFunc=ComparisonFunction.LessEqual,
                StencilEnable=true,StencilReadMask=255,StencilWriteMask=0,FrontFace=outlineOp,BackFace=outlineOp}));
            var maskBlend=BlendDescription.Opaque;
            maskBlend.RenderTarget[0].RenderTargetWriteMask=ColorWriteEnable.None;
            aircraftMaskBlend=Keep(device.CreateBlendState(maskBlend));
            var shadowBlend=BlendDescription.AlphaBlend;
            shadowBlend.RenderTarget[0].RenderTargetWriteMask=ColorWriteEnable.Red|ColorWriteEnable.Green|ColorWriteEnable.Blue;
            aircraftShadowBlend=Keep(device.CreateBlendState(shadowBlend));
            // Each flattened silhouette blends once, even where its original mesh
            // contains overlapping triangles. Increment marks this pixel for the outline.
            var shadowOp=new DepthStencilOperationDescription(StencilOperation.Keep,StencilOperation.Keep,StencilOperation.IncrementSaturate,ComparisonFunction.Equal);
            aircraftShadowDepth=Keep(device.CreateDepthStencilState(new DepthStencilDescription{
                DepthEnable=true,DepthWriteMask=DepthWriteMask.Zero,DepthFunc=ComparisonFunction.LessEqual,
                StencilEnable=true,StencilReadMask=255,StencilWriteMask=255,FrontFace=shadowOp,BackFace=shadowOp}));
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
            dc.VSSetShader(outline?outlineVs:aircraftVs);
            dc.PSSetShader(mask?aircraftMaskPs:outline?outlinePs:shadows?aircraftShadowPs:aircraftPs);
            foreach(var (geometry,model) in models)
            {
                if(model.Count==0 || shadowShapes.Contains(geometry)!=shadows)continue;
                dc.VSSetShaderResource(2,model.Vertices);
                for(int i=0;i*Capacity<model.Count;i++)
                {
                    var page=model.Pages[i];
                    dc.VSSetConstantBuffer(1,page.Poses);
                    dc.VSSetConstantBuffer(2,page.Colors);
                    dc.DrawInstanced(model.VertexCount,(uint)page.Count,0,0);
                    if(!shadows&&!outline&&!mask)AircraftInstances+=page.Count;
                    AircraftDrawCalls++;
                }
            }
        }
        dc.OMSetBlendState(aircraftShadowBlend);
        dc.OMSetDepthStencilState(aircraftShadowDepth,0);
        DrawModels(true,false);
        dc.OMSetBlendState(null);
        dc.OMSetDepthStencilState(null,0);
        Paint(tracks,true);
        DrawModels(false,false);
        // Mark the full visible silhouettes before adding an outline. Dithered holes
        // in translucent aircraft and ground shadows must not expose white pixels.
        dc.OMSetBlendState(aircraftMaskBlend);
        dc.OMSetDepthStencilState(aircraftMaskDepth,1);
        DrawModels(true,false,true);
        DrawModels(false,false,true);
        dc.OMSetBlendState(null);
        dc.OMSetBlendState(aircraftShadowBlend);
        dc.OMSetDepthStencilState(aircraftOutlineDepth,0);
        DrawModels(true,true);
        dc.OMSetDepthStencilState(null,0);
        dc.OMSetBlendState(null);
        Paint(lamps,true);
        Paint(text,false);
    }

    private void BuildBatches(Matrix4x4 matrix, float scale)
    {
        MovingInstances = 0;
        ResetOverlays();
        foreach (var model in models.Values) model.Count = 0;
        var view = surface.View;
        var origin = TileRenderer.Ecef(view.Camera, 0);
        var (sl,cl) = Math.SinCos(view.Longitude * Math.PI / 180);
        var (sp,cp) = Math.SinCos(view.Latitude * Math.PI / 180);
        float rate = Motion.Duration > 0 ? (float)(1 / Motion.Duration) : 0;

        bool Project(in AircraftPose a, out Vector4 state, out Vector4 clip)
        {
            state = clip = default;
            var c = new GeoCamera(a.Longitude, a.Latitude, view.Level);
            var p = TileRenderer.Ecef(c, 0);
            double x = p.X-origin.X, y = p.Y-origin.Y, z = p.Z-origin.Z;
            double radial = cl*x + sl*y;
            var local = new Vector3((float)(cl*y-sl*x), (float)(cp*z-sp*radial), (float)(cp*radial+sp*z));
            // Keep recorded heights unscaled. Apply the display gain once, before
            // packing the two endpoints for GPU interpolation. Ground follows DEM.
            float altitude=(float)a.HeightMetres;
            float height=Math.Clamp(altitude*Style.AltitudeScale,20,400000);
            float runway=(float)(a.RunwayMetres??double.NaN);
            float clearance=Math.Max(0,altitude-runway);
            if (a.Ground || clearance<45)
            {
                var (e,n) = TerrainExtent.Offset(view, new(a.Longitude, a.Latitude, view.Level));
                int ix = GridIndex(e), iy = GridIndex(-n);
                if (ix < 0 || iy < 0) return false;
                float ground=scale>0?surface.Points[iy*surface.Width+ix].W*scale+3:8;
                height=a.Ground ? ground : clearance*Style.AltitudeScale+
                    float.Lerp(ground,runway*Style.AltitudeScale,FlightLighting.Smooth(clearance/45));
            }
            local.Z += height;
            clip = Vector4.Transform(new Vector4(local, 1), matrix);
            float realSize=58*(a.Ground?Style.GroundSize:Style.AircraftSize);
            float factor=Math.Max(realSize,clip.W*1.03f*(a.Ground?10*Style.GroundSize:Style.FarPixels)/size)/a.Model.Length;
            if (a.Ground) local.Z += Math.Max(0,-a.Model.Bottom) * factor + .5f;
            state = new(local, factor);
            return true;
        }

        void Trail(ITrail? trail, AircraftPose pose, Vector4 source, Vector4 to, float speed, bool connect)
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
                color.W*=pose.Decoration!.Opacity;
                stroke=(p.Ground ? 1.5f : 2f)*Style.TrailWidth;
                if (have && !Outside(previousClip,clip))
                    tracks.Add(pos with { W=0 },pos with { W=0 },color,new(0,0,stroke,0),previous);
                previous=pos;
                previousClip=clip;
                have=true;
            }
            if (connect && have)
                tracks.Add(source with { W=0 },to with { W=speed },color,new(0,0,stroke,0),previous);
        }

        foreach (var path in Motion.Segments)
        {
            var a = path.Start;
            var b = path.End;
            bool valid = Project(b, out var end, out var clipB);
            var start = end;
            var clipA = clipB;
            if (a.Latitude != b.Latitude || a.Longitude != b.Longitude ||
                a.HeightMetres != b.HeightMetres || a.Ground != b.Ground)
            {
                if (!Project(a, out start, out clipA)) { start = end; clipA = clipB; }
            }
            if (!valid || Outside(clipA, clipB)) continue;
            var cameraEye=new Vector3(constants[9].X,constants[9].Y,constants[9].Z);
            float distance=Vector3.Distance(new Vector3(end.X,end.Y,end.Z),cameraEye);
            float opacity=1-FlightLighting.Smooth((distance-Style.AircraftFadeStartMetres)/
                Math.Max(1000,Style.AircraftFadeEndMetres-Style.AircraftFadeStartMetres));
            if(opacity<=0)continue;
            var turn = AircraftSegment.Turn(a.TrackDegrees, b.TrackDegrees);
            bool changes = start != end || turn != 0;
            if (changes && rate > 0) MovingInstances++;
            var angles = new Vector4((float)(a.TrackDegrees * Math.PI / 180), (float)(turn * Math.PI / 180),
                changes ? rate : 0, opacity);
            if (b.Decoration is { } info)
            {
                info=info with {Opacity=info.Opacity*opacity};
                b=b with {Decoration=info};
                if (Style.Trails)
                {
                    Trail(info.History,b,start,end,angles.Z,true);
                    Trail(info.Pattern,b,start,end,angles.Z,false);
                }
                if(Style.AltitudeLines && !b.Ground && Project(b with{Ground=true,HeightMetres=0},out var foot,out var baseClip) && baseClip.W>0)
                    tracks.Add(start with{W=0},end with{W=angles.Z},new(.8f,.92f,1,.36f*info.Opacity),new(0,0,1,0),foot);
                if (Style.Labels) AddLabel(b.Key,info,start,end,angles.Z,clipB);
                if (info.LabelOnly) continue;
                if (Style.Lights && Style.Models) AddLights(info,start,end,angles,b.Model.Length);
            }
            if (Style.Models)
            {
                if(Style.GroundShadows && Project(b with{Ground=true,HeightMetres=0,Model=ShadowGeometry(b.Model)},out var shadowEnd,out _))
                {
                    var shadowStart=shadowEnd;
                    if(Project(a with{Ground=true,HeightMetres=0,Model=ShadowGeometry(b.Model)},out var from,out _))shadowStart=from;
                    shadowStart.W=start.W*.9f;shadowEnd.W=end.W*.9f;
                    AddInstance(ShadowGeometry(b.Model),shadowStart,shadowEnd,angles with{W=opacity*.68f},shadowPalette);
                }
                AddInstance(b.Model,start,end,angles,b.Palette);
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
            if (page.PaintDirty || count > page.Count)
                AircraftPaletteBytes += UploadVectors(page.Colors, page.Paint, count * 7);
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

    private void AddInstance(AircraftGeometry model, Vector4 start, Vector4 end, Vector4 angles, Vector4[] palette)
    {
        if (!models.TryGetValue(model, out var batch))
        {
            int rows = (model.Triangles.Length + 255) / 256;
            var points = new Vector4[rows * 256];
            model.Triangles.CopyTo(points, 0);
            var texture = Keep(device.CreateTexture2D<Vector4>(points, Format.R32G32B32A32_Float, 256, (uint)rows, 1, 1));
            models[model] = batch = new(Keep(device.CreateShaderResourceView(texture)), (uint)model.Triangles.Length);
        }
        int index = batch.Count / Capacity;
        int slot = batch.Count++ % Capacity;
        if (index == batch.Pages.Count)
            batch.Pages.Add(new(CreatePageBuffer(Capacity * 3), CreatePageBuffer(Capacity * 7)));
        var page = batch.Pages[index];
        var poses = page.MotionData.AsSpan(slot * 3, 3);
        if (poses[0] != start || poses[1] != end || poses[2] != angles)
        {
            page.MotionDirty = true;
            poses[0] = start;
            poses[1] = end;
            poses[2] = angles;
        }
        var paint = page.Paint.AsSpan(slot * 7, 7);
        if (!paint.SequenceEqual(palette))
        {
            page.PaintDirty = true;
            palette.CopyTo(paint);
        }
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
