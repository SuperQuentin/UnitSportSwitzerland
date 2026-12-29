using Godot;
using UnitSport.Airports.Info;
using UnitSport.Core;
using UnitSport.Terrain;
using UnitSport.Terrain.Format;
using UnitSport.Terrain.Format.Airports;

namespace UnitSport.Airports.Landside;

/// <summary>What the signs of an airport's street side look like in a country (#2633), and the words on them.</summary>
public sealed record LandsideLook(Color Panel, Color Ink, Color Arrow, Color Zebra, Color Bay, StreetLanguage Language, bool SwissKerb)
{
    /// <summary>
    /// The colours of the signs in the terminal (<see cref="RulesProfile.AirportSigns"/>, #2608), so that the way reads the same
    /// from the car park to the gate. Paint: Swiss crossings and stopping places are yellow (SSV Art. 77, 79), Ontario's white (OTM Book 11).
    /// </summary>
    public static LandsideLook Of(RulesProfile rules, StreetLanguage language)
    {
        var inside = InfoLayout.Look.Of(rules.AirportSigns);
        bool swiss = rules.Id != RulesProfileId.Ontario;
        var paint = swiss ? new Color(0.96f, 0.76f, 0.10f) : new Color(0.93f, 0.93f, 0.92f);
        return new(inside.Panel.LinearToSrgb(), inside.Words.LinearToSrgb(), inside.Arrow.LinearToSrgb(), paint, paint, language, swiss);
    }

    /// <summary>A word as the signs in the terminal have it: in the place's language, then in English while both have room on a finger.</summary>
    private string Both(InfoWord word) => InfoWords.Of(word, InfoWords.Languages(Language)) is { Length: <= 16 } both ? both : InfoWords.Of(word, Language);

    /// <summary>A place's name on a sign.</summary>
    public string Word(AccessPlace? place) => place switch
    {
        null => Both(InfoWord.Terminal),
        { Label.Length: > 0, Kind: AccessPlaceKind.CarPark } => place.Label,
        { Kind: AccessPlaceKind.CarPark } => "P",
        { Kind: AccessPlaceKind.Bus } => place.Label.Length > 0 ? $"Bus {place.Label}" : "Bus",
        { Kind: AccessPlaceKind.Tram } => Language == StreetLanguage.English ? "Streetcar" : "Tram",
        { Kind: AccessPlaceKind.TaxiRank } => "Taxi",
        // (a station by its name, which the train beside it says is one)
        { Name.Length: > 0 and <= LongestName } => place.Name,
        _ => Both(InfoWord.Station),
    };

    /// <summary>What a finger towards the terminal says: which one, where the airport has several with a check-in.</summary>
    public string Word(AirportSite site, SiteTerminal terminal) =>
        terminal.Name is { Length: > 0 and <= LongestName } name && Terminal.TerminalPlace.Arrivals(site).Count > 1 ? name : Word((AccessPlace?)null);

    /// <summary>A longer name makes a blade nobody hangs on a post.</summary>
    private const int LongestName = 18;

    /// <summary>An airport on a road sign: by its name from a motorway, by the word in a town. In the road's language alone, as road signs are.</summary>
    public string Word(AirportSite site, RouteSign sign) => sign.For is [{ Kind: not RouteGoalKind.Airport }, ..]
        // (car parks that share a board by their numbers alone)
        ? sign.For.Count == 1 ? sign.For[0].Words : string.Join(", ", sign.For.Select(f => f.Label[1..]))
        : sign.On is RoadClass.Motorway or RoadClass.Expressway && site.Name.Length is > 0 and <= 34 ? site.Name
        : InfoWords.Of(InfoWord.Airport, Language);

    /// <summary>What is written at a stretch of the kerb: on its post and on the road.</summary>
    public string Word(KerbUse use) => use switch { KerbUse.Taxi => "TAXI", KerbUse.Bus => "BUS", _ => SwissKerb ? "K+R" : "DROP-OFF" };
}

