// Win_Hima_Air (37db758) orbit pass. PinP uses the recorded surface and
// volume only. No ground camera, online terrain, radar or falling particles.
// Earth-centred coordinates in km. Textures are geographic, north at the top.
// The observation constrains the top and opacity. Internal structure is visual.
Texture2D<float4> Cloud : register(t0);
Texture2D<float4> Surface : register(t1);
Texture2D<float4> TerrainMap : register(t4);
Texture2D<float4> Context : register(t2);
SamplerState LinearClamp : register(s0);
cbuffer View : register(b0)
{
    float4 eye;         // xyz camera position, w cloud height scale
    float4 forward;     // xyz centre ray, w vertical tan(fov/2)
    float4 right;       // xyz right, w width in pixels
    float4 up;          // xyz up, w height in pixels
    float4 light;       // xyz direction to sun, w shadow strength
    float4 bounds;      // west, north, 1/lon span, 1/lat span
    float4 options;     // density, integration steps, micro detail, cloud texture width
    float4 terrainBounds;
    float4 display;     // subpixel rays, coastline flags (1 surface, 2 overlay), relief, parallax correction
};

static const float R = 6371.0;
static const float Degrees = 57.295779513;
static const float3 Satellite = float3(-0.7738402, 0.6333818, 0.0); // 140.7 E

float4 VSMain(uint id : SV_VertexID) : SV_Position
{
    return float4(id == 1 ? 3.0 : -1.0, id == 2 ? 3.0 : -1.0, 0.0, 1.0);
}

float2 geographic(float3 normal)
{
    float2 ll = float2(atan2(normal.y, normal.x), asin(clamp(normal.z,-1,1))) * Degrees;
    return (ll - bounds.xy) * float2(bounds.z,-bounds.w);
}

// Look up the satellite's apparent pixel for a point at physical altitude h.
// Use the real height here even if the user exaggerates the display height.
float2 apparent(float3 n, float h)
{
    float v = dot(n, Satellite);
    float k = display.w * h / (R * max(0.25, v - R / 42164.0));
    return geographic(normalize(n + k * (n * v - Satellite)));
}

float border(float2 uv)
{
    float2 d = min(uv, 1 - uv);
    return smoothstep(0,0.035,min(d.x, d.y));
}

// Continuous 3D value noise, anchored to the earth rather than to the camera.
float4 lattice(float4 q)
{
    uint4 a = asuint((int4)q);
    a = (a ^ (a >> 16)) * 0x7feb352d;
    a = (a ^ (a >> 15)) * 0x846ca68b;
    return float4(a ^ (a >> 16)) * (1.0 / 4294967296.0);
}
float noise(float3 p)
{
    float3 a = floor(p), b = frac(p);
    b = b*b*(3-2*b);
    float key = dot(a, float3(1,113,157));
    float4 q = key + float4(0,1,113,114);
    float4 v = lerp(lattice(q), lattice(q+157), b.z);
    float2 x = lerp(v.xz, v.yw, b.x);
    return lerp(x.x, x.y, b.y);
}

float3 sky(float3 ray)
{
    float a = dot(ray, normalize(eye.xyz));
    float horizon = -sqrt(saturate(1 - R*R/dot(eye.xyz,eye.xyz)));
    float glow = exp(-max(0, a - horizon) * 15);
    return float3(0.012,0.027,0.062) + float3(0.35,0.54,0.70) * glow;
}

float sunOcclusion(float3 n, float h, float lod, float offset)
{
    float sunCos = max(dot(n,light.xyz),0.32);
    // Account for the increased horizontal distance travelled by oblique light.
    float shift = (offset * eye.w) / (R * sunCos);
    float3 towardLight = normalize(n + shift * light.xyz);
    float2 uv = apparent(towardLight, h+offset);
    float4 f = Cloud.SampleLevel(LinearClamp, uv, lod);
    float delta = f.r * 20 - h;
    float depth = f.g * 12;
    float hit = smoothstep(-0.14,0.36,delta-offset) *
                (1-smoothstep(offset+depth, offset+depth+1.4, delta));
    return hit * f.a * border(uv);
}

static const float MaxTerrainKm = 4;
static const float TerrainScale = 3;
// RG stores a height up to 5 km. B gives land coverage. The base atlas remains visible outside the streamed area.
float demHeight(float4 sampleValue)
{
    return 5.0 * (sampleValue.r + sampleValue.g / 255.0);
}

float heightAt(float2 uv, float mip)
{
    return demHeight(TerrainMap.SampleLevel(LinearClamp,uv,mip)) * border(uv);
}

