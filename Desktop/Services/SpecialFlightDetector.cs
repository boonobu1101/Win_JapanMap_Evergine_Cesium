using Win_AirMap.Models;
using Win_AirMap.Services;

namespace Win_JapanMap.Services;

internal sealed record SpecialFlightInfo(string Caption, int Priority, string EventId,
    IReadOnlyList<RenderedTrackPoint> Track, TourAirport? Origin, TourAirport? Destination, TourAirport? Alternate);

// Single writer on the serial aircraft filter worker. Only snapshots reach the UI.
internal sealed class SpecialFlightDetector(FlightRouteHistory history)
{
    private readonly Dictionary<string, Flight> flights = new();
    private DateTime pruneAt;
    private static readonly Dictionary<string, TourAirport> airports = AirportTourPlanner.Airports
        .SelectMany(a => new[] { a.Code, a.IataCode }.Where(s => s.Length > 0).Select(s => (s, a)))
        .ToDictionary(pair => pair.s, pair => pair.a, StringComparer.OrdinalIgnoreCase);

    internal static TourAirport? Airport(string code) => airports.GetValueOrDefault(code.Trim());
    private static double Distance(double lat, double lon, TourAirport a) =>
        GeoMath.DistanceNm(lat, lon, a.Latitude, a.Longitude) * 1.852;
    private static string Name(string code) => Airport(code) switch
    {
        { Code: "RJTT" } => "羽田",
        { Code: "RJOO" } => "伊丹",
        {} a => a.Name.Replace("国際空港","").Replace("空港","").Replace("飛行場",""),
        _ => code
    };
    private static string Route(string from, string to) => from.Length == 0 || from == to ? Name(to) : $"{Name(from)} → {Name(to)}";

    internal SpecialFlightInfo? Observe(RenderedAircraft plane, DateTime now)
    {
        if (now >= pruneAt)
        {
            foreach (var key in flights.Where(kv => now - kv.Value.Last > TimeSpan.FromMinutes(3)).Select(kv => kv.Key).ToArray())
                flights.Remove(key);
            pruneAt = now.AddMinutes(1);
        }
        if (plane.IsGround)
        {
            flights.Remove(plane.Key);
            return null;
        }
        if (plane.IsPositionEstimated || !double.IsFinite(plane.Lat + plane.Lon) || string.IsNullOrWhiteSpace(plane.Key))
            return null;
        if (!flights.TryGetValue(plane.Key, out var f) || f.Number != plane.RouteFlight ||
            now < f.Last || now - f.Last > TimeSpan.FromMinutes(3))
        {
            f = flights[plane.Key] = new(plane.RouteFlight);
        }
        if (now - f.Last < TimeSpan.FromSeconds(5)) return f.Info;
        f.Last = now;
        return f.Info = f.Update(plane, now, history.Find(f.Number));
    }

    private sealed class Flight(string number)
    {
        internal readonly string Number = number;
        internal DateTime Last;
        internal SpecialFlightInfo? Info;
        private readonly FlightManeuvers maneuvers = new();
        private readonly Queue<RenderedTrackPoint> trail = new();
        private DateTime nextPoint;
        private TourAirport? origin, destination;
        private string received = "", changed = "";
        private DateTime changedAt;
        private double farthest, closest = double.MaxValue;
        private bool returning;
        private TourAirport? alternate;
        private DateTime approaching;
        private double approachHeight;
        private readonly Queue<(DateTime Time, double From, double To)> distances = new();

