cbuffer CloudCamera : register(b10) {
    float4 eye, forward, right, up, bounds, parameters, meridian;
#ifdef JAPAN_DISTANT_CLOUDS
    float4 distantUv, distantInfo;
#endif
}
Texture2D<float4> field : register(t33);
Texture2D<float> depth : register(t34);
SamplerState linearClamp : register(s0);
struct Vertex {
    float4 position : SV_Position;
    float3 ray : TEXCOORD0;
    // Keep UV scales and radius on the same arithmetic path across draws.
    // Specializing these constants can shift the first frame after a camera cut.
    nointerpolation float3 uvScaleAndRadius : TEXCOORD1;
};

Vertex VS(uint id : SV_VertexID) {
    Vertex o;
    float2 xy = float2(id == 1 ? 3 : -1, id == 2 ? -3 : 1);
    o.position = float4(xy, 0, 1);
    o.ray = forward.xyz + right.xyz * xy.x + up.xyz * xy.y;
    o.uvScaleAndRadius = float3(bounds.zw, parameters.w);
    return o;
}

float2 geographic(float3 p) {
    return bounds.xy + bounds.zw * float2(atan2(p.y, p.x), atan2(p.z * parameters.z, length(p.xy)));
}

#ifdef JAPAN_DISTANT_CLOUDS
Texture2D<float4> distantField : register(t42);
#endif

float4 cloudAt(float2 uv, float2 mips, float localWeight) {
#ifdef JAPAN_DISTANT_CLOUDS
    [branch] if (localWeight < 1) {
        float4 wide = distantField.SampleLevel(linearClamp, distantUv.xy + uv*distantUv.zw, mips.y);
        if (localWeight <= 0) return wide;
        float4 close = distantInfo.y > 0 ? field.SampleLevel(linearClamp,uv,mips.x) : 0;
        // Clear texels have no meaningful cloud height. Interpolating their
        // height directly would make the cloud deck sink at the seam.
        float density = lerp(wide.a,close.a,localWeight);
        float weight = localWeight*close.a/max(.00001,density);
        return float4(lerp(wide.rgb,close.rgb,weight),density);
    }
    if (distantUv.z > 0 && distantInfo.y == 0) return 0;
#endif
    return field.SampleLevel(linearClamp,uv,mips.x);
}

// Same earth-fixed lattice as Win Hima Air. No screen-space noise or temporal jitter.
float4 lattice(float4 q) {
    uint4 a = asuint((int4)q);
    a = (a ^ (a >> 16)) * 0x7feb352d;
    a = (a ^ (a >> 15)) * 0x846ca68b;
    return float4(a ^ (a >> 16)) * (1.0 / 4294967296.0);
}
float cloudNoise(float3 p) {
    float3 a = floor(p), f = frac(p);
    f = f*f*(3-2*f);
    float4 q = dot(a,float3(1,113,157)) + float4(0,1,113,114);
    float4 v = lerp(lattice(q),lattice(q+157),f.z);
    float2 x = lerp(v.xz,v.yw,f.x);
    return lerp(x.x,x.y,f.y)-.5;
}

