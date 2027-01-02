using Win_AirMap.Models;
using Win_JapanMap.Settings;

namespace Win_JapanMap.Services;

// The ordinary draw uses the two group weights. The airport's
// actual stay camera is drawn on arrival, once local conditions are known.
internal readonly record struct TourSelection(AirportTourCameraMode Mode, LargeAircraftFollowPath? Follow = null)
{
    private static readonly AircraftShotKind[] Kinds = Enum.GetValues<AircraftShotKind>();
    private static int Tickets(AirportFilmOption option) => option.EnableBit ? option.Weight : 0;

    // One coin toss per planned cut, independent of group weights and number of alerts.
    // A camera must be available for each side; hard run limits still take precedence.
    internal static bool ChooseSpecial(AirportTourSettings settings, Random random, TourHistory history,
        bool airportAvailable, TourSelection? ordinary, TourSelection? special)
    {
        if (!settings.SpecialFlightSelectionEnableBit || !settings.AircraftGroup.EnableBit || special == null) return false;
        if (ordinary == null) return true;
        if (settings.TourBalanceEnableBit && settings.AirportGroup.EnableBit && airportAvailable)
        {
            if (history.AtAircraftLimit(settings)) return false;
            if (ordinary.Value.Mode == AirportTourCameraMode.Airport && history.AtAirportLimit(settings)) return true;
        }
        return random.Next(2) == 0;
    }

    internal static TourSelection? Draw(AirportTourSettings settings, Random random, bool airportAvailable,
        bool localAvailable, RenderedAircraft? large, SolarFollow? sun, TourHistory? history = null)
    {
        int airport = airportAvailable ? Tickets(settings.AirportGroup) : 0;
        int aircraft = Tickets(settings.AircraftGroup);
        int local = localAvailable && settings.AircraftOrbitEnableBit ? settings.AircraftOrbitWeight : 0;
        int normal = 0, fixedFollow = 0, solar = 0;
        Span<int> shots = stackalloc int[Kinds.Length];
        shots.Clear();
        int total = local;
        if (aircraft > 0 && large != null)
        {
            normal = Tickets(settings.NormalOrbit);
            fixedFollow = Tickets(settings.FixedFollow);
            if (sun is {} eventTime) solar = Tickets(eventTime.Rising ? settings.Sunrise : settings.Sunset);
            total += normal + fixedFollow + solar;
            for (int i=0; i<Kinds.Length; i++)
                total += shots[i] = Tickets(settings.Shot(Kinds[i]));
        }
        if (total == 0) aircraft = 0;
        if (airport + aircraft == 0) return null;
        if (!settings.TourBalanceEnableBit) history = null;
        if (history?.PickAirport(settings, random, airport, aircraft) ?? (random.Next(airport + aircraft) < airport))
            return new(AirportTourCameraMode.Airport);

        if (settings.AvoidRepeatedCameraEnableBit && history?.LastSelection is {} last)
        {
            if (last.Mode == AirportTourCameraMode.AircraftOrbit)
                TourHistory.ExcludeRepeat(ref total, ref local);
            else if (last.Mode == AirportTourCameraMode.LargeAircraftOrbit)
            {
                if (last.Follow is not {} path) TourHistory.ExcludeRepeat(ref total, ref normal);
                else if (path.Shot is {} shot) TourHistory.ExcludeRepeat(ref total, ref shots[(int)shot.Kind]);
                else if (path.Sun is {} previous)
                {
                    if (previous.Rising == sun?.Rising) TourHistory.ExcludeRepeat(ref total, ref solar);
                }
                else TourHistory.ExcludeRepeat(ref total, ref fixedFollow);
            }
        }

        int ticket = random.Next(total);
        if ((ticket -= local) < 0) return new(AirportTourCameraMode.AircraftOrbit);
        const AirportTourCameraMode mode = AirportTourCameraMode.LargeAircraftOrbit;
        if ((ticket -= normal) < 0) return new(mode);
        if ((ticket -= fixedFollow) < 0) return new(mode, LargeAircraftFollowPath.Fixed(random));
        if ((ticket -= solar) < 0) return new(mode, LargeAircraftFollowPath.Solar(random,sun!.Value));
        for (int i=0; i<Kinds.Length; i++)
            if ((ticket -= shots[i]) < 0)
                return new(mode, LargeAircraftFollowPath.Cinematic(random,large!.GroundSpeedKt ?? 0,
                    settings.LargeAircraftOrbitDistanceMeters,Kinds[i]));
        throw new InvalidOperationException("Invalid aircraft camera weights");
    }
}
