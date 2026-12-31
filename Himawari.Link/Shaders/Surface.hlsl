// Include after declaring precipitation (t35) and linearClamp (s0).
// bounds = west, north, 1/(east-west), 1/(south-north).
// style = strength, natural rain enabled, wide-view blend, apron reflection.
float3 WeatherSurface(float3 surface, float2 lonlat, float metres, float light, float4 bounds,
                      float4 style, float paved, float nightWeight, out float transmission, out float wetness)
{
    transmission = 1;
    wetness = 0;
    float strength = style.x;
    [branch] if (strength > 0) {
        float2 st = (lonlat - bounds.xy) * bounds.zw;
        float2 wet = precipitation.Sample(linearClamp, st).rg;
        float intensity = wet.x + wet.y;
        if (intensity <= 0 || any(st < 0) || any(st > 1)) return surface;
        bool land = abs(metres) > .01;
        [branch] if (style.y > 0 && wet.x > 0 && (land || paved > 0)) {
            // Preserve the underlying photo, relief and lighting. Radar values
            // are normalized intensities, not millimetres per hour.
            float rain = saturate(wet.x * strength);
            float cover = smoothstep(0,.13,rain);
            wetness = cover * (.18 + .82*sqrt(rain));
            float broad = style.z;
            float grey = dot(surface,float3(.299,.587,.114));
            surface = lerp(surface,grey.xxx,cover*(.10+.25*rain));
            surface *= 1-cover*(.10+.30*rain)*(1-.45*broad);
            float3 mist = lerp(float3(.32,.44,.56),float3(.34,.58,.76),broad);
            float haze = cover*(.05+.15*rain + broad*.10);
            surface = lerp(surface,mist*(.68+.32*light)*(1-.83*nightWeight),haze);
            transmission = 1-haze;
            // White snow keeps its existing transfer curve, including in mixed cells.
            intensity = wet.y;
        }
        if (intensity > 0 && land) {
            float3 tint = lerp(float3(.06,.81,1),float3(.98,.995,1),wet.y/intensity);
            float amount = saturate(strength * (.43 + .26*intensity) * saturate(intensity / .19));
            transmission *= 1-min(.88,amount);
            surface = lerp(surface, tint*(.65+.35*light), min(.88,amount));
        }
    }
    return surface;
}

float3 HimawariSurface(float3 surface, float2 lonlat, float metres, float light, float4 bounds, float strength, out float transmission)
{
    float wetness;
    return WeatherSurface(surface,lonlat,metres,light,bounds,float4(strength,0,0,0),0,0,transmission,wetness);
}

float3 HimawariSurface(float3 surface, float2 lonlat, float metres, float light, float4 bounds, float strength)
{
    float transmission;
    return HimawariSurface(surface,lonlat,metres,light,bounds,strength,transmission);
}
