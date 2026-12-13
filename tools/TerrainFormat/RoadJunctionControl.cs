namespace UnitSport.Terrain.Format;

/// <summary>
/// How a junction is controlled (#2231, Ontario P5a; <c>docs/notes/tools/junction-control.md</c>), as every arm of it records:
/// the kinds the yield bits (<see cref="RoadAttrFlags.YieldAtStart"/>/<c>End</c>) cannot say.
/// </summary>
public enum JunctionControl : byte
{
    /// <summary>A main road and give-way arms (#121): the yield bits say it; never written alone.</summary>
    Priority = 0,
    /// <summary>The minor arms stop, then yield to the through road (HTA s. 136(1)).</summary>
    TwoWayStop = 1,
    /// <summary>Every approach stops; the first to stop goes first, the right on a tie (HTA s. 135(3), 136(1)).</summary>
    AllWayStop = 2,
    /// <summary>No control: yield to whoever arrived first, the right on a tie (HTA s. 135(2)-(3); <see cref="MinorFourWayControl.FirstToArrive"/>).</summary>
    FirstToArrive = 3,
    /// <summary>Traffic lights (<c>SGNL</c>); written only for an approach's turn-on-red flags.</summary>
    Signal = 4,
}

/// <summary>Where a junction's control came from (#2231).</summary>
public enum ControlSource : byte
{
    /// <summary>Mapped: OSM <c>highway=stop</c>, <c>stop=all</c>, a signal node.</summary>
    Tagged = 0,
    /// <summary>The profile's inference (Ontario: two-way stops at untagged tertiary/residential junctions).</summary>
    Inferred = 1,
    /// <summary>The profile's default for an untagged junction (first to arrive).</summary>
    Default = 2,
}

/// <summary>What a car arriving on one arm does (#2231).</summary>
public enum ArmControl : byte
{
    /// <summary>Goes on (the through road of a stop or priority junction; every arm of a first-to-arrive one).</summary>
    Free = 0,
    /// <summary>Gives way at the end without stopping (a YIELD sign, a Wartelinie).</summary>
    Yield = 1,
    /// <summary>Stops with its front at <see cref="RoadEndControl.StopBack"/>, then goes by the junction's rule.</summary>
    Stop = 2,
    /// <summary>Goes by its lights (<see cref="RoadEndControl.SignalArm"/>).</summary>
    Signal = 3,
}

[Flags]
public enum ArmFlags : byte
{
    None = 0,
    /// <summary>Cars in the rightmost lane may turn right on a red after stopping, yielding to walkers and traffic (HTA s. 144(19)(a)).</summary>
    RightOnRed = 1,
    /// <summary>A one-way into a one-way: the left turn on a red, the same way (HTA s. 144(19)(b)).</summary>
    LeftOnRed = 2,
    /// <summary>A NO RIGHT TURN ON RED sign (OTM Book 5 Rb-79) stands on this approach; it is why <see cref="RightOnRed"/> is not set.</summary>
    NoTurnOnRedSign = 4,
}

/// <summary>
/// A window of a timed rule (#2231): the days it holds (Monday bit 0 ... Sunday bit 6) and its minutes of the local day,
/// <see cref="From"/> inclusive to <see cref="To"/> exclusive; <c>To &lt; From</c> runs past midnight (from the named day into the next),
/// <c>To == From</c> is the whole day.
/// </summary>
public readonly record struct TimeWindow(byte Days, ushort From, ushort To)
{
    public const byte EveryDay = 0x7F, Weekdays = 0x1F;

    /// <summary>Whether <paramref name="local"/> (a local civil time) falls in the window.</summary>
    public bool Contains(DateTime local)
    {
        int day = ((int)local.DayOfWeek + 6) % 7;   // Monday 0
        int minute = local.Hour * 60 + local.Minute;
        if (From == To) return (Days & (1 << day)) != 0;
        if (From < To) return (Days & (1 << day)) != 0 && minute >= From && minute < To;
        // past midnight: the evening part on a named day, the morning part on the day after one
        if (minute >= From) return (Days & (1 << day)) != 0;
        int before = (day + 6) % 7;
        return minute < To && (Days & (1 << before)) != 0;
    }
}

