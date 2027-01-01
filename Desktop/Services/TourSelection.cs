using Win_AirMap.Models;
using Win_JapanMap.Settings;

namespace Win_JapanMap.Services;

// Only the two group weights participate in the first draw. The airport's
// actual stay camera is drawn on arrival, once local conditions are known.
internal readonly record struct TourSelection(AirportTourCameraMode Mode, LargeAircraftFollowPath? Follow = null)
{
    private static readonly AircraftShotKind[] Kinds = Enum.GetValues<AircraftShotKind>();
    private static int Tickets(AirportFilmOption option) => option.EnableBit ? option.Weight : 0;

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
