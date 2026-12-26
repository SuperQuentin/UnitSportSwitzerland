using UnitSport.Airports.Terminal;
using Godot;
using UnitSport.Airports.Landside;
using UnitSport.Core;
using UnitSport.Player;
using UnitSport.Terrain.Format;
using UnitSport.Terrain.Format.Airports;

namespace UnitSport.Airports.Traffic;

/// <summary>
/// <c>--arrive air|road</c> of <c>--airtrafficbusy</c> (#2937): from 42 km away to the airport, everything on the way coming in as it does for a
/// player, and what each stretch cost. By air down the glide path of the runway end nearest to <c>--arrivefrom</c> (degrees the
/// aircraft comes from; the first end without). By road over the ground to where the signs begin, then every signed way in as it is driven, down to the
/// road under the wheels and what stands on it. Pictures on the way.
/// </summary>
public partial class AirTrafficBusy
{
    private const double Away = 42_000;
    private static readonly double[] Bands = [30_000, 20_000, 10_000, 5000, 2500, 0];

    private async Task<bool> Arrive(FootPlayer me, string by)
    {
        var ends = _site.Runways.OrderByDescending(r => r.Length).SelectMany(r => new[] { r.A, r.B }).ToList();
        if (ends.Count == 0) { Log($"no runway"); return false; }
        double from = CmdArgs.Value("--arrivefrom") is { } f ? double.Parse(f, System.Globalization.CultureInfo.InvariantCulture) : ends[0].Heading + 180;
        var end = ends.OrderBy(e => SiteGeometry.AngleBetween(e.Heading + 180, from)).First();
        var back = SitePoint.Dir(end.Heading + 180);
        double base0 = double.IsFinite(_site.Origin.H) ? _site.Origin.H : 0;
        SitePoint At(double d) => end.Threshold + back * d;
        Vector3 Place(SitePoint p, double h) => Vehicles.VehicleManager.Instance!.Origin!.ToWorld(GlobalPos.FromEcef(_site.ToGeo(p, h).ToEcef()));

        _camera.MakeCurrent();
        bool air = by == "air";
        // what a glide path of three degrees is over there; by road two metres over the ground
        Vector3 Eye(double d)
        {
            if (air) return Place(At(d), base0 + Math.Min(3000, 8 + d * Math.Tan(3 * Math.PI / 180)));
            var p = Place(At(d), base0);
            return p with { Y = (_ground()?.TryGetHeight(p, out float y) == true ? y : p.Y) + 2f };
        }
        void Be(double d)
        {
            var eye = Eye(d);
            var to = Eye(Math.Max(d - 600, -2000));
            _camera.LookAtFromPosition(eye, eye.DistanceTo(to) > 1 ? to : eye + Vector3.Forward);
            me.GlobalPosition = eye + Vector3.Down;
            me.Velocity = Vector3.Zero;
        }
        for (double t0 = _clock.Elapsed.TotalSeconds; _clock.Elapsed.TotalSeconds < t0 + 20;) { Be(Away); await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
        Log($"{by}: from {Away / 1000:0} km towards {_site.Code} {end.Designator}, {_clock.Elapsed.TotalSeconds:0} s after the start; aircraft known: {Air?.Fields.Sum(x => x.Craft.Count) ?? 0}");
        int over0 = _over;
        double stop = air ? 0 : 3000, last = Away;
        var shots = new Queue<double>(air ? [6000, 3500, 1800, 600] : [5000]);
        int band = 0;
        var frames = new Frames();
        // (ways: only the signed ways in, from beside the airport)
        if (by == "ways") Be(last = stop);
        for (double d = last; d > stop;)
        {
            Be(d);
            double began = _clock.Elapsed.TotalSeconds;
            await Frame(frames);
            double dt = Math.Min(_clock.Elapsed.TotalSeconds - began, 0.1);
            d -= dt * (air ? d > 15_000 ? 130 : 75 : d > 8000 ? 100 : 40);
            _field ??= Air?.Fields.FirstOrDefault(x => x.Code == _site.Code);
            if (shots.TryPeek(out double shot) && d < shot) { shots.Dequeue(); await Seconds(10); await Picture($"{by}-{shot:0}m"); }
            if (d >= Bands[band] && d > stop) continue;
            if (frames.Any) Log($"{by}, {last / 1000:0.0} to {d / 1000:0.0} km: {frames.Line()}; aircraft {_field?.Craft.Count ?? 0}");
            (frames, last) = (new Frames(), d);
            while (band < Bands.Length - 1 && d < Bands[band]) band++;
        }
        bool ok = true;
        if (!air) ok = await Ways(me);
        Log($"{by}: {_over - over0} frames over {MostOnce:0} ms of air traffic's own, the longest {_ownWorst:0.0} ms ({_ownWhat})");
        return ok && _over == over0;
    }

    /// <summary>Every signed way in, driven at 25 m/s from where its signs begin: the road under it, what is on it, its signs.</summary>
    private async Task<bool> Ways(FootPlayer me)
    {
        // (the landside's own site of this airport: another object than the one read here)
        AirportSite? site = null;
        if (!await Until(() => (site = AirportTerminals.Known.FirstOrDefault(p => p.Site.Code == _site.Code)?.Site) != null && AirportLandside.Instance?.RoadWays(site) != null, 300)) { Log($"no ways in planned"); return false; }
        var ways = AirportLandside.Instance!.RoadWays(site!)!.OrderByDescending(w => w.Count).ToList();
        var signs = AirportLandside.Instance.RoadSigns(site!)!;
        Log($"{ways.Count} ways in, {signs.Count} signs");
        var origin = Vehicles.VehicleManager.Instance!.Origin!;
        var been = new List<GlobalPos>();
        var seen = new HashSet<int>();
        int faults = 0, n = 0;
        foreach (var way in ways)
        {
            var frames = new Frames();
            double gone = 0, whole = 0;
            for (int i = 1; i < way.Count; i++) whole += way[i].DistanceTo(way[i - 1]);
            int missing = 0, steps = 0;
            float road = float.NaN;
            string blocked = "";
            bool joined = false;
            // the first of it is come to by a jump: what is there has to come in
            for (int i = 1; i < way.Count && !joined; i++)
            {
                double len = way[i].DistanceTo(way[i - 1]);
                for (double at = 0; at < len;)
                {
                    var (a, b) = (origin.ToWorld(way[i - 1]), origin.ToWorld(way[i]));
                    var p = a.Lerp(b, (float)(at / len));
                    var ahead = ((b - a) with { Y = 0 }).Normalized();
                    if (ahead == Vector3.Zero) break;
                    float ground = _ground()?.TryGetHeight(p, out float y) == true ? y : p.Y;
                    // the road where it was a step before, else from above the ground: a bridge, a cutting, a tunnel
                    var under = Hit(me, p with { Y = (float.IsNaN(road) ? ground + 12 : road) + 2 }, p with { Y = (float.IsNaN(road) ? ground : road) - 3 });
                    steps++;
                    if (under is { } u)
                    {
                        if (!float.IsNaN(road) && Math.Abs(u.At.Y - road) > 0.7f) { faults++; Log($"  way {n}, at {gone:0} m: a step of {u.At.Y - road:0.0} m in the road, {Where(p)}"); }
                        road = u.At.Y;
                    }
                    else { missing++; road = float.NaN; }
                    float on = float.IsNaN(road) ? ground : road;
                    var eye = p with { Y = on + 1.5f };
                    if (Hit(me, p with { Y = on + 1f }, (p with { Y = on + 1f }) + ahead * 2.5f) is { } wall && Math.Abs(wall.Normal.Y) < 0.6f && wall.What != blocked)
                    {
                        faults++;
                        blocked = wall.What;
                        Log($"  way {n}, at {gone:0} m of {whole:0}: {wall.What} stands on the road, {Where(p)}");
                    }
                    _camera.LookAtFromPosition(eye, eye + ahead * 20 + Vector3.Down * 0.6f);
                    me.GlobalPosition = eye + Vector3.Up * 0.5f;
                    me.Velocity = Vector3.Zero;
                    if (steps == 1) { await Seconds(12); road = float.NaN; }
                    signs = AirportLandside.Instance.RoadSigns(site!)!;
                    for (int s = 0; s < signs.Count; s++)
                    {
                        var to = signs[s].At - eye;
                        if (seen.Contains(s) || to.Dot(signs[s].Ahead) < 0 || new Vector2(to.X, to.Z).Length() > (signs[s].Sign.Motorway ? 34 : 17) || ahead.Dot(signs[s].Ahead) < 0.7f) continue;
                        seen.Add(s);
                        _camera.LookAtFromPosition(eye, eye + ahead * 14 + (to with { Y = 0 }).Normalized() * 14 + Vector3.Up * 0.6f);
                        await Seconds(4);
                        await Picture($"way{n}-{gone:0000}m-sign-{signs[s].Sign.Turn}");
                    }
                    double began = _clock.Elapsed.TotalSeconds;
                    await Frame(frames);
                    double step = Math.Min(_clock.Elapsed.TotalSeconds - began, 0.06) * 25;
                    at += step;
                    gone += step;
                }
                // (from here on it is a way driven before)
                joined = been.Any(o => o.DistanceTo(way[i]) < 0.05);
                been.Add(way[i]);
            }
            if (frames.Any) Log($"way {n}, {gone:0} of {whole:0} m{(joined ? ", then as one before" : ", to the kerb")}; no solid road under {missing} of {steps} steps: {frames.Line()}");
            if (!joined) { await Seconds(5); await Picture($"way{n}-kerb"); }
            n++;
        }
        Log($"signs met: {seen.Count} of {signs.Count}; {faults} faults on the ways");
        return seen.Count == signs.Count;

        string Where(Vector3 p) { var g = origin.ToGlobal(p).Geodetic; return FormattableString.Invariant($"{g}"); }
    }

    private (Vector3 At, Vector3 Normal, string What)? Hit(FootPlayer me, Vector3 from, Vector3 to)
    {
        var hit = me.GetWorld3D().DirectSpaceState.IntersectRay(PhysicsRayQueryParameters3D.Create(from, to, me.CollisionMask, [me.GetRid()]));
        if (hit.Count == 0) return null;
        var what = hit["collider"].AsGodotObject() as Node;
        return (hit["position"].AsVector3(), hit["normal"].AsVector3(), what == null ? "?" : $"{what.GetParent()?.Name}/{what.Name}");
    }
}