/// <summary>
/// The low-poly pieces of an airport's street side: fingerposts whose blades point the way, the kerb's plates, and paint and paving
/// as flat quads. Each mesh is built once. Lit, vertex coloured, one shared material, the signs' faces shining at night (<c>sign_glow</c>, #3322).
/// </summary>
public static class LandsideMesh
{
    /// <summary>The lowest blade's lower edge (over a head), a blade's height, thickness, and the step from one to the next, metres.</summary>
    public const float Lowest = 2.3f, Blade = 0.24f, Thick = 0.03f, StepUp = 0.27f;
    private const float PoleSide = 0.08f, Tip = 0.16f, Letter = 0.066f, LetterScale = 1.75f;
    /// <summary>How far print stands off its panel, and letters off it, metres: under 8 mm two faces flicker (<c>--zfightcheck</c>).</summary>
    private const float Proud = 0.011f, LettersProud = 0.013f;
    private static readonly Color Pole = new(0.42f, 0.44f, 0.46f), Edge = new(0.30f, 0.31f, 0.33f);

    /// <summary>One blade: what it says and the way it points, as an angle about the post (0 along +X, turning to -Z).</summary>
    public readonly record struct Finger(string Text, float Turn, bool Plane, bool Train = false);

    private static StandardMaterial3D? _shining;
    /// <summary>As <see cref="StopFurniture.BodyMaterial"/>, with the faces' own light by night after it.</summary>
    private static StandardMaterial3D Shining => _shining ??= Styles.StyleKit.Solid(new StandardMaterial3D
    {
        VertexColorUseAsAlbedo = true, Roughness = 0.85f, NextPass = new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/sign_glow.gdshader") },
    });

    /// <summary>Triangles under construction.</summary>
    public sealed class Build
    {
        private readonly List<Vector3> _at = [], _normals = [];
        private readonly List<Color> _colours = [];
        private bool _shines;
        /// <summary>Whether what is added now is a sign's face, which shines by night: kept in the colour's alpha, that the body's material does not read.</summary>
        public bool Shine { get; set; }

        /// <summary>A flat convex polygon seen from the side of <paramref name="normal"/>.</summary>
        public void Polygon(ReadOnlySpan<Vector3> p, Vector3 normal, Color c)
        {
            c = c.SrgbToLinear() with { A = Shine ? 0 : 1 };
            _shines |= Shine;
            for (int i = 1; i + 1 < p.Length; i++)
            {
                // (Godot's front is clockwise)
                bool turned = (p[i] - p[0]).Cross(p[i + 1] - p[0]).Dot(normal) > 0;
                _at.Add(p[0]); _at.Add(turned ? p[i + 1] : p[i]); _at.Add(turned ? p[i] : p[i + 1]);
                for (int k = 0; k < 3; k++) { _normals.Add(normal); _colours.Add(c); }
            }
        }

        /// <summary>A convex outline in the plane of two axes, given a thickness.</summary>
        public void Slab(ReadOnlySpan<Vector2> outline, Vector3 at, Vector3 x, Vector3 y, float thick, Color face, Color edge)
        {
            var z = x.Cross(y).Normalized();
            Span<Vector3> front = stackalloc Vector3[outline.Length], back = stackalloc Vector3[outline.Length];
            var middle = Vector3.Zero;
            for (int i = 0; i < outline.Length; i++)
            {
                front[i] = at + x * outline[i].X + y * outline[i].Y + z * (thick / 2);
                back[i] = front[i] - z * thick;
                middle += (front[i] + back[i]) / (2 * outline.Length);
            }
            Polygon(front, z, face);
            Polygon(back, -z, face);
            for (int i = 0; i < outline.Length; i++)
            {
                int j = (i + 1) % outline.Length;
                var n = (front[j] - front[i]).Cross(z).Normalized();
                if (n.Dot((front[i] + back[j]) / 2 - middle) < 0) n = -n;
                Polygon([front[i], front[j], back[j], back[i]], n, edge);
            }
        }

        public void Box(Vector3 middle, Vector3 size, Color c)
        {
            Vector2[] ring = [new(-size.X / 2, -size.Y / 2), new(size.X / 2, -size.Y / 2), new(size.X / 2, size.Y / 2), new(-size.X / 2, size.Y / 2)];
            Slab(ring, middle, Vector3.Right, Vector3.Up, size.Z, c, c);
        }

        public bool Empty => _at.Count == 0;

