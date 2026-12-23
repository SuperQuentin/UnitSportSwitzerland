using Godot;
using UnitSport.Core;
using UnitSport.Map;
using UnitSport.Terrain.Format;
using UnitSport.Ui;

namespace UnitSport.Adventure.Places;

/// <summary>
/// Something another plan draws on the adventure map (#1224, places plan 6): navigation's pins and travel
/// points. Registered with <see cref="AdventureMap.AddOverlay"/>; drawn after the places, on the map's top
/// layer, only when the map redraws. <c>lv95</c> is relative to the lattice's south-west corner
/// (<see cref="AdventureMap.LatticeE"/>, <see cref="AdventureMap.LatticeN"/>), in metres.
/// </summary>
public interface IMapOverlay
{
    void Draw(EarthMapView view, CanvasItem on);
    /// <summary>A click on the map, before it selects a place; true when the overlay took it.</summary>
    bool Click(Vector2 lv95, MouseButton button);
    /// <summary>
    /// What it draws as points, for a map that is not a canvas (the phone's hologram, #1827): added to
    /// <paramref name="into"/>. Asked a few times a second, not per frame. An overlay without points adds none.
    /// </summary>
    void Markers(List<MapMarker> into) { }
}

/// <summary>The kinds of point a map shows besides places (#1827): the hologram gives each its own marker.</summary>
public enum MapMarkerKind { Friend, Pin, Quest, Travel }

/// <summary>A point an overlay shows (#1827): what it is, where (an Earth place), its name, its colour on the flat map.</summary>
public readonly record struct MapMarker(MapMarkerKind Kind, GlobalPos At, string Label, Color Colour);

/// <summary>
/// What a <see cref="AdventureMap.MapCanvasView"/> asks of the screen it sits in (#1826): the adventure's map
/// (<see cref="AdventureMap"/>) and the phone's Map app (<c>Phone/PhoneMap</c>) both host the one canvas.
/// </summary>
public interface IMapHost
{
    /// <summary>The adventure's places and this player's fog; null while the adventure is off (no fog, no found or seen state).</summary>
    PlacesService? Places { get; }
    /// <summary>The place search's places, drawn instead of the adventure's when <see cref="Places"/> is null.</summary>
    IReadOnlyList<Place>? Index { get; }
    /// <summary>The adventure place selected, if any.</summary>
    Poi? Selected { get; }
    /// <summary>The place-search place selected, if any.</summary>
    Place? SelectedPlace { get; }
    void Select(Poi poi, bool centre);
    void Select(Place place, bool centre);
}

/// <summary>
/// The adventure map (#1224, places plan 6), on an oblique stereographic projection centred on the view
/// (<see cref="EarthMapView"/>, #1514): M while the adventure is on for the player (the place search
/// otherwise, the Battle Royale map in a round). The relief of <see cref="MapRelief"/>, this player's fog
/// (<see cref="FogTexture"/>, a shader), the canton borders, the places it has found and the landmarks it
/// has sighted under revealed fog (grey), the player's arrow, and every <see cref="IMapOverlay"/>. A side
/// panel searches the places and shows the selected one's card (Track, Show in Atlas). Redrawn only when
/// something changes (<c>general/perf-no-per-frame-allocations</c>). Docs: <c>docs/notes/adventure/map.md</c>.
/// </summary>
public partial class AdventureMap : Screen, IMapHost
{
    public const double LatticeE = FogMask.MinE, LatticeN = FogMask.MinN;

    private static readonly List<IMapOverlay> Overlays = new();

    /// <summary>Adds a layer of another plan's (navigation's pins, travel points); kept for the session.</summary>
    public static void AddOverlay(IMapOverlay overlay)
    {
        if (!Overlays.Contains(overlay)) Overlays.Add(overlay);
    }

    public static void RemoveOverlay(IMapOverlay overlay) => Overlays.Remove(overlay);

    /// <summary>Every registered overlay's points (#1827, the hologram's markers), into a list kept by the caller.</summary>
    public static void CollectMarkers(List<MapMarker> into)
    {
        foreach (var overlay in Overlays) overlay.Markers(into);
    }

    /// <summary>The local player's position and heading (radians from true north, as <c>Rotation.Y</c>), set by the client world.</summary>
    public static Func<(GlobalPos At, float Yaw)?>? Me { get; set; }
    /// <summary>The old place search (teleporting, where the server allows it), set by the client world.</summary>
    public static Action? PlaceSearch { get; set; }

    /// <summary>Another plan adds to the side panel as the map opens (navigation's "Pin the centre"): the map and the panel.</summary>
    public static event Action<AdventureMap, VBoxContainer>? Building;

