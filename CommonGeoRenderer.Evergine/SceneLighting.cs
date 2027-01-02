using System.Numerics;
using Vortice.Direct3D11;
using Vortice.DXGI;

namespace CommonGeoRenderer.Native;

public sealed partial class TileRenderer
{
    public FlightStyle Style { get; set; } = new();
    public Func<char,GlyphBitmap>? Rasterize { get; set; }
    public IReadOnlyList<MapPlace> Places {get;set;} = [];
    public DateTimeOffset? SolarTime { get; set; }
    public int Labels => terrain?.LabelCount ?? 0;
    public int Lights => terrain?.LightCount ?? 0;
    public int Segments => terrain?.TrailCount ?? 0;
}

internal sealed partial class TerrainPass
{
    public FlightStyle Style { get; private set; } = new();
    public Func<char,GlyphBitmap>? Rasterize { get; set; }
    private ID3D11Texture2D? emission;
    private ID3D11ShaderResourceView? emissionView;
    private RegionalLightMap? regionalSource;
    private ID3D11ShaderResourceView? regionalView;
    private DateTimeOffset lastSolar = DateTimeOffset.MinValue;
    private bool solarEffectsEnabled;
    private double elevation;
    private Vector2 sunDirection;
    private TerrainView lastView;

    private AtmosphereState solarAtmosphere;
    private float skyBrightness;
    private bool worldAtmosphere;
    private bool drawSky;

    internal const int AtmosphereRegister = 6;
    internal const int AtmosphereVectorCount = 15;
    private readonly Vector4[] atmosphereConstants = new Vector4[AtmosphereVectorCount];
    private ID3D11Buffer? atmosphereBuffer;
    private (Matrix4x4 Matrix, Vector3 Eye)? atmosphereCamera;
    private (Vector3 Forward, Vector3 Right, Vector3 Up) atmosphereRay;
    private Vector4 localHorizon;
    private float atmosphericHeight, atmosphericDensity, mieDensity;
    private float daylight, hazeIllumination, directExposure, refractionAtSeaLevel, solarGlow;

    private static Vector4 CameraSkyHorizon(Vector3 eye, out float altitude)
    {
        // The mesh origin is tangent to the Earth. Recover radial height and
        // the local vertical even when the camera is far from that origin.
        const float radius = AtmosphereState.PlanetRadiusMetres;
        var relative = eye + new Vector3(0, 0, radius);
        float lateralCorrection = (eye.X * eye.X + eye.Y * eye.Y) / (relative.Length() + relative.Z);
        altitude = Math.Max(0, eye.Z + lateralCorrection);
        float sine = -MathF.Sqrt(altitude * (2 * radius + altitude)) / (radius + altitude);
        return new(Vector3.Normalize(relative), sine);
    }