        public ArrayMesh Mesh()
        {
            ShowcaseTrace.Mark();
            var arrays = new Godot.Collections.Array();
            arrays.Resize((int)Godot.Mesh.ArrayType.Max);
            arrays[(int)Godot.Mesh.ArrayType.Vertex] = _at.ToArray();
            arrays[(int)Godot.Mesh.ArrayType.Normal] = _normals.ToArray();
            arrays[(int)Godot.Mesh.ArrayType.Color] = _colours.ToArray();
            var mesh = new ArrayMesh();
            mesh.AddSurfaceFromArrays(Godot.Mesh.PrimitiveType.Triangles, arrays);
            return mesh;
        }

        public MeshInstance3D Node(string name) => new() { Name = name, Mesh = Mesh(), MaterialOverride = _shines ? Shining : StopFurniture.BodyMaterial };
    }

    /// <summary>
    /// The aircraft of the signs (SSV 5.50 "Flugplatz"), climbing to the upper right as on the Swiss sign, in convex pieces, one
    /// metre high in its own square.
    /// </summary>
    public static readonly Vector2[][] Plane =
    [
        [new(-0.055f, -0.42f), new(0.055f, -0.42f), new(0.065f, 0.36f), new(0.03f, 0.47f), new(-0.03f, 0.47f), new(-0.065f, 0.36f)],
        [new(-0.46f, -0.13f), new(-0.05f, 0.03f), new(-0.05f, 0.19f), new(-0.46f, -0.04f)],
        [new(0.46f, -0.13f), new(0.05f, 0.03f), new(0.05f, 0.19f), new(0.46f, -0.04f)],
        [new(-0.18f, -0.46f), new(-0.04f, -0.38f), new(-0.04f, -0.27f), new(-0.18f, -0.39f)],
        [new(0.18f, -0.46f), new(0.04f, -0.38f), new(0.04f, -0.27f), new(0.18f, -0.39f)],
    ];

    /// <summary>The aircraft on a face: its size, and turned so many radians to the right from straight up.</summary>
    public static void DrawPlane(Build b, Vector3 at, Vector3 right, Vector3 up, float size, float turn, Color c)
    {
        var (s, k) = MathF.SinCos(turn);
        foreach (var piece in Plane)
        {
            var p = new Vector3[piece.Length];
            for (int i = 0; i < p.Length; i++)
                p[i] = at + right * ((piece[i].X * k + piece[i].Y * s) * size) + up * ((piece[i].Y * k - piece[i].X * s) * size);
            b.Polygon(p, right.Cross(up).Normalized(), c);
        }
    }

    /// <summary>The front of a train on a face, body, window and lamps: a station.</summary>
    public static void DrawTrain(Build b, Vector3 at, Vector3 right, Vector3 up, float size, Color ink, Color field)
    {
        var n = right.Cross(up).Normalized();
        void Rect(float x, float y, float w, float h, float off, Color c)
        {
            var (m, r, u) = (at + (right * x + up * y) * size + n * off, right * (w * size / 2), up * (h * size / 2));
            b.Polygon([m - r - u, m + r - u, m + r + u, m - r + u], n, c);
        }
        Rect(0, 0.08f, 0.72f, 0.84f, 0, ink);
        Rect(0, 0.2f, 0.52f, 0.3f, Proud, field);
        foreach (float x in (ReadOnlySpan<float>)[-0.22f, 0.22f]) Rect(x, -0.18f, 0.13f, 0.13f, Proud, field);
        Rect(0, -0.46f, 1, 0.08f, 0, ink);
    }

    public static float LengthOf(Finger f) => 0.30f + f.Text.Length * Letter * LetterScale + (f.Plane || f.Train ? 0.24f : 0) + Tip;

    /// <summary>The height of a post with so many fingers.</summary>
    public static float HeightOf(int fingers) => Lowest + fingers * StepUp;

