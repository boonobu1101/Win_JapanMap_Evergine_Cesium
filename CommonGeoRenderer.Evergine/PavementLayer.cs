using System.Numerics;
using Vortice.D3DCompiler;
using Vortice.Direct3D11;
using Vortice.DXGI;

namespace CommonGeoRenderer.Native;

// Airfield-local metres. Each 16 m cell has 10 x 10 coverage/material texels
// and an indexed list of line segments, evaluated at screen resolution.
public sealed record PavementLayer(double Longitude, double Latitude, int Left, int Top,
    int Columns, int Rows, byte[] Mask, Vector4[] Lines)
{
    // Only immutable, bundled assets opt into reuse. A metadata-only hit can
    // still rebuild its textures if the renderer changes during staging.
    internal Func<CancellationToken,PavementLayer>? Source { get; private init; }

    public static PavementLayer Prepare(Func<CancellationToken,PavementLayer> source,
        PavementLayer? cached, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (cached != null && ReferenceEquals(source, cached.Source)) return cached;
        return source(token) with { Source = source };
    }

    // Work in the same tangent plane as the models. Subtract in double precision:
    // using absolute longitude in a float shader would quantize a 30 cm line by ~1.4 m.
    public Vector4 LocalTransform(TerrainView view)
    {
        var origin = TileRenderer.Ecef(view.Camera, 0);
        var anchor = TileRenderer.Ecef(new(Longitude, Latitude, view.Level), 0);
        var (sl, cl) = Math.SinCos(view.Longitude * Math.PI / 180);
        var (sp, cp) = Math.SinCos(view.Latitude * Math.PI / 180);
        double x = anchor.X-origin.X, y = anchor.Y-origin.Y, z = anchor.Z-origin.Z;
        double angle = (Longitude-view.Longitude)*Math.PI/180*sp;
        return new((float)(cl*y-sl*x), (float)(cp*z-sp*(cl*x+sl*y)),
            (float)Math.Cos(angle), (float)Math.Sin(angle));
    }
}

public sealed partial class TileRenderer
{
    // The loading thread sees only immutable metadata, never COM objects.
    public PavementLayer? CachedPavement { get { lock (renderGate) return terrain?.CachedPavement; } }
}

internal sealed partial class TerrainPass
{
    internal PavementLayer? CachedPavement { get; private set; }
    private ID3D11PixelShader? pavementPs;
    private ID3D11ShaderResourceView? pavementMask, pavementLines;
    private ID3D11Buffer? pavementFrame;

    private void SetPavement(TerrainMesh mesh)
    {
        if (mesh.Pavement is not { } layer)
        {
            ReleasePavement();
            return;
        }
        Vector4[] frame = [layer.LocalTransform(mesh.View), new(layer.Left,layer.Top,layer.Columns,layer.Rows)];
        // Panning within the airfield changes only its tangent-plane transform.
        // Leaving it, disabling the layer or disposing the renderer frees both textures.
        if (layer.Source != null && ReferenceEquals(layer.Source, CachedPavement?.Source))
        {
            dc.UpdateSubresource(frame, pavementFrame!);
            return;
        }
        ReleasePavement();
        if (layer.Mask.Length == 0 && layer.Source != null)
            layer = PavementLayer.Prepare(layer.Source, null, CancellationToken.None);
        if (layer.Mask.Length != checked(layer.Columns*layer.Rows*200) ||
            layer.Lines.Length < layer.Columns*layer.Rows || layer.Lines.Length % 1024 != 0)
            throw new InvalidDataException("Pavement dimensions");
        pavementPs ??= Keep(device.CreatePixelShader(Compiler.Compile("#define AIRFIELD 1\n"+Shader,
            "PS","Pavement","ps_5_0").Span));
        try
        {
            pavementFrame = device.CreateBuffer(frame,BindFlags.ConstantBuffer);
            using var mask = device.CreateTexture2D<byte>(layer.Mask,Format.R8G8_UNorm,
                (uint)layer.Columns*10,(uint)layer.Rows*10,1,1);
            pavementMask = device.CreateShaderResourceView(mask);
            using var strokes = device.CreateTexture2D<Vector4>(layer.Lines,Format.R32G32B32A32_Float,
                1024,(uint)layer.Lines.Length/1024,1,1);
            pavementLines = device.CreateShaderResourceView(strokes);
            if (layer.Source != null) CachedPavement = layer with { Mask = [], Lines = [] };
        }
        catch
        {
            ReleasePavement();
            throw;
        }
    }

    private void BindPavement()
    {
        if (pavementMask is null) return;
        dc.PSSetShaderResource(22,pavementMask);
        dc.PSSetShaderResource(23,pavementLines!);
        dc.PSSetConstantBuffer(8,pavementFrame!);
    }

