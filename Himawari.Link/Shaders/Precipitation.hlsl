cbuffer FallCamera : register(b11) {
    row_major float4x4 viewProjection;
    float4 cameraTime, mapUV, style;
}
Texture2D<float4> rainSnowWind : register(t35);
Texture2D<float> streaks : register(t36);
SamplerState linearClamp : register(s0);
SamplerState wrapNoise : register(s4);

struct Vertex {
    float4 pos : SV_Position;
    float2 local : TEXCOORD0;
    nointerpolation float4 color : COLOR0;
    float4 motion : TEXCOORD1;
};

// Integer hashing keeps world-space locations stable at long distances.
uint hash(uint x) {
    x ^= x >> 16; x *= 0x7feb352du;
    x ^= x >> 15; x *= 0x846ca68bu;
    return x ^ (x >> 16);
}
float random(uint x) { return (hash(x) & 0xffffffu) / 16777216.0; }
float4 weatherAt(float2 position) {
    float2 uv = mapUV.xy + position * mapUV.zw;
    float4 w = rainSnowWind.SampleLevel(linearClamp,uv,0);
    w.ba = (w.ba * 255 - 128) * .25;
    if (any(uv < 0) || any(uv > 1)) w = 0;
    return w;
}
float4 tint(float snow, float alpha) {
    float3 rgb = lerp(float3(.66,.85,1),float3(.99,.995,1),snow);
    return float4(rgb * (1 - .39*style.w), saturate(alpha*style.z));
}
Vertex emptyVertex() {
    Vertex o = (Vertex)0;
    o.pos = float4(0,0,-1,1);
    return o;
}

// Distant showers: staggered, wind-sheared sheets anchored to a
// multi-resolution grid. A dry foreground remains transparent.
Vertex curtain(uint index, float2 corner) {
    uint level = index / 81;
    float size = level == 0 ? 3900 : (level == 1 ? 940 : 240);
    int2 cell = int2(floor(cameraTime.xy / size)) + int2(index % 9, (index / 9) % 9) - 4;
    uint seed = hash(asuint(cell.x) ^ hash(asuint(cell.y)) ^ level);
    float2 center = (cell + .24 + .52 * float2(random(seed),random(seed+1))) * size;
    float2 delta = center - cameraTime.xy;
    float distance = length(delta);
    float radius = distance / size;
    if (radius < .78 || radius > 4.4) return emptyVertex();
    float4 weather = weatherAt(center);
    float wet = saturate(weather.r + weather.g);
    if (wet < .04) return emptyVertex();
    float snow = weather.g / max(.001,weather.r + weather.g);
    float fade = smoothstep(.78,1.45,radius) * (1-smoothstep(3.5,4.4,radius));
    float2 across = float2(delta.y,-delta.x) / distance;
    float2 wind = weather.ba;
    float fall = lerp(9,2.4,snow);
    float2 slope = wind / max(fall*1.7,length(wind)*1.45);
    float top = lerp(1200,3100,random(seed+2));
    float z = lerp(-60,top,corner.y*.5+.5);
    float2 xy = center + across*(corner.x*size*.57) - slope*z;
    Vertex o;
    o.pos = mul(float4(xy,z,1), viewProjection);
    o.local = corner;
    o.motion = float4(corner.x*.5 + random(seed+3), (z+cameraTime.w*fall)/1024, snow, wet);
    o.color = tint(snow,fade * (.045*wet + .16*wet*wet) * (1-.65*snow));
    return o;
}