    /// <summary>A post with its blades, the first the highest, readable from both sides; its foot at the origin.</summary>
    public static Node3D Fingerpost(IReadOnlyList<Finger> fingers, LandsideLook look)
    {
        var root = new Node3D { Name = "Fingerpost" };
        var b = new Build();
        float top = HeightOf(fingers.Count);
        b.Box(new(0, (top + 0.05f - 0.5f) / 2, 0), new(PoleSide, top + 0.05f + 0.5f, PoleSide), Pole);
        b.Shine = true;
        for (int i = 0; i < fingers.Count; i++)
        {
            var f = fingers[i];
            float y = top - i * StepUp - Blade / 2, length = LengthOf(f), from = PoleSide / 2;
            var along = new Vector3(MathF.Cos(f.Turn), 0, -MathF.Sin(f.Turn));
            var side = along.Cross(Vector3.Up);
            var at = Vector3.Up * y;
            float h = Blade / 2, end = from + length;
            b.Slab([new(from, -h), new(end - Tip, -h), new(end, 0), new(end - Tip, h), new(from, h)], at, along, Vector3.Up, Thick, look.Panel, look.Panel);
            foreach (int face in (ReadOnlySpan<int>)[1, -1])
            {
                var (n, right) = (side * face, along * face);
                // the arrow's head, in its own colour
                var proud = at + n * (Thick / 2 + Proud);
                b.Polygon([proud + along * (end - Tip - 0.05f) + Vector3.Up * (h * 0.55f), proud + along * (end - 0.05f), proud + along * (end - Tip - 0.05f) - Vector3.Up * (h * 0.55f)], n, look.Arrow);
                float text = from + 0.06f, room = length - Tip - 0.12f;
                if (f.Plane) { DrawPlane(b, proud + along * (text + 0.12f), right, Vector3.Up, 0.19f, MathF.PI / 4, look.Ink); text += 0.24f; room -= 0.24f; }
                if (f.Train) { DrawTrain(b, proud + along * (text + 0.12f), right, Vector3.Up, 0.19f, look.Ink, look.Panel); text += 0.24f; room -= 0.24f; }
                root.AddChild(Words(f.Text, at + n * (Thick / 2 + LettersProud) + along * (text + room / 2), n, room + 0.1f, look.Ink, LetterScale));
            }
        }
        root.AddChild(b.Node("Post"));
        return root;
    }

    /// <summary>How wide the board of a station with this name is, metres.</summary>
    public static float BoardWidth(string word) => 0.95f + word.Length * 0.17f;

    /// <summary>A station's entrance: a board on two legs with a train's front and the word, readable from both sides, its foot at the origin.</summary>
    public static Node3D StationBoard(string word, LandsideLook look)
    {
        var root = new Node3D { Name = "StationBoard" };
        var b = new Build();
        var field = look.SwissKerb ? new Color(0.02f, 0.20f, 0.52f) : new Color(0f, 0.43f, 0.26f);
        var white = new Color(0.95f, 0.95f, 0.93f);
        float w = BoardWidth(word), h = 0.62f, y = 3.2f;
        foreach (float x in new[] { -w / 2 + 0.12f, w / 2 - 0.12f }) b.Box(new(x, (y - h / 2 - 0.5f) / 2, 0), new(0.08f, y - h / 2 + 0.5f, 0.08f), Pole);
        b.Shine = true;
        b.Box(new(0, y, 0), new(w, h, 0.09f), field);
        foreach (int face in (ReadOnlySpan<int>)[1, -1])
        {
            var right = Vector3.Right * face;
            var n = Vector3.Back * face;
            void Rect(float x, float cy, float rw, float rh, float z, Color c)
            {
                var m = right * x + Vector3.Up * (y + cy) + n * z;
                b.Polygon([m - right * (rw / 2) - Vector3.Up * (rh / 2), m + right * (rw / 2) - Vector3.Up * (rh / 2), m + right * (rw / 2) + Vector3.Up * (rh / 2), m - right * (rw / 2) + Vector3.Up * (rh / 2)], n, c);
            }
            float at = -w / 2 + 0.38f;
            // the front of a train: body, window, lamps, the rail
            Rect(at, 0.03f, 0.32f, 0.38f, 0.045f + Proud, white);
            Rect(at, 0.10f, 0.24f, 0.13f, 0.045f + 2 * Proud, field);
            Rect(at - 0.10f, -0.09f, 0.05f, 0.05f, 0.045f + 2 * Proud, field);
            Rect(at + 0.10f, -0.09f, 0.05f, 0.05f, 0.045f + 2 * Proud, field);
            Rect(at, -0.22f, 0.44f, 0.035f, 0.045f + Proud, white);
            root.AddChild(Words(word, right * (0.29f) + Vector3.Up * y + n * (0.045f + LettersProud), n, w - 0.75f, white, 2.6f));
        }
        root.AddChild(b.Node("Board"));
        return root;
    }

