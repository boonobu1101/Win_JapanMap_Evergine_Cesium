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
    private DateTimeOffset lastSolar = DateTimeOffset.MinValue;
    private double elevation;
    private Vector2 sunDirection;
    private TerrainView lastView;

    private void UpdateEmission(TerrainMesh mesh)
    {
        UploadGround(mesh.Lamps,mesh.LampGround);
        if (mesh.Emission == null) return;
        if (emission == null)
        {
            emission = Keep(device.CreateTexture2D<byte>(mesh.Emission,Format.R8G8B8A8_UNorm,width,width,1,1));
            dc.PSSetShaderResource(3,Keep(device.CreateShaderResourceView(emission)));
        }
        else dc.UpdateSubresource(mesh.Emission,emission,0,width*4);
    }

    public void Configure(FlightStyle style, DateTimeOffset time, double seconds)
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
        if (lastView != v || Math.Abs((time-lastSolar).TotalSeconds) >= 30)
        {
            lastSolar = time;
            lastView = v;
            (elevation,sunDirection)=FlightLighting.Sun(time,v.Latitude,v.Longitude);
            shadowDirty=true;
        }
        bool force = style.Night && style.ForceNight;
        float sun = force ? 0 : FlightLighting.Smooth((elevation+6)/26);
        float night = !style.Night ? 0 : force ? 1 : FlightLighting.Smooth((-.83-elevation)/5.17);
        float sky = force || style.Auto ? float.Lerp(style.NightSky,style.DaySky,sun) : style.Brightness;
        float gain = force || style.Auto ? float.Lerp(Math.Min(style.Gain,style.MinGain),style.Gain,sun) : style.Gain;
        constants[15].Y=style.BuildingWindows?1:0;
        constants[14] = new(sunDirection.X, sunDirection.Y, (float)Math.Max(.05,Math.Sin(elevation*Math.PI/180)),float.Lerp(.25f,1f,sun));
        constants[5] = new(Vector3.Clamp(style.Sky*sky,Vector3.Zero,Vector3.One),night);
        constants[6] = new(gain, style.Contrast,style.Saturation,1/Math.Max(.05f,style.Gamma));
        constants[7] = new(style.Darkness,style.City,style.Airport,style.Dimming);
        constants[8] = new(style.CitySpread,style.AirportSpread,FlightLighting.Flashes(seconds),size);
    }
}
