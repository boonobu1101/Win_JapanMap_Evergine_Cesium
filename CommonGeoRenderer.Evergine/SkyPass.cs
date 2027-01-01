using System.Numerics;
using SharpGen.Runtime;
using Vortice.D3DCompiler;
using Vortice.Direct3D11;
using Vortice.DXGI;

namespace CommonGeoRenderer.Native;

internal sealed partial class TerrainPass
{
    private const string SkyFunctions = """
        Texture2D<float4> skyScatteringTexture : register(t21);
        SamplerState linearClamp : register(s0);
        cbuffer SkyScattering : register(b7) {
            float4 skyScattering; // reciprocal dimensions and enabled flag; zero when unbound
        }

        float AtmospherePath(float mu, float scaleHeight) {
            // Half-chord approximation of the density integral through a curved atmosphere.
            return 2 * scaleHeight / (sqrt(mu * mu + 2 * scaleHeight / 6371000) + mu);
        }

        float3 AtmosphereScattering(float3 ray) {
            float mu = max(0, dot(ray, atmosphereUp.xyz) - atmosphereUp.w);
            float horizon = 1 - smoothstep(0, .31, mu);
            float3 deepBlue = float3(.024, .039, .089);
            float haze = smoothstep(hazeRanges.x, hazeRanges.y, hazeRanges.z);
            [branch] if (DarkNight())
                return lerp(saturate(deepBlue * atmosphereFrame.y), NightHaze(), horizon * haze);
            float angular = dot(ray, AtmosphereSunDirection());
            float rayleighPhase = .75 * (1 + angular * angular);
            float rayleighPath = AtmospherePath(mu, 8000) * atmosphereOptics.z;
            float3 rayleighDepth = atmosphereRayleigh.rgb * rayleighPath;
            // Match the first-order extinction at low optical depth and saturate at high depth.
            float3 rayleigh = sqrt(saturate(rayleighDepth / (1 + .72 * rayleighDepth)));
            float3 blue = atmosphereHaze.rgb * lerp(rayleigh * float3(1.66, 1.53, 1.30) * sqrt(rayleighPhase),
                float3(.99, 1.04, 1.03), horizon * .62);
            float g = atmosphereOptics.x;
            float inversePhase = rsqrt(max(.01, 1 + g * g - 2 * g * angular));
            float miePhase = (1 - g * g) * inversePhase * inversePhase * inversePhase;
            float mieDepth = atmosphereRayleigh.w * AtmospherePath(mu, 1200) * atmosphereFactors.x;
            float mie = mieDepth * miePhase / (1 + .50 * mieDepth);
            float3 day = blue + atmosphereDirect.rgb * min(.16, mie * .055);
            float twilight = atmosphereOptics.w;
            float direction = AtmosphereSunward(angular);
            float3 purple = float3(.27, .20, .47) * (.52 + .48 * rayleighPhase);
            float3 baseColor = lerp(deepBlue, purple, twilight);
            baseColor = lerp(baseColor, day, atmosphereDirect.w);
            float warm = smoothstep(-7, .3, atmosphereSun.w) * (1 - smoothstep(1, 17, atmosphereSun.w));
            float3 amber = float3(1, .24, .075) * (.82 + .18 * atmosphereDirect.rgb);
            amber.g += .30 * smoothstep(0, 14, atmosphereSun.w);
            float3 sky = saturate(lerp(baseColor, amber, horizon * direction * warm * .90) * atmosphereFrame.y);
            return SolarSky(lerp(sky, AtmosphereHazeColor(ray), horizon * haze), ray);
        }

        bool AtmosphereScatteringEnabled() {
            return atmosphereHaze.w > 0 && atmosphereFrame.w == 0;
        }

        float3 AtmosphereBackground(float2 position, float3 legacySky, float3 ray) {
            [branch] if (AtmosphereScatteringEnabled()) {
                [branch] if (skyScattering.z > 0)
                    return skyScatteringTexture.SampleLevel(linearClamp, AtmosphereScreenUv(position), 0).rgb;
                return AtmosphereScattering(ray);
            }
            if (atmosphereForward.w == 0) return legacySky;
            float fraction = position.y * atmosphereFrame.x;
            float gradient = fraction < .52 ? lerp(1.18, 1, fraction / .52) : lerp(1, .68, (fraction - .52) / .48);
            return saturate(atmosphereHaze.rgb * atmosphereFrame.y * gradient);
        }
        """;

