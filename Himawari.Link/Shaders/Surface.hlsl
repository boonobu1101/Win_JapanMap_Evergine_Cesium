// Include after declaring precipitation (t35) and linearClamp (s0).
// bounds = west, north, 1/(east-west), 1/(south-north).
float3 HimawariSurface(float3 surface, float2 lonlat, float metres, float light, float4 bounds, float strength, out float transmission)
{
    transmission = 1;
    [branch] if (strength > 0) {
        float2 st = (lonlat - bounds.xy) * bounds.zw;
        float2 wet = precipitation.Sample(linearClamp, st).rg;
        float intensity = wet.x + wet.y;
        if (intensity > 0 && abs(metres) > .01 && all(st >= 0) && all(st <= 1)) {
            float3 tint = lerp(float3(.06,.81,1),float3(.98,.995,1),wet.y/intensity);
            float amount = saturate(strength * (.43 + .26*intensity) * saturate(intensity / .19));
            transmission = 1-min(.88,amount);
            surface = lerp(surface, tint*(.65+.35*light), min(.88,amount));
        }
    }
    return surface;
}

float3 HimawariSurface(float3 surface, float2 lonlat, float metres, float light, float4 bounds, float strength)
{
    float transmission;
    return HimawariSurface(surface,lonlat,metres,light,bounds,strength,transmission);
}