    /// <summary>A kerb's post: a plate over a head, its face to +Z (who drives up), its foot at the origin.</summary>
    public static Node3D KerbPost(KerbUse use, LandsideLook look)
    {
        // a bus stop is the street's own pole
        if (use == KerbUse.Bus) return StopFurniture.Node(StopPiece.BusPole);
        var root = new Node3D { Name = $"Kerb{use}" };
        var b = new Build();
        string word = look.Word(use);
        const float face = 0.035f;   // the plate's front
        float h = 0.5f, y = 3f + h / 2;   // (over the fingerposts beside it)
        b.Box(new(0, (y + h / 2 - 0.5f) / 2, -0.04f), new(PoleSide, y + h / 2 + 0.5f, PoleSide), Pole);
        var (plate, ink) = use == KerbUse.Taxi ? (new Color(0.98f, 0.80f, 0.08f), new Color(0.07f, 0.07f, 0.08f)) : (new Color(0.05f, 0.28f, 0.62f), new Color(0.97f, 0.97f, 0.97f));
        var label = Words(word, new(0, y, face + LettersProud), Vector3.Back, 6, ink, 2.2f);
        float w = Math.Max(0.6f, WidthOf(label) + 0.2f);
        b.Box(new(0, y, 0.02f), new(w, h, 0.03f), Edge);
        b.Shine = true;
        b.Polygon([new(-w / 2 + 0.02f, y - h / 2 + 0.02f, face + Proud), new(w / 2 - 0.02f, y - h / 2 + 0.02f, face + Proud), new(w / 2 - 0.02f, y + h / 2 - 0.02f, face + Proud), new(-w / 2 + 0.02f, y + h / 2 - 0.02f, face + Proud)], Vector3.Back, plate);
        root.AddChild(b.Node("Post"));
        root.AddChild(label);
        return root;
    }

    /// <summary>An arrow, one metre high in its own square, pointing up.</summary>
    private static readonly Vector2[][] ArrowUp = [[new(-0.09f, -0.5f), new(0.09f, -0.5f), new(0.09f, 0.1f), new(-0.09f, 0.1f)], [new(-0.36f, 0.05f), new(0.36f, 0.05f), new(0, 0.5f)]];

