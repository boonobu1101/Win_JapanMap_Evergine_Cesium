using CommonGeoRenderer;

namespace Win_JapanMap.Services;

// Filter only the aircraft heading used to orient the camera. The subject,
// the orbit choreography and the fixed geographic flyby anchor stay independent.
internal sealed class OrbitCameraHeading
{
    private double heading, velocity;

    internal void Reset(double track)
    {
        heading = double.IsFinite(track) ? track : 0;
        velocity = 0;
    }

    internal double Advance(double track, double deltaSeconds)
    {
        if (!double.IsFinite(track) || !double.IsFinite(deltaSeconds) || deltaSeconds <= 0) return heading;

        // Follow the short arc across north. Limit the input of a critically
        // damped spring so a single bad observation cannot whip the camera around.
        double error = AircraftSegment.Turn(heading, track);
        const double tolerance = .15;
        double offset = Math.Clamp(error - Math.Clamp(error, -tolerance, tolerance), -8, 8);
        const double omega = 2.6;
        double dt = Math.Min(deltaSeconds, .2);
        double decay = Math.Exp(-omega * dt);
        double transient = (velocity - omega * offset) * dt;
        heading += offset * (1 - decay) + transient * decay;
        velocity = (velocity - omega * transient) * decay;
        return heading;
    }
}
