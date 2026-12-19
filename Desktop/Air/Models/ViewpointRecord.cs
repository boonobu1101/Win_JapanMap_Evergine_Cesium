namespace Win_AirMap.Models;

public sealed class ViewpointRecord
{
    public double Latitude { get; set; }
    public double Longitude { get; set; }
    public double HeightMeters { get; set; }
    public double HeadingDeg { get; set; }
    public double PitchDeg { get; set; }
    public double RollDeg { get; set; }
}