    private const string SkyShader = AtmosphereShader + SkyFunctions + """
        cbuffer Quality : register(b9) { float4 quality; }
        cbuffer Camera : register(b0) { float4 matrixRows[4]; float4 settings; float4 legacySky; float4 unusedRows[9]; float4 options; }

        float4 VS(uint id : SV_VertexID) : SV_Position {
            float2 corner = float2(id == 2 ? 3 : -1, id == 1 ? -3 : 1);
            return float4(corner, options.z < 0 ? 0 : 1, 1);
        }

        float4 ScatteringPS(float4 position : SV_Position) : SV_Target {
            return float4(AtmosphereScattering(AtmosphereRayFromUv(position.xy * skyScattering.xy)), 0);
        }

        [earlydepthstencil]
        float4 PS(float4 position : SV_Position) : SV_Target {
            float3 ray = 0;
            [branch] if ((skyScattering.z == 0 && AtmosphereScatteringEnabled()) || atmosphereRight.w > 0)
                ray = AtmosphereRay(position.xy);
            float3 rgb = AtmosphereBackground(position.xy, legacySky.rgb, ray);
            [branch] if (atmosphereRight.w > 0) {
                float3 delta = ray - atmosphereDisc.xyz;
                float radiusSquared = dot(delta, delta);
                float3 skyColor = rgb;
                [branch] if (radiusSquared < .057 * .057 && atmosphereFactors.z < 1) {
                    float radius = sqrt(radiusSquared);
                    float aa = atmosphereDisc.w;
                    float horizon = smoothstep(-aa, aa, dot(ray, atmosphereUp.xyz) - atmosphereUp.w);
                    float discRadius = max(.004653, solarPalette.z);
                    float disc = (1 - smoothstep(discRadius - aa, discRadius + aa, radius)) * horizon;
                    float halo = 1 - smoothstep(discRadius, .057, radius);
                    halo = halo * halo * .28 * horizon;
                    float3 light = lerp(atmosphereDirect.rgb, float3(1, .997, .973), 1 - atmosphereOptics.z);
                    rgb = lerp(saturate(rgb + light * halo), light, disc);
                }
                [branch] if (radiusSquared < .115 * .115 && atmosphereFactors.z > 0) {
                    float aa = atmosphereDisc.w;
                    float h = dot(ray, atmosphereUp.xyz) - atmosphereUp.w;
                    float y = h - solarPalette.y;
                    float r = solarPalette.z;
                    // Slight vertical flattening at low elevation. Keep a sharp
                    // antialiased limb and let the horizon occlude the disc.
                    float radius = sqrt(radiusSquared + y*y*.20);
                    float disc = (1-smoothstep(r-aa,r+aa,radius))*smoothstep(-aa,aa,h);
                    float3 rim = lerp(float3(1,.693,.162),float3(1,.815,.329),solarPalette.x);
                    float3 core = lerp(rim,float3(1,.974,.502),smoothstep(-.96,-.35,y/r));
                    core = lerp(core,float3(1,1,.995),smoothstep(.02,.71,y/r));
                    float light = 1-smoothstep(r,.115,radius);
                    float3 halo = lerp(skyColor,float3(1,.822,.331),.37*light*light);
                    float3 sun = lerp(halo,core,disc);
                    rgb = lerp(rgb,sun,atmosphereFactors.z);
                }
            }
            return float4(rgb, quality.y == 2 ? 1 : 0);
        }
        """;

    private ID3D11VertexShader? skyVertex;
    private ID3D11PixelShader? skyPixel;
    private ID3D11DepthStencilState? skyDepth;

    private const int SkyScatteringBufferSlot = 7;
    private const int SkyScatteringTextureSlot = 21;
    private const uint ScatteringDivisor = 8;
    private const uint MinimumScatteringWidth = 480;
    private const uint MinimumScatteringHeight = 270;
    private ID3D11PixelShader? scatteringPixel;
    private ID3D11RenderTargetView? scatteringTarget;
    private ID3D11ShaderResourceView? scatteringView;
    private ID3D11Buffer? scatteringScale;
    private uint scatteringWidth, scatteringHeight;
    private readonly Vector4[] lastScatteringInputs = new Vector4[AtmosphereVectorCount];
    private bool scatteringValid;
    private bool scatteringUnavailable;

    private bool UseSkyScattering() =>
        worldAtmosphere && !scatteringUnavailable &&
        size >= MinimumScatteringWidth * 2 && height >= MinimumScatteringHeight * 2 &&
        (scatteringView is not null || TryCreateSkyScattering());

