using Win_JapanMap.Settings;
using static Win_JapanMap.Settings.AirportFilmMode;

namespace Win_JapanMap.Services;

// The draw for the approach is frozen before terrain preload. The stay draw is
// separate and uses aircraft that are still there when the approach finishes.
internal static class AirportFilmSelection
{
    internal static AirportFilmMode Approach(AirportTourSettings settings, AirportFilmEnvironment sky, Random random, TourHistory? history = null)
    {
        if (!settings.AirportApproachEnableBit) return Direct;
        var previous = settings.TourBalanceEnableBit && settings.AvoidRepeatedCameraEnableBit ? history?.LastEntry : null;
        AirportFilmMode? film = settings.AirportCinematicApproachEnableBit
            ? Draw(settings, sky, random, Horizontal, Bank, false, false, previous) : null;
        int Tickets(AirportFilmMode mode) => settings.Film(mode) is { EnableBit:true } option ? option.Weight : 0;
        int direct = Tickets(Direct), overhead = Tickets(Overhead);
        int cinematic = film.HasValue ? settings.AirportFilmApproachWeight : 0;
        int total = direct + overhead + cinematic;
        if (previous == Direct) TourHistory.ExcludeRepeat(ref total, ref direct);
        else if (previous == Overhead) TourHistory.ExcludeRepeat(ref total, ref overhead);
        else if (previous == film) TourHistory.ExcludeRepeat(ref total, ref cinematic);
        return TourWeights.Draw(random, (Direct, direct), (Overhead, overhead), (film ?? Direct, cinematic)) ?? Direct;
    }

    private static int Weight(AirportTourSettings settings, AirportFilmMode mode,
        AirportFilmEnvironment sky, bool traffic, bool departure)
    {
        var option = settings.Film(mode);
        if (!option.EnableBit || !Available(mode, sky, traffic, departure)) return 0;
        return option.Weight * (settings.AirportFilmPriorityEnableBit ? Priority(mode, sky, traffic) : 1);
    }

    internal static bool HasStay(AirportTourSettings settings, AirportFilmEnvironment sky,
        bool traffic, bool departure)
    {
        if (settings.FixedAirportEnableBit || settings.AirportOrbitEnableBit) return true;
        if (!settings.AirportCinematicStayEnableBit) return false;
        for (var mode = RunwayAlong; mode <= PullAway; mode++)
            if (Weight(settings, mode, sky, traffic, departure) > 0) return true;
        return false;
    }

    internal static (AirportFilmMode? Film, bool Orbit) Stay(AirportTourSettings settings, AirportFilmEnvironment sky,
        Random random, bool traffic, bool departure, TourHistory? history = null)
    {
        int fixedView = settings.FixedAirportEnableBit ? settings.FixedAirportWeight : 0;
        int orbit = settings.AirportOrbitEnableBit ? settings.AirportOrbitWeight : 0;
        int total = fixedView + orbit;
        Span<int> weights = stackalloc int[PullAway - RunwayAlong + 1];
        weights.Clear();
        if (settings.AirportCinematicStayEnableBit)
            for (var mode = RunwayAlong; mode <= PullAway; mode++)
                total += weights[mode - RunwayAlong] = Weight(settings, mode, sky, traffic, departure);
        if (total == 0) return default;
        if (settings.TourBalanceEnableBit && settings.AvoidRepeatedCameraEnableBit && history?.LastStay is {} last)
        {
            if (last.Film is {} film) TourHistory.ExcludeRepeat(ref total, ref weights[film - RunwayAlong]);
            else if (last.Orbit) TourHistory.ExcludeRepeat(ref total, ref orbit);
            else TourHistory.ExcludeRepeat(ref total, ref fixedView);
        }
        int ticket = random.Next(total);
        if ((ticket -= fixedView) < 0) return default;
        if ((ticket -= orbit) < 0) return (null,true);
        for (int i=0; i<weights.Length; i++)
            if ((ticket -= weights[i]) < 0) return (RunwayAlong+i,false);
        throw new InvalidOperationException("Invalid airport camera weights");
    }

    internal static bool Available(AirportFilmMode mode, AirportFilmEnvironment sky, bool traffic, bool departure) =>
        mode switch
        {
            Cloud => sky.Cloudy,
            City => sky.CityBearing.HasValue,
            Sea => sky.SeaBearing.HasValue,
            Terminal => sky.Terminal.HasValue,
            Tower => traffic,
            Departure => departure,
            _ => true
        };

    private static AirportFilmMode? Draw(AirportTourSettings settings, AirportFilmEnvironment sky,
        Random random, AirportFilmMode first, AirportFilmMode last, bool traffic, bool departure, AirportFilmMode? previous)
    {
        Span<int> weights = stackalloc int[(int)(last - first) + 1];
        int total = 0;
        for (var mode = first; mode <= last; mode++)
        {
            total += weights[mode - first] = Weight(settings, mode, sky, traffic, departure);
        }
        if (total == 0) return null;
        if (previous is {} modeToSkip && modeToSkip >= first && modeToSkip <= last)
            TourHistory.ExcludeRepeat(ref total, ref weights[modeToSkip - first]);
        int pick = random.Next(total);
        for (int i = 0; i < weights.Length; i++)
            if ((pick -= weights[i]) < 0) return first + i;
        return null;
    }

    private static int Priority(AirportFilmMode mode, AirportFilmEnvironment sky, bool traffic) => mode switch
    {
        Cloud or Tower or Departure => 4,
        Sea => sky.Twilight ? 5 : 3,
        Horizontal when sky.Twilight => 4,
        Landing when sky.Night => 4,
        LowOrbit when sky.Night || sky.Rain => 4,
        RunwayAlong when sky.Rain || traffic => 3,
        Horizontal or Spiral when !sky.Cloudy && !sky.Rain && !sky.Night => 2,
        _ => 1
    };
}
