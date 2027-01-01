using System.Numerics;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.D3DCompiler;
using Vortice.DXGI;

namespace CommonGeoRenderer.Native;

internal sealed partial class TerrainPass
{
    // Each quad carries both motion endpoints. Camera time is shared with the aircraft shader.
    private const string OverlayShader = """
        cbuffer Camera : register(b0) { row_major float4x4 vp; float4 settings; float4 sky; float4 tone; float4 night; float4 effects; float4 eye,detail,layers,shadow,balance,sunLight,options,orbit; float4 reservedCamera[4]; float4 bank; }
        """ + BankShader + OrbitProjection + OpacityShader + """
        cbuffer Quads : register(b3) { float4 items[2560]; }
        Texture2D<float> atlas : register(t4);
        Texture2D<float4> cities : register(t41);
        SamplerState linearClamp : register(s0);
        struct Out { float4 pos:SV_Position; float2 uv:TEXCOORD0; float4 color:COLOR; nointerpolation float kind:TEXCOORD1; };
        Out VS(uint id:SV_VertexID, uint index:SV_InstanceID) {
            uint baseId = index*5;
            float4 a=items[baseId], b=items[baseId+1], c=items[baseId+2], d=items[baseId+3], e=items[baseId+4];
            float t = saturate(settings.w * b.w);
            c.a = MotionOpacity(c.a,t);
            float2 corner = float2(id & 1, id >> 1);
            float3 point3 = lerp(a.xyz,b.xyz,t);
            float4 p = ProjectOrbit(point3);
            float2 pixel = float2(2,-2)/float2(effects.w,abs(settings.z));
            Out o;
            o.kind = a.w;
            o.uv = corner;
            if (a.w<0) {
                float airport = -a.w-1;
                float spread=lerp(effects.x,effects.y,airport);
                p.xy += (corner-.5)*pixel*p.w*spread*d.w;
                p.z -= options.z*p.w*.00003;
                c.a *= sky.w*lerp(night.y,night.z,airport)*saturate(1-night.w*p.w/150000);
            } else if (a.w==0 || a.w==3) {
                float4 q = a.w==0 ? ProjectOrbit(e.xyz) : p;
                if(a.w==3) q.xy += d.xy*pixel*q.w;
                float2 delta = (q.xy/q.w-p.xy/p.w)/pixel;
                float2 normal = float2(-delta.y,delta.x)/max(.001,length(delta));
                p = lerp(p,q,corner.x);
                p.xy += normal*(corner.y-.5)*d.z*pixel*p.w;
                p.z -= options.z*p.w*.000005;
            } else if (a.w==1 || a.w==1.5) {
                p.xy += (d.xy+corner*d.zw)*pixel*p.w;
                o.uv = e.xy+corner*e.zw;
            } else {
                float2 dir;
                sincos(e.x+e.y*t,dir.x,dir.y);
                float3 offset = d.xyz*lerp(abs(e.z),e.w,t);
                if (e.z<0) offset.xz=BankOffset(offset.xz);
                float3 source = point3+float3(float2(dir.y,-dir.x)*offset.x + dir*offset.y,offset.z);
                p = ProjectOrbit(source);
                float diameter = abs(d.w);
                if (a.w==3.5) {
                    float front = saturate(dot(normalize(eye.xyz-source).xy,dir));
                    float beam = pow(front,12);
                    c.a *= saturate(3*front)*(.36+.64*beam);
                    diameter *= (.48+.52*beam)*lerp(.60,1,sky.w)*clamp(750/max(1,p.w),.28,1.7);
                }
                p.xy += (corner-.5)*diameter*pixel*p.w;
                p.z -= options.z*p.w*.00004;
                // An unlit strobe contributes no colour or depth. Cull its
                // entire quad before rasterization, including vehicle beacons.
                if (a.w >= 4 && ((uint)effects.z & (uint)(a.w-4))==0) p=float4(0,0,-1,1);
            }
            o.pos=p;
            o.color=c;
            return o;
        }
        float4 PS(Out i):SV_Target {
            float4 c = i.color;
            if (i.kind==1.5) return cities.Sample(linearClamp,i.uv);
            if (i.kind==1) {
                float ink = atlas.SampleLevel(linearClamp,i.uv,0);
                float2 d = 1.2/1024.0;
                float outline = max(max(atlas.SampleLevel(linearClamp,i.uv+float2(d.x,0),0),
                    atlas.SampleLevel(linearClamp,i.uv-float2(d.x,0),0)),
                    max(atlas.SampleLevel(linearClamp,i.uv+float2(0,d.y),0),atlas.SampleLevel(linearClamp,i.uv-float2(0,d.y),0)));
                c.rgb = lerp(float3(.015,.025,.045),c.rgb,ink);
                c.a *= saturate(ink+outline*1.7);
            } else if(i.kind<0) {
                float r=length(i.uv-.5)*2;
                c.a=saturate(c.a*(exp(-22*r*r)+.20*exp(-4*r*r)))*(1-smoothstep(.85,1,r));
            } else if(i.kind==3.5) {
                float2 v = 2*i.uv-1;
                float r2 = dot(v,v);
                c.a *= saturate(1.4*exp2(-68*r2)+.48*exp2(-15*r2)+.14*exp2(-5*r2))*saturate(1-r2);
                c.rgb = lerp(c.rgb,1,saturate(1-r2*42));
            } else if(i.kind==2 || i.kind>=4) {
                float r = 2*length(i.uv-.5);
                float core=exp2(-r*r*28);
                float halo=exp2(-r*r*5)*(1-smoothstep(.75,1,r));
                c.a*=saturate(core*1.4+halo*(i.kind==2?.38:.62));
                c.rgb=lerp(c.rgb,1,core*(i.kind==2?.3:.55));
            }
            return float4(c.rgb*c.a,c.a);
        }
        """;

