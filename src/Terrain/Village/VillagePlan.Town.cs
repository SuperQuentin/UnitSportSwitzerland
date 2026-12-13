using Godot;
using UnitSport.Terrain.Format;

namespace UnitSport.Terrain.Village;

/// <summary>What kind of place a door stands in, as the town pass reads it (S1's settlement class stand-in, through <c>StreetShops.PlaceAt</c>).</summary>
public enum TownPlace : byte { Other, Village, Quarter, Centre, OldTown }

/// <summary>What a building is to the town pass: who hangs a flag out.</summary>
public enum TownUse : byte { House, Flats, Shops, Commercial, Civic, Bank, Church, Other }

/// <summary>A building's main door for the town pass (#2278): where it is, which way the street is, its building's top, place and use.</summary>
public readonly record struct TownDoor(int Index, Vector2 At, Vector2 Out, float Y, float Top, TownPlace Place, TownUse Use);

/// <summary>
/// The overhead layer's planned part (#2278, street life S8): flags on facades (civic buildings, banks, tall commercial blocks for
/// hotels, a share of old-town houses so an old town's main streets show rows of them), flagpoles along town bridges, and the
/// village square's pole (in <see cref="Ctx.Square"/>). The projecting signs are the shop fronts' (<c>ShopDress</c>).
/// </summary>
public static partial class VillagePlan
{
    /// <summary>A flag's encoding in <see cref="DressItem.Variant"/>: the low byte is the flag, the bits above a commune's colours.</summary>
    public const int FlagCommune = 2;

    /// <summary>How high a facade flag's pole leaves the wall, over the door's sill, m: the first floor's.</summary>
    public const float FacadeFlagUp = 4.0f;

    /// <summary>How much wall a facade flag needs over the door's sill, m: its pole climbs and its cloth hangs under it.</summary>
    public const float FacadeFlagRoom = 6.6f;

    /// <summary>Flags hung side by side on one facade, m apart.</summary>
    public const float FacadeFlagGap = 1.6f;

    /// <summary>Shares of the doors that fly flags, by use and place.</summary>
    public const float CivicFlagShare = 0.8f, BankFlagShare = 0.5f, HotelFlagShare = 0.35f, OldTownFlagShare = 0.3f,
        CentreFlagShare = 0.07f, SquarePoleShare = 0.7f;

    /// <summary>A commercial block this tall over its door (m) in a centre or an old town stands in for a hotel: no hotel data.</summary>
    public const float HotelTop = 14f;

    /// <summary>Flagpoles along a bridge: this far apart on each side (staggered), from this far in from its ends, m; the shortest bridge that gets them.</summary>
    public const float BridgePoleGap = 24f, BridgePoleIn = 6, BridgePoleClear = 8f, BridgeTownR = 200f, PoleReachM = 30f, BridgeMinM = 30f;

    /// <summary>A tile's bridge poles at most: a long viaduct in a town is a few dozen, not hundreds.</summary>
    public const int BridgePolesMax = 48;

    private const int SaltTownFlag = 12, SaltTownCount = 13, SaltTownKind = 14, SaltBridge = 15, SaltSquarePole = 16;

    /// <summary>
    /// The flag of a variant: the Swiss flag, the canton's, or a commune's two colours (no coats of arms: a commune's field is a pair
    /// of heraldic colours from the bits over the low byte, split across or down).
    /// </summary>
    public static int CommuneFlag(TileId id)
    {
        // neighbouring houses fly the same commune's flag: one per 3 km cell
        var (te, tn) = id;
        int key = (int)(Hash(new TileId(te / 3, tn / 3), 0, SaltTownKind) & 0xFFFF);
        return FlagCommune | key << 8;
    }

