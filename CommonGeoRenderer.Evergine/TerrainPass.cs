using System.Numerics;
using System.Runtime.InteropServices;
using Vortice.Direct3D11;
using Vortice.Direct3D;
using Vortice.DXGI;
using Vortice.D3DCompiler;
using Vortice.Mathematics;

namespace CommonGeoRenderer.Native;

public sealed partial class TileRenderer
{
    public void Refine(byte[] pixels,int x,int y) { lock (renderGate) terrain?.Refine(pixels,x,y); }
    public float LookUp {get;set;}
    public float? FocusHeight {get;set;}
    public float Fade {get;set;}
    private TerrainPass? terrain;
    public TerrainGrid? Ground => terrain?.Ground;
    public ReadOnlySpan<uint> VerifiedPixels => terrain?.Readback;
    public int EdgePixels => terrain?.EdgePixels ?? 0;
    public uint ColorSignature => terrain?.ColorSignature ?? 0;

    public void Upload(TerrainMesh mesh, byte[] rgba)
    {
        lock (renderGate)
        {
        if (context == null || chain == null) throw new InvalidOperationException();
        sceneVersion++;
        if (terrain != null) { terrain.Update(mesh, rgba); return; }
        terrain = new TerrainPass { Motion = motion };
        terrain.Setup(context.NativeDevicePointer, chain.NativeSwapChainPointer, mesh, rgba, side,renderHeight);
        }
    }

    public int Draw(float yaw, float tilt, float distance, float scale, bool verify, int east = 0, int north = 0, double seconds = 0)
    {
        lock (renderGate)
        {
            sceneVersion++;
            return DrawImmediate(yaw,tilt,distance,scale,verify,east,north,seconds,false);
        }
    }

    // The ID verification pass intentionally disables SSAA. For quality checks
    // read the actual resolved colour attachment before presenting instead.
    internal uint CaptureResolved(float yaw, float tilt, float distance, float scale, double seconds = 0)
    {
        lock (renderGate)
        {
            DrawImmediate(yaw,tilt,distance,scale,false,0,0,seconds,true);
            return ColorSignature;
        }
    }

    private int DrawImmediate(float yaw, float tilt, float distance, float scale, bool verify, int east, int north, double seconds, bool readResolved)
    {
        RenderFrame frame;
        lock (frameGate)
        {
            frame = CaptureFrame(yaw,tilt,distance,scale,verify,east,north,seconds);
            directMotion = frame.Motion;
        }
        try { return DrawCore(frame,readResolved); }
        finally { lock (frameGate) directMotion = null; }
    }

    private int DrawCore(in RenderFrame frame, bool readResolved = false)
    {
        if (terrain == null || chain == null) throw new InvalidOperationException();
        terrain.Motion = frame.Motion;
        terrain.SetLargeOrbitTarget(frame.LargeOrbitTargetKey,frame.LargeOrbitBaseDistance);
        terrain.TrackingEffects=frame.TrackingEffects;
        terrain.Rasterize = Rasterize;
        terrain.SetPlaces(frame.Places);
        terrain.Aspect=frame.Aspect;terrain.LookUp=frame.LookUp;terrain.FocusHeight=frame.FocusHeight;terrain.Fade=frame.Fade;
        terrain.CameraOffset=frame.CameraOffset;
        terrain.CameraRoll=frame.CameraRoll;
        terrain.Configure(frame.Style, frame.SolarTime, frame.Seconds, frame.SolarEffects);
        terrain.BindClouds(cloudLayer);
        long started = frame.Style.AdaptivePreload ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;
        chain.InitFrame();
        var result = terrain.Draw(frame.Yaw, frame.Tilt, frame.Distance, frame.Scale, frame.Verify, frame.East, frame.North, frame.Seconds, frame.SolarTime);
        terrain.DrawScreenOverlays(frame.Overlays);
        if (readResolved) terrain.ReadPixels(checkEdges:false);
        chain.Present();
        if (started != 0) PreloadBudget.ObservePresentation(started, System.Diagnostics.Stopwatch.GetTimestamp());
        return result;
    }
}

