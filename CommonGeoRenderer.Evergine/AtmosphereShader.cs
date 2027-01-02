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
            float4 solarPalette;         // dawn fraction, apparent height above horizon, disc radius, reserved
            float4 hazeRanges;           // terrain start, end and horizon distance in metres, coastline visibility
        }

        float3 AtmosphereSunDirection() { return atmosphereSun.xyz; }
        bool AtmosphereLightingEnabled() { return atmosphereAmbient.w > 0; }

        float3 AtmosphereSurfaceLight(float3 normal, float3 legacyLight) {
            if (!AtmosphereLightingEnabled() || atmosphereSun.w <= -13) return legacyLight;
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

        // Use elevation relative to the dipped horizon, not screen Y. The
        // colour bands stay level as the camera descends and follows the aircraft.
        float SolarGlow(float3 ray) {
            float h = dot(ray, atmosphereUp.xyz) - atmosphereUp.w;
            float facing = smoothstep(.32,.96,dot(ray,atmosphereDisc.xyz));
            return atmosphereFactors.z * facing * (1-smoothstep(.365,.65,abs(h)));
        }

        float3 SolarSky(float3 color, float3 ray) {
            [branch] if (atmosphereFactors.z > 0) {
                float dawn = solarPalette.x;
                float h = dot(ray,atmosphereUp.xyz) - atmosphereUp.w;
                float3 delta = ray - atmosphereDisc.xyz;
                float d2 = dot(delta,delta);
                float rise = smoothstep(-.037,.07,solarPalette.y);
                float edge = smoothstep(.02,.42,d2);
                float3 horizon = lerp(float3(.99,.252,.219),float3(1,.405,.398),dawn);
                float3 amber = lerp(float3(1,.525,.144),float3(1,.641,.351),dawn);
                float3 gold = lerp(float3(1,.789,.395),float3(1,.847,.608),dawn);
                float3 upper = lerp(float3(.58,.288,.494),float3(.504,.526,.766),dawn);
                // At cruising altitude the sunlit layer subtends a smaller angle.
                float highView = smoothstep(400,9000,atmosphereOptics.y);
                float level = h*(1+1.18*highView) + .032*(rise-.5) - .055*edge;
                float3 band = lerp(horizon,amber,smoothstep(-.012,.175,level));
                band = lerp(band,gold,smoothstep(.115,.33,level));
                band = lerp(band,upper,smoothstep(lerp(.385,.275,highView),.555,level));
                // A cooler rose veil away from the sun and a gradual transition
                // into the shadow of the Earth below the visible horizon.
                float3 rose = lerp(float3(.69,.174,.292),float3(.82,.363,.566),dawn);
                band = lerp(band,rose,.48*edge*(1-smoothstep(.04,.26,h)));
                float3 shadow = lerp(float3(.345,.129,.256),float3(.416,.291,.482),dawn);
                band = lerp(band,shadow,smoothstep(.0,.17,-h));
                band = lerp(band,float3(1,.708,.287),.30*exp2(-34*d2));
                band *= (.85+.15*saturate(atmosphereFrame.y)) * (.84+.16*smoothstep(-.036,.008,solarPalette.y));
                color = lerp(color,band,SolarGlow(ray));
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

        // After twilight the directional and warm components are exactly zero.
        bool DarkNight() { return atmosphereSun.w <= -16 && atmosphereFactors.z == 0; }
        float3 NightHaze() {
            return saturate(atmosphereHaze.rgb * float3(.88,.91,.97) * (atmosphereFrame.y * atmosphereFactors.y));
        }

        float3 AtmosphereHaze(float3 eyeToSurface, float3 legacySky) {
            if (atmosphereHaze.w == 0) return legacySky;
            [branch] if (DarkNight()) return NightHaze();
            float3 ray = eyeToSurface * rsqrt(max(dot(eyeToSurface, eyeToSurface), .01));
            return SolarSky(AtmosphereHazeColor(ray), ray);
        }

        """;
}