    private sealed partial class Ctx
    {
        /// <summary>The facade flags: who flies how many, from the place and use of each main door.</summary>
        public void Town()
        {
            foreach (var d in input.Fronts)
            {
                if (d.Top - d.Y < FacadeFlagRoom || d.Out.LengthSquared() < 1e-4f) continue;
                bool town = d.Place is TownPlace.Centre or TownPlace.OldTown;
                (float share, int count) = d.Use switch
                {
                    TownUse.Civic when d.Place != TownPlace.Other => (CivicFlagShare, town ? 3 : 2),
                    TownUse.Bank when d.Place != TownPlace.Other => (BankFlagShare, 1),
                    TownUse.Commercial when town && d.Top - d.Y >= HotelTop => (HotelFlagShare, 2),
                    TownUse.Church => (0f, 0),
                    _ when d.Place == TownPlace.OldTown => (OldTownFlagShare, 1),
                    _ when d.Place == TownPlace.Centre => (CentreFlagShare, 1),
                    _ => (0f, 0),
                };
                if (count == 0 || U(d.Index, SaltTownFlag) >= share) continue;
                var outward = d.Out.Normalized();
                var along = new Vector2(-outward.Y, outward.X);
                // a civic building flies the Swiss flag, the canton's and the commune's; a hotel the Swiss and the canton's; a house one
                Span<int> flags = stackalloc int[3];
                if (count >= 2)
                {
                    flags[0] = FlagSwiss;
                    flags[1] = input.Canton != null ? FlagCanton : CommuneFlag(input.Id);
                    flags[2] = CommuneFlag(input.Id);
                }
                else
                {
                    float k = U(d.Index, SaltTownKind);
                    flags[0] = d.Use == TownUse.Bank || k < 0.45f ? FlagSwiss
                        : k < 0.8f && input.Canton != null ? FlagCanton : CommuneFlag(input.Id);
                }
                for (int f = 0; f < count; f++)
                {
                    // the middle one over the door, the others either side of it
                    float s = f == 0 ? 0 : (f % 2 == 1 ? -1 : 1) * FacadeFlagGap * ((f + 1) / 2);
                    var at = d.At + along * s;
                    if (at.X < 1 || at.Y < 1 || at.X > ChunkFormat.TileSizeM - 1 || at.Y > ChunkFormat.TileSizeM - 1) continue;
                    items.Add(new DressItem(DressKind.FacadeFlag, at, d.Y, YawOf(outward), 0, flags[f], d.Index));
                }
            }
        }

        /// <summary>Flagpoles on the parapets of a town's bridges, staggered either side every <see cref="BridgePoleGap"/> m.</summary>
        public void Bridges(VillageSense.Counts counts)
        {
            if (input.Roads == null) return;
            int poles = 0;
            // every bridge deck of the tile: a divided bridge is several segments side by side, and a pole on one's inner side
            // would stand on the other's carriageway
            var decks = input.Roads.Segments.Where(s => (s.Flags & RoadFlags.Bridge) != 0).ToList();
            var boxes = decks.Select(Box).ToList();
            var near = new List<RoadSegment>();
            var placed = new List<Vector2>();
            for (int si = 0; si < input.Roads.Segments.Count && poles < BridgePolesMax; si++)
            {
                var seg = input.Roads.Segments[si];
                if ((seg.Flags & RoadFlags.Bridge) == 0 || (seg.Flags & RoadFlags.Tunnel) != 0) continue;
                if (seg.Class is not (RoadClass.Major or RoadClass.Road or RoadClass.Minor or RoadClass.Lane)) continue;
                // the bridge's run, its points in order
                float length = 0;
                for (int i = 0; i + 1 < seg.PointCount; i++) length += P(seg, i).DistanceTo(P(seg, i + 1));
                if (length < BridgeMinM) continue;
                var mid = P(seg, seg.PointCount / 2);
                // the decks a pole of this one could meet: those whose boxes come within reach of its own
                var own = Box(seg).Grow(Half(seg) + 1.5f + PoleReachM);
                near.Clear();
                for (int d = 0; d < decks.Count; d++)
                    if (!ReferenceEquals(decks[d], seg) && boxes[d].Intersects(own)) near.Add(decks[d]);
                var place = VillageSense.Of(counts, mid);
                // S10's count reads a city's dense blocks as a village; the doors' places (S7's stand-in) know a town's streets
                if (place != Settlement.Town && input.Fronts.Any(f => f.Place >= TownPlace.Quarter && f.At.DistanceSquaredTo(mid) < BridgeTownR * BridgeTownR))
                    place = Settlement.Town;
                // a town's bridges; a village's long ones, every other one
                if (place == Settlement.Open || (place == Settlement.Village && (length < 2 * BridgeMinM || Unit(Hash(input.Id, si, SaltBridge)) < 0.5f)))
                    continue;
                float off = seg.Width * 0.5f + Math.Max(seg.Attributes.Left.Reach, seg.Attributes.Right.Reach) + 0.35f;
                int k = 0;
                for (float t = BridgePoleIn; t <= length - BridgePoleIn && poles < BridgePolesMax; t += BridgePoleGap / 2, k++)
                {
                    if (!At(seg, t, out var p, out float y, out var dir)) break;
                    var side = new Vector2(-dir.Y, dir.X) * (k % 2 == 0 ? 1 : -1);
                    // past any other deck beside this one (a divided bridge's other carriageway, a footway on its own): the outer parapet
                    var at = p + side * off;
                    float o = off;
                    for (int hop = 0; hop < 4 && DeckAt(near, seg, at) is { } other; hop++)
                    {
                        o = Math.Max(o, (Nearest(other, p) - p).Dot(side) + Half(other) + 0.35f);
                        at = p + side * o;
                    }
                    if (at.X < 0.5f || at.Y < 0.5f || at.X > ChunkFormat.TileSizeM - 0.5f || at.Y > ChunkFormat.TileSizeM - 0.5f) continue;
                    if (OnADeck(near, seg, at) || placed.Any(q => q.DistanceSquaredTo(at) < BridgePoleClear * BridgePoleClear)) continue;
                    placed.Add(at);
                    // the banner hangs over the deck's side, its arm along the road
                    int flag = k % 3 == 1 && input.Canton != null ? FlagCanton : k % 3 == 2 ? CommuneFlag(input.Id) : FlagSwiss;
                    items.Add(new DressItem(DressKind.Flagpole, at, y, YawOf(-side), 0, flag));
                    poles++;
                }
            }
        }