// Search along the ray from the outer terrain shell to sea level or the
// tangent point. A mountain may be in view even if the sea-level ray misses
// the DEM rectangle entirely. Only the final hit changes the map coordinates.
float terrainHit(inout float3 n, inout float2 uv, inout float2 demUV, float3 ray, float disc, float mip, float footprintKm)
{
    float scale = TerrainScale;
    float ceiling = MaxTerrainKm * scale;
    float outer = disc + ceiling * (2*R + ceiling);
    if (outer <= 0) return 0;
    float nearSea = sqrt(max(0,disc));
    float span = sqrt(outer) - nearSea;
    float above = max(0,-disc);
    float3 start = n * sqrt(R*R + above);
    float2 travel = (geographic(normalize(start - ray * span)) - uv) * (terrainBounds.zw / bounds.zw);
    if (any(max(demUV,demUV+travel) < -0.01) || any(min(demUV,demUV+travel) > 1.01)) return 0;

    // Interpolate the geographic projection through its midpoint to account
    // for curvature without evaluating atan2 and asin at every terrain sample.
    float2 mid = (geographic(normalize(start - ray * (span*0.5))) - uv) * (terrainBounds.zw / bounds.zw);
    float2 bend = 4*mid - 2*travel;
    bool moving = options.y < 100;
    float stepSize = rcp((moving ? 6 : 16) * scale);
    float minStep = min(stepSize, max(stepSize * 0.10, footprintKm / span));
    float top = 1, bottom = 1;
    // Compare squared radii relative to sea level to preserve metre precision.
    // Shorten the steps near a hillside to avoid skipping narrow, steep ridges.
    [loop] for (int j=0; j<=192; ++j)
    {
        float s = span * bottom;
        float h = heightAt(demUV + bottom * (travel + (1-bottom)*bend),mip) * scale;
        float clearance = above + s * (2*nearSea + s) - h * (2*R + h);
        if (clearance < 0) break;
        if (bottom <= 0 || j == 192) return 0;
        float dt = clearance / (2 * R * span * (1 + scale));
        float stride = moving ? stepSize : clamp(dt,minStep,stepSize);
        top = bottom;
        bottom = max(0, bottom - max(stride, bottom / (192 - j)));
    }
    int refinements = footprintKm < 0.035 ? 8 : 5;
    [loop] for (int k=0; k<refinements; ++k)
    {
        float t = (top + bottom) * 0.5;
        float s = span * t;
        float h = heightAt(demUV + t * (travel + (1-t)*bend),mip) * scale;
        if (above + s * (2*nearSea + s) < h * (2*R + h)) bottom = t;
        else top = t;
    }
    float s = span * bottom;
    float delta = above + s * (2*nearSea + s);
    n = normalize(start - ray * s);
    float2 hit = geographic(n);
    demUV += (hit - uv) * (terrainBounds.zw / bounds.zw);
    uv = hit;
    return delta / (sqrt(R*R + delta) + R);
}