    private void BindAtmosphere(Matrix4x4 matrix, Vector3 eye)
    {
        float coast = CoastVisibility(eye);
        drawSky = Style.Atmosphere;
        solarGlow = 0;
        if (!drawSky)
        {
            // Distance fading remains active when solar scattering is disabled.
            Span<Vector4> legacy = stackalloc Vector4[AtmosphereVectorCount];
            legacy.Clear();
            legacy[^1] = new(Style.TerrainHaze, 0, coast);
            UploadAtmosphere(legacy);
            return;
        }
        if (atmosphereCamera != (matrix, eye))
        {
            atmosphereCamera = (matrix, eye);
            var right = new Vector3(matrix.M11, matrix.M21, matrix.M31);
            var up = new Vector3(matrix.M12, matrix.M22, matrix.M32);
            var forward = new Vector3(matrix.M14, matrix.M24, matrix.M34);
            if (forward.LengthSquared() < 1e-8f)
                atmosphereRay = (Vector3.Normalize(Vector3.Cross(up, right)), Vector3.Zero, Vector3.Zero);
            else
                atmosphereRay = (forward, right / right.LengthSquared(), up / up.LengthSquared());

            localHorizon = CameraSkyHorizon(eye, out atmosphericHeight);
            atmosphericDensity = MathF.Exp(-atmosphericHeight / AtmosphereState.RayleighScaleHeightMetres);
            mieDensity = MathF.Exp(-atmosphericHeight / AtmosphereState.MieScaleHeightMetres);
        }

        var cameraUp = new Vector3(localHorizon.X, localHorizon.Y, localHorizon.Z);
        bool sunVisible = worldAtmosphere &&
            Vector3.Dot(solarAtmosphere.SunDirection, cameraUp) > localHorizon.W - .07f;
        // Apply the near-horizon component of standard astronomical refraction.
        var apparent = sunVisible
            ? new Vector4(Vector3.Normalize(solarAtmosphere.SunDirection + cameraUp * (refractionAtSeaLevel * atmosphericDensity)),
                Math.Max(.00005f, 1.2f * atmosphereRay.Up.Length() / height))
            : Vector4.Zero;
        // Use the horizon seen from the camera, including its dip at cruising altitude.
        // Peak colour at the crossing, then ease back to the ordinary daytime palette.
        Vector4 palette = default;
        if (solarEffectsEnabled && sunVisible)
        {
            float offset = Vector3.Dot(new Vector3(apparent.X, apparent.Y, apparent.Z), cameraUp) - localHorizon.W;
            solarGlow = FlightLighting.Smooth((offset + .095f) / .073f)
                * (1 - FlightLighting.Smooth((offset - .052f) / .115f));
            // The east component of the solar direction distinguishes dawn
            // from dusk even when the playback clock crosses midnight.
            float dawn = FlightLighting.Smooth((sunDirection.X + .12f) / .24f);
            palette = new(dawn, offset, .029f, 0);
        }
        Span<Vector4> next = stackalloc Vector4[AtmosphereVectorCount]
        {
            new(solarAtmosphere.SunDirection, solarAtmosphere.SunElevationDegrees),
            new(solarAtmosphere.Sunlight, daylight),
            new(solarAtmosphere.AmbientLight, worldAtmosphere ? 1 : 0),
            new(solarAtmosphere.RayleighScattering, solarAtmosphere.MieScattering),
            new(solarAtmosphere.MieAnisotropy, atmosphericHeight, atmosphericDensity, solarAtmosphere.Twilight),
            new(Style.Sky, worldAtmosphere ? 1 : 0),
            localHorizon,
            new(atmosphereRay.Forward, 1),
            new(atmosphereRay.Right, sunVisible ? 1 : 0),
            new(atmosphereRay.Up, 1f / SceneWidth),
            new(1f / SceneHeight, skyBrightness, solarAtmosphere.SunAzimuthDegrees, 0),
            apparent,
            new(mieDensity, hazeIllumination, solarGlow, directExposure),
            palette,
            new(Style.TerrainHaze, -localHorizon.W * (AtmosphereState.PlanetRadiusMetres + atmosphericHeight), coast)
        };
        UploadAtmosphere(next);
    }

    private void UploadAtmosphere(scoped ReadOnlySpan<Vector4> next)
    {
        if (atmosphereBuffer is null)
        {
            next.CopyTo(atmosphereConstants);
            atmosphereBuffer = Keep(device.CreateBuffer(atmosphereConstants, BindFlags.ConstantBuffer));
        }
        else if (!next.SequenceEqual(atmosphereConstants))
        {
            next.CopyTo(atmosphereConstants);
            dc.UpdateSubresource(atmosphereConstants, atmosphereBuffer);
        }
        dc.VSSetConstantBuffer(AtmosphereRegister, atmosphereBuffer);
        dc.PSSetConstantBuffer(AtmosphereRegister, atmosphereBuffer);
    }

