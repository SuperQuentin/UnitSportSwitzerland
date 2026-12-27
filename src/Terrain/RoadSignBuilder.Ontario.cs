using Godot;
using UnitSport.Terrain.Format;

namespace UnitSport.Terrain;

/// <summary>
/// Ontario's signs (#2223, P6a of #2183): <see cref="PointPropType.OtmSign"/> props drawn after the Ontario Traffic Manual,
/// Book 5 (Ra-1 STOP and its Ra-1t ALL-WAY tab, Ra-2 YIELD, Rb-1 MAXIMUM, Rb-21 ONE WAY, Rb-79R NO RIGHT TURN ON RED) and
/// Book 8 (street-name blades, 400-series guide signs): the plate as flat layers a centimetre apart (#1079), the words as
/// <see cref="Label3D"/>s (<see cref="OtmLabels"/>). Sizes: <see cref="OtmSigns"/>; sources:
/// <c>docs/notes/tools/ontario-street-sources.md</c>.
/// </summary>
public static partial class RoadSignBuilder
{
    // OTM Book 5 s. 1.6 colours: regulatory red, white, black; Book 8 guide green
    private static readonly Color OtmRed = new(0.74f, 0.09f, 0.12f);
    private static readonly Color OtmGreen = new(0.0f, 0.42f, 0.25f);
    // a crossover's flasher lens, unlit (MUTCDC amber)
    private static readonly Color BeaconAmber = new(0.85f, 0.55f, 0.08f);

    /// <summary>A layer's step in front of the one behind it.</summary>
    private const float Layer = 0.01f;

    /// <summary>A street-name blade's name until the road data carries street names (P2 of #2183): only the model viewer shows one.</summary>
    public const string BladeSample = "Richmond St";

    /// <summary>A guide sign's legend until signs are placed from data: London's Highway 401 exit, for the model viewer.</summary>
    public const string GuideSample = "401\nEXIT 186\nWellington Rd";

