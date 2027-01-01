using System.Numerics;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.D3DCompiler;

namespace CommonGeoRenderer.Native;

internal sealed partial class TerrainPass
{
    // A lamp has a visible lens and a separate pool of light. The latter is
    // reconstructed on the actual runway, even over sloped DEM or cached scenery.
    private readonly OverlayList beams = new();
    private ID3D11VertexShader? beamVs;
    private ID3D11PixelShader beamPs = null!;
    private ID3D11Buffer beamCamera = null!;
    private ID3D11BlendState beamBlend = null!;

    private void AddForwardLights(AircraftPose pose, AircraftDecoration info, Vector4 start, Vector4 end, Vector4 angles, float opacity, float beacon)
    {
        var model = pose.Model;
        var motion = new Vector4(angles.X, angles.Y, start.W * model.Length, end.W * model.Length);
        var target = end with { W = angles.Z };
        if (Style.Lights && model.WingLampRatio.HasValue)
        {
            lamps.Add(start with { W = 2 }, target, new(1,.98f,.90f,opacity),
                new(0,-.479f,info.LightLayout.W*1.6f,8), motion);
        }
        if (pose.ForwardLight == AircraftForwardLight.Off) return;

        void Lens(Vector3 lens, bool landing)
        {
            var color = landing ? new Vector4(1,.98f,.92f,opacity) : new Vector4(1,.91f,.72f,opacity);
            lamps.Add(start with { W = 3.5f }, target, color,
                new(lens.X,lens.Z,lens.Y,landing ? 44 : 35), motion);
            // High aircraft keep the directed glare, without painting anything on the ground.
            if (pose.Ground || pose.HeightMetres < 150)
            {
                // Lens W selects the taxi, roll, belly beacon or approach pattern.
                int pattern = !pose.Ground ? 3 : landing ? 1 : 0;
                beams.Add(start with { W = 0 },target,motion,new(lens,pattern),color);
            }
        }

        if (Style.Lights && model.WingLampRatio.HasValue)
        {
            // The ventral and dorsal red beacons share the same 1.2 second clock.
            uint group = info.Phase/4;
            var red = new Vector4(1,.055f,.012f,beacon);
            var belly = new Vector3(0,-.002f,info.LightLayout.Z);
            lamps.Add(start with { W = 4+(16 << (int)group) },target,red,new(0,belly.Z,belly.Y,17),motion);
            if (pose.Ground)
                beams.Add(start with { W = 16 << (int)group },target,motion,new(belly,2),red);
        }
        if (pose.Ground)
        {
            // A model without a deployed strut has a recessed light below the radome.
            var nose = model.TaxiLampRatio ?? (model.WingLampRatio.HasValue
                ? new Vector3(0,.012f,.485f) : new Vector3(0,.04f,.50f));
            Lens(nose,false);
        }
        if (pose.ForwardLight == AircraftForwardLight.Landing)
        {
            var wing = model.LandingLampRatio ?? new Vector3(.09f,.028f,.11f);
            Lens(wing,true);
            Lens(wing with { X = -wing.X },true);
        }
    }

