using Godot;

namespace UnitSport.Terrain.Rail;

/// <summary>The boards a line's track side carries (#2087).</summary>
public enum TracksideBoard : byte
{
    /// <summary>Speed announcement: the speed ahead, on an orange board.</summary>
    SpeedAnnounce,
    /// <summary>Speed execution: the speed from here, on a white board.</summary>
    SpeedExecute,
    /// <summary>End of a speed restriction: a white board with a black diagonal.</summary>
    SpeedEnd,
    /// <summary>Catenary: main switch off ahead (an open bar on a blue square on its corner).</summary>
    CatenaryOff,
    /// <summary>Catenary: main switch on (a closed bar).</summary>
    CatenaryOn,
    /// <summary>Catenary: lower the pantograph (a horizontal bar).</summary>
    PantographDown,
    /// <summary>Catenary: raise the pantograph (an upright bar).</summary>
    PantographUp,
    /// <summary>Catenary: end of the overhead line (a white frame).</summary>
    CatenaryEnd,
}

/// <summary>
/// Track-side boards and kilometre posts (#2087), each a short parts list emitted into a road tile's mesh where it stands
/// (<see cref="RailParts.AppendTo"/>: many of them, one mesh per tile, no node each) or as a node in the model viewer.
/// Frame: the board stands at the origin beside the track, facing +z (the trains it speaks to). Speed boards 0.9 m wide
/// at 2.0 m; kilometre posts a white plate with the kilometre over the hectometre on a 1.3 m post; catenary boards a
/// 0.7 m blue square on its corner at 3.5 m (after the FDV's look; their exact Swiss drawings were not found online).
/// Numbers are seven-segment bars (<see cref="Number"/>).
/// </summary>
public static class RailTrackside
{
    /// <summary>
    /// Draws <paramref name="number"/> as seven-segment bars <paramref name="height"/> tall, centred at
    /// <paramref name="centre"/> on a face looking along <paramref name="normal"/> (±x or ±z).
    /// </summary>
    public static void Number(RailParts p, Vector3 centre, Vector3 normal, int number, float height, Color colour)
    {
        string digits = Math.Max(0, number).ToString(System.Globalization.CultureInfo.InvariantCulture);
        float cell = height * 0.75f;
        var right = Vector3.Up.Cross(normal).Normalized();   // the reader's right on that face
        if (right.LengthSquared() < 0.5f) right = Vector3.Right;
        float start = -(digits.Length - 1) * cell * 0.5f;
        var segments = RailSignals.Segments(height);
        for (int d = 0; d < digits.Length; d++)
        {
            int mask = RailSignals.DigitSegments[digits[d] - '0'];
            var c = centre + right * (start + d * cell) + normal * 0.004f;
            for (int s = 0; s < 7; s++)
            {
                if ((mask >> s & 1) == 0) continue;
                var (at, size) = segments[s];
                var pos = c + right * at.X + Vector3.Up * at.Y;
                var sz = Mathf.Abs(normal.X) > 0.5f ? new Vector3(0.004f, size.Y, size.X) : new Vector3(size.X, size.Y, 0.004f);
                p.Box(pos, sz, colour);
            }
        }
    }

