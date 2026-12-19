namespace Win_AirMap.Models;

public enum AircraftDisplayState
{
    Ground,
    ArrivalCandidate,
    FinalApproach,
    LandingRoll,
    DepartureCandidate,
    TakeoffRoll,
    ClimbOut,
    // Retained only so previously recorded playback data remains readable.
    // Live aircraft classification no longer produces this state.
    GoAround,
    UnknownAirborne,
    FilteredOut
}