        /// <summary>Whether a spot lies on another bridge segment's deck or in the gap beside it (a median): within its carriageway and side reach plus 1.5 m.</summary>
        private static bool OnADeck(List<RoadSegment> decks, RoadSegment own, Vector2 at) => DeckAt(decks, own, at) != null;

        /// <summary>The other deck a spot lies on or beside (see <see cref="OnADeck"/>), or null.</summary>
        private static RoadSegment? DeckAt(List<RoadSegment> decks, RoadSegment own, Vector2 at)
        {
            foreach (var d in decks)
            {
                if (ReferenceEquals(d, own)) continue;
                float half = Half(d) + 1.5f;
                if (Nearest(d, at).DistanceSquaredTo(at) < half * half) return d;
            }
            return null;
        }

        /// <summary>A segment's centreline box, grown by its half width.</summary>
        private static Rect2 Box(RoadSegment d)
        {
            var r = new Rect2(P(d, 0), Vector2.Zero);
            for (int i = 1; i < d.PointCount; i++) r = r.Expand(P(d, i));
            return r.Grow(Half(d));
        }

        /// <summary>A deck's half width: its carriageway and its wider side's reach.</summary>
        private static float Half(RoadSegment d) => d.Width * 0.5f + Math.Max(d.Attributes.Left.Reach, d.Attributes.Right.Reach);

        /// <summary>The point of a segment's centreline nearest a spot.</summary>
        private static Vector2 Nearest(RoadSegment d, Vector2 at)
        {
            var best = P(d, 0);
            float bestD = float.MaxValue;
            for (int i = 0; i + 1 < d.PointCount; i++)
            {
                var a = P(d, i);
                var ab = P(d, i + 1) - a;
                float t = ab.LengthSquared() > 1e-6f ? Mathf.Clamp((at - a).Dot(ab) / ab.LengthSquared(), 0, 1) : 0;
                var q = a + ab * t;
                if (q.DistanceSquaredTo(at) < bestD) { bestD = q.DistanceSquaredTo(at); best = q; }
            }
            return best;
        }

        private static Vector2 P(RoadSegment s, int i) => new(s.Points[i * 3], s.Points[i * 3 + 2]);

        /// <summary>The point <paramref name="t"/> m along a segment, its deck height and its direction there.</summary>
        private static bool At(RoadSegment s, float t, out Vector2 p, out float y, out Vector2 dir)
        {
            for (int i = 0; i + 1 < s.PointCount; i++)
            {
                var a = P(s, i);
                var b = P(s, i + 1);
                float l = a.DistanceTo(b);
                if (t <= l && l > 1e-3f)
                {
                    float f = t / l;
                    p = a.Lerp(b, f);
                    y = Mathf.Lerp(s.Points[i * 3 + 1], s.Points[i * 3 + 4], f);
                    dir = (b - a) / l;
                    return true;
                }
                t -= l;
            }
            p = default; y = 0; dir = default;
            return false;
        }
    }
}