    /// <summary>A board's parts: its post and its face. <paramref name="speed"/> is the km/h a speed board shows.</summary>
    public static RailParts Board(TracksideBoard board, int speed = 80)
    {
        var p = new RailParts();
        var black = RailGeometry.Black;
        var white = RailGeometry.White;
        switch (board)
        {
            case TracksideBoard.SpeedAnnounce:
            case TracksideBoard.SpeedExecute:
            case TracksideBoard.SpeedEnd:
            {
                p.Post(new Vector3(0, 0, -0.05f), 2.6f, 0.08f, RailGeometry.Mast);
                var c = new Vector3(0, 2.2f, 0);
                var face = board == TracksideBoard.SpeedAnnounce ? RailGeometry.Orange : white;
                p.Box(c, new Vector3(0.9f, 0.8f, 0.03f), black);
                p.Box(c + new Vector3(0, 0, 0.016f), new Vector3(0.84f, 0.74f, 0.004f), face);
                if (board == TracksideBoard.SpeedEnd)
                    p.Add(new RailPart(c + new Vector3(0, 0, 0.021f), new Vector3(0.10f, 1.0f, 0.004f), black, new Basis(Vector3.Back, 0.85f)));
                else
                    Number(p, c + new Vector3(0, 0, 0.018f), Vector3.Back, speed / 10, 0.5f, black);
                // the back of the board, plain grey
                p.Box(c + new Vector3(0, 0, -0.016f), new Vector3(0.84f, 0.74f, 0.004f), RailGeometry.Mast);
                break;
            }
            default:
            {
                p.Post(new Vector3(0, 0, -0.05f), 3.9f, 0.08f, RailGeometry.Mast);
                var c = new Vector3(0, 3.5f, 0);
                var diamond = new Basis(Vector3.Back, Mathf.Pi * 0.25f);
                p.Add(new RailPart(c, new Vector3(0.52f, 0.52f, 0.03f), white, diamond));
                p.Add(new RailPart(c + new Vector3(0, 0, 0.016f), new Vector3(0.47f, 0.47f, 0.004f), RailGeometry.CatenaryBlue, diamond));
                var z = new Vector3(0, 0, 0.021f);
                switch (board)
                {
                    case TracksideBoard.CatenaryOff:       // an open bar: two pieces with a gap
                        p.Box(c + z + new Vector3(-0.14f, 0, 0), new Vector3(0.16f, 0.06f, 0.004f), white);
                        p.Box(c + z + new Vector3(0.14f, 0, 0), new Vector3(0.16f, 0.06f, 0.004f), white);
                        break;
                    case TracksideBoard.CatenaryOn:        // a closed U
                        p.Box(c + z + new Vector3(0, -0.10f, 0), new Vector3(0.36f, 0.06f, 0.004f), white);
                        p.Box(c + z + new Vector3(-0.15f, 0.02f, 0), new Vector3(0.06f, 0.26f, 0.004f), white);
                        p.Box(c + z + new Vector3(0.15f, 0.02f, 0), new Vector3(0.06f, 0.26f, 0.004f), white);
                        break;
                    case TracksideBoard.PantographDown:
                        p.Box(c + z, new Vector3(0.40f, 0.07f, 0.004f), white);
                        break;
                    case TracksideBoard.PantographUp:
                        p.Box(c + z, new Vector3(0.07f, 0.40f, 0.004f), white);
                        break;
                    case TracksideBoard.CatenaryEnd:      // a white frame
                        foreach (float s in (ReadOnlySpan<float>)[-1f, 1f])
                        {
                            p.Box(c + z + new Vector3(0, s * 0.13f, 0), new Vector3(0.32f, 0.05f, 0.004f), white);
                            p.Box(c + z + new Vector3(s * 0.13f, 0, 0), new Vector3(0.05f, 0.32f, 0.004f), white);
                        }
                        break;
                }
                p.Add(new RailPart(c + new Vector3(0, 0, -0.016f), new Vector3(0.47f, 0.47f, 0.004f), RailGeometry.Mast, diamond));
                break;
            }
        }
        return p;
    }

    /// <summary>
    /// A kilometre post: a white plate, the kilometre over the hectometre in black on both faces (along ±z, read from a
    /// train either way), on a 1.3 m post. <paramref name="metres"/> along the line.
    /// </summary>
    public static RailParts KilometrePost(int metres)
    {
        var p = new RailParts();
        int km = metres / 1000, hm = metres % 1000 / 100;
        p.Post(Vector3.Zero, 1.3f, 0.07f, RailGeometry.White.Darkened(0.2f));
        var c = new Vector3(0, 1.55f, 0);
        p.Box(c, new Vector3(0.40f, 0.52f, 0.03f), RailGeometry.Black);
        foreach (float side in (ReadOnlySpan<float>)[1f, -1f])
        {
            p.Box(c + new Vector3(0, 0, side * 0.016f), new Vector3(0.37f, 0.49f, 0.004f), RailGeometry.White);
            var n = new Vector3(0, 0, side);
            Number(p, c + new Vector3(0, 0.11f, side * 0.018f), n, km, 0.17f, RailGeometry.Black);
            Number(p, c + new Vector3(0, -0.12f, side * 0.018f), n, hm, 0.15f, RailGeometry.Black);
        }
        return p;
    }
}
