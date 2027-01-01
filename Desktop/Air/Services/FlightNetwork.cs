namespace Win_AirMap.Services;

// A small residual MLP. Units at the boundary are degrees, feet, knots and seconds.
// Output velocities are in the current aircraft's forward/right axes and feet/sec.
internal sealed class FlightNetwork(float[] weights)
{
    internal const int Inputs = 10, Hidden = 12, Outputs = 3;
    internal const int OutputStart = (Inputs + 1) * Hidden;
    internal const int Count = OutputStart + (Hidden + 1) * Outputs;
    internal const double MetresPerKnot = 1852d / 3600;
    internal readonly record struct Point(double Lat, double Lon, double Alt, double Speed, double Track);

    internal static (double Forward, double Right) Relative(Point current, Point other)
    {
        double north = (other.Lat - current.Lat) * 111195;
        double east = (other.Lon - current.Lon) * 111195 * Math.Cos(current.Lat * Math.PI / 180);
        var (sin, cos) = Math.SinCos(current.Track * Math.PI / 180);
        return (north*cos + east*sin, east*cos - north*sin);
    }

    internal static void Features(Point previous, Point current, double interval, double horizon, Span<float> x)
    {
        var (f, r) = Relative(current, previous);
        double speed = current.Speed * MetresPerKnot;
        double turn = Math.IEEERemainder(current.Track - previous.Track, 360) / interval;
        x[0] = (float)(speed / 140 - 1);
        x[1] = (float)(current.Alt / 20000 - 1);
        x[2] = (float)((current.Speed - previous.Speed) / interval / 2);
        x[3] = (float)((current.Alt - previous.Alt) / interval / 25);
        x[4] = (float)(turn / 2);
        x[5] = (float)((-f / interval - speed) / 15);
        x[6] = (float)(-r / interval / 12);
        x[7] = (float)(horizon / 15 - 1);
        x[8] = (float)(turn * horizon / 30);
        x[9] = (float)(interval / 6 - 1);
        for (int i=0;i<Inputs;i++) x[i] = Math.Clamp(x[i], -2, 2);
    }

    internal void Evaluate(ReadOnlySpan<float> x, Span<float> h, Span<float> y)
    {
        int k=0;
        for (int j=0;j<Hidden;j++)
        {
            float a=weights[k++];
            for (int i=0;i<Inputs;i++) a+=x[i]*weights[k++];
            h[j]=a/(1+Math.Abs(a));
        }
        for (int j=0;j<Outputs;j++)
        {
            float a=weights[k++];
            for (int i=0;i<Hidden;i++) a+=h[i]*weights[k++];
            y[j]=a;
        }
    }

    internal (double Forward, double Right, double Climb) Predict(Point previous, Point current,
        double interval, double horizon, double mix)
    {
        Span<float> x=stackalloc float[Inputs], h=stackalloc float[Hidden], y=stackalloc float[Outputs];
        Features(previous,current,interval,horizon,x);
        Evaluate(x,h,y);
        double speed=current.Speed*MetresPerKnot;
        double maxChange=Math.Min(50, speed*.35);
        double climb=Math.Clamp((current.Alt-previous.Alt)/interval,-80,80);
        return (speed+mix*Math.Clamp(y[0]*15,-maxChange,maxChange),
            mix*Math.Clamp(y[1]*15,-maxChange,maxChange),double.Lerp(climb,Math.Clamp(y[2]*25,-80,80),mix));
    }
}
