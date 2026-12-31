namespace CommonGeoRenderer.Native;

internal sealed partial class TerrainPass
{
    // Independent of the camera buffer at b0 and the per-pass buffers at b1-b5.
    internal const string AtmosphereShader = """
        cbuffer Atmosphere : register(b6) {
            float4 atmosphereSun;        // direction ENU, elevation in degrees
            float4 atmosphereDirect;     // RGB, daylight
            float4 atmosphereAmbient;    // RGB, surface lighting enabled
            float4 atmosphereRayleigh;   // RGB Rayleigh, Mie extinction (both per metre)
            float4 atmosphereOptics;     // anisotropy, height in metres, density, twilight
            float4 atmosphereHaze;       // configured haze RGB, scattering enabled
            float4 atmosphereUp;         // camera-local up ENU, geometric horizon sine
            float4 atmosphereForward;    // ray basis, fallback gradient enabled
            float4 atmosphereRight;      // ray basis, sun enabled
            float4 atmosphereScreenUp;   // ray basis, 1/target width
            float4 atmosphereFrame;      // 1/target height, sky brightness, azimuth, orthographic
            float4 atmosphereDisc;       // apparent sun direction, angular pixel size
            float4 atmosphereFactors;    // Mie density, haze illumination, solar glow, direct exposure
            float4 hazeRanges;           // terrain start, end and horizon distance in metres
        }

        float3 AtmosphereSunDirection() { return atmosphereSun.xyz; }
        bool AtmosphereLightingEnabled() { return atmosphereAmbient.w > 0; }

        float3 AtmosphereSurfaceLight(float3 normal, float3 legacyLight) {
            if (!AtmosphereLightingEnabled()) return legacyLight;
            float incidence = saturate(dot(normal, AtmosphereSunDirection()));
            float direct = .52 * incidence * atmosphereFactors.w;
            float3 ambient = lerp(float3(1, 1, 1), atmosphereAmbient.rgb, smoothstep(-13, -3, atmosphereSun.w));
            float3 light = .68 * ambient + direct * atmosphereDirect.rgb;
            return legacyLight * (light / (.68 + direct));
        }

        float2 AtmosphereScreenUv(float2 position) {
            return position * float2(atmosphereScreenUp.w, atmosphereFrame.x);
        }

        float3 AtmosphereRayFromUv(float2 uv) {
            float2 ndc = float2(2 * uv.x - 1, 1 - 2 * uv.y);
            return normalize(atmosphereForward.xyz + ndc.x * atmosphereRight.xyz + ndc.y * atmosphereScreenUp.xyz);
        }

        float3 AtmosphereRay(float2 position) {
            return AtmosphereRayFromUv(AtmosphereScreenUv(position));
        }

        float AtmosphereSunward(float cosine) {
            float toward = saturate(.5 + .5 * cosine);
            toward *= toward;
            return toward * toward;
        }

        // A broad band along the horizon plus a smaller aureole around the apparent disc.
        float SolarGlow(float3 ray) {
            float h = dot(ray, atmosphereUp.xyz) - atmosphereUp.w;
            float3 delta = ray - atmosphereDisc.xyz;
            float radius2 = dot(delta, delta);
            float band = (1 - smoothstep(.0, .24, abs(h))) * (1 - smoothstep(.0, .54, radius2));
            float aureole = 1 - smoothstep(.0, .048, radius2);
            return atmosphereFactors.z * (.61 * band + .39 * aureole);
        }

        float3 SolarSky(float3 color, float3 ray) {
            [branch] if (atmosphereFactors.z > 0) {
                float glow = SolarGlow(ray);
                float3 crimson = float3(1, .125, .075) * (.7 + .3 * atmosphereFrame.y);
                color = lerp(color, crimson, .72 * glow);
            }
            return color;
        }

        float3 AtmosphereHazeColor(float3 ray) {
            float directional = AtmosphereSunward(dot(ray, AtmosphereSunDirection()));
            float lowSun = 1 - smoothstep(1, 17, atmosphereSun.w);
            float warm = directional * lowSun * smoothstep(-11, -2, atmosphereSun.w);
            float3 tint = lerp(float3(.88, .91, .97), float3(.91, .53, .46), atmosphereOptics.w * .6);
            tint = lerp(tint, float3(1, .49, .25), warm * .68);
            return saturate(atmosphereHaze.rgb * tint * (atmosphereFrame.y * atmosphereFactors.y));
        }

        float HazeAmount(float3 delta) {
            return smoothstep(hazeRanges.x, hazeRanges.y, length(delta));
        }

        float3 AtmosphereHaze(float3 eyeToSurface, float3 legacySky) {
            if (atmosphereHaze.w == 0) return legacySky;
            float3 ray = eyeToSurface * rsqrt(max(dot(eyeToSurface, eyeToSurface), .01));
            return SolarSky(AtmosphereHazeColor(ray), ray);
        }

        """;
}
