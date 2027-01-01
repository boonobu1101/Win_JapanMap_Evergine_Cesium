internal static partial class Program
{
    private readonly record struct Fix(double Time, double Lat, double Lon, float Alt, float Speed, float Track);
    private readonly record struct LandingFix(Fix Fix, bool Ground);
}