    private sealed class OverlayList
    {
        public readonly List<ID3D11Buffer> Pages = [];
        public readonly List<Vector4> Data = [];
        public void Add(Vector4 a, Vector4 b, Vector4 color, Vector4 info, Vector4 extra)
        {
            Data.Add(a); Data.Add(b); Data.Add(color); Data.Add(info); Data.Add(extra);
        }
    }

    private readonly OverlayList tracks = new(), lamps = new(), text = new();
    private ID3D11VertexShader? overlayVs;
    private ID3D11PixelShader overlayPs = null!;
    private ID3D11BlendState alpha = null!;
    private ID3D11DepthStencilState noDepth = null!;
    private DepthPair readDepth;
    private ID3D11Texture2D? fontTexture;
    private readonly Dictionary<char,(int Index,float Advance)> glyphs = new();
    // Slots are assigned in order, so only the current 32-pixel row
    // needs a CPU copy. The full atlas stays on the GPU.
    private byte[]? glyphRow;
    private int firstNewGlyph = -1;
    private readonly List<List<Vector4>> occupiedBands = [];
    private readonly Dictionary<string,int> previousSlots = new();
    // Keep place and aircraft identities separate without allocating prefixed keys.
    private readonly Dictionary<string,int> previousPlaceSlots = new();
    public int LabelCount { get; private set; }
    public int LightCount => lamps.Data.Count/5;
    public int TrailCount => tracks.Data.Count/5;

    private void ResetOverlays()
    {
        LabelCount = 0;
        text.Data.Clear();
        lamps.Data.Clear();
        beams.Data.Clear();
        tracks.Data.Clear();
        foreach (var band in occupiedBands) band.Clear();
        if (previousSlots.Count + previousPlaceSlots.Count > 4096)
        {
            previousSlots.Clear();
            previousPlaceSlots.Clear();
        }
        if (glyphs.Count > 900)
        {
            glyphs.Clear();
            firstNewGlyph = -1;
        }
    }

    private void EnsureOverlayPipeline()
    {
        if (overlayVs == null)
        {
            overlayVs = Keep(device.CreateVertexShader(Compiler.Compile(OverlayShader,"VS","FlightOverlay","vs_5_0").Span));
            overlayPs = Keep(device.CreatePixelShader(Compiler.Compile(OverlayShader,"PS","FlightOverlay","ps_5_0").Span));
            var blend = BlendDescription.AlphaBlend;
            blend.RenderTarget[0].RenderTargetWriteMask = ColorWriteEnable.Red | ColorWriteEnable.Green | ColorWriteEnable.Blue;
            alpha = Keep(device.CreateBlendState(blend));
            noDepth = Keep(device.CreateDepthStencilState(DepthStencilDescription.None));
            readDepth = CreateReadDepth(DepthStencilDescription.DepthRead);
        }
    }