    /// <summary>
    /// A direction sign to the airport, one of its terminals or a car park, its face to +Z, its foot at the origin: the aircraft in its white (or
    /// black) square or the parking P in its own, the name, the arrow. One <see cref="RouteSign.Over"/> others hangs above them on their post. Swiss colours by the road it sends to (SSV Art. 51), Ontario's green (OTM Book 8).
    /// </summary>
    public static Node3D RoadSign(RouteSign sign, string name, LandsideLook look)
    {
        bool large = sign.On is RoadClass.Motorway or RoadClass.Expressway;
        var white = new Color(0.95f, 0.95f, 0.93f);
        var black = new Color(0.06f, 0.06f, 0.06f);
        var green = new Color(0f, 0.43f, 0.26f);
        // (an exit's signs are blue: to the places it serves, Art. 84)
        var (field, ink) = !look.SwissKerb || sign.Onto is RoadClass.Motorway or RoadClass.Expressway ? (green, white)
            : large || sign.On is RoadClass.Ramp or RoadClass.Major || sign.Onto == RoadClass.Major ? (new Color(0f, 0.33f, 0.62f), white) : (white, black);
        float em = large ? 0.46f : sign.On is RoadClass.Major or RoadClass.Ramp ? 0.26f : 0.2f, pad = em * 0.7f, box = em * 1.7f;
        float text = Math.Max(em * 2, name.Length * em * 0.56f), w = pad * 4 + box * 2 + text, h = box + 2 * pad, low = (large ? 1.6f : 2.1f) + sign.Over * (h + 0.05f), y = low + h / 2;
        var root = new Node3D { Name = "AirportRoadSign" };
        var b = new Build();
        float legs = w > 2.4f ? w * 0.32f : 0;
        float side = large ? 0.14f : 0.08f;
        foreach (float x in legs > 0 ? new[] { -legs, legs } : [0f]) 
        {
            // (from the ground, or from behind the board below)
            float foot = sign.Over > 0 ? low - 0.13f : -1, top = low + h - 0.1f;
            b.Box(new(x, (foot + top) / 2, -side / 2 - 0.02f), new(side, top - foot, side), Pole);
        }
        b.Box(new(0, y, 0), new(w, h, 0.04f), new Color(0.60f, 0.62f, 0.64f));
        void Rect(float x, float cy, float rw, float rh, float z, Color c) =>
            b.Polygon([new(x - rw / 2, cy - rh / 2, z), new(x + rw / 2, cy - rh / 2, z), new(x + rw / 2, cy + rh / 2, z), new(x - rw / 2, cy + rh / 2, z)], Vector3.Back, c);
        b.Shine = true;
        Rect(0, y, w, h, 0.032f, ink);
        Rect(0, y, w - em * 0.24f, h - em * 0.24f, 0.044f, field);
        // the arrow on the side it points to
        bool left = sign.Turn is RouteTurn.Left or RouteTurn.HalfLeft;
        float arrow = (w / 2 - pad - box / 2) * (left ? -1 : 1), plane = left ? -w / 2 + pad * 2 + box * 1.5f : -w / 2 + pad + box / 2, words = plane + box / 2 + pad + text / 2;
        bool park = sign.For is [{ Kind: RouteGoalKind.CarPark }, ..];
        Rect(plane, y, box, box, 0.056f, park ? white : ink);
        if (park) Rect(plane, y, box * 0.9f, box * 0.9f, 0.068f, look.SwissKerb ? new Color(0f, 0.33f, 0.62f) : green);
        else DrawPlane(b, new(plane, y, 0.068f), Vector3.Right, Vector3.Up, box * 0.86f, MathF.PI / 4, field);
        float turn = sign.Turn switch { RouteTurn.HalfLeft => -MathF.PI / 4, RouteTurn.HalfRight => MathF.PI / 4, RouteTurn.Left => -MathF.PI / 2, RouteTurn.Right => MathF.PI / 2, RouteTurn.Back => MathF.PI, _ => 0 };
        var (s, c) = MathF.SinCos(turn);
        foreach (var piece in ArrowUp)
            b.Polygon(Array.ConvertAll(piece, p => new Vector3(arrow + (p.X * c + p.Y * s) * box, y + (p.Y * c - p.X * s) * box, 0.057f)), Vector3.Back, ink);
        root.AddChild(b.Node("Panel"));
        var label = Words(name, new(words, y, 0.06f), Vector3.Back, text * 1.2f, ink, em / 0.1f, seen: large ? 500 : 250);
        root.AddChild(label);
        if (park) root.AddChild(Words("P", new(plane, y, 0.082f), Vector3.Back, box, white, em * 1.5f / 0.1f, seen: large ? 500 : 250));
        return root;
    }

    /// <summary>Letters on a face, seen from its front.</summary>
    /// <param name="seen">From how far they are drawn, metres; a zoomed camera sees them from further.</param>
    public static Label3D Words(string text, Vector3 at, Vector3 front, float width, Color ink, float scale, float seen = 90)
    {
        var label = RoadSignBuilder.Make(new RoadSignBuilder.Label(at, front, text, width, ink, scale));
        label.AutowrapMode = TextServer.AutowrapMode.Off;
        label.VisibilityRangeEnd = seen;
        return Styles.ZoomRanges.Track(label);
    }

    /// <summary>How wide a label's one line is, metres.</summary>
    private static float WidthOf(Label3D label) =>
        (ThemeDB.GetDefaultTheme()?.DefaultFont ?? ThemeDB.FallbackFont).GetStringSize(label.Text, fontSize: label.FontSize).X * label.PixelSize;

    /// <summary>Letters painted on the road for who drives along <paramref name="ahead"/>, narrowed where the word is wider than its bay.</summary>
    /// <param name="width">What the word has to fit into, across the road, metres.</param>
    public static Label3D OnRoad(string text, Vector3 at, Vector3 ahead, Color ink, float width)
    {
        // (made upright and then laid down: a label's own turn is about the upright)
        var label = Words(text, at, Vector3.Back, 6, ink, 9, seen: 120);
        float natural = WidthOf(label), fit = natural > width ? width / natural : 1;
        label.Transform = new Transform3D(new Basis(ahead.Cross(Vector3.Up).Normalized() * fit, ahead.Normalized() * 1.6f, Vector3.Up), at);
        return label;
    }

