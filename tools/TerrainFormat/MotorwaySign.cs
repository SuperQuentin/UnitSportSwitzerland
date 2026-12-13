namespace UnitSport.Terrain.Format;

/// <summary>
/// The Swiss motorway signals RoadGen stands round interchanges (#2196, <c>docs/notes/tools/motorway-signs.md</c>), by their
/// SSV (SR 741.21) Anhang 2 number: the value is the number's last two digits.
/// </summary>
public enum MotorwaySignal : byte
{
    /// <summary>4.01 Autobahn: where an entrance ramp starts (SSV Art. 85).</summary>
    Motorway = 1,
    /// <summary>4.02 Ende der Autobahn: on an exit ramp before it meets the ordinary road.</summary>
    MotorwayEnd = 2,
    /// <summary>4.03 Autostrasse (an expressway's entrance).</summary>
    Expressway = 3,
    /// <summary>4.04 Ende der Autostrasse.</summary>
    ExpresswayEnd = 4,
    /// <summary>4.60 Ankündigung des nächsten Anschlusses: blue, the exit's name and "1000 m", the exit number plate (4.59) under it.</summary>
    NextExit = 60,
    /// <summary>4.61 Vorwegweiser bei Anschlüssen: a green field (↑ the exit after) over a blue one (↗ the exit's places, "500 m").</summary>
    ExitAdvance = 61,
    /// <summary>4.62 Wegweiser bei Anschlüssen: blue, the exit's name and up to two places, ↗; the number plate under it. Where the exit lane opens.</summary>
    ExitDirection = 62,
    /// <summary>4.63 Ausfahrtstafel: blue square, a big ↗ and AUSFAHRT / SORTIE / USCITA, in the gore.</summary>
    ExitGore = 63,
    /// <summary>4.64 Trennungstafel: two green panels in the gore, ↙ the carriageway's places, ↘ the branch's.</summary>
    Split = 64,
    /// <summary>4.66 Verzweigungstafel: green, the fork arrow and "1500 m"; the junction's name plate and number plate (4.59.1) under it.</summary>
    Branch = 66,
    /// <summary>4.67 Erster Vorwegweiser bei Verzweigungen: green, ↑ the carriageway's places over ↗ the branch's, "1000 m".</summary>
    BranchFirst = 67,
    /// <summary>4.68 Zweiter Vorwegweiser bei Verzweigungen: as 4.67, "500 m".</summary>
    BranchSecond = 68,
    /// <summary>4.69 Einspurtafeln: green panels over the lanes on a gantry, each with its places and a ↓ to its lanes.</summary>
    LaneSigns = 69,
}

/// <summary>The language of a sign's words (AUSFAHRT / SORTIE / USCITA): the canton's.</summary>
public enum SignLanguage : byte { German = 0, French = 1, Italian = 2 }

/// <summary>
/// A motorway sign round an interchange (#2196, section <c>MWSG</c>), tile-local like every road record (x east, y up, z south).
/// <list type="bullet">
/// <item><see cref="X"/>, <see cref="Y"/>, <see cref="Z"/>: a roadside sign's edge nearest the carriageway, on the ground (its
/// panel reaches away from the road on <see cref="Side"/>: +1 right of the drivers, -1 left, 0 centred on the point: a gore
/// sign, a ramp's pole); a gantry's foot A, beside the carriageway's right edge, and <see cref="EndX"/>.. its foot B beyond the
/// left edge. <see cref="Heading"/>: radians about +Y the panel faces (0 = -Z), toward the arriving drivers.</item>
/// <item><see cref="Bottom"/>: the panel's lower edge above <see cref="Y"/> (SSV Art. 103: 1.50 m by a motorway, 4.50 m over
/// it).</item>
/// <item>What it says: <see cref="Number"/> (the exit number, OSM <c>ref</c>), <see cref="Name"/> (the junction's),
/// <see cref="Exit"/> (where the exit leads), <see cref="Through"/> (where the carriageway goes on), their route numbers
/// (<see cref="ExitRefs"/>, <see cref="ThroughRefs"/>: the red 4.58 plates), <see cref="Distance"/> (m). A gantry's
/// <see cref="ExitAlong"/> / <see cref="ThroughAlong"/>: metres from foot A to the middle of the panel over the exit lane / the
/// lanes going on.</item>
/// </list>
/// The game lays each panel out by its <see cref="Signal"/> (the SSV pictures).
/// </summary>
public sealed class MotorwaySign
{
    public MotorwaySignal Signal { get; init; }
    public SignLanguage Language { get; init; }
    public sbyte Side { get; init; }
    public float X { get; set; }
    public float Y { get; set; }
    public float Z { get; set; }
    public float EndX { get; set; }
    public float EndY { get; set; }
    public float EndZ { get; set; }
    public float Heading { get; set; }
    public float Bottom { get; init; }
    public ushort Distance { get; init; }
    public string Number { get; init; } = "";
    public string Name { get; init; } = "";
    public List<string> Exit { get; init; } = new();
    public List<string> ExitRefs { get; init; } = new();
    public List<string> Through { get; init; } = new();
    public List<string> ThroughRefs { get; init; } = new();
    public float ExitAlong { get; init; }
    public float ThroughAlong { get; init; }