    private void FlushGlyphs()
    {
        if (firstNewGlyph<0) return;
        if (fontTexture == null)
        {
            fontTexture = Keep(device.CreateTexture2D(new Texture2DDescription(Format.R8_UNorm,
                1024,1024,1,1,BindFlags.RenderTarget|BindFlags.ShaderResource)));
            using var target = device.CreateRenderTargetView(fontTexture);
            dc.ClearRenderTargetView(target,default);
            dc.PSSetShaderResource(4,Keep(device.CreateShaderResourceView(fontTexture)));
        }
        int x=firstNewGlyph%32*32, y=firstNewGlyph/32*32;
        int right=x+(glyphs.Count-firstNewGlyph)*32;
        var region=new Vortice.Mathematics.Box(x,y,0,right,y+32,1);
        dc.UpdateSubresource<byte>(glyphRow.AsSpan(x),fontTexture,0,1024,0,region);
        firstNewGlyph=-1;
    }

    private void UploadOverlays()
    {
        if (text.Data.Count + lamps.Data.Count + tracks.Data.Count + beams.Data.Count + GroundCount == 0) return;
        EnsureOverlayPipeline();
        FlushGlyphs();
        UploadList(tracks);
        UploadList(lamps);
        UploadList(beams);
        UploadList(text);
    }

    private void UploadList(OverlayList list)
    {
        var data = System.Runtime.InteropServices.CollectionsMarshal.AsSpan(list.Data);
        for (int i=0; i*2560<data.Length; i++)
        {
            if (i==list.Pages.Count) list.Pages.Add(CreatePageBuffer(2560));
            var buffer = list.Pages[i];
            var src = data.Slice(i*2560,Math.Min(2560,data.Length-i*2560));
            var mapped = dc.Map(buffer,MapMode.WriteDiscard,Vortice.Direct3D11.MapFlags.None);
            try { src.CopyTo(mapped.AsSpan<Vector4>(src.Length)); }
            finally { dc.Unmap(buffer,0); }
        }
    }

    private void Paint(OverlayList list, bool depth)
    {
        int count = list.Data.Count/5;
        if (count==0) return;
        dc.OMSetBlendState(alpha);
        dc.OMSetDepthStencilState(depth ? SelectDepth(readDepth) : noDepth,0);
        dc.VSSetShader(overlayVs!);
        dc.PSSetShader(overlayPs);
        if(list==text && cityTexture!=null)dc.PSSetShaderResource(41,cityTexture);
        dc.IASetPrimitiveTopology(PrimitiveTopology.TriangleStrip);
        for (int i=0; i*512<count; i++)
        {
            dc.VSSetConstantBuffer(3,list.Pages[i]);
            dc.DrawInstanced(4,(uint)Math.Min(512,count-i*512),0,0);
        }
        dc.IASetPrimitiveTopology(PrimitiveTopology.TriangleList);
        dc.OMSetBlendState(null!);
        dc.OMSetDepthStencilState(null!,0);
    }

    private void AddLights(AircraftDecoration info, Vector4 start, Vector4 end, Vector4 angles, AircraftGeometry model, float opacity, float beacon)
    {
        var length = model.Length;
        var layout = info.LightLayout;
        Vector4 extra = new(angles.X,angles.Y,start.W*length,end.W*length);
        var target = end with { W=angles.Z };
        if (model.RoofBeaconRatio is { } roof)
        {
            lamps.Add(start with { W=4+(16 << (int)(info.Phase/4)) },target,new(1,.48f,.03f,beacon),
                new(roof.X,roof.Z,roof.Y,13),extra);
            return;
        }
        bool detailedLights = Style.AircraftHeadlights && model.WingLampRatio.HasValue;
        // Geometry can change independently of the headlight option.
        var wing = model.WingLampRatio ?? new Vector3(layout.Y,layout.W*.12f,layout.X);
        if (detailedLights) wing += new Vector3(.002f,.003f,0);
        for (int side=-1;side<=1;side+=2)
        {
            var nav = side == -1 ? new Vector4(1,.02f,.02f,opacity) : new Vector4(.02f,1,.10f,opacity);
            lamps.Add(start with { W=2 },target,nav,new(side*wing.X,wing.Z,wing.Y,detailedLights?13:9),extra);
            lamps.Add(start with { W=4+(1 << (int)(info.Phase%4)) },target,new(1,1,1,opacity),
                new(side*wing.X,wing.Z-.006f,wing.Y,20),extra);
        }
        float beaconHeight = detailedLights ? 2.25f : 1.08f;
        lamps.Add(start with { W=4+(16 << (int)(info.Phase/4)) },target,new(1,.06f,.02f,beacon),
            new(0,layout.Z,layout.W*beaconHeight,15),extra);
    }
}