    private const string BeamShader = """
        cbuffer Camera : register(b0) { row_major float4x4 vp; float4 settings,sky,tone,night,effects,eye,detail,layers,shadow,balance,sunLight,options,orbit; float4 reservedCamera[4]; float4 bank; }
        """ + BankShader + OrbitProjection + OpacityShader + """
        cbuffer Instances : register(b3) { float4 items[2560]; }
        cbuffer Reconstruction : register(b4) { row_major float4x4 inverseVP; }
        Texture2D<float> sceneDepth : register(t31);
        struct Out {
            float4 pos:SV_Position;
            nointerpolation float4 origin:TEXCOORD0;
            nointerpolation float4 aim:TEXCOORD1;
            nointerpolation float4 color:COLOR;
        };
        Out VS(uint id:SV_VertexID, uint index:SV_InstanceID) {
            uint k=index*5;
            float4 a=items[k], b=items[k+1], motion=items[k+2], lens=items[k+3];
            bool beacon=lens.w==2;
            // Reject an unlit beacon before projecting the five cone bounds.
            if(beacon && ((uint)effects.z & (uint)a.w)==0)return (Out)0;
            float t=saturate(settings.w*b.w);
            float2 dir;
            sincos(motion.x+motion.y*t,dir.x,dir.y);
            float2 side=float2(dir.y,-dir.x);
            float scale=lerp(abs(motion.z),motion.w,t);
            float3 offset=lens.xyz*scale;
            if (motion.z<0) offset.xy=BankOffset(offset.xy);
            float3 origin=lerp(a.xyz,b.xyz,t) + float3(side*offset.x+dir*offset.z,offset.y);
            // The displayed aircraft is level even on final. Aim the approach
            // pattern farther down the runway, allowing for the 20 m altitude floor.
            float reach=(lens.w==3 ? 435 : lens.w==1 ? 285 : 110)*clamp(.76+scale*.004,.82,1.38);
            float spread=lens.w==0 ? .20 : .083;
            if(beacon) reach=clamp(.22*scale,7,32);

            // Bound each cone in screen space. Only the visible depth inside this
            // rectangle is read. Near-plane crossings are clipped by the viewport.
            float2 lo=1,hi=-1;
            float front=0;
            [unroll] for(int j=0;j<5;j++) {
                float3 v=origin;
                if(j>0) {
                    float x=(j&1 ? 1 : -1)*(2.8*spread*reach+2);
                    float z=(j&2 ? .01 : -.32)*reach;
                    v+=beacon ? float3((j&1 ? 1 : -1),(j&2 ? 1 : -1),-1)*reach : float3(dir*reach+side*x,z);
                }
                float4 p=ProjectOrbit(v);
                float2 ndc=clamp(p.xy/max(p.w,.001),-1,1);
                lo=min(lo,ndc);
                hi=max(hi,ndc);
                front=max(front,p.w);
            }
            Out o;
            float2 corner=float2(id&1,id>>1);
            o.pos=float4(front>0 ? lerp(lo,hi,corner) : 0,0,1);
            o.origin=float4(origin,lens.w);
            o.aim=float4(dir,reach,spread);
            o.color=items[k+4];
            o.color.a=MotionOpacity(o.color.a,t);
            return o;
        }
        float4 PS(Out i):SV_Target {
            float depth=sceneDepth.Load(int3(i.pos.xy,0));
            if(depth<=0 || depth>=1) discard;
            uint w,h;
            sceneDepth.GetDimensions(w,h);
            float2 ndc=(i.pos.xy/float2(w,h)-.5)*float2(2,-2);
            float4 world=mul(float4(ndc,depth,1),inverseVP);
            float3 delta=world.xyz/world.w-i.origin.xyz;
            if(i.origin.w==2) {
                float r2=dot(delta,delta)/(i.aim.z*i.aim.z);
                float glow=.46*exp2(-5*r2)*saturate(1-r2)*saturate(-delta.z);
                return float4(i.color.rgb*glow*sky.w*i.color.a,0);
            }
            float along=dot(delta.xy,i.aim.xy);
            float u=along/i.aim.z;
            if(u<=0 || u>=1 || delta.z>=0) discard;
            float across=dot(delta.xy,float2(i.aim.y,-i.aim.x));
            bool approach=i.origin.w==3;
            float landing=saturate(i.origin.w);
            float slope=approach ? .106 : lerp(.114,.063,landing);
            float width=.75+along*i.aim.w;
            float height=.60+along*(approach ? .067 : lerp(.094,.048,landing));
            float2 v=float2(across/width,(delta.z+along*slope)/height);
            float r2=dot(v,v);
            float hotspot=exp2(-2.7*r2)+.32*exp2(-.85*r2);
            float falloff=saturate(along/5)*saturate(-delta.z*2)*(1-u*u)*(1-u*u)/(1+3*u*u);
            float power=lerp(.36,.32,landing)*sky.w*i.color.a*hotspot*falloff;
            return float4(i.color.rgb*power,0);
        }
        """;

    private Matrix4x4? lastBeamCamera;
    private void DrawForwardBeams(Matrix4x4 matrix)
    {
        int count = beams.Data.Count / 5;
        if (count == 0 || constants[5].W <= 0) return;
        if (beamVs == null)
        {
            beamVs = Keep(device.CreateVertexShader(Compiler.Compile(BeamShader,"VS","AircraftBeams","vs_5_0").Span));
            beamPs = Keep(device.CreatePixelShader(Compiler.Compile(BeamShader,"PS","AircraftBeams","ps_5_0").Span));
            beamCamera = CreatePageBuffer(4);
            // Screen blend preserves markings and never darkens an existing runway lamp.
            var blend = BlendDescription.AlphaBlend;
            blend.RenderTarget[0].DestinationBlend = Blend.InverseSourceColor;
            blend.RenderTarget[0].RenderTargetWriteMask = ColorWriteEnable.Red | ColorWriteEnable.Green | ColorWriteEnable.Blue;
            beamBlend = Keep(device.CreateBlendState(blend));
        }
        if (lastBeamCamera != matrix)
        {
            if (!Matrix4x4.Invert(matrix, out var inverse)) return;
            var mapped = dc.Map(beamCamera,MapMode.WriteDiscard,Vortice.Direct3D11.MapFlags.None);
            try { mapped.AsSpan<Matrix4x4>(1)[0] = inverse; }
            finally { dc.Unmap(beamCamera,0); }
            lastBeamCamera = matrix;
        }
        dc.OMSetRenderTargets(target,null);
        dc.PSSetShaderResource(31,sceneDepthRead);
        dc.OMSetBlendState(beamBlend);
        dc.VSSetShader(beamVs);
        dc.PSSetShader(beamPs);
        dc.PSSetConstantBuffer(4,beamCamera);
        dc.IASetPrimitiveTopology(PrimitiveTopology.TriangleStrip);
        for (int i=0; i*512<count; i++)
        {
            dc.VSSetConstantBuffer(3,beams.Pages[i]);
            dc.DrawInstanced(4,(uint)Math.Min(512,count-i*512),0,0);
        }
        dc.IASetPrimitiveTopology(PrimitiveTopology.TriangleList);
        dc.PSSetShaderResource(31,null!);
        dc.OMSetRenderTargets(target,depth);
        dc.OMSetBlendState(null);
    }
}