float4 PS(Vertex v) : SV_Target {
    // Intersect the measured atmosphere, clipped by the actual terrain/building
    // depth. The perspective coefficients cover both normal and reverse Z.
    float R = v.uvScaleAndRadius.z;
    float factor = length(v.ray);
    float3 dir = v.ray / factor;
    float b = dot(eye.xyz, dir);
#ifdef JAPAN_DISTANT_CLOUDS
    // Observer is above every cloud in both textures, looking away from Earth.
    if (distantInfo.w > 0 && b >= 0) return 0;
#endif
    float inner = b*b - (dot(eye.xyz, eye.xyz) - R*R);
    float outer = inner + 21000 * (2*R + 21000);
    if (outer <= 0) return 0;
    float start = max(0, -b - sqrt(outer));
    float end = -b + sqrt(outer);
    if (inner >= 0 && b < 0) end = min(end, -b - sqrt(inner));
    float z = depth.Load(int3(v.position.xy, 0));
    if (z != parameters.x) end = min(end, factor * up.w / (z + right.w));
    if (end <= start) return 0;

    // Quadratic interpolation in longitude/latitude along the ray avoids
    // trigonometry per step while retaining curvature near the horizon.
    float span = end - start;
    float3 p = eye.xyz + start * dir;
    float2 a = geographic(p), c = geographic(p + dir * span);
    float2 bend = 4 * (geographic(p + dir * (.5 * span)) - .5 * (a+c));
    // Project the satellite direction into the local east/north basis once per ray.
    // The source UVs are apparent satellite positions, not surface coordinates.
    float3 midRay = p + dir * (.5 * span);
    float3 n = normalize(midRay * float3(1,1,parameters.z));
    float3 east = normalize(float3(-n.y,n.x,0));
    float3 north = cross(n,east);
    float2 sat = float2(dot(float2(-.7738402,.6333818),meridian.xy),
                        dot(float2(.6333818,.7738402),meridian.xy));
    float2 metresToUv = v.uvScaleAndRadius.xy / (R * float2(max(.25,length(n.xy)),1));
    float2 parallax = -metresToUv * float2(dot(east.xy,sat),dot(north.xy,sat))
                       / max(.25,dot(n.xy,sat)-.1511);
    float pixelMetres = meridian.z * (start + .5*span) / factor;
    float lod = max(0,log2(max(1,parameters.y * (start + .5*span) / factor))-.38);
    float2 mips = lod.xx;
#ifdef JAPAN_DISTANT_CLOUDS
    mips.y = max(0,log2(max(1,distantInfo.x * (start + .5*span) / factor))-.38);
#endif
    float2 sunUv = metresToUv * float2(-.74,.42) * max(1250,pixelMetres*1.75);
    float detailFade = 1-smoothstep(350,2200,pixelMetres);
    float grazing = 1 - smoothstep(.12,.75,abs(b + start) / R);
    float steps = 16 + 16 * grazing;
    float4 sum = 0;
    float previous = 0;
    [loop] for (int i = 0; i < steps; ++i) {
        // More samples nearby at low elevation. Integrate the vertical
        // overlap of each interval so very thin decks are never skipped.
        // Fractional last step avoids bands at changes of sample count.
        float u = min(1, (i+1) / steps);
        float next = lerp(u, u*u, grazing);
        float t = .5 * (previous + next);
        float dr = span * (next - previous);
        previous = next;
        // Keep the arithmetic order stable when deriving metre-scale heights
        // and satellite offsets from Earth-centred positions.
        precise float3 pointOnRay = p + dir * (t*span);
        float h = length(pointOnRay) - R;
        float dh = max(1, dr * abs(dot(pointOnRay, dir)) / R);
#ifdef JAPAN_DISTANT_CLOUDS
        // Skip only intervals entirely above both filtered cloud fields.
        // Do not change the ray span, sample spacing or boundary overlap.
        if (h - dh*.5 >= distantInfo.z) continue;
#endif
        float2 uv = lerp(a,c,t) + bend * (t*(1-t)) + parallax * max(0,h);
        float margin = .5 - max(abs(uv.x-.5), abs(uv.y-.5));
        float localWeight = 1;
#ifdef JAPAN_DISTANT_CLOUDS
        // Blend only in the outer 8% of the local image. Keep the actual
        // observation boundary, never extrapolate cloud beyond the satellite.
        [branch] if (distantUv.z > 0 && margin < .08) {
            float2 wideUv = distantUv.xy + uv*distantUv.zw;
            float edge = .5 - max(abs(wideUv.x-.5),abs(wideUv.y-.5));
            if (edge > 0) localWeight = smoothstep(0,.08,margin);
            margin = max(margin,edge);
        }
#endif
        if (margin <= 0) continue;
        float4 sample = cloudAt(uv,mips,localWeight);
        float top = sample.r * 20000;
        float bottom = max(0, top - max(420, sample.g * 12000));
        float high = min(h + dh*.5, top), low = max(h - dh*.5, bottom);
        float overlap = high - low;
        if (overlap <= 0 || sample.a < .015) continue;
        float relative = (.5 * (high + low) - bottom) / max(1,top-bottom);
        float3 normal = normalize(pointOnRay * float3(1,1,parameters.z));
        float3 world = float3(normal.x*meridian.x-normal.y*meridian.y,
                              normal.x*meridian.y+normal.y*meridian.x,normal.z);
        float3 pos = world*(6371+.0018*(high+low));
        float coarse = cloudNoise(pos*.18);
        float mid = cloudNoise(pos*.449 + coarse*.88);
        float fine = 0;
        [branch] if (detailFade > 0) fine = cloudNoise(pos*1.11 + mid*1.2)*detailFade;
        float detail = (.63*coarse+.48*mid+.38*fine)*(1-.36*saturate(lod*.75));
        float4 mean = cloudAt(uv,mips+1.45,localWeight);
        float contrast = clamp(sample.b-mean.b,-.23,.23);
        float side = 1-smoothstep(.50,.95,relative);
        float billow = (.66*mid+.48*fine)*side;
        float column = saturate(sample.a*(.86+.39*sample.b+1.22*detail+1.28*billow+.40*contrast));
        column *= smoothstep(0,.53,.53+.45*sample.a-.20*side+billow+.46*detail);
        // Integrate thickness even for a thin deck crossing just one interval.
        // The existing 65% setting corresponds to the viewer's nominal extinction.
        float profile = .62+.38*smoothstep(.1,.5,relative)*(1-smoothstep(.65,1,relative));
        float optical = profile*column*(.8+3.35*column)*(.97/.65)*eye.w
                        * dr * overlap / (dh * max(420,top-bottom));
        float amount = (1-exp(-optical))*smoothstep(0,.035,margin);
        if (amount < .0003) continue;
        float4 front = cloudAt(uv+sunUv,mips+.42,localWeight);
        float4 back = cloudAt(uv-sunUv,mips+.42,localWeight);
        float slope = clamp((back.r-front.r)*20000*min(front.a,back.a)/max(1250,pixelMetres*1.75)*1.45
                            +.78*(back.a-front.a)+.51*(back.b-front.b),-1,1);
        float shadow = front.a*saturate((front.r*20000-.5*(high+low)-700)/2400);
        float sculpt = .41*slope+.26*contrast+.15*relative*(1-column);
        float sunlit = saturate(.94-.62*shadow-.13*side+sculpt+.19*detail+.24*billow);
        float white = saturate(.055+.42*sample.b+.17*relative+.305*sunlit+.16*detail);
        float3 rgb = lerp(float3(.385,.50,.65),float3(1,.996,.98),white);
        rgb *= .68+.37*sunlit+.11*billow;
        rgb += float3(.13,.12,.10)*(sculpt+.75*contrast)+.14*fine;
        float3 bright = max(0,rgb-.86);
        rgb = min(rgb,.86)+bright/(1+4.8*bright);
        rgb *= lerp(float3(1,1,1),float3(.22,.27,.36),forward.w);
        float alpha = (1-sum.a) * amount;
        sum += float4(rgb,1) * alpha;
        if (sum.a > .992) break;
    }
    #ifdef JAPAN_SOLAR_GLOW
    // Warm the illuminated cloud tops without changing transmission or the coastline.
    [branch] if (atmosphereFactors.z > 0 && sum.a > 0) {
        float3 solarRay = AtmosphereRay(v.position.xy);
        float glow = .35 * SolarGlow(solarRay);
        // Preserve transmission, and separate cool violet hollows, coral
        // midtones and the soft gold on the brightest cloud tops.
        float luma = dot(sum.rgb,float3(.21,.72,.07))/sum.a;
        float3 shadow = lerp(float3(.185,.079,.218),float3(.239,.201,.398),solarPalette.x);
        float3 rose = lerp(float3(.939,.309,.18),float3(.949,.494,.542),solarPalette.x);
        float3 gold = lerp(float3(1,.764,.353),float3(1,.847,.591),solarPalette.x);
        float3 warm = lerp(shadow,rose,smoothstep(.09,.73,luma));
        warm = lerp(warm,gold,smoothstep(.61,.97,luma));
        float below = atmosphereUp.w-dot(solarRay,atmosphereUp.xyz);
        float shadowMix = smoothstep(.015,.32,below);
        warm = lerp(warm,shadow,shadowMix*(.70-.41*luma));
        sum.rgb = lerp(sum.rgb,warm*sum.a,glow*(.84-.29*shadowMix));
    }
    #endif
    #ifdef JAPAN_COAST
    // The terrain end point is independent of satellite parallax and cloud height.
    if (hazeRanges.w > 0 && sum.a > .001 && z != parameters.x) {
        float2 ll = (c-bounds.xy)/v.uvScaleAndRadius.xy * 57.2957795 + float2(meridian.w,0);
        float2 uv = JapanUv(ll);
        if (all(uv>0) && all(uv<1)) {
            float footprint = meridian.z*end/(factor*900*max(.1,abs(b+end)/R));
            float keyline = Coast(uv,footprint,linearClamp).z * hazeRanges.w;
            float luma = dot(sum.rgb,float3(.21,.72,.07))/sum.a;
            float3 ink = lerp(float3(.84,.95,1),float3(.06,.21,.32),smoothstep(.37,.62,luma));
            sum.rgb = lerp(sum.rgb,ink*sum.a,keyline*.70*sum.a*smoothstep(.04,.2,abs(b+end)/R));
        }
    }
    #endif
    return sum;
}