    private static void AppendOtm(RoadPointProp p, List<Vector3> vertices, List<Color> colors, List<Vector2> uvs,
        List<Vector2> uv2s, List<int> indices)
    {
        var (foot, front, right) = Frame(p);
        var (w, h) = OtmSigns.Plate(p.Variant);
        var kind = OtmSigns.KindOf(p.Variant);
        float top = p.Height, bottom = top - h;
        void Poly(Color colour, Vector3[] ring) => Polygon(vertices, colors, uvs, uv2s, indices, colour.SrgbToLinear(), ring);
        Vector3[] Rect(Vector3 c, float hw, float hh) =>
            [c - right * hw + Vector3.Down * hh, c + right * hw + Vector3.Down * hh, c + right * hw + Vector3.Up * hh, c - right * hw + Vector3.Up * hh];

        // the posts: one under a plate, two under a guide sign (Book 8: breakaway posts at a third in from each edge)
        if (kind == OtmSignKind.Guide400)
        {
            Post(foot - right * (w / 3f), 0.10f, top);
            Post(foot + right * (w / 3f), 0.10f, top);
        }
        else Post(foot, OtmSigns.PoleDiameter, top);
        if (kind is OtmSignKind.Stop or OtmSignKind.StopAllWay)
        {
            // a red retroreflective strip down the STOP's post, facing the driver (OTM Book 5, the 2021 option)
            float r = OtmSigns.PoleDiameter * 0.5f;
            var f = foot + front * (r + 0.002f);
            Quad(vertices, colors, uvs, uv2s, indices, OtmRed.SrgbToLinear(), f - right * r * 0.8f + Vector3.Up * OtmSigns.StripFrom,
                f + right * r * 0.8f + Vector3.Up * OtmSigns.StripFrom, f + right * r * 0.8f + Vector3.Up * (bottom - 0.05f), f - right * r * 0.8f + Vector3.Up * (bottom - 0.05f));
        }
        void Post(Vector3 at, float size, float height)
        {
            float r = size * 0.5f;
            var corners = new[] { front * r + right * r, front * r - right * r, -front * r - right * r, -front * r + right * r };
            for (int k = 0; k < 4; k++)
            {
                var a = corners[k];
                var b = corners[(k + 1) % 4];
                Quad(vertices, colors, uvs, uv2s, indices, Pole.SrgbToLinear(),
                    at + a + Vector3.Down * Sink, at + b + Vector3.Down * Sink, at + b + Vector3.Up * height, at + a + Vector3.Up * height);
            }
        }

        float offset = (kind == OtmSignKind.Guide400 ? 0.10f : OtmSigns.PoleDiameter) * 0.5f + 0.01f;
        var face = foot + front * offset;
        Vector3 Mid(float y) => face + Vector3.Up * y;

        if (OtmSigns.IsPxo(kind))
        {
            // a crossover's assembly (OTM Book 5 s. 4.2): the Ra-4 or Ra-5 sign (black legend and border on white), the Ra-4t tab
            // under it, and on Types A-C a bar of two amber flashers under that (drawn dark: nothing flashes yet)
            var sc = Mid(top - OtmSigns.PxoHeight * 0.5f);
            Poly(Back, Rect(sc - front * PlateThickness, OtmSigns.PxoWidth * 0.5f, OtmSigns.PxoHeight * 0.5f));
            Poly(Black, Rect(sc, OtmSigns.PxoWidth * 0.5f, OtmSigns.PxoHeight * 0.5f));
            Poly(White, Rect(sc + front * Layer, OtmSigns.PxoWidth * 0.5f - 0.02f, OtmSigns.PxoHeight * 0.5f - 0.02f));
            var ink = sc + front * (2 * Layer);
            Vector3 P(float x, float y) => ink + right * x + Vector3.Up * y;
            void Stroke(float x0, float y0, float x1, float y1, float t)
            {
                var d = new Vector2(x1 - x0, y1 - y0).Normalized() * (t * 0.5f);
                Poly(Black, [P(x0 + d.Y, y0 - d.X), P(x1 + d.Y, y1 - d.X), P(x1 - d.Y, y1 + d.X), P(x0 - d.Y, y0 + d.X)]);
            }
            if (kind is OtmSignKind.PxoX or OtmSignKind.PxoXBeacons)
            {
                // Ra-4: the large X
                Stroke(-0.21f, -0.29f, 0.21f, 0.29f, 0.10f);
                Stroke(-0.21f, 0.29f, 0.21f, -0.29f, 0.10f);
            }
            else
            {
                // Ra-5R/L: a walking person over the crosswalk's bars, walking into the road (left on the right side's sign)
                float m = kind is OtmSignKind.PxoWalkRight or OtmSignKind.PxoWalkRightBeacons ? -1f : 1f;
                Poly(Black, Octagon(P(0.03f * m, 0.25f), right, 0.05f));
                Stroke(0.02f * m, 0.18f, -0.03f * m, 0.0f, 0.09f);                                      // body
                Stroke(-0.03f * m, 0.0f, 0.08f * m, -0.17f, 0.06f);                                     // front leg
                Stroke(-0.03f * m, 0.0f, -0.12f * m, -0.17f, 0.06f);                                    // back leg
                Stroke(0.01f * m, 0.15f, 0.11f * m, 0.04f, 0.05f);                                      // front arm
                Stroke(0.0f, 0.15f, -0.10f * m, 0.06f, 0.05f);                                          // back arm
                for (int k = -2; k <= 2; k++) Stroke(k * 0.1f - 0.03f, -0.27f, k * 0.1f + 0.03f, -0.27f, 0.04f);   // the crosswalk
            }
            float tabTop = top - OtmSigns.PxoHeight - OtmSigns.PxoTabGap;
            var tc = Mid(tabTop - OtmSigns.PxoTabHeight * 0.5f);
            Poly(Back, Rect(tc - front * PlateThickness, OtmSigns.PxoTabWidth * 0.5f, OtmSigns.PxoTabHeight * 0.5f));
            Poly(Black, Rect(tc, OtmSigns.PxoTabWidth * 0.5f, OtmSigns.PxoTabHeight * 0.5f));
            Poly(White, Rect(tc + front * Layer, OtmSigns.PxoTabWidth * 0.5f - 0.015f, OtmSigns.PxoTabHeight * 0.5f - 0.015f));
            if (OtmSigns.HasBeacons(kind))
            {
                var bc = Mid(tabTop - OtmSigns.PxoTabHeight - OtmSigns.BeaconGap - OtmSigns.BeaconHeight * 0.5f);
                Poly(Back, Rect(bc - front * PlateThickness, OtmSigns.PxoWidth * 0.5f, OtmSigns.BeaconHeight * 0.5f));
                Poly(Black, Rect(bc, OtmSigns.PxoWidth * 0.5f, OtmSigns.BeaconHeight * 0.5f));
                foreach (float x in (ReadOnlySpan<float>)[-0.17f, 0.17f])
                    Poly(BeaconAmber, Rect(bc + front * Layer + right * x, 0.09f, OtmSigns.BeaconHeight * 0.5f - 0.03f));
            }
            return;
        }
        if (kind == OtmSignKind.PxoNoPassing)
        {
            // Ra-10 (#2242): black legend and border on white under a red top band
            var c = Mid((top + bottom) * 0.5f);
            Poly(Back, Rect(c - front * PlateThickness, w * 0.5f, h * 0.5f));
            Poly(Black, Rect(c, w * 0.5f, h * 0.5f));
            Poly(White, Rect(c + front * Layer, w * 0.5f - 0.015f, h * 0.5f - 0.015f));
            Poly(OtmRed, Rect(Mid(top - 0.09f) + front * (2 * Layer), w * 0.5f - 0.03f, 0.06f));
            return;
        }
        if (kind == OtmSignKind.StopHereOnRed)
        {
            // Rb-78 (#2438): black legend and border on white, STOP HERE over a thick arrow pointing down to the left (toward the
            // line, the sign standing right of it) beside ON RED (Book 5 p. 207-210)
            var c = Mid((top + bottom) * 0.5f);
            Poly(Back, Rect(c - front * PlateThickness, w * 0.5f, h * 0.5f));
            Poly(Black, Rect(c, w * 0.5f, h * 0.5f));
            Poly(White, Rect(c + front * Layer, w * 0.5f - 0.015f, h * 0.5f - 0.015f));
            // the arrow in the lower left quarter, from upper right down to lower left: a shaft and a head at its tip (two convex
            // pieces: Polygon fans)
            var o = Mid(bottom + h * 0.27f) + front * (2 * Layer) - right * (w * 0.20f);
            Vector3 A(float x, float y) => o + right * x + Vector3.Up * y;
            Poly(Black, [A(-0.034f, -0.070f), A(0.138f, 0.102f), A(0.102f, 0.138f), A(-0.070f, -0.034f)]);
            Poly(Black, [A(-0.13f, -0.13f), A(-0.0025f, -0.1015f), A(-0.1015f, -0.0025f)]);
            return;
        }
        if (kind is OtmSignKind.DoNotEnter or OtmSignKind.WrongWay)
        {
            // Rb-19 (#2488): a red disc with a white bar on white; Rb-20 the same over a red WRONG WAY panel (Book 5 p. 97-101)
            var c = Mid((top + bottom) * 0.5f);
            Poly(Back, Rect(c - front * PlateThickness, w * 0.5f, h * 0.5f));
            Poly(White, Rect(c, w * 0.5f, h * 0.5f));
            float side = w, discY = top - side * 0.5f;
            var dc = Mid(discY) + front * Layer;
            Poly(OtmRed, Disc(dc, right, side * 0.42f));
            Poly(White, Rect(dc + front * Layer, side * 0.30f, side * 0.07f));
            if (kind == OtmSignKind.WrongWay)
                Poly(OtmRed, Rect(Mid(bottom + (h - side) * 0.5f) + front * Layer, w * 0.5f - 0.03f, (h - side) * 0.5f - 0.03f));
            return;
        }
        if (OtmSigns.SpeedOf(p.Variant) is not null || kind == OtmSignKind.NoRightTurnOnRed)
        {
            // Rb-1, Rb-79R: black legend and a thin black border on white (Book 5 s. 3.1)
            var c = Mid((top + bottom) * 0.5f);
            Poly(Back, Rect(c - front * PlateThickness, w * 0.5f, h * 0.5f));
            Poly(Black, Rect(c, w * 0.5f, h * 0.5f));
            Poly(White, Rect(c + front * Layer, w * 0.5f - 0.015f, h * 0.5f - 0.015f));
            return;
        }
        switch (kind)
        {
            case OtmSignKind.Stop:
            case OtmSignKind.StopAllWay:
            {
                // Ra-1: a red octagon, a white border; the ALL-WAY tab under it (Book 5 s. 2.1)
                var c = Mid(top - OtmSigns.StopSide * 0.5f);
                Poly(Back, Octagon(c - front * PlateThickness, right, OtmSigns.StopSide * 0.5f));
                Poly(White, Octagon(c, right, OtmSigns.StopSide * 0.5f));
                Poly(OtmRed, Octagon(c + front * Layer, right, OtmSigns.StopSide * 0.5f - OtmSigns.StopBorder));
                if (kind == OtmSignKind.StopAllWay)
                {
                    var t = Mid(bottom + OtmSigns.AllWayHeight * 0.5f);
                    Poly(Back, Rect(t - front * PlateThickness, OtmSigns.AllWayWidth * 0.5f, OtmSigns.AllWayHeight * 0.5f));
                    Poly(Black, Rect(t, OtmSigns.AllWayWidth * 0.5f, OtmSigns.AllWayHeight * 0.5f));
                    Poly(White, Rect(t + front * Layer, OtmSigns.AllWayWidth * 0.5f - 0.015f, OtmSigns.AllWayHeight * 0.5f - 0.015f));
                }
                return;
            }
            case OtmSignKind.Yield:
            {
                // Ra-2: on its tip, a broad red border (a sixth of the side) round a white field, no words (Book 5 s. 2.2)
                float side = OtmSigns.YieldSide, th = h;
                var c = Mid((top + bottom) * 0.5f) + Vector3.Up * (th / 6f);
                Poly(Back, Triangle(c - front * PlateThickness, right, side, th));
                Poly(OtmRed, Triangle(c, right, side, th));
                float s = 1f - side / 6f / (th / 3f);
                Poly(White, Triangle(c + front * Layer, right, side * s, th * s));
                return;
            }
            case OtmSignKind.OneWayRight:
            case OtmSignKind.OneWayLeft:
            {
                // Rb-21: a white arrow on black, its words in black inside the arrow (Book 5)
                var c = Mid((top + bottom) * 0.5f);
                Poly(Back, Rect(c - front * PlateThickness, w * 0.5f, h * 0.5f));
                Poly(Black, Rect(c, w * 0.5f, h * 0.5f));
                float dir = kind == OtmSignKind.OneWayRight ? 1f : -1f;
                Vector3 A(float x, float y) => c + front * Layer + right * (x * dir) + Vector3.Up * y;
                float hx = w * 0.5f - 0.03f, shaft = h * 0.22f, head = h * 0.42f, neck = hx - h * 0.45f;
                Poly(White, kind == OtmSignKind.OneWayRight
                    ? [A(-hx, -shaft), A(neck, -shaft), A(neck, -head), A(hx, 0), A(neck, head), A(neck, shaft), A(-hx, shaft)]
                    : [A(-hx, shaft), A(neck, shaft), A(neck, head), A(hx, 0), A(neck, -head), A(neck, -shaft), A(-hx, -shaft)]);
                return;
            }
            case OtmSignKind.ExitGore:
            {
                // G121 (#2488): EXIT and an arrow up to the right, white on green with a white border (Book 8 p. 35-37)
                var c = Mid((top + bottom) * 0.5f);
                Poly(Back, Rect(c - front * PlateThickness, w * 0.5f, h * 0.5f));
                Poly(White, Rect(c, w * 0.5f, h * 0.5f));
                Poly(OtmGreen, Rect(c + front * Layer, w * 0.5f - 0.03f, h * 0.5f - 0.03f));
                var o = Mid(bottom + h * 0.30f) + front * (2 * Layer);
                Vector3 A(float x, float y) => o + right * x + Vector3.Up * y;
                // the shaft from lower left to upper right, the head at its tip
                Poly(White, [A(-0.20f, -0.26f), A(0.10f, 0.04f), A(0.04f, 0.10f), A(-0.26f, -0.20f)]);
                Poly(White, [A(0.24f, 0.24f), A(0.24f, -0.04f), A(-0.04f, 0.24f)]);
                return;
            }
            case OtmSignKind.StreetName:
            case OtmSignKind.Guide400:
            {
                // white legend and border on green (Book 8)
                var c = Mid((top + bottom) * 0.5f);
                float edge = kind == OtmSignKind.Guide400 ? 0.05f : 0.012f;
                if (kind == OtmSignKind.StreetName)
                {
                    // a blade reads from both sides (#2242): its back is a face too
                    Poly(White, Rect(c - front * PlateThickness, w * 0.5f, h * 0.5f));
                    Poly(OtmGreen, Rect(c - front * (PlateThickness + Layer), w * 0.5f - edge, h * 0.5f - edge));
                }
                else Poly(Back, Rect(c - front * PlateThickness, w * 0.5f, h * 0.5f));
                Poly(White, Rect(c, w * 0.5f, h * 0.5f));
                Poly(OtmGreen, Rect(c + front * Layer, w * 0.5f - edge, h * 0.5f - edge));
                if (kind == OtmSignKind.Guide400)
                {
                    // the King's Highway shield over the legend: a white crowned shield (Book 8)
                    var s = c + front * (2 * Layer) + Vector3.Up * (h * 0.27f);
                    Vector3 S(float x, float y) => s + right * x + Vector3.Up * y;
                    Poly(White, [S(-0.36f, 0.30f), S(-0.18f, 0.36f), S(0, 0.30f), S(0.18f, 0.36f), S(0.36f, 0.30f), S(0.36f, -0.12f), S(0, -0.38f), S(-0.36f, -0.12f)]);
                }
                return;
            }
        }
    }