    private void UpdateEmission(TerrainMesh mesh)
    {
        var regional = mesh.RegionalLights;
        constants[15].W = regional == null ? 0 : mesh.View.Level;
        if (regional != null && !ReferenceEquals(regional, regionalSource))
        {
            uint w = (uint)regional.Width, h = (uint)regional.Height;
            if (regional.Intensity.Length != checked(regional.Width * regional.Height)) throw new ArgumentException(nameof(mesh));
            using var texture = device.CreateTexture2D(PhotoDescription(Format.R8_UNorm, w, h, true));
            dc.UpdateSubresource(regional.Intensity, texture, 0, w);
            regionalView?.Dispose();
            regionalView = device.CreateShaderResourceView(texture);
            dc.GenerateMips(regionalView);
            regionalSource = regional;
        }
        dc.PSSetShaderResource(24, regional == null ? null! : regionalView!);
        UploadGround(mesh.Lamps,mesh.LampGround);
        if (mesh.Emission != null)
        {
            if (emission == null)
            {
                emission = Keep(device.CreateTexture2D<byte>(mesh.Emission,Format.R8G8B8A8_UNorm,width,width,1,1));
                emissionView = Keep(device.CreateShaderResourceView(emission));
            }
            else dc.UpdateSubresource(mesh.Emission,emission,0,width*4);
        }
        dc.PSSetShaderResource(3, mesh.Emission == null ? null! : emissionView!);
    }

    public void Configure(FlightStyle style, DateTimeOffset time, double seconds, bool solarEffects = true)
    {
        if (Style != style)
        {
            float warm=style.Temperature*.0022f,magenta=style.Tint*.0018f;
            constants[13]=new(MathF.Exp(warm+magenta*.5f),MathF.Exp(-magenta),
                MathF.Exp(-warm+magenta*.5f),style.Imagery?1:0);
            Style = style;
            dirtyAircraft = true;
        }
        var v = surface.View;
        if (solarEffectsEnabled != solarEffects || lastView != v || Math.Abs((time-lastSolar).TotalSeconds) >= 30
            || (style.Atmosphere && !solarAtmosphere.Enabled))
        {
            if (solarEffectsEnabled != solarEffects) InvalidateBackground();
            solarEffectsEnabled = solarEffects;
            lastSolar = time;
            lastView = v;
            (elevation,sunDirection)=FlightLighting.Sun(time,v.Latitude,v.Longitude);
            solarAtmosphere = default;
            if (style.Atmosphere)
            {
                solarAtmosphere = AtmosphereState.FromSun(elevation, sunDirection, 0, Vector3.Zero, true);
                daylight = FlightLighting.Smooth((elevation + 10) / 20);
                // Manual background brightness still scales the airlight of a naturally dark sky.
                hazeIllumination = float.Lerp(.10f, 1, Math.Max(daylight, .45f * solarAtmosphere.Twilight));
                directExposure = FlightLighting.Smooth((elevation + 2) / 3);
                refractionAtSeaLevel = .57f * MathF.PI / 180 * (1 - FlightLighting.Smooth(elevation / 5));
            }
            shadowDirty=true;
        }
        bool force = style.Night && style.ForceNight;
        // Forced night keeps the configured night sky gradient without a daytime sun.
        worldAtmosphere = style.Atmosphere && !force;
        float sun = force ? 0 : FlightLighting.Smooth((elevation+6)/26);
        float night = !style.Night ? 0 : force ? 1 : FlightLighting.Smooth((-.83-elevation)/5.17);
        skyBrightness = force || style.Auto ? float.Lerp(style.NightSky,style.DaySky,sun) : style.Brightness;
        float gain = force || style.Auto ? float.Lerp(Math.Min(style.Gain,style.MinGain),style.Gain,sun) : style.Gain;
        constants[15].Y=style.BuildingWindows?1:0;
        constants[14] = new(sunDirection.X, sunDirection.Y, (float)Math.Max(.05,Math.Sin(elevation*Math.PI/180)),float.Lerp(.25f,1f,sun));
        constants[5] = new(Vector3.Clamp(style.Sky*skyBrightness,Vector3.Zero,Vector3.One),night);
        constants[6] = new(gain, style.Contrast,style.Saturation,1/Math.Max(.05f,style.Gamma));
        constants[7] = new(style.Darkness,style.City,style.Airport,style.Dimming);
        constants[8] = new(style.CitySpread,style.AirportSpread,FlightLighting.Flashes(seconds),size);
    }
}
