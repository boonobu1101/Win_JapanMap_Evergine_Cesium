namespace Win_AirMap.Models;

// Supplemental display data only; never merged into live aircraft state or phase detection.
public sealed record AircraftLabelMetadata(string Origin, string Destination, string AircraftType, string Source);
