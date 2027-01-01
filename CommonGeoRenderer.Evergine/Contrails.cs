using System.Numerics;
using Vortice.Direct3D11;
using Vortice.D3DCompiler;

namespace CommonGeoRenderer.Native;

public readonly record struct TrackedFlightEffects(float Seed, bool Sway, bool Contrail,
    float MinimumAltitudeMetres, float SpeedMetresPerSecond)
{
    // A gentle roll and a much smaller cross-track movement. Both use the
    // render clock, never the interval between observations or rendered frames.
    internal Vector4 Bank(double seconds)
    {
        if (!Sway) return new(0,1,0,0);
        double angle=.008 * (.72*Math.Sin(.79*seconds+Seed) + .28*Math.Sin(1.31*seconds+Seed*2));
        float sideways=(float)(.16*Math.Sin(.63*seconds+Seed)+.055*Math.Sin(1.09*seconds+Seed));
        var (sin,cos)=Math.SinCos(angle);
        return new((float)sin,(float)cos,sideways,1);
    }

    internal float Density(float altitude)
    {
        if (!Contrail || !float.IsFinite(altitude) || altitude<MinimumAltitudeMetres ||
            !float.IsFinite(SpeedMetresPerSecond) || SpeedMetresPerSecond<=0) return 0;
        return (.38f+.57f*(Seed-MathF.Floor(Seed))) *
            (.25f+.75f*FlightLighting.Smooth((altitude-MinimumAltitudeMetres)/300));
    }
}

internal sealed partial class TerrainPass
{
    internal TrackedFlightEffects TrackingEffects {get;set;}
    private readonly record struct ExhaustSource(Vector4 Start, Vector4 End, Vector4 Angles,
        AircraftGeometry? Model, float FromAltitude, float ToAltitude, float FromOpacity, float ToOpacity);
    private ExhaustSource exhaustSource;
    private const string BankShader = """
        float2 BankOffset(float2 xy) {
            return float2(bank.y*xy.x - bank.x*xy.y + bank.z, bank.x*xy.x + bank.y*xy.y);
        }

        """;

    // A bounded history of velocity samples keeps old vapour behind the flight
    // path on turns, even when the terrain origin shifts. No ADS-B data is changed.
    private sealed class Wake
    {
        private readonly Vector2[] velocities=new Vector2[21];
        private double last=double.NegativeInfinity;
        private float seed;
        public readonly Vector4[] Data=new Vector4[27];
        public void Update(double now, float visit, Vector2 velocity)
        {
            double dt=now-last;
            if (visit!=seed || dt<0 || dt>2)
            {
                Array.Fill(velocities,velocity);
                seed=visit;
            }
            else
            {
                int ticks=(int)(Math.Floor(now)-Math.Floor(last));
                if (ticks>0)
                {
                    Array.Copy(velocities,0,velocities,ticks,velocities.Length-ticks);
                    Array.Fill(velocities,velocity,0,ticks);
                }
            }
            last=now;
            float f=(float)(now-Math.Floor(now));
            Vector2 distance=default;
            Data[6]=default;
            for(int i=0;i<20;i++)
            {
                var older=Vector2.Lerp(velocities[i+1],velocities[i],f);
                distance+=.5f*(velocity+older);
                Data[7+i]=new(distance,0,0);
                velocity=older;
            }
        }
    }