    /// <summary>The map is on for this player now: M opens it.</summary>
    public static bool Available => PlacesService.Instance != null && AdventureLog.Adventuring;

    private Poi? _focus;
    private MapCanvasView _canvas = null!;
    private VBoxContainer _cardBox = null!;
    private LineEdit _search = null!;
    private ItemList _results = null!;
    private readonly List<Poi> _found = new();
    private PlacesService? _places;

    /// <summary>The place selected (checks).</summary>
    public Poi? Selected { get; private set; }
    PlacesService? IMapHost.Places => _places;
    IReadOnlyList<Place>? IMapHost.Index => null;
    Place? IMapHost.SelectedPlace => null;
    void IMapHost.Select(Place place, bool centre) { }

    public static AdventureMap Create(Poi? focus = null) => new() { Name = "AdventureMap", _focus = focus };

    /// <summary>M: opens the map, or closes it when it is in front.</summary>
    public static void Toggle()
    {
        if (GameShell.Instance is not { InWorld: true } shell) return;
        if (shell.Top is AdventureMap) shell.Back();
        else if (shell.Top == null) shell.Push(Create());
    }

    /// <summary>Opens the map on a place (the Atlas's "Show on map").</summary>
    public static void Open(Poi? focus)
    {
        if (GameShell.Instance is not { InWorld: true } shell) return;
        if (shell.Top is AdventureMap open) { if (focus != null) open.Select(focus, centre: true); return; }
        shell.Push(Create(focus));
    }

    /// <summary>
    /// Opens the map centred on a point that is no place (the chat's coordinates, #1277), or centres an open one.
    /// </summary>
    public static void OpenAt(double e, double n)
    {
        if (GameShell.Instance is not { InWorld: true } shell) return;
        if (shell.Top is AdventureMap open)
        {
            open.View.FocusOn(e, n, Math.Max(open.View.PxPerKm, 32));
            open.Redraw();
            return;
        }
        if (shell.Top != null) return;
        shell.Push(new AdventureMap { Name = "AdventureMap", _point = (e, n) });
    }

    private (double E, double N)? _point;