float3 ground(float3 n, float3 ray, float disc, float lod, float groundFootprint, float footprintKm, inout float height, out float shore)
{
    shore = 0;
    float2 uv = geographic(n);
    float2 ll = bounds.xy + uv / float2(bounds.z,-bounds.w);
    float3 east = normalize(float3(-n.y,n.x,0));
    float3 north = cross(n,east);
    float2 kmPerDegree = 111.195 * float2(length(n.xy),1);
    float2 demUV = (ll - terrainBounds.xy) * float2(terrainBounds.z,-terrainBounds.w);
    float relief = 1;
    [branch] if (terrainBounds.z > 0)
    {
        uint w,h;
        TerrainMap.GetDimensions(w,h);
        float2 texel = 1.0 / float2(w,h);
        float2 cell = texel * kmPerDegree / terrainBounds.zw;
        float mip = max(0, log2(max(0.01,footprintKm/cell.x)) - 0.30);
        height = terrainHit(n,uv,demUV,ray,disc,mip,footprintKm);
        float scale = TerrainScale;
        float2 span = texel * exp2(mip);
        float4 here = TerrainMap.SampleLevel(LinearClamp,demUV,mip);
        float elevation = demHeight(here);
        float2 x = float2(span.x,0), y = float2(0,span.y);
        float2 slope = float2(heightAt(demUV+x,mip)-heightAt(demUV-x,mip),
                              heightAt(demUV-y,mip)-heightAt(demUV+y,mip)) / (2 * cell * exp2(mip));
        float3 normal = normalize(n - (east*slope.x + north*slope.y) * (1.28 * scale));
        float facing = dot(normal,light.xyz) - dot(n,light.xyz);
        float ridges = (elevation - demHeight(TerrainMap.SampleLevel(LinearClamp,demUV,mip+2.2)))
                     / max(0.065,cell.x * exp2(mip));
        relief = 1 + clamp(facing * 1.10 + ridges * 0.26,-0.42,0.46) * border(demUV) * here.b;
    }
    uint mapWidth, mapHeight;
    Surface.GetDimensions(mapWidth, mapHeight);
    float groundLod = max(0, log2(groundFootprint * mapWidth / options.w) - 0.58);
    float4 map = Surface.SampleLevel(LinearClamp, uv, groundLod);
    float4 neighbourhood = Surface.SampleLevel(LinearClamp, uv, groundLod+1.2);
    float inland = smoothstep(0.78,1,neighbourhood.a);
    map.rgb += clamp(map.rgb-neighbourhood.rgb, -0.075,0.075) * 0.72 * inland;
    if (ll.x < 0) ll.x += 360;
    float2 atlas = (ll-float2(70,79)) / float2(135,-95);
    float3 wide = Context.SampleLevel(LinearClamp,atlas,max(0,lod-2.4)).rgb;
    if (all(wide == 0)) wide=float3(0.034,0.089,0.147);
    wide = lerp(float3(0.034,0.089,0.147),wide,border(atlas));
    float3 rgb = lerp(wide,map.rgb,border(uv));
    float land = neighbourhood.a;
    float edge = saturate(4.0*land*(1-land));

    rgb *= relief;
    float outline = border(uv) * edge;
    rgb += outline * float3(0.12,0.18,0.18);
    float footprint = groundFootprint * mapWidth / options.w;
    float band = clamp(footprint,0.012,0.5);
    float fineLine = border(uv) * (1-smoothstep(0,band,abs(map.a-0.5)));
    shore = lerp(fineLine,smoothstep(0.38,0.97,outline),smoothstep(0.35,1,footprint));
    float shade = 0;
    if (light.w > 0 && options.x > 0)
    {
        float h0 = height / eye.w;
        shade = sunOcclusion(n,h0,lod+0.35,0.38) * 0.55
              + sunOcclusion(n,h0,lod+0.45,1.07) * 0.56
              + sunOcclusion(n,h0,lod+0.65,2.05) * 0.50
              + sunOcclusion(n,h0,lod+0.80,3.42) * 0.47
              + sunOcclusion(n,h0,lod+1.00,5.30) * 0.45
              + sunOcclusion(n,h0,lod+1.25,7.90) * 0.44
              + sunOcclusion(n,h0,lod+1.50,11.4) * 0.42;
    }
    float3 lit = rgb * (0.96 + 0.13 * saturate(dot(n,light.xyz)));
    lit *= 1 - float3(0.58,0.54,0.44)*light.w * saturate(shade * options.x);
    return lit;
}