internal sealed partial class TerrainPass : IDisposable
{
    private const string OrbitProjection = """
        float4 ProjectOrbit(float3 world) {
            float2 relative = world.xy - orbit.xy;
            float sn, cs;
            sincos(orbit.z, sn, cs);
            world.xy = orbit.xy + float2(cs*relative.x-sn*relative.y, sn*relative.x+cs*relative.y);
            return mul(float4(world,1),vp);
        }
        """;
    private static readonly string Shader = SurfaceCamera + AtmosphereShader + SkyFunctions + MapFiltering + """
        Texture2D<float4> points : register(t0);
        Texture2D<float4> lamps : register(t3);
        Texture2D<float> regionalLight : register(t24);
        Texture2D<float4> photo : register(t1);
        Texture2D<float4> finePhoto : register(t8);
        Texture2D<float> groundShadow : register(t16);
        Texture2D<float4> gridCoords : register(t9);
        Texture2D<float4> middle : register(t10);
        Texture2D<float4> farMap : register(t11);
        Texture2D<float4> precipitation : register(t35);
        """ + "\n" + CoastShader + "\n" + SeaShader + "\n" + Himawari.Link.HimawariGpu.SurfaceShader + "\n" + CoverageShader + PavementShader + "\n" + WetPavementShader + "\n" + """
        struct Vertex {float4 pos:SV_Position; float horizon:SV_CullDistance0; float2 uv:TEXCOORD0; float3 local:POSITION;
                       float2 lonlat:TEXCOORD1; float4 outer:TEXCOORD2; float2 regionalUv:TEXCOORD3; float metres:TEXCOORD4;};
        Vertex VS(uint id:SV_VertexID, uint row:SV_InstanceID) {
            uint w = (uint)settings.x;
            // Top/bottom pairs form the same diagonal as the original grid.
            // The final step at coarser levels may be shorter than the stride.
            uint2 cell = uint2(id >> 1, row + (id & 1));
            uint2 xy = min(cell * (uint)detail.w, w - 1);
            float4 p = points.Load(int3(xy,0));
            Vertex v;
            v.local = float3(p.xy, p.z + p.w * settings.y);
            v.metres = p.w;
            v.pos = ProjectOrbit(v.local);
            v.horizon = HorizonMargin(v.local);
            v.uv = (xy + .5) / settings.x;
            float4 x=gridCoords.Load(int3(xy.x,0,0));
            float4 y=gridCoords.Load(int3(xy.y,0,0));
            v.lonlat=float2(x.x,y.y);
            float4 fx=gridCoords.Load(int3(xy.x,1,0)),fy=gridCoords.Load(int3(xy.y,1,0));
            v.outer=float4(x.z,y.w,fx.x,fy.y);
            v.regionalUv=float2(fx.z,fy.w);
            return v;
        }
        float4 ReadPhoto(Texture2D<float4> tex,float2 uv,float2 dx,float2 dy) {
            [branch] if(mapQuality.x>0) return tex.SampleGrad(photoClamp,uv,dx,dy);
            return tex.SampleLevel(linearClamp,uv,0);
        }
        float4 PS(Vertex v):SV_Target {
            float3 n = normalize(cross(ddy(v.local),ddx(v.local)));
            if(n.z < 0) n = -n;
            float light = .68 + .4 * saturate(dot(n, normalize(sunLight.xyz)));
            float edge = max(abs(v.uv.x-.5),abs(v.uv.y-.5));
            float edgeBlend = smoothstep(.464,.495,edge);
            // Compute footprints before branching across texture boundaries.
            float2 dx=ddx(v.uv),dy=ddy(v.uv);
            float4 outerDx=ddx(v.outer),outerDy=ddy(v.outer);
            float3 rgb = ReadPhoto(photo,v.uv,dx,dy).rgb;
            if(layers.x>0 && edge>.35){
                float2 m=abs(v.outer.xy-.5);
                float3 outer=lerp(ReadPhoto(middle,v.outer.xy,outerDx.xy,outerDy.xy).rgb,
                    ReadPhoto(farMap,v.outer.zw,outerDx.zw,outerDy.zw).rgb,smoothstep(.44,.5,max(m.x,m.y)));
                rgb=lerp(rgb,outer,smoothstep(.35,.375,edge));
            }
            float2 uv=(v.uv-.5)*2+detail.xy;
            float r=max(abs(uv.x-.5),abs(uv.y-.5));
            if(detail.z>0 && r<.5){
                float4 fine=ReadPhoto(finePhoto,uv,dx*2,dy*2);
                rgb=lerp(rgb,fine.rgb/max(.001,fine.a),fine.a*(1-smoothstep(.46,.5,r)));
            }
            float paved=0;
            #ifdef AIRFIELD
            float3 original=rgb;
            float4 pavement;
            rgb = ApplyPavement(rgb,v.local.xy,pavement);
            paved=any(original!=rgb) ? 1 : 0;
            #endif
            rgb = saturate(rgb*balance.rgb);
            rgb = lerp(dot(rgb,float3(.299,.587,.114)).xxx,rgb,tone.z);
            rgb = saturate((rgb-.5)*tone.y+.5);
            float3 surface = lerp(float3(.23,.26,.27),pow(saturate(rgb),tone.w)*tone.x,balance.w);
            float rim, ocean, weatherTransmission;
            float3 illumination = AtmosphereSurfaceLight(n, light.xxx);
            surface = JapanSea(surface,v.lonlat,v.metres,paved,rim,ocean)*illumination;
            // Use the unscaled DEM. The open sea and missing elevations are
            // stored as zero and must not turn into an uninterrupted snow field.
            float wetness;
            surface = WeatherSurface(surface,v.lonlat,v.metres,light,weatherBounds,weatherStyle,
                                     paved,sky.w,weatherTransmission,wetness);
            rim *= weatherTransmission;
            if(shadow.w>0){
                float2 st=v.local.xy*shadow.z+.5;
                float fade=1-smoothstep(.46,.5,max(abs(st.x-.5),abs(st.y-.5)));
                float shade=1-.38*shadow.w*fade*groundShadow.SampleLevel(linearClamp,st,0);
                surface*=shade;
                rim*=shade;
            }
            if (sky.w > 0) {
                float4 bulb = lamps.SampleLevel(linearClamp,v.uv,0);
                float2 d = lerp(effects.x,effects.y,bulb.w) / settings.x;
                float4 halo = (lamps.SampleLevel(linearClamp,v.uv+float2(d.x,0),0) +
                    lamps.SampleLevel(linearClamp,v.uv-float2(d.x,0),0) +
                    lamps.SampleLevel(linearClamp,v.uv+float2(0,d.y),0) +
                    lamps.SampleLevel(linearClamp,v.uv-float2(0,d.y),0))*.25;
                float3 glow = bulb.rgb*lerp(night.y,night.z,bulb.w) +
                    halo.rgb*lerp(night.y,night.z,halo.w)*.5;
                float range=length(eye.xyz-v.local);
                // Finish the handoff before the central 768 samples end. In the
                // margins one terrain texel can cover kilometres along just one axis.
                if (options.w > 0) {
                    float radiance=regionalLight.Sample(linearClamp,v.regionalUv);
                    float3 city=radiance * (float3(217,173,104)/255.) * night.y;
                    float outer=smoothstep(.25,.375,edge);
                    float gain=lerp(.018,.29,smoothstep(70000,215000,range));
                    // At wide zooms the local layer has no regional samples.
                    // Keep its independent road lights in the undistorted centre.
                    if (options.w < 10)
                        glow=glow*(1-outer)+city*lerp(.018,gain,max(outer,smoothstep(240000,500000,range)));
                    else
                        glow=lerp(glow,city*gain,max(outer,smoothstep(35000,60000,range)));
                }
                float distant=smoothstep(18000,55000,range);
                float fade=1-night.w*smoothstep(25000,120000,range);
                float metersPerPixel=max(.01,v.pos.w*1.15470054/effects.w);
                float unlit=layers.y>0?groundDarkness(v.lonlat,metersPerPixel):1-saturate(max(glow.r,glow.g));
                float dimming = 1-saturate(night.x*sky.w)*unlit;
                surface *= dimming;
                rim *= dimming;
                // The regional atlas supplements the individual lights as they become subpixel.
                float3 regionalGlow=glow * lerp(.45,.85,distant);
                surface += regionalGlow * sky.w * fade;
            }
            #ifdef AIRFIELD
            [branch] if (wetness>0 && pavement.w>0)
                surface=WetPavement(surface,v.local,wetness,pavement);
            #endif
            float3 delta = v.local - eye.xyz;
            [branch] if (atmosphereFactors.z>0 && ocean>0) surface=SolarSea(surface,delta,ocean);
            surface = lerp(surface, AtmosphereHaze(delta,sky.rgb), HazeAmount(delta));
            // Keep the shoreline lit and weathered, but independent of distance haze.
            surface += float3(.14,.21,.21)*rim*illumination;
            if (edgeBlend>0) {
                float3 background = sky.rgb;
                if (atmosphereForward.w != 0)
                    background = AtmosphereBackground(v.pos.xy, sky.rgb, AtmosphereRay(v.pos.xy));
                surface = lerp(surface,background,edgeBlend);
            }
            return float4(surface, settings.z > 0 && edge >= .495 ? 254.0/255.0 : 1);
        }
        """;

