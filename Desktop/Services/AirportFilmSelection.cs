using Win_JapanMap.Settings;
using static Win_JapanMap.Settings.AirportFilmMode;

namespace Win_JapanMap.Services;

// The draw for the approach is frozen before terrain preload. The stay draw is
// separate and uses aircraft that are still there when the approach finishes.
internal static class AirportFilmSelection
{
    internal static AirportFilmMode Approach(AirportTourSettings settings, AirportFilmEnvironment sky, Random random)
    {
        if (!settings.AirportApproachEnableBit) return Direct;
        AirportFilmMode? film = settings.AirportCinematicApproachEnableBit
            ? Draw(settings, sky, random, Horizontal, Bank, false, false) : null;
        int Tickets(AirportFilmMode mode) => settings.Film(mode) is { EnableBit:true } option ? option.Weight : 0;
        return TourWeights.Draw(random, (Direct, Tickets(Direct)), (Overhead, Tickets(Overhead)),
            (film ?? Direct, film.HasValue ? settings.AirportFilmApproachWeight : 0)) ?? Direct;
    }

    internal static AirportFilmMode? Stay(AirportTourSettings settings, AirportFilmEnvironment sky,
        Random random, bool traffic, bool departure)
    {
        if (!settings.AirportCinematicStayEnableBit || random.Next(100) >= settings.AirportFilmStayPercent)
            return null;
        return Draw(settings, sky, random, RunwayAlong, PullAway, traffic, departure);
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
        Random random, AirportFilmMode first, AirportFilmMode last, bool traffic, bool departure)
    {
        Span<int> weights = stackalloc int[(int)(last - first) + 1];
        int total = 0;
        for (var mode = first; mode <= last; mode++)
        {
            var option = settings.Film(mode);
            if (option.EnableBit && Available(mode, sky, traffic, departure))
                total += option.Weight * (settings.AirportFilmPriorityEnableBit ? Priority(mode, sky, traffic) : 1);
            weights[mode - first] = total;
        }
        if (total == 0) return null;
        int pick = random.Next(total);
        for (int i = 0; i < weights.Length; i++)
            if (pick < weights[i]) return first + i;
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