    // One draw per subject. The overlapping soft particles are closer together at
    // the nozzle. Their random shapes are keyed by emission time, not frame number.
    private const string ContrailShader = """
        cbuffer Camera : register(b0) {
            row_major float4x4 vp;
            float4 settings, sky, tone, night, effects, eye, detail, layers, shadow, balance, sunLight, options, orbit;
        }
        """ + OrbitProjection + """
        cbuffer WakeData : register(b4) {
            float4 flow; // seconds, seed, speed, density
            float4 colour;
            float4 outlets[4];
            float4 path[21];
        }
        struct Vapour { float4 pos:SV_Position; float2 uv:TEXCOORD0; float4 rgba:COLOR; };
        float3 RandomPuff(uint k) {
            uint3 v=k*uint3(15731,789221,1376312589)+uint3(53,307,491);
            v=(v^(v>>16))*0x7feb352du;
            return float3(v^(v>>15))*(1.0/4294967296.0)-.5;
        }
        Vapour VS(uint id:SV_VertexID,uint instance:SV_InstanceID) {
            uint engine=instance/336, p=instance%336;
            float4 source=outlets[engine];
            // The three sample groups overlap for 0.3 and 0.8 seconds.
            float hz=p<128 ? 80 : (p<240 ? 20 : 8);
            uint start=p<128 ? 0 : (p<240 ? 128 : 240);
            float firstAge=p<128 ? 0 : (p<240 ? 1.30 : 6.10);
            float time=flow.x*hz;
            float age=firstAge+(float(p-start)+frac(time))/hz;
            float nearWeight=1-smoothstep(1.30,1.60,age);
            float farWeight=smoothstep(6.10,6.90,age);
            float level=p<128 ? nearWeight : (p<240 ? 1-nearWeight-farWeight : farWeight);
            float emitted=flow.x-age;
            float3 noise=RandomPuff(((uint)(floor(time)+4096*hz)-p)%(uint)(4096*hz)+engine*881+(uint)(flow.y*1000));
            int i=(int)age;
            float2 offset=lerp(path[i].xy,path[i+1].xy,frac(age));
            float metres=length(offset);
            float3 center=source.xyz-float3(offset,0);
            // Integer cycles in 4096 s keep the time wrap continuous.
            float phase=emitted*(6.2831853/4096);
            float variation=.73+.22*sin(phase*763+flow.y)+.12*sin(phase*1845+flow.y*1.9);
            float radius=(source.w+metres*.045)*(1+.37*noise.z);
            float drift=smoothstep(0,1,age);
            center+=radius*drift*(noise*.42+float3(.17*sin(phase*1304+flow.y),.14*cos(phase*652+flow.y),-.20));
            float4 pos=ProjectOrbit(center);
            // A rear view can look straight through the plume. Reduce axial
            // overdraw and let the trail disappear before reaching the lens.
            float3 toEye=eye.xyz-center;
            float nearFade=smoothstep(radius*1.3,radius*4,pos.w);
            float along=dot(normalize(toEye).xy,offset/max(metres,.01));
            float crossView=sqrt(saturate(1-along*along));
            float spacing=flow.z/hz;
            float width=max(radius,1.6*pos.w/effects.w);
            float alpha=flow.w*level*variation*smoothstep(0,.12,age)*(1-smoothstep(9,18,age));
            alpha=saturate(alpha*min(1.06,spacing/width)*lerp(.12,1.22,crossView)*nearFade*min(1,3*radius/width));
            float2 corner=float2(id==1||id==4||id==5,id==2||id==3||id==5)*2-1;
            pos.xy+=corner*width*float2(1.73205,1.73205*effects.w/abs(settings.z));
            Vapour o;
            o.pos=alpha>.0001 ? pos : float4(0,0,-1,1);
            o.uv=corner;
            o.rgba=float4(colour.rgb*(.96+.08*noise.y),alpha);
            return o;
        }
        float4 PS(Vapour p):SV_Target {
            float r2=dot(p.uv,p.uv);
            float alpha=p.rgba.a*exp2(-4.1*r2)*saturate(2-2*r2);
            // Sunlit droplets above a cooler, shaded lower edge retain depth
            // against a bright cloud deck without drawing a hard outline.
            float underside=smoothstep(-.23,.65,-p.uv.y);
            float3 tint=lerp(float3(1.07,1.05,1.02),float3(.56,.66,.80),underside);
            return float4(saturate(p.rgba.rgb*tint)*alpha,alpha);
        }
        """;

    private Wake? wake;
    private ID3D11Buffer? wakeBuffer;
    private ID3D11VertexShader? wakeVs;
    private ID3D11PixelShader? wakePs;

    private void DrawContrails(double seconds)
    {
        var s=exhaustSource;
        var fx=TrackingEffects;
        if (!fx.Contrail || s.Model==null) return;
        float t=Math.Clamp(constants[4].W*s.Angles.Z,0,1);
        float density=fx.Density(float.Lerp(s.FromAltitude,s.ToAltitude,t))*float.Lerp(s.FromOpacity,s.ToOpacity,t);
        if (density<=0) return;
        if (wake==null)
        {
            wakeVs=Keep(device.CreateVertexShader(Compiler.Compile(ContrailShader,"VS","Contrail","vs_5_0").Span));
            wakePs=Keep(device.CreatePixelShader(Compiler.Compile(ContrailShader,"PS","Contrail","ps_5_0").Span));
            EnsureOverlayPipeline();
            wake=new();
            wakeBuffer=CreatePageBuffer((uint)wake.Data.Length);
        }
        var center=Vector4.Lerp(s.Start,s.End,t);
        var (sin,cos)=MathF.SinCos(s.Angles.X+s.Angles.Y*t);
        var heading=new Vector2(sin,cos);
        var right=new Vector2(cos,-sin);
        float speed=Math.Clamp(fx.SpeedMetresPerSecond,60,330);
        wake.Update(seconds,fx.Seed,heading*speed);
        var data=wake.Data;
        var bank=constants[21];
        data[0]=new((float)(seconds%4096),fx.Seed,speed,density);
        var tint=Vector3.Lerp(new(.96f,.98f,1f),new(.34f,.40f,.56f),constants[5].W);
        tint=Vector3.Lerp(tint,new(1,.90f,.82f),solarGlow);
        data[1]=new(tint,0);
        int count=Math.Min(4,s.Model.Exhausts.Length);
        for(int i=0;i<count;i++)
        {
            var p=s.Model.Exhausts[i]*center.W;
            var xy=new Vector2(center.X,center.Y)+heading*p.Z+right*(bank.Y*p.X-bank.X*p.Y+bank.Z);
            data[i+2]=new(xy,center.Z+bank.X*p.X+bank.Y*p.Y,Math.Clamp(s.Model.Length*center.W*.052f,3.6f,10));
        }
        UploadVectors(wakeBuffer!,data,data.Length);
        dc.VSSetConstantBuffer(4,wakeBuffer!);
        dc.VSSetShader(wakeVs!);
        dc.PSSetShader(wakePs!);
        dc.OMSetDepthStencilState(SelectDepth(readDepth),0);
        dc.OMSetBlendState(alpha);
        dc.DrawInstanced(6,(uint)(336*count),0,0);
        dc.OMSetBlendState(null!);
        dc.OMSetDepthStencilState(null!,0);
    }
}