        internal SpecialFlightInfo? Update(RenderedAircraft p, DateTime now, FlightRouteHistory.Route? usual)
        {
            while (trail.TryPeek(out var point) && now - point.Time > TimeSpan.FromHours(1)) trail.Dequeue();
            if (now >= nextPoint)
            {
                trail.Enqueue(new(p.Lat,p.Lon,p.AltitudeFt,false,Time:now));
                nextPoint = now.AddSeconds(10);
            }
            maneuvers.Observe(p,now);
            var raw = p.ReceivedDestination.Trim();
            if (raw.Length != 0)
            {
                if (received.Length == 0) received = raw;
                // Changing a schedule match or label must never trigger this branch.
                string next = raw == received || (Airport(raw) is {} a && a == Airport(received)) ? "" : raw;
                if (next != changed) { changed = next; changedAt = now; }
            }
            origin = Airport(p.ReceivedOrigin) ?? origin ?? Airport(p.OriginAirportCode);
            if (origin == null && trail.Count < 4 && p.AltitudeFt is < 2500 && p.VRateFtMin > 200)
                origin = FlightRouteHistory.Nearest(p.Lat,p.Lon,6);
            origin ??= Airport(usual?.Origin ?? "");
            if (received.Length > 0) destination = Airport(received);
            else destination ??= Airport(p.DestinationAirportCode) ??
                (usual == null || usual.Origin.Length > 0 && origin != null && usual.Origin != origin.Code
                    ? null : Airport(usual.Destination)) ?? maneuvers.Approach;
            string original = received.Length > 0 ? received : destination?.Code ?? p.DestinationAirportCode;
            SpecialFlightInfo Show(string caption, int priority, string id, TourAirport? target = null) =>
                new(caption, priority, id, trail.ToArray(), origin, destination, target);

            string divert = p.DivertedToAirportCode.Trim();
            if (divert.Length > 0 || changed.Length > 0 && (now-changedAt).TotalSeconds >= 15)
            {
                string code = divert.Length > 0 ? divert : changed;
                var target = Airport(code);
                bool back = target != null && target == origin;
                string text = back ? "出発地へ引き返し" : divert.Length > 0 ? "ダイバート" : "目的地変更";
                return Show($"{text}（受信）  {Route(original, code)}", 100, "reported:" + code, target);
            }

            string attempts = maneuvers.GoArounds > 0 ? $"　再上昇 {maneuvers.GoArounds}回" : "";
            if (destination != null && destination != origin)
            {
                double to = Distance(p.Lat,p.Lon,destination);
                closest = Math.Min(closest, to);
                if (origin != null)
                {
                    double from = Distance(p.Lat,p.Lon,origin);
                    farthest = Math.Max(farthest, from);
                    distances.Enqueue((now,from,to));
                    while (now-distances.Peek().Time > TimeSpan.FromMinutes(5)) distances.Dequeue();
                    var first = distances.Peek();
                    // Require sustained progress toward departure, not the outbound leg of a hold.
                    if (!returning && (now-first.Time).TotalMinutes >= 4 && first.From-from > 35 && to-first.To > 35 &&
                        farthest-from > 100 && to-closest > 100 && p.TrackDeg is {} heading &&
                        Math.Abs(Math.IEEERemainder(GeoMath.BearingDeg(p.Lat,p.Lon,origin.Latitude,origin.Longitude)-heading,360)) < 20)
                        returning = true;
                    if (returning && (first.From + 35 < from || to < closest + 30)) returning = false;
                }

                // Only name a possible replacement field on a sustained low approach.
                var near = p.AltitudeFt is < 5000 ? FlightRouteHistory.Nearest(p.Lat,p.Lon,16) : null;
                if (near == destination || near != null && (to < 18 || p.AltitudeFt - near.ElevationMeters/.3048 > 3200
                    || Distance(p.Lat,p.Lon,near) > 6 && p.TrackDeg is {} course &&
                        Math.Abs(Math.IEEERemainder(GeoMath.BearingDeg(p.Lat,p.Lon,near.Latitude,near.Longitude)-course,360)) > 32))
                    near = null;
                if (near != alternate)
                {
                    alternate = near;
                    approaching = now;
                    approachHeight = p.AltitudeFt ?? 0;
                }
                // Nearby departures and level overflights can temporarily point at the runway.
                if (alternate != null && (now-approaching).TotalSeconds >= 25 &&
                    approachHeight - p.AltitudeFt >= 300 && p.AltitudeFt - alternate.ElevationMeters/.3048 < 2200 &&
                    (alternate != origin || farthest > 40 && to-closest > 25))
                {
                    if (alternate == origin) returning = true;
                    else return Show($"目的地変更の可能性  {Route(original,alternate.Code)}{attempts}",
                        90, "alternate:" + alternate.Code, alternate);
                }
                if (returning && origin != null)
                    return Show($"引き返しの可能性  {Name(origin.Code)}まで {Distance(p.Lat,p.Lon,origin):F0} km{attempts}",
                        90, "return", origin);
                if (maneuvers.GoArounds > 0 && to-closest > 70 && p.AltitudeFt > 10000)
                    return Show($"{Name(destination.Code)}から離脱　目的地変更の可能性{attempts}", 75, "departed");
            }
            if (maneuvers.GoArounds > 0 && (now-maneuvers.LastGoAround).TotalMinutes < 10)
                return Show($"{maneuvers.Approach?.Name}　着陸やり直し推定 {maneuvers.GoArounds}回",
                    maneuvers.GoArounds > 1 ? 80 : 70, "go:" + maneuvers.GoArounds);
            if (maneuvers.Laps > 0)
                return Show($"上空待機の可能性　{(maneuvers.Oval ? "楕円旋回" : "旋回")} {maneuvers.Laps}周・{maneuvers.HoldingMinutes}分",
                    maneuvers.Oval ? 60 : 50, maneuvers.Oval ? "oval" : "hold");
            return null;
        }
    }
}