    /// <summary>Spans the carriageway on posts at both ends (4.69).</summary>
    public bool Overhead => Signal == MotorwaySignal.LaneSigns;

    public const byte SectionVersion = 1;

    /// <summary>
    /// <c>version u8</c>, <c>count varint</c>, per sign: signal, language u8, side i8, x y z, end x y z, heading, bottom f32,
    /// distance u16, number, name (strings), exit, exitRefs, through, throughRefs (u8 count, strings), exitAlong, throughAlong f32.
    /// A string is a varint byte count and its UTF-8.
    /// </summary>
    public static void Write(BinaryWriter w, IReadOnlyList<MotorwaySign> signs)
    {
        w.Write(SectionVersion);
        w.Write7BitEncodedInt(signs.Count);
        foreach (var s in signs)
        {
            w.Write((byte)s.Signal);
            w.Write((byte)s.Language);
            w.Write(s.Side);
            foreach (float f in (ReadOnlySpan<float>)[s.X, s.Y, s.Z, s.EndX, s.EndY, s.EndZ, s.Heading, s.Bottom]) w.Write(f);
            w.Write(s.Distance);
            Str(w, s.Number);
            Str(w, s.Name);
            foreach (var list in (List<string>[])[s.Exit, s.ExitRefs, s.Through, s.ThroughRefs])
            {
                w.Write(checked((byte)list.Count));
                foreach (var x in list) Str(w, x);
            }
            w.Write(s.ExitAlong);
            w.Write(s.ThroughAlong);
        }
    }

    /// <summary>The section's signs; null for another version (the caller skips it).</summary>
    public static List<MotorwaySign>? Read(BinaryReader r)
    {
        if (r.ReadByte() != SectionVersion) return null;
        int n = r.Read7BitEncodedInt();
        var signs = new List<MotorwaySign>(n);
        for (int k = 0; k < n; k++)
        {
            var signal = (MotorwaySignal)r.ReadByte();
            var language = (SignLanguage)r.ReadByte();
            sbyte side = r.ReadSByte();
            float x = r.ReadSingle(), y = r.ReadSingle(), z = r.ReadSingle(), ex = r.ReadSingle(), ey = r.ReadSingle(), ez = r.ReadSingle();
            float heading = r.ReadSingle(), bottom = r.ReadSingle();
            ushort distance = r.ReadUInt16();
            string number = ReadStr(r), name = ReadStr(r);
            var lists = new List<string>[4];
            for (int i = 0; i < 4; i++)
            {
                lists[i] = new List<string>();
                for (int c = r.ReadByte(); c > 0; c--) lists[i].Add(ReadStr(r));
            }
            float exitAlong = r.ReadSingle(), throughAlong = r.ReadSingle();
            signs.Add(new MotorwaySign
            {
                Signal = signal, Language = language, Side = side, X = x, Y = y, Z = z, EndX = ex, EndY = ey, EndZ = ez, Heading = heading,
                Bottom = bottom, Distance = distance, Number = number, Name = name, Exit = lists[0], ExitRefs = lists[1], Through = lists[2],
                ThroughRefs = lists[3], ExitAlong = exitAlong, ThroughAlong = throughAlong,
            });
        }
        return signs;
    }

    // UTF-8 whatever the writer's encoding (the road file's is ASCII: "Genève" would come back "Gen?ve")
    private static void Str(BinaryWriter w, string s)
    {
        var bytes = System.Text.Encoding.UTF8.GetBytes(s);
        w.Write7BitEncodedInt(bytes.Length);
        w.Write(bytes);
    }

    private static string ReadStr(BinaryReader r) => System.Text.Encoding.UTF8.GetString(r.ReadBytes(r.Read7BitEncodedInt()));

    /// <summary>The language of a canton's signs (a bilingual canton: its majority's).</summary>
    public static SignLanguage LanguageOf(string? canton) => canton switch
    {
        "GE" or "VD" or "NE" or "JU" or "FR" => SignLanguage.French,
        "TI" => SignLanguage.Italian,
        _ => SignLanguage.German,
    };

    /// <summary>The word on a 4.63 gore sign.</summary>
    public static string ExitWord(SignLanguage language) => language switch
    {
        SignLanguage.French => "SORTIE",
        SignLanguage.Italian => "USCITA",
        _ => "AUSFAHRT",
    };
}
