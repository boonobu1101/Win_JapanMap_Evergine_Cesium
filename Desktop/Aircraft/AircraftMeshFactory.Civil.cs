namespace Win_JapanMap.Aircraft;

public static partial class AircraftMeshFactory
{
    private enum AirlinerFamily { None, B737Classic, B737NG, B737Max, A320, EJet, B757, B767, A300, A330 }

    // Keep resolver, airframe and gear in one catalogue. Building profiles is
    // cheap; the actual mesh is created only when that variant is first seen.
    private sealed record CivilType(string Key, AircraftShapeProfile Shape, GearFootprint Gear);

    private static class CivilFleet
    {
        internal static readonly Dictionary<string, CivilType> Types = Create();

        private static Dictionary<string, CivilType> Create()
        {
            var fleet = new Dictionary<string, CivilType>(StringComparer.OrdinalIgnoreCase);
            void Add(string code, string key, AircraftShapeProfile shape, GearFootprint gear) =>
                fleet.Add(code, new(key, shape, gear));

            // Metres, rounded from the airport planning drawings. The cabin
            // stretches while the wing, tail and nose retain their own dimensions.
            // Boeing ACAP D6-58325-6/-7, D6-38A004, D6-58327, D6-58328 sections 2.2, 2.7.
            // Airbus AC 2-2-0 / 2-7-0 and Embraer APM 2.2. Representative exits,
            // engine installations and winglets where operators have a choice.
            Add("B732", "b737-200", new(30.53f, 28.35f, 3.76f, 4.95f, -.74f, -1.90f, -3.36f,
                10.97f, 7.99f, 2f, 4.83f, .80f, 5.95f, WingtipStyle.Classic,
                Airliner: AirlinerFamily.B737Classic, CabinWindowCount: 26, Entries: [4.98f, 13.6f, 23.24f]),
                new(5.23f, 1.02f, .65f, .82f, NoseOffset: 3.96f, Wheelbase: 11.38f, GroundY: -1.05f));

            void SevenThree(string code, string key, bool max, float length, float wheelbase, int windows, float[] exits)
            {
                Add(code, key, new(length, max ? 35.92f : 35.79f, 3.76f, 5.63f, -.83f, -3.28f, -4.68f,
                    14.35f, max ? 9.16f : 9.36f, max ? 5.15f : 5f, max ? 4.82f : 4.83f,
                    max ? 1.16f : 1.04f, max ? 4.95f : 4.55f, max ? WingtipStyle.Split : WingtipStyle.Blended,
                    Airliner: max ? AirlinerFamily.B737Max : AirlinerFamily.B737NG, CabinWindowCount: windows,
                    Entries: exits), new(5.72f, 1.13f, .69f, .86f, NoseOffset: 4.09f, Wheelbase: wheelbase, GroundY: -1.10f));
            }
            SevenThree("B736","b737-600",false,31.24f,11.07f,27,[5.03f,13.05f,23.65f]);
            SevenThree("B737","b737-700",false,33.63f,12.60f,30,[5.03f,14.18f,26.04f]);
            SevenThree("B738","b737-800",false,39.47f,15.60f,38,[5.03f,16.71f,17.68f,31.88f]);
            SevenThree("B739","b737-900",false,42.11f,17.17f,42,[5.03f,18.29f,19.25f,26.70f,34.52f]);
            SevenThree("B37M","b737-max7",true,35.56f,13.57f,33,[5.03f,14.48f,15.44f,27.97f]);
            SevenThree("B38M","b737-max8",true,39.47f,15.60f,38,[5.03f,16.71f,17.68f,31.88f]);
            SevenThree("B39M","b737-max9",true,42.11f,17.17f,42,[5.03f,18.29f,19.25f,26.70f,34.52f]);
            SevenThree("B3XM","b737-max10",true,43.79f,18.18f,44,[5.03f,19.30f,20.27f,28.06f,36.20f]);

            void AirbusSingle(string code, string key, bool neo, float length, float wheelbase, int windows, float[] exits)
            {
                bool sharklet = neo || code == "A321";
                Add(code, key, new(length, sharklet ? 35.8f : 34.1f, 3.95f, 6.60f, .62f,
                    sharklet ? -1.15f : -1.30f, sharklet ? -2.70f : -2.93f,
                    12.45f, code == "A318" ? 9.30f : 8.53f, neo ? 6.25f : 6.45f, 5.75f,
                    neo ? 1.19f : 1.05f, neo ? 4.65f : 3.82f, sharklet ? WingtipStyle.Sharklet : WingtipStyle.Fence,
                    CockpitWindows: CockpitWindowStyle.Airbus, Airliner: AirlinerFamily.A320, Neo: neo,
                    CabinWindowCount: windows, Entries: exits),
                    new(7.59f, length > 40 ? 1.27f : 1.17f, .76f, .93f, NoseOffset: 5.07f,
                        Wheelbase: wheelbase, GroundY: -1.39f));
            }
            AirbusSingle("A318","a318",false,31.44f,10.25f,27,[5.04f,12.10f,23.44f]);
            AirbusSingle("A319","a319ceo",false,33.84f,11.04f,31,[5.04f,13.68f,25.81f]);
            AirbusSingle("A19N","a319neo",true,33.84f,11.04f,31,[5.04f,12.83f,13.68f,25.81f]);
            AirbusSingle("A320","a320ceo",false,37.57f,12.64f,37,[5.04f,14.43f,15.28f,29.53f]);
            AirbusSingle("A20N","a320neo",true,37.57f,12.64f,37,[5.04f,14.43f,15.28f,29.53f]);
            AirbusSingle("A321","a321ceo",false,44.51f,16.90f,47,[5.02f,13.84f,24.79f,36.58f]);
            AirbusSingle("A21N","a321neo",true,44.51f,16.90f,47,[5.04f,18.70f,19.54f,26.82f,36.47f]);

            void EJet(string code, string key, float length, float span, float wheelbase, int windows)
            {
                bool longBody = length > 34;
                Add(code, key, new(length, span, 3.01f, longBody ? 4.95f : 4.4f, .55f,
                    longBody ? -1.13f : -1.45f, longBody ? -2.40f : -2.65f,
                    longBody ? 12.08f : 10f, longBody ? 7.56f : 6.98f, 5f, longBody ? 4.27f : 4.30f,
                    longBody ? .95f : .86f, longBody ? 3.95f : 3.12f,
                    code == "E75L" ? WingtipStyle.Raked : WingtipStyle.SmallWinglet,
                    CockpitWindows: CockpitWindowStyle.Embraer, Airliner: AirlinerFamily.EJet, CabinWindowCount: windows,
                    Entries: longBody ? [4.58f, length*.43f, length-8.21f] : [4.58f, length-7.44f]),
                    new(longBody ? 5.94f : 5.42f, 1.07f, .69f, .87f, NoseOffset: 4.13f,
                        Wheelbase: wheelbase, GroundY: -1.19f));
            }
            EJet("E170","e170",29.90f,26f,10.30f,25);
            EJet("E75S","e175",31.68f,26f,11.40f,27);
            EJet("E75L","e175-longwing",31.68f,28.65f,11.40f,27);
            EJet("E190","e190",36.24f,28.72f,13.83f,33);
            EJet("E195","e195",38.65f,28.72f,14.63f,37);


            void SevenFive(string code, string key, float length, float wheelbase, int windows, float[] exits) =>
                Add(code, key, new(length, 38.05f, 3.76f, 6.83f, -1.65f, -2.70f, -4.52f,
                    15.21f, 9.5f, 5.65f, 6.48f, 1.27f, 5.1f, WingtipStyle.Classic,
                    Airliner: AirlinerFamily.B757, CabinWindowCount: windows, Entries: exits),
                    new(7.32f, 1.14f, .80f, 1.04f, 2, 1.48f, 5.88f, wheelbase, -1.94f));
            SevenFive("B752","b757-200",47.32f,18.29f,45,[5.05f,13.99f,21,21.94f,38.23f]);
            SevenFive("B753","b757-300",54.43f,22.34f,55,[5.05f,13.99f,24.55f,25.5f,35.99f,45.34f]);

            void SevenSix(string code, string key, float length, float wheelbase, int windows, float[] exits)
            {
                bool raked = code == "B764";
                Add(code, key, new(length, raked ? 51.92f : 47.57f, 5.03f, 10.1f, -.86f,
                    raked ? -8.16f : -4.72f, raked ? -8.7f : -7.36f,
                    18.62f, 11.4f, 7, 7.92f, 1.43f, 6.50f, raked ? WingtipStyle.Raked : WingtipStyle.Classic,
                    Airliner: AirlinerFamily.B767, CabinWindowCount: windows, Entries: exits),
                    new(9.30f, 1.17f, .94f, 1.14f, 2, 1.42f, 4.55f, wheelbase, raked ? -1.85f : -1.62f));
            }
            SevenSix("B762","b767-200",48.51f,19.69f,40,[5.70f,20.38f,21.31f,36.12f]);
            SevenSix("B763","b767-300er",54.94f,22.76f,49,[5.70f,23.45f,24.38f,42.55f]);
            SevenSix("B764","b767-400er",61.37f,26.20f,57,[5.70f,19.54f,35.79f,48.95f]);

            Add("A306","a300-600",new(54.08f, 44.84f, 5.64f, 9.8f, 1.52f, -1.78f, -3.86f,
                16.26f, 11.3f, 9.30f, 7.94f, 1.46f, 6.33f, WingtipStyle.Fence,
                CockpitWindows: CockpitWindowStyle.Airbus, Airliner: AirlinerFamily.A300,
                CabinWindowCount: 46, Entries: [5.85f,14.56f,31.35f,41.5f]),
                new(9.60f, 1.24f, 1.0f, 1.22f, 2, 1.64f, 6.67f, 18.60f, -2.0f));

            void ThreeThirty(string code, string key, bool neo, bool stretch) =>
                Add(code, key, new(stretch ? 63.67f : 59f, neo ? 64f : 60.3f, 5.64f,
                    10.5f, .22f, -5.85f, -8.32f, 19.40f, stretch ? 11.85f : 12.7f,
                    neo ? 8.7f : 8.85f, 9.37f, neo ? 1.84f : 1.68f, neo ? 7.2f : 6.5f,
                    neo ? WingtipStyle.Curved : WingtipStyle.SmallWinglet,
                    CockpitWindows: CockpitWindowStyle.Airbus, Airliner: AirlinerFamily.A330, Neo: neo,
                    CabinWindowCount: stretch ? 60 : 52,
                    Entries: stretch ? [5.85f,17.74f,35.96f,50.96f] : [5.85f,14.56f,32.77f,45.63f]),
                    new(10.68f, 1.4f, 1.05f, 1.40f, 2, 1.98f, 6.67f, stretch ? 25.38f : 22.18f, -1.88f));
            ThreeThirty("A332","a330-200",false,false);
            ThreeThirty("A333","a330-300",false,true);
            ThreeThirty("A338","a330-800",true,false);
            ThreeThirty("A339","a330-900",true,true);

            foreach (var code in "C172 C208 DA40 D228 BE20 B350 B190 DH8D DH8C AT46 AT76".Split(' '))
                Add(code, code.ToLowerInvariant(), PropellerProfile(code), PropellerGear(code));
            foreach (var code in "HDJT GL7T GLEX C25C C25A C510 CL60 GLF4 GLF6 PC24 C560 C68A F2TH".Split(' '))
                Add(code, code == "GLEX" ? "global-6000" : code.ToLowerInvariant(), BusinessProfile(code), BusinessGear(code));
            return fleet;
        }
    }

    internal static string? CivilShapeKey(string code) => CivilFleet.Types.GetValueOrDefault(code)?.Key;

    private static Dictionary<string, AircraftShapeProfile> WithCivilAirframes(Dictionary<string, AircraftShapeProfile> profiles)
    {
        foreach (var item in CivilFleet.Types.Values)
            profiles.Add(item.Key, item.Shape);
        return profiles;
    }

    private static Dictionary<string, GearFootprint> WithCivilGear(Dictionary<string, GearFootprint> gears)
    {
        foreach (var item in CivilFleet.Types.Values)
            gears.Add(item.Key, item.Gear);
        return gears;
    }
}
