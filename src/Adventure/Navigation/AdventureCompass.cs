using Godot;
using UnitSport.Adventure.Places;
using UnitSport.Core;
using UnitSport.Terrain.Format;
using UnitSport.Ui;

namespace UnitSport.Adventure.Navigation;

/// <summary>
/// The free-roam compass (#1226, navigation plan 1): the shared <see cref="CompassStrip"/> at the top centre while
/// adventuring (not in a Battle Royale round, which draws its own; not in the headset, where the watch's bezel is the
/// compass), on foot, mounted, driving or flying, when <c>Settings > Gameplay > Compass</c> is on. Markers in priority
/// order: the tracked target (amber diamond, "1.2 km ▲340 m"; glacier blue when it is the story's), the story's next point
/// while something else is tracked (glacier blue, #2445), party members (green, name and distance), pins (their
/// icon), discovered places within 1.5 km (faint, their name only near the caret; at most 5, the query at 2 Hz).
/// Labels are rebuilt only when a rounded distance changes (<see cref="NavFormat.Step"/>); it fades to 30 % when
/// nothing changes for 6 s.
/// </summary>
public partial class AdventureCompass : CanvasLayer, ICompassSource
{
    private const float PlacesM = 1500f, PlaceLabelDeg = 12f;
    private const int MaxPlaces = 5;
    private const double PlacesEvery = 0.5;

    public static AdventureCompass? Instance { get; private set; }

    /// <summary>Where the local body is (LV95), set by the client world.</summary>
    public static Func<GlobalPos?>? Me { get; set; }
    /// <summary>Where another player is (its replicated body), set by the client world.</summary>
    public static Func<long, GlobalPos?>? PeerAt { get; set; }

    public CompassStrip Strip { get; private set; } = null!;

    private readonly Dictionary<int, (int Step, int Climb, string Text)> _labels = new();
    private readonly List<Poi> _near = new();
    private readonly (Poi Poi, double D)[] _places = new (Poi, double)[MaxPlaces];
    private int _placeCount;
    private double _nextPlaces;

    public override void _EnterTree() => Instance = this;

    public override void _ExitTree()
    {
        if (Instance == this) Instance = null;
    }

    public override void _Ready()
    {
        Name = "AdventureCompass";
        Layer = 5;
        Strip = new CompassStrip(this) { Name = "Strip" };
        AddChild(Strip);
    }

    public bool Shown => GameSettings.Current.AdventureCompass && AdventureLog.Adventuring && !Permissions.InMatch
        && !XR.XrSession.Active && ShootingRange.RangeSession.Instance is not { Sighting: true } && Me?.Invoke() != null && GameShell.Instance is not { Top: not null };

    /// <summary>The camera's heading in true east and north, the markers' axes (<see cref="GlobalPos.OffsetTo"/>).</summary>
    public Vector2? Heading
    {
        get
        {
            if (GetViewport()?.GetCamera3D() is not { } cam) return null;
            var f = -cam.GlobalBasis.Z;
            // the view's way as true east and north, as the markers' Toward (OffsetTo, #1502; a flat world's -Z is grid north)
            var h = new Vector2(f.X, -f.Z);
            return TargetMarker.Origin?.Invoke() is { } origin ? _north.WorldToEnu(origin.Frame, cam.GlobalPosition, h) : h;
        }
    }

    /// <summary>True north's bearing in the axes of <see cref="Heading"/> and the markers: the local ENU's (#1502), so 0.</summary>
    public float North => 0f;

    private TrueNorth.Near _north;

    public bool Declutter => true;
    public bool Fades => true;

    private string Label(int key, double m, double climb, string name = "")
    {
        int step = NavFormat.Step(m), c = double.IsNaN(climb) || Math.Abs(climb) <= 30 ? 0 : (int)Math.Round(climb / 10);
        if (_labels.TryGetValue(key, out var l) && l.Step == step && l.Climb == c) return l.Text;
        string text = NavFormat.Label(name, m, double.IsNaN(climb) ? 0 : climb, 0);
        _labels[key] = (step, c, text);
        return text;
    }