/// <summary>
/// A pedestrian crossover's <see cref="RoadPointProp.Variant"/> (#2231, <see cref="PointPropType.Pxo"/>): its type (OTM Book 15
/// s. 6.3: Level 1 Type A; Level 2 Types B, C, D) in the low bits, <see cref="Beacons"/> where amber flashers are actuated (A, B, C).
/// </summary>
public static class PxoVariant
{
    public const byte TypeA = 1, TypeB = 2, TypeC = 3, TypeD = 4, Beacons = 0x10;

    /// <summary>
    /// #2242: a one-way road's crossover: traffic only along the prop's road direction (<c>r</c> = (cos h, -sin h) in the tile,
    /// x east, z south), or only against it. Neither: both ways.
    /// </summary>
    public const byte OneWayAlong = 0x20, OneWayAgainst = 0x40;

    public static byte Type(byte variant) => (byte)(variant & 0x0F);
    public static bool HasBeacons(byte variant) => (variant & Beacons) != 0;

    /// <summary>Whether traffic goes along the road direction (<paramref name="way"/> +1) or against it (-1) at the crossover.</summary>
    public static bool Carries(byte variant, int way) => way > 0 ? (variant & OneWayAgainst) == 0 : (variant & OneWayAlong) == 0;

    /// <summary>The crossover's road is one-way.</summary>
    public static bool IsOneWay(byte variant) => (variant & (OneWayAlong | OneWayAgainst)) != 0;

    /// <summary>Level 1 (Type A) and Type B carry overhead signs (OTM Book 15 Tables 10, 11; O.Reg. 402/15 s. 3, 6).</summary>
    public static bool HasOverhead(byte variant) => Type(variant) is TypeA or TypeB;

    /// <summary>
    /// From OSM's <c>crossing_ref</c> (<c>pxo</c>, <c>pxo:Type_B</c>, <c>pxo:C</c>); null for anything else. Unnamed: Type D, signs
    /// and markings only, the most common in a city's residential streets.
    /// </summary>
    public static byte? FromOsm(string? crossingRef)
    {
        if (crossingRef is null || !crossingRef.StartsWith("pxo", StringComparison.OrdinalIgnoreCase)) return null;
        if (crossingRef.Length > 3 && crossingRef[3] != ':') return null;
        string t = crossingRef.Length > 4 ? crossingRef[4..].Replace("Type_", "", StringComparison.OrdinalIgnoreCase).Replace("Type ", "", StringComparison.OrdinalIgnoreCase).Trim() : "";
        byte type = t.ToUpperInvariant() switch { "A" or "1" => TypeA, "B" => TypeB, "C" => TypeC, "D" or "2" => TypeD, _ => TypeD };
        return (byte)(type | (type is TypeA or TypeB or TypeC ? Beacons : 0));
    }
}

/// <summary>Pedestrian crossover rules (#2231).</summary>
public static class PxoRules
{
    /// <summary>The yield line ("shark teeth") lies this far before the crosswalk (OTM Book 15 s. 6.2.4.3, p. 48).</summary>
    public const double YieldLineM = 6.0;
    /// <summary>The ladder crosswalk's width along the road (Book 15 s. 6.2.4.4, p. 49: at least 2.5 m, 3-4 m typical in a city).</summary>
    public const double CrosswalkM = 3.0;
}

/// <summary>
/// The subset of OSM's <c>opening_hours</c> syntax a turn condition uses (#2231): rules of weekdays and time ranges, e.g.
/// <c>Mo-Fr 07:00-09:00,15:00-18:00</c>, <c>Mo,We 7:00-9:00</c>, <c>Sa-Su 10:00-02:00</c>, <c>07:00-19:00</c> (every day).
/// Rules may be split by <c>;</c> or by <c>,</c> (the region files write <c>;</c> as <c>,</c>). Anything else (holidays, months,
/// sunrise, week numbers, <c>off</c>) gives null: the caller counts it and keeps the move, as an untimed graph did.
/// </summary>
public static class OpeningHours
{
    private static readonly string[] DayNames = ["Mo", "Tu", "We", "Th", "Fr", "Sa", "Su"];