    /// <summary>A disc of <paramref name="radius"/> facing along the plate's normal, as a 24-gon.</summary>
    private static Vector3[] Disc(Vector3 c, Vector3 right, float radius)
    {
        var ring = new Vector3[24];
        for (int k = 0; k < ring.Length; k++)
        {
            float a = k * Mathf.Tau / ring.Length;
            ring[k] = c + right * (Mathf.Cos(a) * radius) + Vector3.Up * (Mathf.Sin(a) * radius);
        }
        return ring;
    }

    /// <summary>An octagon with flat top and sides, <paramref name="apothem"/> from its centre to each flat.</summary>
    private static Vector3[] Octagon(Vector3 c, Vector3 right, float apothem)
    {
        float r = apothem / Mathf.Cos(Mathf.Pi / 8f);
        var ring = new Vector3[8];
        for (int k = 0; k < 8; k++)
        {
            float a = Mathf.Pi / 8f + k * Mathf.Pi / 4f;
            ring[k] = c + right * (r * Mathf.Cos(a)) + Vector3.Up * (r * Mathf.Sin(a));
        }
        return ring;
    }

    /// <summary>An Ontario sign's words: white on a STOP and on green, black elsewhere; letter sizes after Book 5's tables.</summary>
    private static void OtmLabels(RoadTile? tile, RoadPointProp p, List<Label> labels)
    {
        var (foot, front, right) = Frame(p);
        var (w, h) = OtmSigns.Plate(p.Variant);
        var kind = OtmSigns.KindOf(p.Variant);
        float top = p.Height, bottom = top - h;
        float offset = (kind == OtmSignKind.Guide400 ? 0.10f : OtmSigns.PoleDiameter) * 0.5f + 0.01f + 0.03f;
        Vector3 At(float y, float x = 0) => foot + front * offset + Vector3.Up * y + right * x;
        void Add(Vector3 at, string text, float width, Color ink, float scale) => labels.Add(new Label(at, front, text, width, ink, scale));

        if (OtmSigns.SpeedOf(p.Variant) is int kmh)
        {
            // Rb-1: MAXIMUM over the number (Book 5 s. 3.1: 100 mm and 250 mm letters)
            Add(At(top - h * 0.22f), "MAXIMUM", w, Black, 1.0f);
            Add(At(bottom + h * 0.40f), kmh.ToString(System.Globalization.CultureInfo.InvariantCulture), w, Black, 3.2f);
            return;
        }
        switch (kind)
        {
            case OtmSignKind.Stop:
            case OtmSignKind.StopAllWay:
                // Ra-1: 250 mm letters on a 750 mm octagon
                Add(At(top - OtmSigns.StopSide * 0.5f), "STOP", w, White, 2.2f);
                if (kind == OtmSignKind.StopAllWay) Add(At(bottom + OtmSigns.AllWayHeight * 0.5f), "ALL-WAY", OtmSigns.AllWayWidth, Black, 1.3f);
                break;
            case OtmSignKind.NoRightTurnOnRed:
                Add(At((top + bottom) * 0.5f), "NO\nRIGHT TURN\nON RED", w, Black, 1.25f);
                break;
            case OtmSignKind.StopHereOnRed:
                Add(At(top - h * 0.25f), "STOP\nHERE", w, Black, 1.45f);   // the top half: two lines that keep clear of the lower half (#2438)
                Add(At(bottom + h * 0.24f, w * 0.20f), "ON\nRED", w * 0.45f, Black, 1.25f);
                break;
            case OtmSignKind.PxoNoPassing:
                Add(At(bottom + h * 0.42f), "NO PASSING\nHERE TO\nCROSSING", w * 0.9f, Black, 1.0f);
                break;
            case var k when OtmSigns.IsPxo(k):
                // Ra-4t: STOP FOR PEDESTRIANS (Book 5 s. 4.2), in the tab under the sign
                Add(At(top - OtmSigns.PxoHeight - OtmSigns.PxoTabGap - OtmSigns.PxoTabHeight * 0.5f), "STOP\nFOR\nPEDESTRIANS",
                    OtmSigns.PxoTabWidth, Black, 1.05f);
                break;
            case OtmSignKind.OneWayRight:
            case OtmSignKind.OneWayLeft:
                Add(At((top + bottom) * 0.5f, kind == OtmSignKind.OneWayRight ? -0.08f : 0.08f), "ONE WAY", w * 0.6f, Black, 0.95f);
                break;
            case OtmSignKind.StreetName:
            {
                // the street's name (#2242: the tile's STNM), on both faces of the blade, smaller for a long name to keep one line
                string name = (tile is null ? null : OtmSigns.NameOf(tile, p)) ?? BladeSample;
                float scale = Mathf.Min(1.1f, 13f / Mathf.Max(1, name.Length));
                Add(At((top + bottom) * 0.5f), name, w, GantryInk, scale);
                labels.Add(new Label(foot - front * offset + Vector3.Up * ((top + bottom) * 0.5f), -front, name, w, GantryInk, scale));
                break;
            }
            case OtmSignKind.Guide400:
            {
                // its words (#2488): the tile's name, "<route>\nEXIT <n>\n<destination>" (the shield's number, then the legend)
                string text = (tile is null ? null : OtmSigns.NameOf(tile, p)) ?? GuideSample;
                int cut = text.IndexOf('\n');
                Add(At(bottom + h * 0.30f), cut < 0 ? text : text[(cut + 1)..], w, GantryInk, 2.6f);
                if (cut > 0) Add(At(top - h * 0.23f), text[..cut], 0.6f, Black, 2.4f);
                break;
            }
            case OtmSignKind.ExitGore:
                Add(At(top - h * 0.24f), "EXIT", w, GantryInk, 2.2f);
                break;
            case OtmSignKind.WrongWay:
                Add(At(bottom + (h - w) * 0.5f), "WRONG\nWAY", w * 0.9f, White, 1.25f);
                break;
        }
    }