    public override void _Ready()
    {
        _places = PlacesService.Instance;
        var dim = new ColorRect { Color = new Color(0.01f, 0.012f, 0.02f, 0.45f), MouseFilter = MouseFilterEnum.Stop };
        dim.SetAnchorsPreset(LayoutPreset.FullRect);
        AddChild(dim);
        var view = GetViewportRect().Size;
        var (body, _) = Framed("Map", InputHints.Format("Drag to move, wheel to zoom, click a place · {teleport} closes"),
            new Vector2(Mathf.Min(view.X - 32, 1240), Mathf.Min(view.Y - 32, 700)));
        var row = UiKit.HBox(12);
        row.SizeFlagsVertical = SizeFlags.ExpandFill;
        body.AddChild(row);

        _canvas = new MapCanvasView(this) { SizeFlagsHorizontal = SizeFlags.ExpandFill, SizeFlagsVertical = SizeFlags.ExpandFill };
        row.AddChild(_canvas);

        var side = UiKit.VBox(8);
        side.CustomMinimumSize = new Vector2(320, 0);
        row.AddChild(side);
        _search = new LineEdit { PlaceholderText = "Search a place…", ClearButtonEnabled = true };
        _search.TextChanged += Search;
        side.AddChild(_search);
        _results = new ItemList { CustomMinimumSize = new Vector2(0, 140), Visible = false, FocusMode = FocusModeEnum.All };
        _results.ItemActivated += i => PickResult((int)i);
        _results.ItemClicked += (i, _, _) => PickResult((int)i);
        side.AddChild(_results);
        var scroll = new ScrollContainer { SizeFlagsVertical = SizeFlags.ExpandFill, HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
        side.AddChild(scroll);
        _cardBox = UiKit.VBox(8);
        _cardBox.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        scroll.AddChild(_cardBox);
        _cardBox.AddChild(UiKit.Text("Click a place on the map, or search one.", UiTheme.FontSmall, UiTheme.TextDim));
        var legend = UiKit.Text("Coloured: stamped · grey ?: seen, not reached · clouds: not explored yet", UiTheme.FontSmall, UiTheme.TextFaint);
        legend.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        side.AddChild(legend);
        Building?.Invoke(this, side);
        if (PlaceSearch != null)
        {
            var places = UiKit.Button("Town search");
            places.TooltipText = "The town search: go there where the server allows teleporting";
            places.Pressed += () => { Shell.Back(); PlaceSearch?.Invoke(); };
            side.AddChild(places);
        }

        // centred on the player, or the place asked for
        if (Me?.Invoke() is { } me) _canvas.View.FocusOn(me.At, 32);
        if (_focus != null) Select(_focus, centre: true);
        if (_point is { } point) _canvas.View.FocusOn(point.E, point.N, 32);
        if (AdventureService.Instance is { } svc) svc.SectionChanged += OnSection;
    }

    public override void _ExitTree()
    {
        if (AdventureService.Instance is { } svc) svc.SectionChanged -= OnSection;
    }

    private void OnSection(string id)
    {
        if (id != PlacesProgress.Section.Id) return;
        _canvas.Redraw();
        if (Selected != null) ShowCard(Selected);
    }

    public override void OnShown() => _canvas.CallDeferred(Control.MethodName.GrabFocus);

    private void Search(string text)
    {
        _found.Clear();
        _results.Clear();
        var cat = _places?.Catalogue;
        string q = PlaceIndex.Normalize(text.Trim());
        if (cat != null && q.Length >= 2)
        {
            var mine = AdventureService.Instance?.Mine.Get(PlacesProgress.Section);
            var fog = _places!.MyFog;
            // only what this player has found or seen: the map is no list of secrets
            foreach (var poi in cat.All)
            {
                if (!PlaceIndex.Normalize(poi.Name).Contains(q, StringComparison.Ordinal)) continue;
                if (mine?.Has(poi) != true && !fog.Revealed(poi.E, poi.N)) continue;
                _found.Add(poi);
                if (_found.Count >= 12) break;
            }
            foreach (var poi in _found) _results.AddItem($"{PlaceCard.TitleOf(poi)} · {AtlasFacts.KindName(poi.Kind)}");
        }
        _results.Visible = _found.Count > 0;
    }

    private void PickResult(int i)
    {
        if (i < 0 || i >= _found.Count) return;
        Select(_found[i], centre: true);
    }

    /// <summary>Selects a place: its card in the side panel, centred if asked.</summary>
    public void Select(Poi poi, bool centre)
    {
        Selected = poi;
        if (centre) _canvas.View.FocusOn(poi.E, poi.N, Math.Max(_canvas.View.PxPerKm, 32));
        ShowCard(poi);
        _canvas.Redraw();
    }

    /// <summary>The map's view (an overlay's hit tests).</summary>
    public EarthMapView View => _canvas.View;

    /// <summary>The point under the centre cross, LV95 (the pad's and VR's "Pin here").</summary>
    public (double E, double N) Centre => _canvas.View.ToLv95(_canvas.Size / 2);

    /// <summary>Shows another plan's card in the side panel (a travel point's, a pin's) in place of a place's.</summary>
    public void ShowCard(Control card)
    {
        Selected = null;
        foreach (var c in _cardBox.GetChildren()) c.QueueFree();
        _cardBox.AddChild(card);
        _canvas.Redraw();
    }

    /// <summary>Shows or hides this player's fog (a check's picture of the relief under it).</summary>
    public void ShowFog(bool on) => _canvas.ShowFog(on);

    /// <summary>Redraws the map's layers (an overlay's data changed).</summary>
    public void Redraw() => _canvas.Redraw();

    private void ShowCard(Poi poi)
    {
        foreach (var c in _cardBox.GetChildren()) c.QueueFree();
        if (_places == null) return;
        _cardBox.AddChild(PlaceCard.Build(poi, _places.Catalogue, AdventureService.Instance?.Mine.Get(PlacesProgress.Section), onMap: null));
    }

    /// <summary>M closes it again (the world's handler does not run while a page is open).</summary>
    public override void _UnhandledInput(InputEvent e)
    {
        if (!IsVisibleInTree() || !e.IsPressed() || e.IsEcho() || UiFocus.TextEntryActive || GetViewport().GuiGetFocusOwner() is LineEdit) return;
        if (e.IsActionPressed(PlayerInput.Teleport))
        {
            GetViewport().SetInputAsHandled();
            Shell.Back();
        }
    }

    // ===================================================================================================

    /// <summary>The map itself: the relief here, the fog and the top layer as two children drawn over it.</summary>
    public partial class MapCanvasView : Control
    {
        private static readonly int[] Steps = [2, 4, 8, 16, 32, 64, 128];

        public readonly EarthMapView View = new(Steps);
        private readonly IMapHost _map;
        private readonly Control _fog, _top;
        private static CountryData? _country;
        private Vector2 _last;
        private Vector2? _press, _rightPress;
        private bool _dragging;
        private int _fogVersion = -1;
        private bool _reliefDrawn, _linesDrawn;
        private readonly List<(Poi Poi, Vector2 At)> _drawn = new();
        private readonly List<(Vector2 At, float Width)> _labels = new();
        private readonly List<(Place Place, Vector2 At)> _drawnPlaces = new();
        private readonly List<IMapOverlay> _extras = new();
        private readonly List<Place> _visible = new();

        /// <summary>
        /// Embedded in the phone (#1826): the host drives it (<see cref="PanBy"/>, <see cref="ZoomStep"/>, <see cref="PickAtCentre"/>),
        /// so it does not read the arrow keys, the sticks or Enter itself.
        /// </summary>
        public bool Driven { get; set; }
        /// <summary>Where the player is, when the world's own <see cref="AdventureMap.Me"/> is not set (a check, a world without the adventure).</summary>
        public Func<(GlobalPos At, float Yaw)?>? MeOverride { get; set; }

        /// <summary>Layers only this canvas draws (the phone's nearby players), after the shared overlays.</summary>
        public void AddExtra(IMapOverlay overlay) => _extras.Add(overlay);

        private float _fillAlpha = 1f;
        /// <summary>
        /// How opaque the fills are (#1826): the background and the relief, and the fog on it; the borders, labels and
        /// markers stay crisp. A modulate on the fills alone, set by the caller only when it changes.
        /// </summary>
        public float FillAlpha
        {
            get => _fillAlpha;
            set
            {
                _fillAlpha = value;
                SelfModulate = new Color(1, 1, 1, value);
                _fog.SelfModulate = new Color(1, 1, 1, value);
            }
        }

        /// <summary>
        /// The relief and background through a brightening shader (#1826): over a see-through fill the relief's dark ramp would read as
        /// a murky blur, so the phone's map lifts and spreads its tones. The fog child has its own material and is not touched.
        /// </summary>
        public bool Boosted
        {
            set
            {
                if (!value) { Material = null; return; }
                Material = new ShaderMaterial { Shader = GD.Load<Shader>("res://src/Adventure/Places/map_boost.gdshader") };
            }
        }

        private (GlobalPos At, float Yaw)? Me() => MeOverride?.Invoke() ?? AdventureMap.Me?.Invoke();

        public MapCanvasView(IMapHost map)
        {
            _map = map;
            FocusMode = FocusModeEnum.All;
            MouseFilter = MouseFilterEnum.Stop;
            ClipContents = true;
            TextureFilter = TextureFilterEnum.Linear;
            _fog = new FogLayer(this) { MouseFilter = MouseFilterEnum.Ignore, TextureFilter = TextureFilterEnum.Linear };
            _fog.SetAnchorsPreset(LayoutPreset.FullRect);
            _top = new TopLayer(this) { MouseFilter = MouseFilterEnum.Ignore };
            _top.SetAnchorsPreset(LayoutPreset.FullRect);
        }

        public MapCanvasView() : this((IMapHost)null!) { }

        public override void _Ready()
        {
            AddChild(_fog);
            AddChild(_top);
            Resized += Redraw;
            if (_country == null)
                try { _country = CountryData.LoadEmbedded(); }
                catch (Exception e) { GD.PushWarning($"[map] no canton borders: {e.Message}"); }
        }

        public void ShowFog(bool on)
        {
            _fog.Visible = on;
            Redraw();
        }

        public void Redraw()
        {
            View.Size = Size;
            QueueRedraw();
            _fog.QueueRedraw();
            _top.QueueRedraw();
        }

        /// <summary>Redraws only the top layer (borders, places, the arrow, the overlays): the player moved or turned, the relief did not change.</summary>
        public void RedrawMarkers() => _top.QueueRedraw();

        public override void _Draw()
        {
            View.Size = Size;
            DrawRect(new Rect2(Vector2.Zero, Size), new Color(0.05f, 0.06f, 0.08f));
            if (MapRelief.TryGet() is { } relief) View.DrawSampled(this, relief, MapRelief.Lattice());
            if (!Driven && MapLines.TryGet()) MapLines.DrawRivers(View, this);
        }

        private sealed partial class FogLayer : Control
        {
            private readonly MapCanvasView _c;
            private static Shader? _shader;
            public FogLayer(MapCanvasView c) => _c = c;
            public FogLayer() : this(null!) { }

            public override void _Ready()
            {
                _shader ??= GD.Load<Shader>("res://src/Adventure/Places/fog_map.gdshader");
                var m = new ShaderMaterial { Shader = _shader };
                m.SetShaderParameter("style", Styles.StyleKit.Style switch
                {
                    Styles.VisualStyle.Ps1 => 0,
                    Styles.VisualStyle.Cartoon => 1,
                    _ => 2,
                });
                Material = m;
            }

            public override void _Draw() => _c.View.DrawSampled(this, FogTexture.Get(), FogTexture.Lattice);
        }

        private sealed partial class TopLayer : Control
        {
            private readonly MapCanvasView _c;
            public TopLayer(MapCanvasView c) => _c = c;
            public TopLayer() : this(null!) { }
            public override void _Draw() => _c.DrawTop(this);
        }

        private void DrawTop(CanvasItem on)
        {
            // rivers and borders as smooth lines, not cells (#1826); the straight tile borders until the lines are built
            if (MapLines.TryGet())
            {
                // the phone's map keeps its rivers crisp in the top layer; the adventure's lie under the fog, so unexplored land shows none
                if (Driven) MapLines.DrawRivers(View, on);
                if (Driven) MapLines.DrawBorders(View, on, new Color(1, 0.97f, 0.85f, 0.95f), 1.6f, halo: true);
                else MapLines.DrawBorders(View, on, new Color(1, 1, 1, 0.35f), 1.2f, halo: false);
            }
            else if (Driven) View.DrawBorders(on, _country, new Color(1, 0.97f, 0.85f, 0.9f), 1.8f);
            else View.DrawBorders(on, _country, new Color(1, 1, 1, 0.22f));
            DrawPlaces(on);
            DrawMe(on);
            foreach (var overlay in Overlays)
            {
                try { overlay.Draw(View, on); }
                catch (Exception e) { GD.PushWarning($"[map] overlay {overlay.GetType().Name}: {e.Message}"); }
            }
            foreach (var overlay in _extras)
            {
                try { overlay.Draw(View, on); }
                catch (Exception e) { GD.PushWarning($"[map] overlay {overlay.GetType().Name}: {e.Message}"); }
            }
            // the centre, for the stick and the A button
            var c = Size / 2;
            on.DrawLine(c - new Vector2(7, 0), c + new Vector2(7, 0), new Color(1, 1, 1, 0.5f), 1);
            on.DrawLine(c - new Vector2(0, 7), c + new Vector2(0, 7), new Color(1, 1, 1, 0.5f), 1);
        }

        private void DrawPlaces(CanvasItem on)
        {
            _drawn.Clear();
            _drawnPlaces.Clear();
            _labels.Clear();
            if (_map.Places is not { } places)
            {
                DrawIndexPlaces(on);
                return;
            }
            var cat = places.Catalogue;
            var fog = places.MyFog;
            var mine = AdventureService.Instance?.Mine.Get(PlacesProgress.Section);
            var (w, s, e, n) = View.Bounds();
            int ppk = View.PxPerKm;
            var font = UiTheme.Font;
            foreach (var poi in cat.All)
            {
                if (poi.E < w || poi.E > e || poi.N < s || poi.N > n) continue;
                bool found = mine?.Found.ContainsKey(poi.Id) == true;
                bool landmark = poi.Tier <= 2 || cat.IsLandmark(poi);
                // minor places only when stamped and zoomed in; landmarks once sighted under revealed fog
                if (!found && (!landmark || !fog.Revealed(poi.E, poi.N))) continue;
                if (!landmark && ppk < 32) continue;
                if (landmark && !cat.IsLandmark(poi) && ppk < 4 && !found) continue;
                var at = View.ToScreen(poi.E, poi.N);
                float r = cat.IsLandmark(poi) ? 7 : landmark ? 5.5f : 3.5f;
                bool selected = _map.Selected == poi;
                on.DrawCircle(at, r + 2, new Color(0, 0, 0, 0.55f));
                if (found)
                {
                    on.DrawCircle(at, r + 1, selected ? UiTheme.Amber : new Color(0.96f, 0.94f, 0.88f));
                    PlaceCard.Glyph(on, poi.Kind, at, r * 0.7f, new Color(0.78f, 0.16f, 0.14f));
                }
                else
                {
                    on.DrawCircle(at, r + 1, selected ? UiTheme.Amber : new Color(0.55f, 0.57f, 0.6f));
                    on.DrawString(font, at + new Vector2(-r, r * 0.6f), "?", HorizontalAlignment.Center, r * 2, (int)(r * 1.8f), new Color(0.12f, 0.12f, 0.14f));
                }
                _drawn.Add((poi, at));
                if (ppk >= 16 && (found || cat.IsLandmark(poi)))
                {
                    string label = PlaceCard.TitleOf(poi);
                    float width = label.Length * 6.2f;
                    if (Collides(at, width)) continue;
                    _labels.Add((at, width));
                    on.DrawString(font, at + new Vector2(r + 5, 5), label, HorizontalAlignment.Left, -1, 12, new Color(0, 0, 0, 0.8f));
                    on.DrawString(font, at + new Vector2(r + 4, 4), label, HorizontalAlignment.Left, -1, 12, new Color(1, 1, 1, 0.95f));
                }
            }
        }

        /// <summary>
        /// The place search's places, with the adventure off (#1826): no fog, nothing found or sighted. Towns outrank summits and
        /// passes, bigger first; a mark is drawn only when its name fits at this zoom (to its right, else its left) and its mark
        /// touches no other, so there are never bare dots crowding the labels. A town is a disc, a summit a triangle, a pass a
        /// diamond (<see cref="DrawPlaceMarker"/>); the colours repeat it.
        /// </summary>
        private void DrawIndexPlaces(CanvasItem on)
        {
            if (_map.Index is not { Count: > 0 } index) return;
            var (w, s, e, n) = View.Bounds();
            int ppk = View.PxPerKm;
            var font = UiTheme.Font;
            // the smallest rank worth a mark at this zoom: a town's rank is its buildings, a summit's or pass's its height
            int minTown = ppk >= 64 ? 0 : ppk >= 32 ? 120 : ppk >= 16 ? 700 : ppk >= 8 ? 3000 : ppk >= 4 ? 10000 : 40000;
            int minHeight = ppk >= 64 ? 0 : ppk >= 32 ? 2400 : ppk >= 16 ? 2900 : ppk >= 8 ? 3400 : 3900;
            var picked = _map.SelectedPlace;
            _visible.Clear();
            foreach (var place in index)
            {
                var (pe, pn) = place.Lv95;
                if (pe < w || pe > e || pn < s || pn > n) continue;
                if (place != picked && place.Rank < (place.Kind == PlaceKind.Town ? minTown : minHeight)) continue;
                _visible.Add(place);
            }
            // the picked one first (it always shows), then every town, then the summits and passes, each the biggest first
            var chosen = picked;
            _visible.Sort((a, b) =>
            {
                if (a == chosen) return b == chosen ? 0 : -1;
                if (b == chosen) return 1;
                int ka = a.Kind == PlaceKind.Town ? 0 : 1, kb = b.Kind == PlaceKind.Town ? 0 : 1;
                return ka != kb ? ka.CompareTo(kb) : b.Rank.CompareTo(a.Rank);
            });
            _boxes.Clear();
            foreach (var place in _visible)
            {
                var (placeE, placeN) = place.Lv95;
                var at = View.ToScreen(placeE, placeN);
                bool selected = place == picked;
                float r = place.Kind == PlaceKind.Town ? (ppk >= 16 ? 5f : 4f) : 5f;
                float width = font.GetStringSize(place.Name, HorizontalAlignment.Left, -1, 12).X;
                var right = new Rect2(at.X - r - 1, at.Y - 8, r * 2 + 8 + width, 16);
                var left = new Rect2(at.X - r - 8 - width, at.Y - 8, r * 2 + 8 + width, 16);
                Rect2 box;
                bool onLeft = false;
                if (!Overlaps(right)) box = right;
                else if (!Overlaps(left)) { box = left; onLeft = true; }
                else if (selected) box = right;
                else continue;   // no room for its name: no mark either
                _boxes.Add(box);
                DrawPlaceMarker(on, place.Kind, at, r, selected);
                _drawnPlaces.Add((place, at));
                var text = onLeft ? new Vector2(at.X - r - 5 - width, at.Y + 5) : at + new Vector2(r + 5, 5);
                on.DrawString(font, text + new Vector2(1, 1), place.Name, HorizontalAlignment.Left, -1, 12, new Color(0, 0, 0, 0.85f));
                on.DrawString(font, text, place.Name, HorizontalAlignment.Left, -1, 12, new Color(1, 1, 1, 0.97f));
            }
        }

        private readonly List<Rect2> _boxes = new();

        private bool Overlaps(Rect2 box)
        {
            // a name cut by the map's edge is no name: that side does not fit
            if (box.Position.X < 2 || box.End.X > Size.X - 2 || box.Position.Y < 2 || box.End.Y > Size.Y - 2) return true;
            var grown = box.Grow(1.5f);
            foreach (var other in _boxes)
                if (grown.Intersects(other)) return true;
            return false;
        }

        private static readonly Vector2[] Triangle = new Vector2[3], Diamond = new Vector2[4];

        /// <summary>
        /// A place's mark (#1826): a town a disc, a summit a triangle, a pass a diamond, with a dark rim, in the kind's colour (red, brown, blue);
        /// amber when selected. Also drawn by the phone map's legend.
        /// </summary>
        public static void DrawPlaceMarker(CanvasItem on, PlaceKind kind, Vector2 at, float r, bool selected)
        {
            var dark = new Color(0, 0, 0, 0.7f);
            var fill = selected ? UiTheme.Amber : kind switch
            {
                PlaceKind.Summit => new Color(0.62f, 0.40f, 0.22f),
                PlaceKind.Pass => new Color(0.25f, 0.52f, 0.86f),
                _ => new Color(0.86f, 0.20f, 0.18f),
            };
            switch (kind)
            {
                case PlaceKind.Summit:
                    Tri(at, r + 2.5f); on.DrawColoredPolygon(Triangle, dark);
                    Tri(at, r + 0.5f); on.DrawColoredPolygon(Triangle, new Color(0.97f, 0.95f, 0.90f));
                    Tri(at, r - 1.8f); on.DrawColoredPolygon(Triangle, fill);
                    break;
                case PlaceKind.Pass:
                    Dia(at, r + 2.5f); on.DrawColoredPolygon(Diamond, dark);
                    Dia(at, r + 0.5f); on.DrawColoredPolygon(Diamond, new Color(0.97f, 0.95f, 0.90f));
                    Dia(at, r - 1.8f); on.DrawColoredPolygon(Diamond, fill);
                    break;
                default:
                    on.DrawCircle(at, r + 2, dark);
                    on.DrawCircle(at, r + 0.5f, new Color(0.97f, 0.95f, 0.90f));
                    on.DrawCircle(at, r - 1.8f, fill);
                    break;
            }
        }

        private static void Tri(Vector2 at, float r)
        {
            Triangle[0] = at + new Vector2(0, -r * 1.1f);
            Triangle[1] = at + new Vector2(r * 1.05f, r * 0.8f);
            Triangle[2] = at + new Vector2(-r * 1.05f, r * 0.8f);
        }

        private static void Dia(Vector2 at, float r)
        {
            Diamond[0] = at + new Vector2(0, -r * 1.15f);
            Diamond[1] = at + new Vector2(r * 1.15f, 0);
            Diamond[2] = at + new Vector2(0, r * 1.15f);
            Diamond[3] = at + new Vector2(-r * 1.15f, 0);
        }

        private bool Collides(Vector2 at, float width)
        {
            foreach (var (other, ow) in _labels)
                if (Math.Abs(at.Y - other.Y) < 13 && at.X < other.X + ow + 8 && other.X < at.X + width + 8) return true;
            return false;
        }

        private void DrawMe(CanvasItem on)
        {
            if (Me() is not { } me) return;
            var at = View.ToScreen(me.At);
            // off the view (or far round the Earth): no arrow; a polygon thousands of km off screen is drawn as a sliver across it
            if (!float.IsFinite(at.X) || !float.IsFinite(at.Y) || at.X < -40 || at.Y < -40 || at.X > Size.X + 40 || at.Y > Size.Y + 40) return;
            // the heading from true north as one on the map (its convergence there), 0 up
            float yaw = View.ScreenYaw(at, me.Yaw);
            if (!float.IsFinite(yaw)) yaw = me.Yaw;
            var fwd = new Vector2(Mathf.Sin(-yaw), -Mathf.Cos(yaw));
            var side = new Vector2(-fwd.Y, fwd.X);
            Vector2[] arrow = [at + fwd * 11, at - fwd * 7 + side * 7, at - fwd * 3, at - fwd * 7 - side * 7];
            on.DrawColoredPolygon(arrow, new Color(0, 0, 0, 0.6f));
            Vector2[] inner = [at + fwd * 9, at - fwd * 5.5f + side * 5.5f, at - fwd * 2, at - fwd * 5.5f - side * 5.5f];
            on.DrawColoredPolygon(inner, UiTheme.Amber);
        }

        public override void _GuiInput(InputEvent e)
        {
            switch (e)
            {
                case InputEventMouseMotion motion:
                    var moved = motion.Position - _last;
                    _last = motion.Position;
                    if (_press is { } down && !_dragging && motion.Position.DistanceTo(down) > 5) _dragging = true;
                    if (_dragging || (motion.ButtonMask & (MouseButtonMask.Right | MouseButtonMask.Middle)) != 0)
                    {
                        View.Pan(moved);
                        Redraw();
                    }
                    AcceptEvent();
                    break;
                case InputEventMouseButton button:
                    _last = button.Position;
                    if (button.ButtonIndex == MouseButton.WheelUp && button.Pressed) { if (View.ZoomAt(button.Position, +1)) Redraw(); }
                    else if (button.ButtonIndex == MouseButton.WheelDown && button.Pressed) { if (View.ZoomAt(button.Position, -1)) Redraw(); }
                    else if (button.ButtonIndex == MouseButton.Right)
                    {
                        // a right click (not a drag) goes to the overlays: navigation's pins (#1226)
                        if (button.Pressed) _rightPress = button.Position;
                        else
                        {
                            if (_rightPress is { } rdown && rdown.DistanceTo(button.Position) < 5) ClickAt(button.Position, MouseButton.Right);
                            _rightPress = null;
                        }
                    }
                    else if (button.ButtonIndex == MouseButton.Left)
                    {
                        GrabFocus();
                        if (button.Pressed) { _press = button.Position; _dragging = false; }
                        else
                        {
                            if (!_dragging) ClickAt(button.Position, MouseButton.Left);
                            _press = null;
                            _dragging = false;
                        }
                    }
                    AcceptEvent();
                    break;
                case InputEventScreenDrag drag:
                    View.Pan(drag.Relative);
                    Redraw();
                    AcceptEvent();
                    break;
                case InputEventJoypadButton { ButtonIndex: JoyButton.X, Pressed: true }:
                    // pad X at the centre cross: a pin there (#1226), as a right click
                    ClickAt(Size / 2, MouseButton.Right);
                    AcceptEvent();
                    break;
                case InputEventMagnifyGesture pinch:
                    if (View.ZoomAt(pinch.Position, pinch.Factor > 1 ? 1 : -1)) Redraw();
                    AcceptEvent();
                    break;
            }
        }

        private void ClickAt(Vector2 at, MouseButton button)
        {
            var (e, n) = View.ToLv95(at);
            var rel = new Vector2((float)(e - LatticeE), (float)(n - LatticeN));
            foreach (var overlay in Overlays)
                if (overlay.Click(rel, button)) { Redraw(); return; }
            Poi? best = null;
            float bd = 14 * 14;
            foreach (var (poi, p) in _drawn)
            {
                float d = p.DistanceSquaredTo(at);
                if (d < bd) { bd = d; best = poi; }
            }
            if (best != null) { _map.Select(best, centre: false); return; }
            Place? bestPlace = null;
            bd = 14 * 14;
            foreach (var (place, p) in _drawnPlaces)
            {
                float d = p.DistanceSquaredTo(at);
                if (d < bd) { bd = d; bestPlace = place; }
            }
            if (bestPlace != null) _map.Select(bestPlace, centre: false);
        }

        /// <summary>The host's pan (#1826): <paramref name="dir"/> is the arrows or the D-pad (-1..1), the map moves 620 px a second.</summary>
        public void PanBy(Vector2 dir, float dt)
        {
            if (dir == Vector2.Zero) return;
            View.Pan(-dir * (620f * dt));
            Redraw();
        }

        /// <summary>One zoom step about the centre cross (a key, the shoulders, the on-map buttons). False at the end of the range.</summary>
        public bool ZoomStep(int steps)
        {
            if (!View.ZoomAt(Size / 2, steps)) return false;
            Redraw();
            return true;
        }

        /// <summary>A on the pad, Enter: selects what is nearest the centre cross (or an overlay's point there).</summary>
        public void PickAtCentre() => ClickAt(Size / 2, MouseButton.Left);

        /// <summary>Centres on a point, at least at <paramref name="pxPerKm"/> pixels to the kilometre.</summary>
        public void CentreOn(GlobalPos at, int pxPerKm)
        {
            View.FocusOn(at, pxPerKm);
            Redraw();
        }

        public override void _Process(double delta)
        {
            if (!_reliefDrawn && MapRelief.TryGet() != null) { _reliefDrawn = true; Redraw(); }
            if (!_linesDrawn && MapLines.Ready) { _linesDrawn = true; QueueRedraw(); _top.QueueRedraw(); }
            if (FogTexture.Version != _fogVersion) { _fogVersion = FogTexture.Version; _fog.QueueRedraw(); _top.QueueRedraw(); }
            if (Driven || !HasFocus()) return;
            var pan = Input.GetVector("ui_left", "ui_right", "ui_up", "ui_down");
            if (pan != Vector2.Zero)
            {
                View.Pan(-pan * (float)(620 * delta));
                Redraw();
            }
            if (!XR.XrSession.Active)
            {
                if (Input.IsActionJustPressed(PlayerInput.MapZoomIn) && View.ZoomAt(Size / 2, +1)) Redraw();
                if (Input.IsActionJustPressed(PlayerInput.MapZoomOut) && View.ZoomAt(Size / 2, -1)) Redraw();
            }
            if (Input.IsActionJustPressed("ui_accept")) ClickAt(Size / 2, MouseButton.Left);
        }
    }
}
