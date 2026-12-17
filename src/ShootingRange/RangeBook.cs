using UnitSport.Combat;
using UnitSport.Items;
using UnitSport.Terrain.Format;

namespace UnitSport.ShootingRange;

// Plain C#, no Godot: linked into the unit tests (docs/notes/terrain/shooting-ranges.md).

/// <summary>A lane of a range: the row's id and the lane's number.</summary>
public readonly record struct LaneKey(string Row, int Lane);

/// <summary>What became of asking for a lane.</summary>
public enum RangeTake : byte { Ok, NoLane, TooFar, Taken, OtherLane, WrongGun, Busy }

/// <summary>What became of a shot told to the server.</summary>
public enum RangeShot : byte { Ok, NoLane, WrongGun, SeriesOver, BadNumbers, BadTarget, TooFast }

/// <summary>Why a lane was let go.</summary>
public enum RangeRelease : byte { None, Left, Gone, Down, Vehicle, Away, Idle }

/// <summary>What the server knows of a holder's body at a check.</summary>
public readonly record struct RangeBody(bool There, EcefPos At, bool OnFoot, bool Up);

/// <summary>One held lane: who, with what gun, and the shooting on it.</summary>
public sealed class LaneHold
{
    public required LaneKey Key { get; init; }
    public required long Holder { get; init; }
    public required RangeLayout Layout { get; init; }
    public RangeLane Lane => Layout.Lanes[Key.Lane - 1];
    public ItemId Gun { get; internal set; }

    /// <summary>The gun is the range's, lent for as long as the lane is held: it hurts nobody and never enters an inventory.</summary>
    public bool Borrowed { get; internal set; }
    public RangeSeries Series { get; } = new();
    internal double ActiveAt;
    internal readonly HitGuard Rate = new();
}

/// <summary>
/// The server's list of held lanes and every rule about them (#2407): one shooter a lane, one lane a shooter, who may take one, what a shot told by a
/// client must pass before the server scores it, and what lets a lane go. No state outlives a hold, and a hold keeps at most ten marks.
/// </summary>
public sealed class RangeBook
{
    /// <summary>How near its firing point a lane is taken, and how far from it the holder may be, m on the ground.</summary>
    public const double TakeReach = 4, HoldReach = 3;

    /// <summary>The most the body may stand above or below the table's height there, m (the world's ground lies up to 3 m off it, a pad 1.5 m over it).</summary>
    public const double HeightSlack = 10;

    /// <summary>A lane nobody shoots on this long is let go, s.</summary>
    public const double IdleSeconds = 180;

    /// <summary>Two firing points nearer than this are one place: ranges of two distances often fire from one pad.</summary>
    public const double SamePlace = 1.0;

    private readonly Dictionary<LaneKey, LaneHold> _lanes = new();
    private readonly Dictionary<long, LaneHold> _holders = new();

    public IReadOnlyCollection<LaneHold> Holds => _lanes.Values;
    public LaneHold? Of(long holder) => _holders.GetValueOrDefault(holder);
    public LaneHold? At(LaneKey key) => _lanes.GetValueOrDefault(key);

    /// <summary>Whether a row is shot lying on the mat with a rifle.</summary>
    public static bool Prone(int distanceM) => RangeParts.HasMat(distanceM);

    /// <summary>The guns a distance is shot with.</summary>
    public static bool Fits(ItemId gun, int distanceM) =>
        Prone(distanceM) ? Fass90.Family(gun) is ItemId.HuntingRifle or ItemId.Rifle : gun == ItemId.Pistol;

    /// <summary>The distance from which the range lends the army's rifle (the olive Fass 90) instead of the hunting rifle, m (#2489).</summary>
    public const int LentFassFrom = 100;

    /// <summary>The gun the range lends: a pistol, the hunting rifle at 50 m, the olive Fass 90 from 100 m.</summary>
    public static ItemId Lent(int distanceM) =>
        !Prone(distanceM) ? ItemId.Pistol : distanceM >= LentFassFrom ? ItemId.Rifle : ItemId.HuntingRifle;

    /// <summary>The hole a distance's shot makes, m (the ISSF gauges).</summary>
    public static double Calibre(int distanceM) =>
        distanceM == 0 || distanceM >= 100 ? TargetFace.Calibre300 : Prone(distanceM) ? TargetFace.CalibreSmallBore : TargetFace.CalibreCentreFire;

    /// <summary>How far a body is from a lane's firing point on the ground, m; infinite when it is at another height, or the lane has none.</summary>
    public static double Off(RangeLayout layout, RangeLane lane, EcefPos at)
    {
        if (lane.Firing is not { } f) return double.PositiveInfinity;
        var p = layout.FromEcef(at);
        double dx = p.X - f.X, dz = p.Z - f.Z, dy = p.Y - f.Y;
        double d = Math.Sqrt(dx * dx + dz * dz);
        return double.IsFinite(d) && Math.Abs(dy) <= HeightSlack ? d : double.PositiveInfinity;
    }