    private readonly Stack<IDisposable> resources = new();
    private T Keep<T>(T item) where T : IDisposable { resources.Push(item); return item; }
    private ID3D11Device device = null!;
    private ID3D11DeviceContext dc = null!;
    private ID3D11Buffer camera = null!;
    private ID3D11Texture2D back = null!;
    private ID3D11RenderTargetView nativeTarget = null!;
    private ID3D11DepthStencilView? nativeDepth;
    private uint size, width, height;
    internal float Aspect=1,LookUp;
    internal float? FocusHeight;
    internal Vector3 CameraOffset;
    internal float CameraRoll;
    private ID3D11Texture2D positions = null!;
    private ID3D11Buffer terrainIndices = null!;
    private PhotoTexture imagery = null!;
    private float centerHeight, spacing;

    private PhotoTexture? finePhoto;
    internal void Refine(byte[] data,int x,int y)
    {
        if(data.Length!=2048*2048*4)throw new ArgumentException(nameof(data));
        UpdateLayer(ref finePhoto,data,2048);
        InvalidateBackground();
        constants[10]=new(x/2048f,y/2048f,1,0);
    }

    private void SetMetrics(TerrainMesh mesh)
    {
        rainPose = null;
        constants[10]=default;
        // The detail loader starts at level 8. Keep its reusable allocation
        // during local navigation, release it on return to the national map.
        if (finePhoto != null && mesh.View.Level < 8)
        {
            dc.PSSetShaderResource(8,null!);
            finePhoto.Dispose();
            finePhoto = null;
        }
        SetPavement(mesh);
        surface = mesh.CompactGrid ?? new TerrainGrid(mesh.View, mesh.Points, mesh.Width);
        placesPrepared = false;
        dirtyAircraft = true;
        int i = (int)(width / 2 * (width + 1));
        centerHeight = mesh.Points[i].W;
        spacing = mesh.Points[i+1].X - mesh.Points[i].X;
    }

