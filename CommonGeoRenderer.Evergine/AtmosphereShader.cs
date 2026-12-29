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
            float4 atmosphereFactors;    // Mie density, haze illumination, range scale, direct exposure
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

        float3 AtmosphereHazeColor(float3 ray) {
            float directional = AtmosphereSunward(dot(ray, AtmosphereSunDirection()));
            float lowSun = 1 - smoothstep(1, 17, atmosphereSun.w);
            float warm = directional * lowSun * smoothstep(-11, -2, atmosphereSun.w);
            float3 tint = lerp(float3(.88, .91, .97), float3(.91, .53, .46), atmosphereOptics.w * .6);
            tint = lerp(tint, float3(1, .49, .25), warm * .68);
            return saturate(atmosphereHaze.rgb * tint * (atmosphereFrame.y * atmosphereFactors.y));
        }

        float AtmosphereViewRange(float3 ray, float range, float geographicMpp) {
            if (geographicMpp > 0) return range * length(ray.xy);
            float vertical = abs(dot(ray, atmosphereUp.xyz));
            return range * atmosphereFactors.z * lerp(1, .36, smoothstep(.10, .94, vertical));
        }

        float3 AtmosphereHaze(float3 eyeToSurface, float3 legacySky) {
            if (atmosphereHaze.w == 0) return legacySky;
            return AtmosphereHazeColor(eyeToSurface * rsqrt(max(dot(eyeToSurface, eyeToSurface), .01)));
        }

        float AtmosphereHazeDistance(float3 eyeToSurface, float legacyDistance, float geographicMpp) {
            if (atmosphereHaze.w == 0) return legacyDistance;
            float squaredRange = max(.01, dot(eyeToSurface, eyeToSurface));
            float inverseRange = rsqrt(squaredRange);
            return AtmosphereViewRange(eyeToSurface * inverseRange, squaredRange * inverseRange, geographicMpp);
        }

        float3 AtmosphereTerrainHaze(float3 surface, float3 eyeToSurface, float2 legacyOffset,
                float3 legacySky, float geographicMpp, float decay, float night) {
            float3 hazeColor = legacySky;
            float airDistance;
            [branch] if (atmosphereHaze.w > 0) {
                float squaredRange = max(.01, dot(eyeToSurface, eyeToSurface));
                float inverseRange = rsqrt(squaredRange);
                float3 ray = eyeToSurface * inverseRange;
                airDistance = AtmosphereViewRange(ray, squaredRange * inverseRange, geographicMpp);
                hazeColor = AtmosphereHazeColor(ray);
            } else {
                airDistance = length(legacyOffset);
            }
            float air = (1 - exp(-airDistance * decay)) * (1 - .78 * night);
            return lerp(surface, hazeColor, air);
        }
        """;
}