    /// <summary>What a painted word leaves free of its bay, both sides together, metres.</summary>
    public const float WordMargin = 0.5f;

    [Showcase("World", "Airport kerb and walks")]
    public static IEnumerable<(string Name, Func<Node3D> Make)> Showcase()
    {
        foreach (var (country, look) in new[] { ("Swiss", LandsideLook.Of(RulesProfile.Switzerland, StreetLanguage.German)), ("Ontario", LandsideLook.Of(RulesProfile.Ontario, StreetLanguage.English)) })
        {
            yield return ($"Fingerpost with a station's name, {country}", () => Fingerpost([new("Terminal 1  4 min", 0.3f, true), new("Zürich Flughafen  3 min", 2.6f, false, true)], look));
            yield return ($"Fingerpost, {country}", () => Fingerpost([new($"{look.Word((AccessPlace?)null)} 4 min", 0.3f, true), new("P1 3 min", 2.6f, false), new($"{look.Word(new AccessPlace("", AccessPlaceKind.Station, "", default, default))} 6 min", -2.2f, false)], look));
            yield return ($"Drop-off post, {country}", () => KerbPost(KerbUse.DropOff, look));
        }
        foreach (var (name, on, onto, turn, look) in new[] { ("motorway", RoadClass.Motorway, RoadClass.Ramp, RouteTurn.HalfRight, "Aéroport"), ("main road", RoadClass.Major, RoadClass.Major, RouteTurn.Left, "Flughafen"), ("side road", RoadClass.Road, RoadClass.Road, RouteTurn.Straight, "Flughafen") })
            yield return ($"Road sign, {name}", () => RoadSign(new RouteSign(default, default, 0, default, turn, 0, on, onto, false), look, LandsideLook.Of(RulesProfile.Switzerland, StreetLanguage.German)));
        var pair = new List<RouteGoal> { new(RouteGoalKind.CarPark, "P1", ""), new(RouteGoalKind.CarPark, "P3", "") };
        foreach (var (name, goals, look) in new[] { ("car park", pair.Take(1).ToList(), LandsideLook.Of(RulesProfile.Switzerland, StreetLanguage.French)), ("car parks, Ontario", pair, LandsideLook.Of(RulesProfile.Ontario, StreetLanguage.English)) })
            yield return ($"Road sign, {name}, over the airport's", () =>
            {
                var sign = new RouteSign(default, default, 0, default, RouteTurn.Right, 0, RoadClass.Road, RoadClass.Road, false);
                var post = RoadSign(sign, InfoWords.Of(InfoWord.Airport, look.Language), look);
                var over = sign with { Turn = RouteTurn.Left, Over = 1, For = goals };
                post.AddChild(RoadSign(over, look.Word(null!, over), look));
                return post;
            });
        yield return ("Station board", () => StationBoard("Gare", LandsideLook.Of(RulesProfile.Switzerland, StreetLanguage.French)));
        yield return ("Road sign, Ontario", () => RoadSign(new RouteSign(default, default, 0, default, RouteTurn.Right, 0, RoadClass.Major, RoadClass.Road, false), "Airport", LandsideLook.Of(RulesProfile.Ontario, StreetLanguage.English)));
        foreach (var (country, look) in new[] { ("Swiss", LandsideLook.Of(RulesProfile.Switzerland, StreetLanguage.German)), ("Ontario", LandsideLook.Of(RulesProfile.Ontario, StreetLanguage.English)) })
            foreach (var use in Enum.GetValues<KerbUse>())
                yield return ($"Painted bay, {use}, {country}", () =>
                {
                    // a bay's end: as deep as a kerb's, its word inside
                    var root = new Node3D { Name = "PaintedBay" };
                    var b = new Build();
                    b.Box(new(0, -0.03f, 0), new((float)KerbPlan.Bay, 0.04f, 4), new Color(0.2f, 0.2f, 0.22f));
                    root.AddChild(b.Node("Bay"));
                    root.AddChild(OnRoad(look.Word(use), Vector3.Up * 0.01f, Vector3.Forward, new Color(0.95f, 0.95f, 0.93f), (float)KerbPlan.Bay - WordMargin));
                    return root;
                });
        yield return ("Taxi post", () => KerbPost(KerbUse.Taxi, LandsideLook.Of(RulesProfile.Switzerland, StreetLanguage.German)));
    }
}
