using Win_JapanMap.Settings;

namespace Win_JapanMap.Services;

// Only committed automatic visits advance the counters. A planned stop can be
// discarded, or retried several times while the terrain is loading.
internal sealed class TourHistory
{
    private int run; // positive for airports, negative for aircraft
    private double deficit;
    private double previousTarget;
    internal TourSelection? LastSelection { get; private set; }
    internal AirportFilmMode? LastEntry { get; private set; }
    internal (AirportFilmMode? Film, bool Orbit)? LastStay { get; private set; }

    internal void Reset()
    {
        run = 0;
        deficit = previousTarget = 0;
        LastSelection = null;
        LastEntry = null;
        LastStay = null;
    }

    private static double Target(AirportTourSettings settings)
    {
        if (!settings.CorrectTourRatioEnableBit || !settings.AirportGroup.EnableBit ||
            !settings.AircraftGroup.EnableBit) return 0;
        double a = settings.AirportGroup.Weight;
        // Between two aircraft runs there must be at least one airport, and vice versa.
        return Math.Clamp(a / (a + settings.AircraftGroup.Weight),
            1d / (1 + settings.MaxConsecutiveAircraft),
            settings.MaxConsecutiveAirports / (1d + settings.MaxConsecutiveAirports));
    }

    internal bool AtAircraftLimit(AirportTourSettings settings) => run <= -settings.MaxConsecutiveAircraft;
    internal bool AtAirportLimit(AirportTourSettings settings) => run >= settings.MaxConsecutiveAirports;

    internal bool PickAirport(AirportTourSettings settings, Random random, int airport, int aircraft)
    {
        if (airport == 0 || aircraft == 0) return airport > 0;
        if (AtAirportLimit(settings)) return false;
        if (AtAircraftLimit(settings)) return true;
        if (!settings.CorrectTourRatioEnableBit) return random.Next(airport + aircraft) < airport;
        double target = Target(settings);
        double correction = previousTarget == target ? deficit : 0;
        return random.NextDouble() < Math.Clamp(target + correction, 0, 1);
    }

    internal void Record(AirportTourSettings settings, TourSelection choice, AirportFilmMode? entry = null,
        (AirportFilmMode? Film, bool Orbit)? stay = null)
    {
        if (!settings.TourBalanceEnableBit) { Reset(); return; }
        bool airport = choice.Mode == AirportTourCameraMode.Airport;
        run = airport ? Math.Max(run, 0) + 1 : Math.Min(run, 0) - 1;
        LastSelection = choice;
        LastEntry = airport ? entry : null;
        LastStay = airport ? stay : null;
        double target = Target(settings);
        if (target != previousTarget || target == 0) deficit = 0;
        previousTarget = target;
        // Bound catch-up after a long gap with no eligible aircraft.
        if (target > 0) deficit = Math.Clamp(deficit + target - (airport ? 1 : 0), -2, 2);
    }

    internal static void ExcludeRepeat(ref int total, ref int weight)
    {
        if (weight >= total) return;
        total -= weight;
        weight = 0;
    }
}