    public int Fill(CompassMarker[] into)
    {
        if (Me?.Invoke() is not { } me) return 0;
        int n = 0;
        // a place given as LV95 numbers (a catalogue POI, a pin, a target), at the body's own height
        GlobalPos P(double e, double nn) => GlobalPos.FromLv95(e, nn, me.Alt);
        void Add(int key, GlobalPos at, Color color, MarkerShape shape, int row, byte icon, string label)
        {
            if (n >= into.Length) return;
            var (east, north, _) = me.OffsetTo(at);
            into[n++] = new CompassMarker
            {
                Key = key, Toward = new Vector2((float)east, (float)north), Color = color, Shape = shape, Row = (byte)row,
                Icon = icon, Label = label,
            };
        }
        static double Dist(GlobalPos me, GlobalPos at) => me.HorizontalDistanceTo(at);

        // 1. the tracked target
        if (NavTarget.Current is { } t)
        {
            var target = P(t.E, t.N);
            double d = Dist(me, target);
            double climb = NavTarget.Alt is { } alt ? alt - me.Alt : double.NaN;
            string label = t.RadiusM > 0 && d <= t.RadiusM ? "in the area" : Label(1, d, climb);
            // the story's own colour when it is the story's: its next point, its mission's step (#2445)
            Add(1, target, AdventureService.Instance?.TrackedIsStory == true ? UiTheme.Story : UiTheme.Amber, MarkerShape.Diamond, 0, 0, label);
        }
        // 1b. the story's next point while something else is tracked: the one story marker (#2445, plan 3.1)
        if (Story.StoryService.Instance?.Next is { } next && AdventureService.Instance?.TrackedIsStory != true)
        {
            var at = P(next.StartE, next.StartN);
            Add(4000, at, UiTheme.Story, MarkerShape.Diamond, 0, 0, Label(4000, Dist(me, at), double.NaN));
        }
        // 2. the party
        if (Net.Parties.Client is { InParty: true } party)
        {
            long self = Multiplayer.GetUniqueId();
            foreach (var (peer, name) in party.Members)
            {
                if (peer == self || PeerAt?.Invoke(peer) is not { } at) continue;
                Add(1000 + (int)(peer % 1000), at, BattleRoyale.BrMapDraw.Mate, MarkerShape.Down, 1, 0,
                    Label(1000 + (int)(peer % 1000), Dist(me, at), double.NaN, name));
            }
        }
        // 3. pins: mine, then the party's
        if (AdventureTravel.Instance is { } travel)
        {
            foreach (var pin in travel.MyPins.Pins)
                Add(2000 + pin.Id, P(pin.E, pin.N), NavIcons.ColorOf(pin.Icon), MarkerShape.Icon, 2, pin.Icon, Label(2000 + pin.Id, Dist(me, P(pin.E, pin.N)), double.NaN));
            foreach (var (owner, (_, pins)) in travel.PartyPins)
                foreach (var pin in pins)
                {
                    int key = 3000 + (int)(owner % 100) * 64 + pin.Id % 64;
                    Add(key, P(pin.E, pin.N), NavIcons.ColorOf(pin.Icon), MarkerShape.Icon, 2, pin.Icon, Label(key, Dist(me, P(pin.E, pin.N)), double.NaN));
                }
        }
        // 3b. the world events running near: a cow loose, a lost hiker, an avalanche, smoke (#1339)
        if (Errands.WorldEvents.Instance is { } events)
            foreach (var (key, ee, nn2, kind, name) in events.Markers)
                Add(key, P(ee, nn2), Errands.WorldEvents.ColorOf(kind), MarkerShape.Diamond, 1, 0, Label(key, Dist(me, P(ee, nn2)), double.NaN, name));
        // 4. discovered places nearby, nearest first, their name near the caret only
        RefreshPlaces(me);
        float heading = Heading is { } h ? CompassMath.Bearing(h) : 0;
        for (int i = 0; i < _placeCount; i++)
        {
            var (poi, _) = _places[i];
            var at = P(poi.E, poi.N);
            var (east, north, _) = me.OffsetTo(at);
            float rel = CompassMath.Relative(CompassMath.Bearing(new Vector2((float)east, (float)north)), heading);
            Add(5000 + i, at, new Color(1, 1, 1, 0.6f), MarkerShape.Place, 3, (byte)poi.Kind, Math.Abs(rel) <= PlaceLabelDeg ? poi.Name : "");
        }
        return n;
    }

    private void RefreshPlaces(GlobalPos me)
    {
        double now = GameClock.Now;
        if (now < _nextPlaces) return;
        _nextPlaces = now + PlacesEvery;
        _placeCount = 0;
        if (PlacesService.Instance is not { } places || AdventureService.Instance is not { } svc || !svc.Mine.Has(PlacesProgress.Section.Id)) return;
        var mine = svc.Mine.Get(PlacesProgress.Section);
        places.Catalogue.Near(me, PlacesM, _near);
        foreach (var poi in _near)
        {
            if (poi.Outline != null || !mine.Found.ContainsKey(poi.Id)) continue;
            double d = me.HorizontalDistanceTo(GlobalPos.FromLv95(poi.E, poi.N, me.Alt));
            if (d < 15) continue;
            // keep the nearest few: insertion into a short sorted array
            if (_placeCount == MaxPlaces && d >= _places[MaxPlaces - 1].D) continue;
            int at = _placeCount < MaxPlaces ? _placeCount++ : MaxPlaces - 1;
            while (at > 0 && _places[at - 1].D > d) { _places[at] = _places[at - 1]; at--; }
            _places[at] = (poi, d);
        }
    }
}