    public static List<TimeWindow>? Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var windows = new List<TimeWindow>();
        byte days = TimeWindow.EveryDay, pending = 0;
        foreach (var raw in text.Split([',', ';']))
        {
            var token = raw.Trim();
            if (token.Length == 0) continue;
            // a token: [days] [time range] ; days alone carry into the next token ("Mo,We 07:00-09:00")
            int space = token.IndexOf(' ');
            string head = space < 0 ? token : token[..space], rest = space < 0 ? "" : token[(space + 1)..].Trim();
            if (Days(head) is { } d)
            {
                pending |= d;
                if (rest.Length == 0) continue;
                days = pending;
                pending = 0;
                token = rest;
            }
            else if (pending != 0) return null;   // days that no time followed
            if (Range(token) is not var (from, to)) return null;
            windows.Add(new TimeWindow(days, from, to));
        }
        return windows.Count == 0 || pending != 0 ? null : windows;
    }

    private static byte? Days(string s)
    {
        int dash = s.IndexOf('-');
        int a = Array.IndexOf(DayNames, dash < 0 ? s : s[..dash]);
        int b = dash < 0 ? a : Array.IndexOf(DayNames, s[(dash + 1)..]);
        if (a < 0 || b < 0) return null;
        byte bits = 0;
        for (int i = a; ; i = (i + 1) % 7) { bits |= (byte)(1 << i); if (i == b) break; }   // Fr-Mo wraps over the weekend
        return bits;
    }

    private static (ushort From, ushort To)? Range(string s)
    {
        int dash = s.IndexOf('-');
        if (dash < 0 || Minute(s[..dash]) is not { } from || Minute(s[(dash + 1)..]) is not { } to) return null;
        return (from, to == 24 * 60 ? (ushort)0 : to);   // 24:00 is the day's end: a window to midnight
    }

    private static ushort? Minute(string s)
    {
        var parts = s.Trim().Split(':');
        if (parts.Length != 2 || !int.TryParse(parts[0], System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int h)
            || !int.TryParse(parts[1], System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int m)
            || parts[1].Length != 2 || h > 24 || m > 59 || h == 24 && m != 0)
            return null;
        return (ushort)(h * 60 + m);
    }
}

/// <summary>A turn ban that holds only in its windows (#2231, OSM <c>restriction:conditional</c>).</summary>
public sealed record TimedBan(SignalMoves Moves, IReadOnlyList<TimeWindow> Windows)
{
    /// <summary>Whether the ban holds at <paramref name="local"/> (a local civil time: <c>WorldClock.LocalOf</c>).</summary>
    public bool Active(DateTime local)
    {
        foreach (var w in Windows)
            if (w.Contains(local)) return true;
        return false;
    }

    public bool Equals(TimedBan? o) => o is not null && Moves == o.Moves && Windows.SequenceEqual(o.Windows);
    public override int GetHashCode() => HashCode.Combine(Moves, Windows.Count);
}