    public void Update(TerrainMesh mesh, byte[] pixels)
    {
        if (mesh.Width != width || pixels.Length != width * width * 4) throw new ArgumentException();
        dc.UpdateSubresource(mesh.Points, positions, 0, width * 16);
        imagery.Update(dc,pixels);
        SetMetrics(mesh);
        UpdatePhotos(mesh);
        UpdateEmission(mesh);
        SetBuildings(mesh.Scenery);
    }
    private readonly Vector4[] constants = new Vector4[22];

    public void Setup(nint nativeDevice, nint swap, TerrainMesh mesh, byte[] pixels, uint side,uint rows)
    {
        size = side; height=rows;
        width = (uint)mesh.Width;
        Marshal.AddRef(nativeDevice);
        device = Keep(new ID3D11Device(nativeDevice));
        Marshal.AddRef(swap);
        using var chain = new IDXGISwapChain(swap);
        dc = Keep(device.ImmediateContext);
        back = Keep(chain.GetBuffer<ID3D11Texture2D>(0));
        nativeTarget = Keep(device.CreateRenderTargetView(back));
        constants[13]=Vector4.One;
        SetMetrics(mesh);
        UpdatePhotos(mesh);
        UpdateEmission(mesh);
        SetBuildings(mesh.Scenery);
        positions = Keep(device.CreateTexture2D<Vector4>(mesh.Points, Format.R32G32B32A32_Float, width, width, 1, 1));
        imagery = Keep(UploadPhoto(pixels,width,width));
        dc.VSSetShaderResource(0, Keep(device.CreateShaderResourceView(positions)));
        dc.PSSetSampler(0, Keep(device.CreateSamplerState(SamplerDescription.LinearClamp)));
        BindSeaAtlas();
        var vs = Compiler.Compile(Shader, "VS", "GsiTerrain", "vs_5_0");
        var ps = Compiler.Compile(Shader, "PS", "GsiTerrain", "ps_5_0");
        terrainVs = Keep(device.CreateVertexShader(vs.Span));
        terrainPs = Keep(device.CreatePixelShader(ps.Span));
        camera = Keep(device.CreateBuffer(constants, BindFlags.ConstantBuffer));
        dc.VSSetConstantBuffer(0, camera);
        dc.PSSetConstantBuffer(0, camera);
        dc.RSSetState(Keep(device.CreateRasterizerState(RasterizerDescription.CullNone)));
        dc.IASetPrimitiveTopology(PrimitiveTopology.TriangleList);
        // Share one row of top/bottom vertex pairs across all rows and LODs.
        // Consecutive indices preserve vertex reuse. Keep the exact triangle
        // order to avoid changing interpolation near terrain and cloud edges.
        var indices = new ushort[6 * (width - 1)];
        for (int x = 0; x < width - 1; x++)
        {
            int i = x * 6;
            ushort a = checked((ushort)(x * 2)), b = (ushort)(a + 2);
            ushort c = (ushort)(a + 1), d = (ushort)(b + 1);
            indices[i] = a; indices[i+1] = b; indices[i+2] = c;
            indices[i+3] = c; indices[i+4] = b; indices[i+5] = d;
        }
        terrainIndices = Keep(device.CreateBuffer(indices, BindFlags.IndexBuffer, ResourceUsage.Immutable));
        dc.IASetIndexBuffer(terrainIndices, Format.R16_UInt, 0);
    }