Vertex VS(uint id : SV_VertexID) {
    uint i = id/6, c = id%6;
    float2 corner = float2(c == 1 || c == 4 || c == 5, c == 2 || c == 3 || c == 5) * 2 - 1;
    if (i < 243) return curtain(i,corner);
    i -= 243;
    uint group = i / 4096;
    float period = group == 0 ? 1450 : group == 1 ? 230 : 40;
    uint seed = i*9;
    float3 p = float3(random(seed),random(seed+1),random(seed+2));
    float3 eye = cameraTime.xyz;
    float t = cameraTime.w;

    // Use the undisturbed column for wind. Advect in metres and wrap
    // around the camera, fading particles out before the periodic edge.
    float2 anchor = eye.xy + (frac(p.xy - eye.xy/period + .5)-.5)*period;
    float4 source = weatherAt(anchor);
    bool snow = random(seed+3)*(source.x+source.y) < source.y;
    float2 wind = source.ba * (snow ? .85 : .55);
    float speed = lerp(.76,1.2,random(seed+4)) * (snow ? 1.35 : 9);
    float3 velocity = float3(wind,-speed);
    float3 offset = velocity*t;
    if (snow) {
        float a = t*lerp(1.1,2.2,random(seed+5)) + p.x*83;
        offset.xy += (.35 + .055*length(wind)) * float2(sin(a),cos(a*.76));
    }
    float3 relative = (frac(p + (offset-eye) / period + .5)-.5) * period;
    float d = length(relative);
    if (d > period*.49 || d < .45 || (group != 2 && d < period*.052)) return emptyVertex();
    float3 position = relative + eye;
    float4 clipPos = mul(float4(position,1),viewProjection);
    if (clipPos.w <= .25 || any(abs(clipPos.xy) > clipPos.w*1.3)) return emptyVertex();
    float4 weather = weatherAt(position.xy);
    float wet = saturate(weather.x + weather.y);
    if (wet < .006 || (snow ? weather.y : weather.x) < .003 ||
        random(seed+6) > .14 + wet*.86) return emptyVertex();
    float fade = 1 - smoothstep(.34,.49,d/period);
    fade *= group == 2 ? smoothstep(.45,2.2,d) : smoothstep(.052,.082,d/period);
    float2 flow = float2(0,-1);
    float scale = max(.8,style.y/1080);
    float radius = clamp(.048*style.y/clipPos.w, 1.55*scale, 6.5*scale);
    float halfLength = radius;
    if (!snow) {
        // Perspective motion of a moving point, including headwind.
        float4 step = mul(float4(velocity,0),viewProjection);
        float2 projected = (step.xy - clipPos.xy/clipPos.w*step.w) * .5*style.xy/clipPos.w;
        float speedPx = length(projected);
        if (speedPx > .001) flow = projected/speedPx;
        halfLength = clamp(speedPx*.019, 3.6*scale, 38*scale);
        radius = clamp(.004*style.y/clipPos.w,1.05*scale,2.2*scale);
    }
    float2 normal = float2(flow.y,-flow.x);
    clipPos.xy += 2*clipPos.w/style.xy * (normal*radius*corner.x + flow*halfLength*corner.y);
    Vertex o;
    o.pos = clipPos;
    o.local = corner;
    o.motion = float4(0,0,snow ? 1 : 0,-1);
    o.color = tint(snow ? 1 : 0, fade*lerp(.34,.9,sqrt(wet))*(snow ? 1 : .73));
    return o;
}

float4 PS(Vertex v) : SV_Target {
    float2 p = v.local;
    float alpha;
    if (v.motion.w >= 0) {
        float streak = streaks.SampleLevel(wrapNoise,v.motion.xy,0);
        float veil = 1 + (streak-.5)*lerp(.5,1.55,smoothstep(.2,.85,v.motion.w))*(1-.7*v.motion.z);
        alpha = veil * (1-smoothstep(.08,1,abs(p.x))) * (1-smoothstep(.15,1,p.y));
    } else {
        float streak = (1-abs(p.x))*(1-p.y*p.y);
        float flake = 1-smoothstep(.18,1,dot(p,p));
        alpha = lerp(streak,flake,v.motion.z);
    }
    float a = saturate(alpha * v.color.a);
    clip(a - .003);
    return float4(v.color.rgb*a,a);
}