/// <summary>
/// The control at one end of a road segment where it meets a junction (#2231, section <c>JCTL</c>), carried on the segment's
/// <see cref="RoadAttributes"/> (<see cref="RoadAttributes.StartControl"/>/<see cref="RoadAttributes.EndControl"/>) so it
/// follows the segment through cuts and frames. Traffic leaving the segment at that end obeys it.
/// </summary>
/// <param name="StopBack">Where a stopping car's front stops: metres back from the segment's end along it (the stop bar's near edge).</param>
/// <param name="SignalArm">The arm's index in its junction's <c>SGNL</c> plan for a <see cref="ArmControl.Signal"/> arm; <see cref="NoSignalArm"/> else.</param>
/// <param name="Bans">Turns banned from this approach at some hours (OSM <c>restriction:conditional</c>), by local time.</param>
public sealed record RoadEndControl(
    JunctionControl Junction,
    ControlSource Source,
    ArmControl Arm,
    ArmFlags Flags = ArmFlags.None,
    float StopBack = 0,
    byte SignalArm = RoadEndControl.NoSignalArm,
    IReadOnlyList<TimedBan>? Bans = null)
{
    public const byte NoSignalArm = 255;

    /// <summary>The moves banned at <paramref name="local"/> (a local civil time).</summary>
    public SignalMoves BannedAt(DateTime local)
    {
        var moves = SignalMoves.None;
        if (Bans is null) return moves;
        foreach (var b in Bans)
            if (b.Active(local)) moves |= b.Moves;
        return moves;
    }

    // lists compare by content, so equal controls share their segments' attribute records
    public bool Equals(RoadEndControl? o) =>
        o is not null && Junction == o.Junction && Source == o.Source && Arm == o.Arm && Flags == o.Flags && StopBack == o.StopBack
        && SignalArm == o.SignalArm && (Bans ?? []).SequenceEqual(o.Bans ?? []);

    public override int GetHashCode() => HashCode.Combine(Junction, Source, Arm, Flags, StopBack, SignalArm, Bans?.Count ?? 0);

    // ---------------------------------------------------------------- JCTL

    /// <summary>1 is the first; a reader skips a section of a version it does not know.</summary>
    public const byte SectionVersion = 1;

    /// <summary>
    /// JCTL: <c>version u8, count varint</c>; per end <c>segment varint, end u8 (0 first point, 1 last), junction u8, source u8,
    /// arm u8, flags u8, stopBack varint cm, signalArm u8, bans u8</c>, per ban <c>moves u8, windows u8</c>, per window
    /// <c>days u8, from u16, to u16</c>.
    /// </summary>
    public static void Write(BinaryWriter w, IReadOnlyList<RoadSegment> segments)
    {
        var ends = new List<(int Segment, byte End, RoadEndControl Control)>();
        for (int i = 0; i < segments.Count; i++)
        {
            if (segments[i].Attributes.StartControl is { } s) ends.Add((i, 0, s));
            if (segments[i].Attributes.EndControl is { } e) ends.Add((i, 1, e));
        }
        w.Write(SectionVersion);
        w.Write7BitEncodedInt(ends.Count);
        foreach (var (segment, end, c) in ends)
        {
            w.Write7BitEncodedInt(segment);
            w.Write(end);
            w.Write((byte)c.Junction); w.Write((byte)c.Source); w.Write((byte)c.Arm); w.Write((byte)c.Flags);
            w.Write7BitEncodedInt((int)MathF.Round(Math.Max(0, c.StopBack) * 100));
            w.Write(c.SignalArm);
            var bans = c.Bans ?? [];
            w.Write(checked((byte)bans.Count));
            foreach (var b in bans)
            {
                w.Write((byte)b.Moves);
                w.Write(checked((byte)b.Windows.Count));
                foreach (var win in b.Windows) { w.Write(win.Days); w.Write(win.From); w.Write(win.To); }
            }
        }
    }

    /// <summary>Reads JCTL: each end's segment, whether it is the last point, and its control; null for a section version this build does not know (skipped whole).</summary>
    public static List<(int Segment, bool AtEnd, RoadEndControl Control)>? Read(BinaryReader r)
    {
        if (r.ReadByte() != SectionVersion) return null;
        int count = r.Read7BitEncodedInt();
        var list = new List<(int, bool, RoadEndControl)>(count);
        for (int k = 0; k < count; k++)
        {
            int segment = r.Read7BitEncodedInt();
            bool atEnd = r.ReadByte() != 0;
            var junction = (JunctionControl)r.ReadByte();
            var source = (ControlSource)r.ReadByte();
            var arm = (ArmControl)r.ReadByte();
            var flags = (ArmFlags)r.ReadByte();
            float stopBack = r.Read7BitEncodedInt() / 100f;
            byte signalArm = r.ReadByte();
            int banCount = r.ReadByte();
            List<TimedBan>? bans = banCount > 0 ? new(banCount) : null;
            for (int b = 0; b < banCount; b++)
            {
                var moves = (SignalMoves)r.ReadByte();
                var windows = new TimeWindow[r.ReadByte()];
                for (int i = 0; i < windows.Length; i++) windows[i] = new TimeWindow(r.ReadByte(), r.ReadUInt16(), r.ReadUInt16());
                bans!.Add(new TimedBan(moves, windows));
            }
            list.Add((segment, atEnd, new RoadEndControl(junction, source, arm, flags, stopBack, signalArm, bans)));
        }
        return list;
    }
}