    /// <summary>
    /// <paramref name="who"/> asks for a lane, or (holding it already) changes the gun on it. <paramref name="held"/> is the item the server sees in its hand:
    /// a gun said to be its own must be that one, else the range lends.
    /// </summary>
    public RangeTake Take(long who, RangeLayout? layout, int lane, bool own, ItemId held, in RangeBody body, double now)
    {
        if (layout == null || lane < 1 || lane > layout.Lanes.Count || layout.Lanes[lane - 1] is not { Shootable: true, HasTarget: true, Firing: { } f } l) return RangeTake.NoLane;
        if (!body.There || !body.OnFoot || !body.Up) return RangeTake.Busy;
        if (!(Off(layout, l, body.At) <= TakeReach)) return RangeTake.TooFar;
        int distance = layout.Row.DistanceM;
        if (own && !Fits(held, distance)) return RangeTake.WrongGun;
        var key = new LaneKey(layout.Row.Id, lane);
        if (_holders.TryGetValue(who, out var mine))
        {
            if (mine.Key != key) return RangeTake.OtherLane;
        }
        else
        {
            var spot = layout.ToEcef(f);
            foreach (var other in _lanes.Values)
                if (other.Key == key || other.Lane.Firing is { } of && other.Layout.ToEcef(of).DistanceTo(spot) < SamePlace) return RangeTake.Taken;
            mine = new LaneHold { Key = key, Holder = who, Layout = layout };
            _lanes[key] = mine;
            _holders[who] = mine;
        }
        mine.Borrowed = !own;
        mine.Gun = own ? held : Lent(distance);
        mine.ActiveAt = now;
        return RangeTake.Ok;
    }

    /// <summary>Sighting shots to series, finished series to sighting shots; false when <paramref name="who"/> holds no lane or is in a series.</summary>
    public bool Next(long who, double now)
    {
        if (!_holders.TryGetValue(who, out var h) || !h.Series.Next()) return false;
        h.ActiveAt = now;
        return true;
    }

    /// <summary>
    /// A shot <paramref name="who"/> says met <paramref name="target"/>'s card at (<paramref name="right"/>, <paramref name="up"/>) of its middle, m; target 0 met none.
    /// Scored here: rings on its own lane's card, nothing anywhere else. Anything that cannot be is refused and changes nothing.
    /// </summary>
    public RangeShot Shoot(long who, ItemId held, float interval, float right, float up, int target, double now)
    {
        if (!_holders.TryGetValue(who, out var h)) return RangeShot.NoLane;
        if (held != h.Gun || !Fits(held, h.Layout.Row.DistanceM)) return RangeShot.WrongGun;
        if (!h.Series.Open) return RangeShot.SeriesOver;
        double calibre = Calibre(h.Layout.Row.DistanceM), reach = h.Layout.Face.CardHalf + calibre;
        if (!float.IsFinite(right) || !float.IsFinite(up) || Math.Abs(right) > reach || Math.Abs(up) > reach) return RangeShot.BadNumbers;
        if (target != 0 && (target < 0 || target > h.Layout.Lanes.Count || !h.Layout.Lanes[target - 1].HasTarget)) return RangeShot.BadTarget;
        if (!h.Rate.TryShot(who, 0, interval, 1, 0, now)) return RangeShot.TooFast;
        bool mine = target == h.Key.Lane;
        h.Series.Add(mine ? new RangeMark(right, up, (byte)h.Layout.Face.Score(right, up, calibre), true) : new RangeMark(0, 0, 0, false));
        h.ActiveAt = now;
        return RangeShot.Ok;
    }

    /// <summary>What, if anything, makes a holder lose its lane now.</summary>
    public static RangeRelease Check(LaneHold h, in RangeBody body, double now)
    {
        if (!body.There) return RangeRelease.Gone;
        if (!body.Up) return RangeRelease.Down;
        if (!body.OnFoot) return RangeRelease.Vehicle;
        if (!(Off(h.Layout, h.Lane, body.At) <= HoldReach)) return RangeRelease.Away;
        return now - h.ActiveAt >= IdleSeconds ? RangeRelease.Idle : RangeRelease.None;
    }

    /// <summary>Lets go of the lane a player holds; the hold, or null when it held none.</summary>
    public LaneHold? Release(long who)
    {
        if (!_holders.Remove(who, out var h)) return null;
        _lanes.Remove(h.Key);
        return h;
    }
}
