namespace Win_JapanMap.Services;

internal readonly record struct AirportFilmEnvironment(
    bool Cloudy=false, bool Rain=false, bool Night=false, bool Twilight=false,
    double SunBearing=0, double? SeaBearing=null, double? CityBearing=null,
    (double East,double North)? Terminal=null, (double East,double North)? NextStand=null);

internal readonly record struct AirportFilmTarget(double East,double North,double Height,double Track);