    public uint[]? Readback { get; private set; }
    public int EdgePixels { get; private set; }
    public uint ColorSignature { get; private set; }
    // D32 forward depth at the camera target has a precision of about
    // distance/16777. At 4.6 km that loses the airport's 12 cm pavement.
    // Reverse the projection itself (not 1 - z in the shader) so nearby
    // surfaces remain distinct, with the original near and far clip planes.
    private static Matrix4x4 SceneProjection(float aspect, float near, float far, bool reversed)
    {
        float fov = 2 * MathF.Atan(MathF.Tan(MathF.PI / 6) / Math.Max(1, aspect));
        var projection = Matrix4x4.CreatePerspectiveFieldOfView(fov, aspect, near, far);
        if (reversed)
        {
            projection.M33 = near / (far - near);
            projection.M43 = far * projection.M33;
        }
        return projection;
    }

    public int Draw(float yaw, float tilt, float distance, float scale, bool verify, int east, int north, double seconds, DateTimeOffset time)
    {
        ConfigureSceneQuality(verify);
        dc.RSSetViewport(0, 0, SceneWidth, SceneHeight);
        uint stride = distance > spacing * 760 ? 4u : distance > spacing * 550 ? 2u : 1u;
        constants[10].W = stride;
        var focus = new Vector3(east * spacing, north * spacing, FocusHeight ?? centerHeight * scale) + CameraOffset;
        if (largeOrbitTargetKey != null) focus = LargeOrbitFocus(focus,scale,seconds);
        var eye = focus + distance * new Vector3(MathF.Sin(yaw)*MathF.Cos(tilt),
            -MathF.Cos(yaw)*MathF.Cos(tilt), MathF.Sin(tilt));
        var direction = new Vector3(-MathF.Sin(yaw)*MathF.Cos(tilt-LookUp),MathF.Cos(yaw)*MathF.Cos(tilt-LookUp),-MathF.Sin(tilt-LookUp));
        var projection = SceneProjection(Aspect, distance * .001f, Math.Max(distance * 24, spacing * 17500), MapQualityEnabled);
        // Apply the same optical roll to the CPU label and GPU geometry projections.
        if (CameraRoll != 0) projection = Matrix4x4.CreateRotationZ(CameraRoll) * projection;
        var matrix = Matrix4x4.CreateLookAt(eye,eye+direction*distance,Vector3.UnitZ)
            * projection;
        // Keep the CPU projection for label layout. Geometry evaluates the fractional orbit on the GPU.
        float baseYaw = MathF.Floor(yaw * 180 / MathF.PI) * MathF.PI / 180;
        float delta = yaw - baseYaw;
        var baseEye = focus + distance * new Vector3(MathF.Sin(baseYaw)*MathF.Cos(tilt),
            -MathF.Cos(baseYaw)*MathF.Cos(tilt), MathF.Sin(tilt));
        var baseDirection = new Vector3(-MathF.Sin(baseYaw)*MathF.Cos(tilt-LookUp),MathF.Cos(baseYaw)*MathF.Cos(tilt-LookUp),-MathF.Sin(tilt-LookUp));
        var baseMatrix = Matrix4x4.CreateLookAt(baseEye,baseEye+baseDirection*distance,Vector3.UnitZ)
            * projection;
        MemoryMarshal.Write(MemoryMarshal.AsBytes(constants.AsSpan()), in baseMatrix);
        constants[16] = new(focus.X, focus.Y, -delta, Style.AircraftCabinLights ? constants[5].W : 0);
        constants[4] = new(width, scale, verify ? height : -(float)height, (float)Motion.Elapsed(seconds));
        constants[9]=new(eye,(float)((seconds%2)*500));
        horizon = new CameraHorizon(surface.View.Latitude, eye);
        constants[19] = horizon.Plane;
        constants[20] = horizon.Axis;
        constants[21] = largeOrbitTargetKey != null ? TrackingEffects.Bank(seconds) : default;
        PrepareShadow();
        constants[15].X=Fade;
        constants[15].Z=MapQualityEnabled ? -1 : 1; // sign of screen-space depth offsets
        bool drawWeather = PrepareWeather(matrix, eye, scale, tilt, distance);
        constants[18].W = ApronMirrorStrength(eye, tilt-LookUp);
        BindAtmosphere(matrix,eye);
        Vector4 skyHorizon = default;
        float stars = Style.StarrySky && Style.StarCount > 0 ? PrepareStars(eye,out skyHorizon) : 0;
        dc.UpdateSubresource(constants, camera);
        bool cache = CanCacheBackground(matrix,scale,verify);
        // Moving rain must stay behind every lamp. Preserve alpha blending
        // order by keeping everything from the first flashing lamp live.
        int lampCount = constants[5].W > 0 ? GroundCount : 0;
        int staticLamps = cache && !AnimatingWeather && lampCount > 0 ? steadyLamps : 0;
        if (!cache || !RestoreBackground(staticLamps))
        {
            // A restored fixed view needs no terrain or building textures.
            BindPhotoSamplers();
            dc.PSSetShaderResource(1, imagery.ForFrame(this));
            dc.PSSetShaderResource(8, constants[10].Z>0 ? finePhoto!.ForFrame(this) : null!);
            dc.PSSetShaderResource(10, (midMap ?? farMap)?.ForFrame(this)!);
            dc.PSSetShaderResource(11, farMap?.ForFrame(this)!);
            BindPavement();
            if(shadowDirty && constants[12].W>0)RenderShadow();
            if (constants[18].W>0) RenderApronMirror();
            dc.OMSetRenderTargets(target, depth);
            // At 2x, alpha 1 means no emissive scenery, including the sky.
            dc.ClearRenderTargetView(target, new Color4(constants[5].X,constants[5].Y,constants[5].Z,qualityPercent==200 ? 1 : 0));
            dc.ClearDepthStencilView(depth, DepthStencilClearFlags.Depth | DepthStencilClearFlags.Stencil, MapQualityEnabled ? 0 : 1, 0);
            if (UseSkyScattering()) PrepareSkyScattering();
            try
            {
                dc.OMSetDepthStencilState(SceneWriteDepth, 0);
                dc.VSSetShader(terrainVs);
                dc.PSSetShader(pavementMask is null ? terrainPs : pavementPs!);
                if (weatherTexture != null) dc.PSSetShaderResource(35, weatherTexture);
                uint cells = (width - 2) / stride + 1;
                dc.DrawIndexedInstanced(cells * 6, cells, 0, 0, 0);
                if (weatherTexture != null) dc.PSSetShaderResource(35, null!);
                if (constants[18].W>0) dc.PSSetShaderResource(43,null!);
                DrawSky();
                if (stars > 0) DrawStars(matrix,skyHorizon,stars,time);
            }
            finally { EndSkyScattering(); }
            if (verify) ReadPixels(checkEdges: true);
            DrawBuildings();
            dc.OMSetDepthStencilState(null, 0);
            if (cloudTexture != null || distantCloudSurface != null) DrawClouds(eye, matrix, projection);
            if (drawWeather && !AnimatingWeather) DrawPrecipitation(matrix, eye, seconds);
            if (cache)
            {
                DrawGround(0,staticLamps);
                SaveBackground(staticLamps);
            }
        }
        if (AnimatingWeather) DrawPrecipitation(matrix, eye, seconds);
        DrawGround(staticLamps,lampCount);
        DrawAircraft(matrix, scale, seconds);
        DrawFade();
        ResolveScene();
        return verify ? ReadPixels(checkEdges: false) : 0;
    }

