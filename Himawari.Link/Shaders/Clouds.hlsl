cbuffer CloudCamera : register(b10) {
    float4 eye, forward, right, up, bounds, parameters;
}
Texture2D<float4> field : register(t33);
Texture2D<float> depth : register(t34);
SamplerState linearClamp : register(s0);
struct Vertex { float4 position : SV_Position; float3 ray : TEXCOORD0; };

Vertex VS(uint id : SV_VertexID) {
    Vertex o;
    float2 xy = float2(id == 1 ? 3 : -1, id == 2 ? -3 : 1);
    o.position = float4(xy, 0, 1);
    o.ray = forward.xyz + right.xyz * xy.x + up.xyz * xy.y;
    return o;
}

float2 geographic(float3 p) {
    return bounds.xy + bounds.zw * float2(atan2(p.y, p.x), atan2(p.z * parameters.z, length(p.xy)));
}

float4 PS(Vertex v) : SV_Target {
    // Intersect the measured atmosphere, clipped by the actual terrain/building
    // depth. The perspective coefficients cover both normal and reverse Z.
    float R = parameters.w;
    float factor = length(v.ray);
    float3 dir = v.ray / factor;
    float b = dot(eye.xyz, dir);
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
    float footprint = max(1, parameters.y * (start + .5*span) / factor);
    float lod = log2(footprint);
    float grazing = 1 - smoothstep(.12,.75,abs(b + start) / R);
    float steps = 8 + 12 * grazing;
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
        float2 uv = lerp(a,c,t) + bend * (t*(1-t));
        float margin = .5 - max(abs(uv.x-.5), abs(uv.y-.5));
        if (margin <= 0) continue;
        float4 sample = field.SampleLevel(linearClamp, uv, lod);
        float3 pointOnRay = p + dir * (t*span);
        float h = length(pointOnRay) - R;
        float dh = max(80, dr * abs(dot(pointOnRay, dir)) / R);
        float top = sample.r * 20000;
        float bottom = max(0, top - max(180, sample.g * 12000));
        float high = min(h + dh*.5, top), low = max(h - dh*.5, bottom);
        float overlap = high - low;
        if (overlap <= 0 || sample.a <= 0) continue;
        float optical = sample.a * dr * overlap / (dh * max(600, top-bottom));
        float amount = (1 - exp2(-1.85 * optical)) * smoothstep(0, .04, margin);
        float relative = (.5 * (high + low) - bottom) / max(1,top-bottom);
        float light = saturate(.12 + .68 * sample.b + .23 * relative);
        float3 rgb = lerp(float3(.45,.55,.68),float3(1,.995,.98),light);
        rgb *= lerp(float3(1,1,1),float3(.22,.27,.36),forward.w);
        float alpha = (1-sum.a) * amount;
        sum += float4(rgb,1) * alpha;
        if (sum.a > .992) break;
    }
    return sum * eye.w;
}