    private bool TryCreateSkyScattering()
    {
        const Format format = Format.R16G16B16A16_Float;
        const FormatSupport required = FormatSupport.Texture2D | FormatSupport.ShaderSample | FormatSupport.RenderTarget;
        const int outOfMemory = unchecked((int)0x8007000E);
        ID3D11RenderTargetView? renderTarget = null;
        ID3D11ShaderResourceView? shaderResource = null;
        ID3D11PixelShader? pixelShader = null;
        ID3D11Buffer? scaleBuffer = null;
        try
        {
            if ((device.CheckFormatSupport(format) & required) != required)
            {
                scatteringUnavailable = true;
                return false;
            }

            scatteringWidth = Math.Max(MinimumScatteringWidth, (size + ScatteringDivisor - 1) / ScatteringDivisor);
            scatteringHeight = Math.Max(MinimumScatteringHeight, (height + ScatteringDivisor - 1) / ScatteringDivisor);
            using var texture = device.CreateTexture2D(new Texture2DDescription(format,
                scatteringWidth, scatteringHeight, 1, 1, BindFlags.RenderTarget | BindFlags.ShaderResource));
            renderTarget = device.CreateRenderTargetView(texture);
            shaderResource = device.CreateShaderResourceView(texture);
            pixelShader = device.CreatePixelShader(Compiler.Compile(SkyShader, "ScatteringPS", "Sky", "ps_5_0").Span);
            scaleBuffer = device.CreateBuffer(new[] {
                new Vector4(1f / scatteringWidth, 1f / scatteringHeight, 1, 0)
            }, BindFlags.ConstantBuffer, ResourceUsage.Immutable);

            scatteringTarget = Keep(renderTarget);
            scatteringPixel = Keep(pixelShader);
            scatteringScale = Keep(scaleBuffer);
            scatteringView = Keep(shaderResource);
            return true;
        }
        catch (SharpGenException error) when (error.ResultCode == Vortice.DXGI.ResultCode.Unsupported ||
            error.ResultCode.Code == outOfMemory)
        {
            scatteringUnavailable = true;
            return false;
        }
        finally
        {
            if (scatteringView is null)
            {
                scaleBuffer?.Dispose();
                pixelShader?.Dispose();
                shaderResource?.Dispose();
                renderTarget?.Dispose();
            }
        }
    }

    private void PrepareSkyScattering()
    {
        EnsureSkyPipeline();
        dc.PSSetConstantBuffer(SkyScatteringBufferSlot, scatteringScale);
        if (!scatteringValid || !atmosphereConstants.AsSpan().SequenceEqual(lastScatteringInputs))
        {
            // The target contains only the continuous sky field. Full-resolution
            // terrain/sky composition uses the existing depth test and terrain edge blend.
            dc.OMSetRenderTargets(scatteringTarget!, null);
            dc.RSSetViewport(0, 0, scatteringWidth, scatteringHeight);
            try
            {
                dc.VSSetShader(skyVertex);
                dc.PSSetShader(scatteringPixel);
                dc.Draw(3, 0);
            }
            finally
            {
                dc.OMSetRenderTargets(target, depth);
                dc.RSSetViewport(0, 0, SceneWidth, SceneHeight);
            }
            atmosphereConstants.CopyTo(lastScatteringInputs, 0);
            scatteringValid = true;
        }
        dc.PSSetShaderResource(SkyScatteringTextureSlot, scatteringView!);
    }

    private void EndSkyScattering()
    {
        if (!worldAtmosphere || scatteringView is null) return;
        dc.PSSetShaderResource(SkyScatteringTextureSlot, null!);
        dc.PSSetConstantBuffer(SkyScatteringBufferSlot, null);
    }

    private void EnsureSkyDepth() =>
        skyDepth ??= Keep(device.CreateDepthStencilState(new DepthStencilDescription
        {
            DepthEnable = true, DepthWriteMask = DepthWriteMask.Zero, DepthFunc = ComparisonFunction.Equal
        }));

    private void EnsureSkyPipeline()
    {
        if (skyVertex is not null) return;
        skyPixel = Keep(device.CreatePixelShader(Compiler.Compile(SkyShader, "PS", "Sky", "ps_5_0").Span));
        EnsureSkyDepth();
        skyVertex = Keep(device.CreateVertexShader(Compiler.Compile(SkyShader, "VS", "Sky", "vs_5_0").Span));
    }

    private void DrawSky()
    {
        if (!drawSky) return;
        EnsureSkyPipeline();
        dc.OMSetDepthStencilState(skyDepth, 0);
        dc.VSSetShader(skyVertex);
        dc.PSSetShader(skyPixel!);
        dc.Draw(3, 0);
        dc.OMSetDepthStencilState(SceneWriteDepth, 0);
    }
}
