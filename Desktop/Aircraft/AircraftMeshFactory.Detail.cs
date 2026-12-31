using CommonGeoRenderer;

namespace Win_JapanMap.Aircraft;

public static partial class AircraftMeshFactory
{
    internal static partial class Detail
    {
        // Share the airframe across camera panes and paint / lighting settings. Only
        // the deployed gear requires its own vertex buffer, including on approach.
        internal static AircraftGeometry Geometry(string shape, bool highPrecision, bool gear)
        {
            var level = highPrecision ? AircraftMeshLevel.HighPrecision : AircraftMeshLevel.Detailed;
            if (!gear && TypeSpecificProfiles.TryGetValue(shape, out var profile) && profile.PropellerCode is { } code)
                gear = FixedPropellerGear(code);
            return gear && MobileGearFootprints.ContainsKey(shape)
                ? RunwayFollowGeometry(shape, level)
                : NativeGeometry(shape, false, level);
        }
    }
}