    // ---- a crossover's overhead signs (#2242) ---------------------------------------------------

    private const float PxoPole = SignalBuilder.PxoPole, PxoArm = 0.12f;

    /// <summary>A crossover's overhead poles, arms and signs into the road mesh (the lamps are <c>SignalLamps</c>' beacons).</summary>
    private static void AppendPxoOverhead(RoadPointProp p, List<Vector3> vertices, List<Color> colors, List<Vector2> uvs, List<Vector2> uv2s, List<int> indices)
    {
        void Poly(Color colour, Vector3[] ring) => Polygon(vertices, colors, uvs, uv2s, indices, colour.SrgbToLinear(), ring);
        void Box(Vector3 a, Vector3 b, Vector3 across, float size, Color colour)
        {
            // a square tube from a to b, across one axis and up (or along) the other
            var d = (b - a).Normalized();
            var u = across.Normalized() * (size * 0.5f);
            var v = d.Cross(u).Normalized() * (size * 0.5f);
            Vector3[] k = [u + v, -u + v, -u - v, u - v];
            for (int i = 0; i < 4; i++)
                Quad(vertices, colors, uvs, uv2s, indices, colour.SrgbToLinear(), a + k[i], a + k[(i + 1) % 4], b + k[(i + 1) % 4], b + k[i]);
        }
        foreach (var o in SignalBuilder.PxoOverheads(p))
        {
            var pole = new Color(0.62f, 0.63f, 0.64f);
            Box(o.Foot + Vector3.Down * Sink, o.Foot + Vector3.Up * (o.Top - o.Foot.Y), o.Front, PxoPole, pole);
            var armFrom = o.Foot + Vector3.Up * (o.Top - o.Foot.Y);
            Box(armFrom, o.ArmEnd, o.Front, PxoArm, pole);
            float hw = o.Level1 ? OtmSigns.OverheadXWidth * 0.5f : OtmSigns.PxoWidth * 0.5f;
            float hh = o.Level1 ? OtmSigns.OverheadXHeight * 0.5f : OtmSigns.PxoHeight * 0.5f;
            Vector3[] Rect(Vector3 at, float x, float y) =>
                [at - o.Right * x + Vector3.Down * y, at + o.Right * x + Vector3.Down * y, at + o.Right * x + Vector3.Up * y, at - o.Right * x + Vector3.Up * y];
            // hangers from the arm
            foreach (float x in (ReadOnlySpan<float>)[-hw * 0.6f, hw * 0.6f])
                Box(o.Sign + o.Right * x + Vector3.Up * hh, o.Sign + o.Right * x + Vector3.Up * (o.Top - o.Sign.Y), o.Front, 0.03f, pole);
            // the sign, its back the same as its face (it is read from both sides only on a one-way road's far side: drawn plain)
            Poly(Back, Rect(o.Sign - o.Front * PlateThickness, hw, hh));
            if (o.Level1)
            {
                // Wc-20: a black X on an internally lit yellow box
                Poly(new Color(0.98f, 0.82f, 0.10f), Rect(o.Sign, hw, hh));
                var ink = o.Sign + o.Front * Layer;
                Vector3 P(float x, float y) => ink + o.Right * x + Vector3.Up * y;
                void Stroke(float x0, float y0, float x1, float y1, float t)
                {
                    var d = new Vector2(x1 - x0, y1 - y0).Normalized() * (t * 0.5f);
                    Poly(Black, [P(x0 + d.Y, y0 - d.X), P(x1 + d.Y, y1 - d.X), P(x1 - d.Y, y1 + d.X), P(x0 - d.Y, y0 + d.X)]);
                }
                Stroke(-0.16f, -0.15f, 0.16f, 0.15f, 0.07f);
                Stroke(-0.16f, 0.15f, 0.16f, -0.15f, 0.07f);
                // the beacons' black backboards
                foreach (var lamp in o.Lamps)
                    Poly(Black, Rect(lamp - o.Front * 0.1f, OtmSigns.OverheadLamp * 0.5f + 0.05f, OtmSigns.OverheadLamp * 0.5f + 0.05f));
            }
            else
            {
                // Ra-5 over the road: black border, white, a walking person; the flashers' black bar under it
                Poly(Black, Rect(o.Sign, hw, hh));
                Poly(White, Rect(o.Sign + o.Front * Layer, hw - 0.02f, hh - 0.02f));
                var ink = o.Sign + o.Front * (2 * Layer);
                Vector3 P(float x, float y) => ink + o.Right * x + Vector3.Up * y;
                void Stroke(float x0, float y0, float x1, float y1, float t)
                {
                    var d = new Vector2(x1 - x0, y1 - y0).Normalized() * (t * 0.5f);
                    Poly(Black, [P(x0 + d.Y, y0 - d.X), P(x1 + d.Y, y1 - d.X), P(x1 - d.Y, y1 + d.X), P(x0 - d.Y, y0 + d.X)]);
                }
                Poly(Black, Octagon(P(0.03f, 0.25f), o.Right, 0.05f));
                Stroke(0.02f, 0.18f, -0.03f, 0.0f, 0.09f);
                Stroke(-0.03f, 0.0f, 0.08f, -0.17f, 0.06f);
                Stroke(-0.03f, 0.0f, -0.12f, -0.17f, 0.06f);
                Stroke(0.01f, 0.15f, 0.11f, 0.04f, 0.05f);
                Stroke(0.0f, 0.15f, -0.10f, 0.06f, 0.05f);
                for (int k = -2; k <= 2; k++) Stroke(k * 0.1f - 0.03f, -0.27f, k * 0.1f + 0.03f, -0.27f, 0.04f);
                Poly(Black, Rect(o.Sign + Vector3.Down * (hh + 0.12f), hw, 0.09f));
            }
        }
    }
}