    internal int ReadPixels(bool checkEdges)
    {
        var desc = back.Description;
        desc.Usage = ResourceUsage.Staging;
        desc.BindFlags = BindFlags.None;
        desc.CPUAccessFlags = CpuAccessFlags.Read;
        desc.MiscFlags = ResourceOptionFlags.None;
        using var staging = device.CreateTexture2D(desc);
        dc.CopyResource(staging, back);
        var map = dc.Map(staging, 0, MapMode.Read);
        try
        {
            Readback ??= new uint[size*height];
            AircraftPixels = 0;
            AircraftMask = 2166136261;
            long sumX = 0, sumY = 0;
            if (checkEdges) EdgePixels = 0;
            int covered = 0;
            uint hash = 2166136261;
            for (int y = 0; y < height; y++)
            for (int x = 0; x < size; x++)
            {
                uint pixel = unchecked((uint)Marshal.ReadInt32(map.DataPointer, (int)(y * map.RowPitch) + x * 4));
                Readback[y*size+x] = pixel;
                // The outermost band must match the clear colour before the mesh ends.
                if ((pixel >> 24) == 253)
                {
                    AircraftPixels++;
                    sumX += x;
                    sumY += y;
                    AircraftMask = unchecked((AircraftMask ^ (uint)(y * size + x)) * 16777619);
                }
                if (checkEdges && (pixel >> 24) == 254)
                {
                    EdgePixels++;
                    if (!drawSky && (Math.Abs((int)(pixel & 255) - constants[5].X*255) > 1 ||
                        Math.Abs((int)((pixel >> 8) & 255) - constants[5].Y*255) > 1 ||
                        Math.Abs((int)((pixel >> 16) & 255) - constants[5].Z*255) > 1))
                        throw new InvalidDataException("Visible terrain boundary");
                }
                if ((pixel >> 24) == 0) continue;
                covered++;
                hash = unchecked((hash ^ pixel) * 16777619);
            }
            AircraftCentre = AircraftPixels == 0 ? default : new Vector2(sumX, sumY) / AircraftPixels;
            ColorSignature = hash;
            return covered;
        }
        finally { dc.Unmap(staging, 0); }
    }

    public void Dispose()
    {
        cloudSurface?.Dispose();
        distantCloudSurface?.Dispose();
        cityTexture?.Dispose();
        weatherSurface?.Dispose();
        ReleasePavement();
        ReleaseBackground();
        ReleaseSceneQuality();
        nativeDepth?.Dispose();
        nativeDepthRead?.Dispose();
        nativeDepthTexture?.Dispose();
        liveryView?.Dispose();
        foreach(var overlay in screenTextures) overlay.Dispose();
        screenTextures.Clear();
        dc?.ClearState();
        midMap?.Dispose();
        farMap?.Dispose();
        finePhoto?.Dispose();
        regionalView?.Dispose();
        lampGroundView?.Dispose();
        lampView?.Dispose();
        foreach(var item in buildings.Values)item.Dispose();

        while (resources.TryPop(out var item)) item.Dispose();
    }
}