    private void ReleasePavement()
    {
        if (pavementMask is not null)
        {
            dc.PSSetShaderResource(22,null!);
            dc.PSSetShaderResource(23,null!);
            dc.PSSetConstantBuffer(8,null!);
        }
        apronRain=null;
        ReleaseApronMirror();
        pavementFrame?.Dispose();
        pavementMask?.Dispose();
        pavementLines?.Dispose();
        CachedPavement = null;
        pavementFrame = null;
        pavementMask = pavementLines = null;
    }

    // Only the opt-in shader variant reads the two textures. Blend into the
    // imagery before the common tone, sun, shadow, night and haze passes.
    private const string PavementShader = """

        #ifdef AIRFIELD
        Texture2D<float2> paving:register(t22);
        Texture2D<float4> paint:register(t23);
        cbuffer Pavement:register(b8){float4 siteFrame;float4 siteGrid;}
        float Gravel(float2 p) {
            float3 q=frac(p.xyx*float3(.1031,.11369,.13787));
            q+=dot(q,q.yzx+19.19);
            return frac((q.x+q.y)*q.z)-.5;
        }
        float4 PaintData(uint i){ return paint.Load(int3(i%1024,i/1024,0)); }
        // Integrate both edges. A single smoothed distance field leaves a
        // half-intensity spike when a stripe becomes much thinner than a pixel.
        float StripeCoverage(float dist,float halfWidth,float w) {
            return smoothstep(-w,w,halfWidth-dist)-smoothstep(-w,w,-halfWidth-dist);
        }
        float3 ApplyPavement(float3 photoColor,float2 local,out float4 pavement) {
            pavement=0;
            float2 o=local-siteFrame.xy;
            float2 p=float2(dot(o,siteFrame.zw),dot(o,float2(-siteFrame.w,siteFrame.z)));
            float2 grid=(p-siteGrid.xy)*float2(1,-1)/16;
            bool filterDetail=mapQuality.x>0;
            float2 dx=ddx(p),dy=ddy(p);
            float footprint=max(.015,max(length(dx),length(dy)));
            [branch] if(any(grid<0)||any(grid>=siteGrid.zw))return photoColor;
            float2 m=paving.SampleLevel(linearClamp,grid/siteGrid.zw,0);
            // The material mask packs coverage and weighted material, so
            // average both channels together before the division below.
            [branch] if(filterDetail && footprint>1.6) {
                float2 uvMask=grid/siteGrid.zw;
                float2 stepUV=float2(1,-1)*min(.25,8/footprint)/(16*siteGrid.zw);
                float2 a=(dx+dy)*stepUV,b=(dx-dy)*stepUV;
                float2 filtered=(paving.SampleLevel(linearClamp,uvMask+a,0)
                                +paving.SampleLevel(linearClamp,uvMask-a,0)
                                +paving.SampleLevel(linearClamp,uvMask+b,0)
                                +paving.SampleLevel(linearClamp,uvMask-b,0))*.25;
                m=lerp(m,filtered,smoothstep(1.6,3.2,footprint));
            }
            [branch] if(m.x<.002)return photoColor;
            float mat=m.y/m.x;
            float concrete=smoothstep(.62,.88,mat);
            float2 uv=float2(dot(p,float2(.8647,.5025)),dot(p,float2(-.5025,.8647)));
            float2 cell=uv/7.5;
            float2 seam=abs(frac(cell+.5)-.5)*7.5;
            float dist=min(seam.x,seam.y);
            float aa=clamp(footprint,.035,3.8);
            float joint=(1-smoothstep(.025,.025+aa,dist))*min(1,.14/aa);
            float panel=Gravel(floor(cell))*.056+Gravel(floor(cell/4))*.047;
            float strip=Gravel(floor(uv/float2(4.5,56)))*.023;
            // Remove noise bands as their cells become subpixel, leaving
            // larger concrete slabs visible until their own cutoff.
            float fine=filterDetail?1-smoothstep(.025,.085,footprint):saturate(.15/footprint);
            float coarse=filterDetail?1-smoothstep(.2,.65,footprint):saturate(.7/footprint);
            float grain=Gravel(floor(p*15))*.063*fine+Gravel(floor(p*1.9))*.027*coarse;
            if(filterDetail) {
                joint*=1-smoothstep(2,4,footprint);
                strip*=1-smoothstep(1.5,4.5,footprint);
            }
            float3 asphalt=lerp(float3(.24,.25,.26),float3(.47,.46,.44),saturate((mat-.14)*2.1));
            float3 color=lerp(asphalt,float3(.665,.654,.627),concrete);
            float close=1-smoothstep(2,8,footprint);
            color+=lerp(strip,panel-joint*.23,concrete)*close+grain;
            if(mat<.125) {
                float mowing=sin(uv.x*.59)*.017+Gravel(floor(uv/float2(5,23)))*.04;
                if(filterDetail)mowing*=1-smoothstep(2,5,footprint);
                // Wings can extend into the infield on the source imagery.
                float3 turf=float3(.345,.375,.246)+mowing*close+grain*1.5;
                color=lerp(turf,color,smoothstep(.02,.125,mat));
            }
            // Filtering in metres keeps markings stable at shallow viewing angles.
            // Styles: outlined guidance, dashed service road, square ends,
            // rubber deposits, short dashed holding marks, worn pavement.
            [branch] if(footprint<8) {
                uint index=(uint)grid.y*(uint)siteGrid.z+(uint)grid.x;
                uint2 span=(uint2)PaintData(index).xy;
                // Stroke lists include up to 1.95 metres of filter support.
                float maxWidth=min(1.95,aa*(filterDetail?1.02:.65));
                [loop] for(uint i=0;i<span.y;i++) {
                    float4 path=PaintData(span.x+2*i);
                    float4 info=PaintData(span.x+2*i+1);
                    float2 delta=p-path.xy;
                    float along=dot(delta,path.zw);
                    float lateral=abs(dot(delta,float2(-path.w,path.z)));
                    float tip=max(-along,along-info.x);
                    if(tip>maxWidth+info.y || lateral>info.y+maxWidth+.16)continue;
                    uint style=(uint)info.w;
                    float w=maxWidth;
                    float dashCoverage=1;
                    if(filterDetail) {
                        // Project the pixel footprint onto the line normal.
                        // At shallow angles, long stripes can still be sharp
                        // even though their dash spacing is no longer resolved.
                        float2 normal=float2(-path.w,path.z);
                        float across=length(float2(dot(dx,normal),dot(dy,normal)));
                        // The cubic smoothstep kernel has its first spectral
                        // zero at one cycle/pixel with this half-width.
                        w=clamp(.715*across,.035,1.95);
                    }
                    float sd=length(float2(lateral,max(0,tip)))-info.y;
                    if(style==3)sd=max(lateral-info.y,tip);
                    if(style==2 || style==5) {
                        float period=style==2 ? 6 : 1.8;
                        float dash=(abs(frac(along/period)-.5)-.25)*period;
                        if(filterDetail) {
                            float spanAlong=length(float2(dot(dx,path.zw),dot(dy,path.zw)));
                            float blur=clamp(.715*spanAlong,.035,.25*period);
                            dashCoverage=lerp(1-smoothstep(-blur,blur,dash),.5,
                                              smoothstep(.3,.85,spanAlong/period));
                        } else sd=max(sd,dash);
                    }
                    if(style==4) {
                        float fade=saturate(min(along,info.x-along)/(.25*info.x));
                        float streak=Gravel(floor(float2(lateral*10,along*.2)));
                        if(filterDetail)streak*=1-smoothstep(.04,.13,footprint);
                        color*=1-fade*.18*(1-smoothstep(.1,info.y+w,lateral))*(.83+.33*streak);
                        continue;
                    }
                    if(style==6) {
                        float wear=1-smoothstep(0,info.y,max(0,sd+info.y));
                        float wearNoise=Gravel(floor(p));
                        if(filterDetail)wearNoise*=1-smoothstep(.4,1.2,footprint);
                        color*=1-wear*(.073+.024*wearNoise);
                        continue;
                    }
                    if(style==1) {
                        float outline=filterDetail?StripeCoverage(sd+info.y,info.y+.15,w)
                                                  :(1-smoothstep(-w,w,sd-.15))*min(1,(info.y+.15)/w);
                        color*=1-.70*outline*close;
                    }
                    uint rgb=(uint)info.z;
                    float3 ink=float3(rgb>>16,(rgb>>8)&255,rgb&255)/255.;
                    float coverage=filterDetail?StripeCoverage(sd+info.y,info.y,w)*dashCoverage
                                               :min(1-smoothstep(-w,w,sd),info.y/w);
                    color=lerp(color,ink+grain,coverage*close*.97);
                }
            }
            // With full coverage even the last rounding bit must be independent
            // of the photograph. Only the transition band needs interpolation.
            float covered=saturate(m.x*1.25);
            // Exclude the grass infield. Reuse the filtered asphalt and slab
            // texture so patchy water stays fixed to the ground during a pan.
            float sheen=lerp(strip*16,panel*5,concrete);
            pavement=float4(uv,footprint,covered*smoothstep(.025,.13,mat)*saturate(.89+sheen*close));
            return covered>=1 ? saturate(color) : lerp(photoColor,saturate(color),covered);
        }
        #endif

        """;
}