float4 PSMain(float4 pixel : SV_Position) : SV_Target
{
    float2 xy = (pixel.xy * 2.0 - float2(right.w,up.w)) / up.w;
    float3 ray = normalize(forward.xyz + (xy.x * right.xyz - xy.y * up.xyz) * forward.w);
    float closest = -dot(eye.xyz,ray);
    float3 horizonColor = sky(ray);
    if (closest < 0) return float4(horizonColor,1);
    float d2 = dot(eye.xyz,eye.xyz) - closest*closest;
    float disc = R*R - d2;
    float start = max(0,(sqrt(max(0,d2))-R)/eye.w);
    float end = min(20.1,(length(eye.xyz)-R)/eye.w);
    float dist = closest - sqrt(max(0,disc));
    float3 n = normalize(eye.xyz + ray * dist);
    float kmPerPixel = max(0.003, 2 * forward.w * dist / up.w);
    float texelsPerKm = options.w * bounds.z / max(50,111.195 * length(n.xy));
    float lod = clamp(log2(texelsPerKm * kmPerPixel) - 0.38,0,4.5);
    float grazing = sqrt(max(0,disc))/R;
    float footprint = texelsPerKm * kmPerPixel * pow(max(0.02,grazing),-0.62);
    float3 base = horizonColor;
    float shore = 0;
    float groundHeight = 0;
    float surfaceDistance = dist;
    if (disc > 0 || (terrainBounds.z > 0 && start * eye.w < MaxTerrainKm * TerrainScale))
    {
        float3 surface = ground(n,ray,disc,lod,footprint,footprint/texelsPerKm,groundHeight,shore);
        float along = sqrt(max(0,disc + groundHeight*(2*R + groundHeight)));
        float visible = smoothstep(0,0.19,along / (R + groundHeight));
        if (groundHeight > 0)
        {
            surfaceDistance = closest - along;
            visible = lerp(1,visible,smoothstep(180,600,surfaceDistance));
        }
        base = lerp(horizonColor,surface,visible);
        shore *= visible;
    }
    float3 accumulated = 0;
    float trans = 1;
    float fadeDistance = surfaceDistance;
    if (start < end && options.x > 0)
    {
        int steps = (int)options.y;
        float jitter = frac(52.982 * frac(dot(pixel.xy,float2(0.06711056,0.00583715))));
        float previous = end;
        float range = end - start;
        float sunRim = pow(saturate(dot(ray,light.xyz)),4.0);
        [loop] for (int i=0; i<steps; ++i)
        {
            float h, distance, path, localLod;
            float pixelKm = kmPerPixel;
            float3 normal;
            {
                // Denser sampling at low altitude resolves thin decks over the sea.
                float t = (steps-1-i) / (float)steps;
                float next = start + range * t * (0.32 + 0.68*t);
                float dz = previous - next;
                h = lerp(next, previous, 0.18 + 0.64*jitter);
                if (h * eye.w < groundHeight) break;
                previous = next;
                float radial = R + h * eye.w;
                float along = sqrt(max(0,disc + h*eye.w*(R+radial)));
                distance = closest - along;
                normal = (eye.xyz + ray * distance) / radial;
                localLod = max(0, lod + log2(max(0.15,distance / max(1,dist))));
                path = dz * smoothstep(0.015,0.16,along/radial) / max(0.35, along/radial);
            }
            float2 uv = apparent(normal,h);
            float4 c = Cloud.SampleLevel(LinearClamp,uv,localLod);
            if (c.a < 0.015) continue;
            float top = c.r*20.0;
            float thickness = max(0.42,c.g*12.0);
            float z = 1 + (h-top)/thickness;
            if (z < -0.29 || z > 1.3) continue;
            float relief = display.z;
            float side = (1-smoothstep(0.50,0.95,z)) * (1-smoothstep(0.5,2.1,pixelKm));
            float4 interior = Cloud.SampleLevel(LinearClamp,uv,localLod+1.45);
            float contrast = clamp(c.b - interior.b,-0.23,0.23);
            c.b = lerp(c.b,interior.b,0.72*side);
            c.a = lerp(c.a,min(c.a*1.2,interior.a),0.64*side);
            // Earth-anchored lobes vary through the column. The cap displacement
            // is a small fraction of depth, limited to 450 m in physical space.
            float3 pos = normal * (R + h*3.6);
            float coarse = noise(pos*0.18) - 0.5;
            float mid = noise(pos*0.449+coarse*0.88) - 0.5;
            float fine = noise(pos*1.11+mid*1.2) - 0.5;
            float closeUp = 1-smoothstep(0.15,0.65,pixelKm);
            float micro = closeUp > 0 ? noise(pos*2.76+fine*1.15)-0.5 : 0;
            float strength = options.z * (1-0.36*saturate(localLod*0.75));
            float detail = (coarse*0.63+mid*0.48+fine*0.38+micro*0.24*closeUp) * strength;
            float crown = clamp((0.48*contrast + 0.38*detail)*relief,-0.21,0.21);
            float rel = z - crown * min(1,2.14/thickness);
            float profile = smoothstep(-0.09,0.30,rel) * (1-smoothstep(0.64,1.09,rel));
            float billow = (0.66*mid + 0.48*fine + 0.24*micro*closeUp) * side * strength;
            float column = saturate(c.a * (0.86 + 0.39*c.b + 1.22*detail + 1.28*billow + 0.40*contrast*relief));
            // Taper ragged edges, without injecting density in empty columns.
            column *= smoothstep(0.0,0.53,0.53+c.a*0.45-0.20*side+billow + 0.46*detail*relief);
            float tau = profile * column * (0.80+3.35*column) * options.x * border(uv);
            float optical = tau * path / thickness;
            if (optical < 0.0003) continue;
            float opacity = 1 - exp(-optical);
            float shadow = 0, slopeLight = 0, selfShade = 0;
            if (light.w > 0)
            {
                // Trace through neighbouring columns towards the sun. Filter
                // distant hits more widely to soften the far edges of shadows.
                shadow = 0.24 * sunOcclusion(normal,h,localLod,0.13)
                       + 0.27 * sunOcclusion(normal,h,localLod+0.18,0.39)
                       + 0.28 * sunOcclusion(normal,h,localLod+0.34,0.85)
                       + 0.26 * sunOcclusion(normal,h,localLod+0.55,1.70)
                       + 0.22 * sunOcclusion(normal,h,localLod+0.80,3.35)
                       + 0.18 * sunOcclusion(normal,h,localLod+1.15,6.00);
                // Directional derivative of the observed cloud cap. Fade out
                // the height term where a neighbouring column is empty.
                float reach = max(1.25,pixelKm*1.75);
                float2 delta = apparent(normalize(normal + light.xyz*(reach/R)),h) - uv;
                float4 front = Cloud.SampleLevel(LinearClamp,uv+delta,localLod+0.42);
                float4 back = Cloud.SampleLevel(LinearClamp,uv-delta,localLod+0.42);
                float gradient = (back.r-front.r)*20 * min(front.a,back.a) / reach;
                slopeLight = clamp(gradient*1.45 + (back.a-front.a)*0.78 + (back.b-front.b)*0.51,-1,1);
                float ahead = noise((pos + light.xyz*1.65)*0.18)-0.5;
                float nearEdgy = noise((pos + light.xyz*0.74)*0.449+coarse*0.88)-0.5;
                float small = noise((pos + light.xyz*0.32)*1.11 + mid*1.2)-0.5;
                selfShade = ((ahead-coarse)*0.68 + (nearEdgy-mid)*0.54 + (small-fine)*0.36) * strength;
            }
            float rim = smoothstep(0.45,0.95,rel) * (1-column) * (1-shadow*0.60);
            float sculpt = 0.41*slopeLight - 0.92*selfShade + 0.26*contrast + 0.15*rim;
            float sunlit = saturate(0.94 - (shadow*(0.68+0.18*relief) + 0.13*side - sculpt*relief)*light.w
                                    + 0.19*detail + 0.24*billow);
            float white = saturate(0.055+0.42*c.b+0.17*rel+0.305*sunlit+0.16*detail);
            float3 cloudColor = lerp(float3(0.385,0.50,0.65),float3(1.0,0.996,0.98),white);
            cloudColor *= 0.68 + 0.37*sunlit + 0.035*sunRim + 0.11*billow;
            cloudColor += float3(0.13,0.12,0.10) * relief * (sculpt*light.w + 0.75*contrast);
            cloudColor += 0.14 * (fine + 0.44*micro*closeUp) * strength * relief;
            float3 bright = max(0,cloudColor-0.86);
            cloudColor = min(cloudColor,0.86) + bright / (1 + 4.8*bright);
            float fraction = trans * opacity;
            accumulated += fraction * cloudColor;
            fadeDistance -= fraction*(surfaceDistance-distance);
            trans *= 1-opacity;
            if (trans < 0.008) break;
        }
    }
    float3 color = accumulated + trans * base;
    float haze = 1-exp(-max(fadeDistance-350,0)*0.000070);
    color = lerp(color,float3(0.48,0.675,0.82),haze);
    // A light keyline over dark storm clouds, blue-grey over bright cloud tops.
    float3 ink = lerp(float3(0.84,0.95,1),float3(0.06,0.21,0.32),
                      smoothstep(0.37,0.62,dot(color,float3(0.21,0.72,0.07))));
    color = lerp(color,ink,shore * (1-trans) * 0.40);
    return float4(saturate(color),1);
}

// One screen-aligned quad per visible city. Atlas colours are premultiplied.
Texture2D<float4> Names : register(t11);
cbuffer MapLabels : register(b3) { float4 nameRects[512]; }
struct PlaceVertex { float4 position : SV_Position; float2 uv : TEXCOORD0; };
PlaceVertex VSPlace(uint vertex : SV_VertexID, uint city : SV_InstanceID)
{
    float2 corner = float2(vertex & 1, vertex >> 1);
    float4 screen = nameRects[city*2], atlas = nameRects[city*2+1];
    PlaceVertex v;
    v.position = float4((screen.xy + corner * screen.zw) / float2(right.w, up.w)
                        * float2(2,-2) + float2(-1,1),0,1);
    v.uv = atlas.xy + corner * atlas.zw;
    return v;
}
float4 PSPlace(PlaceVertex v) : SV_Target
{
    return Names.Sample(LinearClamp, v.uv).bgra;
}
