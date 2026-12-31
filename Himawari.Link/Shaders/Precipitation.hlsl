cbuffer FallCamera : register(b11) {
    row_major float4x4 viewProjection;
    float4 cameraTime, mapUV, style;
#ifdef JAPAN_CURTAIN_VERTICES
    float4 rainStyle; // sheet strength, cloud opacity
#endif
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
#ifdef JAPAN_CURTAIN_VERTICES
    if (rainStyle.x > 0) weather.r = 0; // snow still uses the original curtains
#endif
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

#ifdef JAPAN_CURTAIN_VERTICES
Texture2D<float4> cloudDeck : register(t33);

// Four overlapping distance bands. Only the vertices sample the weather grids.
// The drops near the camera are a separate, altitude-limited part of this draw.
Vertex rainColumn(uint index, float2 corner) {
    // A narrow shower should not disappear between samples at 15-30 km.
    bool distant = index >= 338;
    uint band = distant ? 2+(index-338)/625 : index/169;
    float size = band == 0 ? 520 : band == 1 ? 1750 : band == 2 ? 2800 : 8250;
    int2 offset = distant ? int2((index-338)%25,((index-338)/25)%25)-12
                          : int2(index%13,(index/13)%13)-6;
    int2 cell = int2(floor(cameraTime.xy/size)) + offset;
    uint seed = hash(asuint(cell.x) ^ hash(asuint(cell.y)) ^ (band+17));
    float2 center = (cell + .28 + .44*float2(random(seed),random(seed+1)))*size;
    float2 delta = center - cameraTime.xy;
    float d = length(delta);
    float radius = d/size * (distant ? .5 : 1);
    if (radius <= 1 || radius >= 6) return emptyVertex();
    float4 weather = weatherAt(center);
    if (weather.r < .02) return emptyVertex();
    float wet = saturate(weather.r * rainStyle.x);
    float fade = smoothstep(1,1.9,radius)*(1-smoothstep(4,6,radius));
    float2 across = float2(delta.y,-delta.x)/d;
    float2 slope = weather.ba / max(26,length(weather.ba)*2.5);
    float top = lerp(2600,1300,wet) * (.86+.28*random(seed+2));
    if (rainStyle.y > 0) {
        float2 uv = mapUV.xy + center*mapUV.zw;
        float4 deck = cloudDeck.SampleLevel(linearClamp,uv,0);
        // Same cloud top and depth encoding as Clouds.hlsl. Overlap the
        // base slightly to avoid a gap when the top of the sheet feathers out.
        float cover = smoothstep(.02,.28,deck.a);
        float base = deck.r*20000 - max(420,deck.g*12000);
        top = lerp(top,clamp(base*1.15+180,550,7000),cover);
        fade *= 1 - saturate(rainStyle.y*deck.a*1.5)*smoothstep(top,top+1700,cameraTime.z);
    }
    float z = lerp(-top*.08,top,.5+.5*corner.y);
    float2 xy = center + across*(corner.x*size*.83) - slope*z;
    float curvature = dot(xy,xy)/12756274;
    float time = cameraTime.w;
    float pulse = .93 + .07*sin(time*.19634954 + random(seed+4)*6.2831853);
    float alpha = fade * pulse * wet * (distant ? .062+.25*wet : .075+.20*wet);
    Vertex o;
    o.pos = mul(float4(xy,z-curvature,1),viewProjection);
    o.local = corner;
    // A negative snow fraction distinguishes rain sheets from legacy weather.
    o.motion = float4(corner.x*.64 + random(seed+3), (z+time*9)/1024, -1, wet);
    float3 veil = lerp(float3(.40,.49,.59),float3(.69,.74,.79),wet*wet);
    o.color = float4(veil*(1-.76*style.w),alpha);
    return o;
}
#endif

Vertex VS(uint id : SV_VertexID) {
    uint i = id/6, c = id%6;
    float2 corner = float2(c == 1 || c == 4 || c == 5, c == 2 || c == 3 || c == 5) * 2 - 1;
#ifdef JAPAN_CURTAIN_VERTICES
    if (rainStyle.x > 0) {
        if (i < JAPAN_CURTAIN_VERTICES/6) return rainColumn(i,corner);
        i -= JAPAN_CURTAIN_VERTICES/6;
    }
#endif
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
        float veil = 1 + (streak-.5)*lerp(.5,1.55,smoothstep(.2,.85,v.motion.w))*(1-.7*max(0,v.motion.z));
        alpha = veil * (1-smoothstep(.08,1,abs(p.x))) * (1-smoothstep(.15,1,p.y));
#ifdef JAPAN_CURTAIN_VERTICES
        if (v.motion.z < 0) {
            // Soften the intersection with sloping terrain and runways.
            alpha *= smoothstep(-1,-.27,p.y);
        }
#endif
    } else {
        float streak = (1-abs(p.x))*(1-p.y*p.y);
        float flake = 1-smoothstep(.18,1,dot(p,p));
        alpha = lerp(streak,flake,v.motion.z);
    }
    float a = saturate(alpha * v.color.a);
    clip(a - .003);
    return float4(v.color.rgb*a,a);
}
