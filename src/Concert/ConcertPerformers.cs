using Godot;
using UnitSport.Audio.Cd;
using UnitSport.Avatar;

namespace UnitSport.Concert;

/// <summary>
/// The artists on stage (#885): a DJ, a singer and two dancers, or a band of four, by genre — the game's
/// own figures, dancing the music's moves on the show's beat: skinned figures posed by their bones
/// (#1202), each built once. What the cameras film. They are not statues: the singer walks the stage on a
/// plan of the song (#2597), the others roam about their marks on the shared show clock, and a rock band's players hold their instruments (a guitar, a bass, the drummer's kit), arms in
/// the hold pose so the instrument stays in their hands.
/// </summary>
public partial class ConcertPerformers : Node3D
{
    private readonly StagePlan _plan;
    private readonly LightDesk _desk;

    /// <summary>One artist on the deck: the figure, its look, and how it moves about its mark.</summary>
    private sealed class Performer
    {
        public required SkinnedFigure Node { get; init; }
        public required HumanPalette Palette { get; init; }
        /// <summary>The artist's own number for the move picks and the faces.</summary>
        public int Offset { get; init; }
        /// <summary>The mark on the deck (stage frame, x across, z towards the audience) the artist roams about.</summary>
        public float MarkX { get; init; }
        public float MarkZ { get; init; }
        /// <summary>The way the artist faces at rest (the audience); the lead's turn is the gaze's, not this.</summary>
        public float Yaw { get; init; }
        /// <summary>How far the artist roams from the mark, m; 0 for one who keeps a post (a drummer at the kit).</summary>
        public float Roam { get; init; }
        /// <summary>The artist's own phase in the roam and the sway, so no two move alike.</summary>
        public float Phase { get; init; }
        /// <summary>An instrument the artist carries (its mesh); null for a dancer or the singer.</summary>
        public JazzInstruments.Kind? Instrument { get; init; }
        /// <summary>The fist its look is built with (the fretting hand's for a guitar, both for sticks); None for a dancer or the singer.</summary>
        public GripId Grip { get; init; }
        /// <summary>The instrument's arms it plays with; null for a dancer or the singer.</summary>
        public HumanMeshBuilder.InstrumentKind? Play { get; init; }
        /// <summary>The instrument node placed from the hand's grip frame at each pose (a guitar or bass); null for a drummer or a dancer.</summary>
        public Node3D? Held { get; set; }
        /// <summary>The drummer's two stick nodes, placed from each hand's grip frame at each pose.</summary>
        public Node3D? StickItem { get; set; }
        public Node3D? StickOther { get; set; }
        /// <summary>The artist's roam, for their steps.</summary>
        public RoamPath? Path { get; set; }
    }

    private readonly List<Performer> _people = new();

    /// <summary>
    /// <see cref="PerBeat"/> poses a beat over a move's 8 counts: the artists move in those steps.
    /// 12 (24 fps at 120 bpm) rather than 8 halves the stepping the IMAG camera shows at close range
    /// for half again the cached-pose builds; the pose cache (one new pose a frame at most) is what
    /// keeps concerts cheap, so this does not go to 16.
    /// </summary>
    private const int PerBeat = 12;
    /// <summary>
    /// The pose each artist shows. Its mesh is never swapped once shown: the figure material's face
    /// parameters are per instance, and Godot registers them again on every new mesh without freeing
    /// the old (the buffer overflowed); a skinned figure keeps its look's mesh and only moves its bones.
    /// </summary>
    private readonly List<(long Look, long Step)> _showing = new();
    private Audio.Cd.MusicStyle _style;

    /// <summary>The lead artist (centre stage, the first) sings the song's vocal (#1153); the others keep the shader's idle face.</summary>
    private const int Singer = 0;

    /// <summary>Where the artists stand on the deck (rig frame), the lead first: what stands between a camera and the lead.</summary>
    public List<Vector3> Marks()
    {
        var marks = new List<Vector3>(_people.Count);
        foreach (var p in _people) marks.Add(p.Node.Position);
        return marks;
    }

    /// <summary>How many artists stand on the deck: for the checks.</summary>
    internal int Count => _people.Count;

    /// <summary>Artist <paramref name="i"/>'s two ankles, rig frame, as last posed: for the checks.</summary>
    internal (Vector3 L, Vector3 R) Ankles(int i)
    {
        var node = _people[i].Node;
        var to = GlobalTransform.AffineInverse() * node.GlobalTransform;
        return (to * node.BoneAt(HumanMeshBuilder.BoneFootL), to * node.BoneAt(HumanMeshBuilder.BoneFootR));
    }

    /// <summary>
    /// The lead's planned blocking (#2597), readable ahead of time by the cameras and the Steadicam operators; null when the lead keeps to a post
    /// (a DJ, the jazz quartet) or no plan is made yet.
    /// </summary>
    public IStageBlocking? Blocking { get; private set; }

    /// <summary>
    /// A Steadicam's lens on or by the deck that the lead may play to (#2597), rig frame, set by <see cref="ConcertCameras"/>; null with none near.
    /// The lead turns to it as far as <see cref="StageState.ToCamera"/> says; a guest on the stage comes first.
    /// </summary>
    public Vector3? LensAt { get; set; }

    /// <summary>The lead artist's figure (the singer, the DJ, the saxophonist): its head carries the artist POV (#2059).</summary>
    public SkinnedFigure? Lead => _people.Count > Singer ? _people[Singer].Node : null;
    private readonly Avatar.Face.FaceAnimator _singerFace = new();

    public ConcertPerformers(StagePlan plan, LightDesk desk)
    {
        _plan = plan;
        _desk = desk;
        Name = "Performers";
    }

    public ConcertPerformers() : this(null!, null!) { }

    /// <summary>
    /// A guest on the stage and how much the show has picked them out (#2501, <see cref="ConcertGuest"/>): the lead turns to them, the eyes first, then
    /// the head, then the body (<see cref="LeadGaze"/>), now and then back to the crowd. Rig frame, their feet; null with nobody.
    /// </summary>
    public Vector3? GuestAt { get; set; }
    public float GuestAttention { get; set; }
    private readonly LeadGaze _gaze = new();
    private float _spin, _turned;
    private Basis _leadRest = Basis.Identity;
    /// <summary>How the lead is turned now: for the checks.</summary>
    public LeadGaze Gaze => _gaze;

    /// <summary>Whether the lead holds their guest at <paramref name="t"/> (the shared clock), not glancing back to the crowd: for the checks.</summary>
    internal bool Staring(double t) => LeadGaze.Staring(t, SeedOf(Singer));

    /// <summary>The lead's turn to the guest for this frame: the body about its mark, the head on its neck, the eyes in <see cref="Sing"/>'s face.</summary>
    private void Turn(float dt)
    {
        if (_people.Count <= Singer || _band.Count > 0 || dt <= 0f) return;
        var lead = _people[Singer].Node;
        if (Partner != 0 && GodotObject.InstanceFromId(Partner) is Node3D partner) { TurnToPartner(dt, partner); return; }
        // a guest comes first; with none, the Steadicam they are to play to (#2597)
        bool guest = GuestAt != null && GuestAttention > 0.05f;
        var at = guest ? GuestAt : LensAt;
        float attention = at == null ? 0f : guest ? GuestAttention : _shown.ToCamera;
        // whoever has them also has them out of a walk's turn: the body comes back to the crowd's side first, then turns from there
        float off = LeadOffCrowd(), back = off * Mathf.Clamp(attention * 3f, 0f, 1f);
        var rest = new Basis(Vector3.Up, back) * _leadRest;
        float bearing = 0f;
        if (at is { } g)
        {
            var d = new Vector2(g.X - lead.Position.X, g.Z - lead.Position.Z);
            if (d.LengthSquared() > 0.04f)
            {
                var f = new Vector2(-rest.Z.X, -rest.Z.Z);
                bearing = MathF.Atan2(f.Y * d.X - f.X * d.Y, f.X * d.X + f.Y * d.Y);
            }
        }
        // no glance away from a lens: its window is only a bar or two
        _gaze.Step(dt, bearing, attention, Net.ClockSync.ServerNow, SeedOf(Singer), glances: guest);
        lead.Basis = new Basis(Vector3.Up, _gaze.Body - _spin) * rest;
        _turned = back + _gaze.Body;
        // turned into a crossing, the head stays with the crowd
        lead.SetGaze(Mathf.Clamp(_gaze.Head + HeadBack(off) - back, -LeadGaze.HeadMax, LeadGaze.HeadMax));
    }

    /// <summary>
    /// A duet's turn (#2888): the head and eyes on the partner and the body round to them when the choreography says, not the
    /// lead's own stare. The body turns once they are beside each other; walking over, they only look.
    /// </summary>
    private void TurnToPartner(float dt, Node3D partner)
    {
        var lead = _people[Singer].Node;
        var at = ToLocal(partner.GlobalPosition);
        var d = new Vector2(at.X - lead.Position.X, at.Z - lead.Position.Z);
        var now = DuetNow;
        bool there = d.Length() < Arrived;
        float off = LeadOffCrowd(), back = off * (there ? 1f : now.Look);
        var rest = new Basis(Vector3.Up, back) * _leadRest;
        var f = new Vector2(-rest.Z.X, -rest.Z.Z);
        float bearing = MathF.Atan2(f.Y * d.X - f.X * d.Y, f.X * d.X + f.Y * d.Y);
        _gaze.Duet(dt, bearing, there ? now.Face : 0f, now.Look, lead.PoseHeadYaw);
        lead.Basis = new Basis(Vector3.Up, _gaze.Body - _spin) * rest;
        _turned = back + _gaze.Body;
        lead.SetGaze(Mathf.Clamp(_gaze.Head + off - back, -LeadGaze.HeadMax, LeadGaze.HeadMax));
    }

    public override void _Ready()
    {
        var e = _plan.Event;
        _style = e.Genre switch
        {
            Genre.Rock => Audio.Cd.MusicStyle.Rock, Genre.Electronic => Audio.Cd.MusicStyle.Electronic,
            Genre.HipHop => Audio.Cd.MusicStyle.HipHop, Genre.Ballad or Genre.Jazz => Audio.Cd.MusicStyle.Chill, _ => Audio.Cd.MusicStyle.Pop,
        };
        float h = e.DeckHeight, z = _plan.Round ? 0 : -e.Depth * 0.35f;
        if (e.Genre == Genre.Jazz)
        {
            BuildBand(e, h);
            return;
        }
        float[] xs = e.Genre switch
        {
            Genre.Electronic => new[] { 0f },
            Genre.Rock => new[] { 0f, -5f, 5f, -1.5f },
            _ => new[] { 0f, -3.5f, 3.5f },
        };
        for (int i = 0; i < xs.Length; i++)
        {
            // the drummer (a band's fourth) sits back on a riser
            float back = e.Genre == Genre.Rock && i == 3 ? -4f : 0f;
            // nobody's mark, nor the reach of their roam, is in a safe zone (#2597)
            var (mx, mz, mr) = StageZones.Settle(_plan.SafeZones, xs[i], z + back,
                e.Genre == Genre.Rock && i == 3 || i == Singer ? 0f : e.Genre == Genre.Rock && i > Singer ? 1.0f : 1.7f);
            var at = _plan.StagePoint(mx, h, mz);
            var face = (_plan.StagePoint(xs[i], h, z + back + 10f) - at) with { Y = 0 };
            float yaw = Mathf.Atan2(-face.X, -face.Z);
            var node = new SkinnedFigure
            {
                Name = $"Artist{i}", Position = at, MaterialOverride = HumanMeshBuilder.FigureMaterial(),
                Basis = new Basis(Vector3.Up, yaw),
            };
            var palette = HumanPalette.ForRider(e.Seed + i * 7);
            // a rock band's players play their instruments by the hand-object rules (#2560): a guitar, an electric
            // bass, and the kit the drummer keeps to — the fists built into their looks, the arms solved to the
            // instruments, the instruments placed from the hands' grip frames
            JazzInstruments.Kind? instrument = e.Genre == Genre.Rock && i > Singer ? i switch
            {
                1 => JazzInstruments.Kind.Guitar,
                2 => JazzInstruments.Kind.ElectricBass,
                _ => JazzInstruments.Kind.Kit,
            } : null;
            GripId grip = i == Singer && Singing ? GripId.Microphone   // the singer's fist is closed on it (#2597)
                : instrument is JazzInstruments.Kind.Guitar or JazzInstruments.Kind.ElectricBass ? GripId.Guitar
                : instrument is JazzInstruments.Kind.Kit ? GripId.Stick : GripId.None;
            HumanMeshBuilder.InstrumentKind? play = instrument is JazzInstruments.Kind.Guitar ? HumanMeshBuilder.InstrumentKind.Guitar
                : instrument is JazzInstruments.Kind.ElectricBass ? HumanMeshBuilder.InstrumentKind.Bass
                : instrument is JazzInstruments.Kind.Kit ? HumanMeshBuilder.InstrumentKind.Drums : null;
            node.Show(new FigureLook(palette, Grip: grip));
            var performer = new Performer
            {
                Node = node, Palette = palette, Offset = i * 3,
                MarkX = mx, MarkZ = mz, Yaw = yaw,
                // the lead goes by the blocking, a DJ keeps to the decks
                Roam = mr,
                Phase = i * 2.399f,
                Instrument = instrument, Grip = grip, Play = play,
            };
            if (play is { } pk)
            {
                // posed with its instrument's arms from the first frame, the instrument placed from the hand's grip frame
                var play0 = new HumanMeshBuilder.InstrumentPlay(pk, 0f);
                if (instrument is JazzInstruments.Kind.Kit)
                {
                    // the drummer keeps to the kit: seated at it, the sticks placed from the hands' grip frames
                    HumanMeshBuilder.PoseDrummer(node, play0);
                    var mounts = HumanMeshBuilder.MountsForDrummer(play0);
                    node.AddChild(JazzInstruments.Node(instrument.Value));   // the kit stands on the floor around the drummer
                    performer.StickItem = JazzInstruments.Node(JazzInstruments.Kind.Stick);
                    performer.StickOther = JazzInstruments.Node(JazzInstruments.Kind.Stick);
                    node.AddChild(performer.StickItem);
                    node.AddChild(performer.StickOther);
                    performer.StickItem.Transform = HumanMeshBuilder.StickNodeAt(mounts, true);
                    performer.StickOther.Transform = HumanMeshBuilder.StickNodeAt(mounts, false);
                }
                else
                {
                    HumanMeshBuilder.PoseStride(node, 0f, 0f, instrument: play0);
                    var mounts = HumanMeshBuilder.MountsFor(0f, 0f, instrument: play0);
                    performer.Held = JazzInstruments.Node(instrument.Value);
                    node.AddChild(performer.Held);
                    performer.Held.Transform = HumanMeshBuilder.GuitarNodeAt(mounts);
                }
            }
            else
            {
                HumanMeshBuilder.PoseStride(node, 0f, 0f);
                if (instrument is { } kind) node.AddChild(JazzInstruments.Node(kind));
            }
            AddChild(node);
            _people.Add(performer);
            _showing.Add((long.MinValue, 0));
        }
        if (_people.Count > Singer) _leadRest = _people[Singer].Node.Basis;
        if (Singing) _floor = FloorOf();
    }

    // ---- the jazz quartet (#1394) -------------------------------------------------------------------------

    /// <summary>One player of the quartet: a pivot at the post (turned to face), the figure and its instrument as children, swaying as a node.</summary>
    private readonly List<(Node3D Pivot, Basis Yaw, float Phase)> _band = new();
    private bool _bandShown = true;

    /// <summary>
    /// A quartet at fixed posts of the deck (stage frame, x across, z towards the audience): the saxophonist at the front, the bassist stage left, the
    /// pianist stage right at a piano turned side-on (the stool pushed back), the drummer on the back line. Instruments are nodes
    /// (<see cref="JazzInstruments"/>), the figures idle skinned ones holding them; the sway is the pivot's roll.
    /// </summary>
    private void BuildBand(ConcertEvent e, float deck)
    {
        (float X, float Z, float FaceX, float FaceZ, JazzInstruments.Kind Kind)[] posts =
        {
            (-1.2f, -1.9f, 0f, 1f, JazzInstruments.Kind.Sax),
            (-4.3f, -3.0f, 0f, 1f, JazzInstruments.Kind.Bass),
            (4.0f, -3.6f, -1f, 0.35f, JazzInstruments.Kind.Piano),
            (1.4f, -5.1f, 0f, 1f, JazzInstruments.Kind.Kit),
        };
        for (int i = 0; i < posts.Length; i++)
        {
            var post = posts[i];
            var at = _plan.StagePoint(post.X, deck, post.Z);
            var face = (_plan.StagePoint(post.X + post.FaceX * 10f, deck, post.Z + post.FaceZ * 10f) - at) with { Y = 0 };
            var yaw = new Basis(Vector3.Up, Mathf.Atan2(-face.X, -face.Z));
            var pivot = new Node3D { Name = $"Band{i}", Position = at, Basis = yaw };
            var node = new SkinnedFigure { Name = $"Artist{i}", MaterialOverride = HumanMeshBuilder.FigureMaterial() };
            var palette = HumanPalette.ForRider(e.Seed + i * 7);
            node.Show(new FigureLook(palette));
            HumanMeshBuilder.PoseStride(node, 0f, 0f, ItemArmPose.Hold, 1f);
            pivot.AddChild(node);
            pivot.AddChild(JazzInstruments.Node(post.Kind));
            AddChild(pivot);
            _people.Add(new Performer
            {
                Node = node, Palette = palette, Offset = i * 3,
                MarkX = post.X, MarkZ = post.Z, Yaw = Mathf.Atan2(-face.X, -face.Z),
                Roam = 0f, Phase = i * 0.7f, Instrument = post.Kind,
            });
            _showing.Add((long.MinValue, 0));
            _band.Add((pivot, yaw, i * 0.7f));
        }
    }

    /// <summary>The band sways a little to the beat, each on its own phase (the pivot's roll); out of sight while it is off for the encore.</summary>
    private void StepJazz()
    {
        var part = _desk.Jazz.Part;
        bool away = part is JazzPart.Call or JazzPart.Rest && _desk.HeldSection == null;
        if (away == _bandShown)
        {
            _bandShown = !away;
            foreach (var (pivot, _, _) in _band) pivot.Visible = _bandShown;
        }
        if (away) return;
        bool playing = _desk.Section is not (ShowSection.Blackout or ShowSection.WalkIn);
        float beat = _desk.Beat;
        for (int i = 0; i < _band.Count; i++)
        {
            var (pivot, yaw, phase) = _band[i];
            float roll = playing ? 0.045f * MathF.Sin(beat * MathF.PI * 0.5f + phase) : 0f;
            pivot.Basis = yaw * new Basis(Vector3.Back, roll);
        }
    }

    /// <summary>
    /// The singer's face (#1153, #2501) at <paramref name="heardT"/> (the listener's delayed song time): the song's mood on the
    /// brows, eyes and smile, then the lips on the CD's vocal, the jaw on the voice and its syllables, the lips' "oo" and "ee".
    /// Without a vocal analysis, or between songs, a closed-mouthed smile.
    /// </summary>
    private void Sing(Audio.Cd.CdInfo? song, double heardT, float dt)
    {
        if (_people.Count <= Singer || dt <= 0f) return;
        var face = Avatar.Face.FaceState.Neutral;
        face.Smile = 0.3f;
        if (song != null && heardT >= 0)
        {
            Audio.Cd.CdAnalysisRuntime.Sample(song, heardT, out _, out float kick);
            Audio.Cd.CdAnalysisRuntime.MelodyAt(song, heardT, out _, out float hold, out _);
            int phrase = (int)Math.Floor(GridBeats(song, heardT) / 8.0);
            Avatar.Face.DanceFace.Mood(ref face, Audio.Cd.SongMoodReader.At(song, heardT), kick, hold, phrase, SeedOf(Singer));
            if (Audio.Cd.CdAnalysisRuntime.SampleVocal(song, heardT + Audio.Cd.CdAnalysisRuntime.LipLead,
                    out float voice, out float syllable, out float vowel, out _, out float aperture, out float consonant))
                Avatar.Face.DanceFace.Sing(ref face, voice, syllable, vowel, 1f, aperture, consonant);
        }
        TrackedLips(ref face, song, heardT, dt);
        // the eyes make up the turn the head and body have not yet made (the lead looking at a guest)
        face.GazeX = Math.Clamp(face.GazeX + _gaze.Eyes, -1f, 1f);
        if (Partner != 0) face.Smile = Math.Max(face.Smile, 0.3f + 0.5f * DuetNow.Look);
        _singerFace.Step(_people[Singer].Node, face, null, dt, ease: Avatar.Face.FaceAnimator.LipEase);
    }

    /// <summary>The song's beat count from its real bar one, at <paramref name="songT"/> seconds into it (<c>RadioBody.BeatOf</c>'s count).</summary>
    internal static double GridBeats(Audio.Cd.CdInfo song, double songT) =>
        (songT - song.BeatOffset) * song.Bpm / 60.0 - (song.Analysis?.Downbeat ?? 0);

    /// <summary>An artist's own number for the move picks and the faces: the same on every peer, from the show's seed.</summary>
    private uint SeedOf(int person) => Avatar.DancePick.Hash((uint)_plan.Event.Seed ^ (uint)(person + 1) * 0x9E3779B1u) | 1u;

    /// <summary>What an artist's move was picked from: the same key, the same move.</summary>
    private readonly record struct PickKey(int Cd, int Slot, int Section, float Bpm);
    private readonly List<PickKey> _pickKeys = new();
    private readonly List<int> _picks = new();

    /// <summary>
    /// One frame: each artist's move, on the beat. With a song, the dance is the song's (#2501): its own style (not the event's
    /// genre), the moves picked as a dancer picks them (<see cref="Avatar.DancePick"/>, by the section's feel, the tempo, no
    /// repeat of the last two), each on its own clock (x0.5, x1 or x2 to stay in the move's tempo range) and at the song as this
    /// listener hears it (<paramref name="heardT"/>, the PA's delay, eased), the energy from the song's mood. Without one, the desk's
    /// beat and the genre's style. Between songs they still roam about their marks, walking. Under a fast strobe (<paramref name="strobeHz"/>, on the rig's clock
    /// <paramref name="strobeT"/>) each flash shows a new pose, a move's hit picked at random, held until the next: the
    /// freeze-frame dance of a strobe.
    /// </summary>
    public void Step(float strobeHz = 0f, float strobeT = 0f, Audio.Cd.CdInfo? song = null, double heardT = -1, float dt = 0f)
    {
        if (_band.Count > 0)
        {
            Sing(song, heardT, dt);
            StepJazz();
            return;
        }
        bool dancing = _desk.Section is not (ShowSection.Blackout or ShowSection.WalkIn);
        var cd = dancing && song is { Bpm: >= 1f } && heardT >= 0 && heardT <= song.Duration ? song : null;
        var style = cd?.Style ?? _style;
        double gridBeats = cd != null ? GridBeats(cd, heardT) : _desk.Beat;
        StepDuet(cd, gridBeats, dancing, dt);
        if (_floor != null) StepLead(cd, gridBeats, dancing, dt);
        Turn(dt);
        Sing(song, heardT, dt);
        StepPose(cd, heardT, dancing && strobeHz > 0f ? (int)MathF.Floor(strobeT * strobeHz) : null, dt);
        StepHeadset(cd, heardT, dt);
        int bar = (int)Math.Floor(gridBeats / 4.0);
        int slot = (int)Math.Floor(bar / (double)HumanMeshBuilder.BarsPerMove);
        var mood = cd != null ? Audio.Cd.SongMoodReader.At(cd, heardT) : Audio.Cd.SongMood.Neutral;
        int energyStep = Math.Clamp((int)(mood.Energy * 2.999f), 0, 2);
        int moves = HumanMeshBuilder.MoveCount(style);
        uint flashHash = 0;
        int flashFrame = 0;
        if (dancing && strobeHz > 0f)
        {
            // a flash's pose: one of each move's eight hits (on the beats), so few poses to build
            flashHash = (uint)(int)MathF.Floor(strobeT * strobeHz) * 2654435761u;
            flashHash ^= flashHash >> 15;
            flashFrame = (int)(flashHash % 8u) * PerBeat;
        }
        var section = cd != null ? Items.RadioBody.SectionOfBar(cd.Id, bar, slot * HumanMeshBuilder.BarsPerMove, out _) : new DanceSlotMusic(1, 0, false);
        // the deck, shrunk by a metre at its edges: how far a roam may carry an artist
        var ev = _plan.Event;
        float deckHw = ev.Width / 2f;
        if (_floor != null)
        {
            // behind the strip the fixtures at the front leave to nobody (#2597)
            if (_plan.Round) deckHw = Math.Min(deckHw, _floor.Rim + 1f);
        }
        float minX = -deckHw + 1f, maxX = deckHw - 1f;
        float minZ = _plan.Round ? -deckHw + 1f : -ev.Depth + 1f, maxZ = _plan.Round ? deckHw - 1f : Math.Min(-1f, _floor?.Front ?? -1f);
        float deckY = ev.DeckHeight;
        // the roam runs on the shared show clock (the same on every peer, as the concert itself does)
        double roamT = Net.ClockSync.ServerNow % 86400.0;
        float swayBpm = MathF.Max(40f, cd?.Bpm ?? ev.Bpm);
        for (int p = 0; p < _people.Count; p++)
        {
            var person = _people[p];
            var node = person.Node;
            bool musician = person.Play != null, walks = p == Singer && _floor != null;
            // where they are now: a slow roam about their mark, stepping as they go. Posed in twelfths of a step, the node with the
            // feet, so a planted foot stays put; the lead every frame
            double stepQ = 0;
            HumanMeshBuilder.StageStep? step = null;
            if (person.Roam > 0f)
            {
                var path = person.Path ??= new RoamPath
                {
                    MarkX = person.MarkX, MarkZ = person.MarkZ, Roam = person.Roam, Phase = person.Phase, MinX = minX, MaxX = maxX, MinZ = minZ, MaxZ = maxZ,
                };
                stepQ = Math.Floor(roamT * RoamPath.Rate * PerBeat) / PerBeat;
                if (p != Singer) path.Aside(_place != null ? AsideFor(person.MarkX, person.MarkZ, person.Roam) : TrackedAside(person.MarkX, person.Roam), stepQ);
            }
            float beatFrac = (float)(gridBeats - Math.Floor(gridBeats));
            int move = -1, frame = 0;
            float scale = 1f, phaseNow = 0f, barNow = 0f;
            int barCount = 0;
            if (dancing && !musician)
            {
                move = PickMove(p, style, slot, cd, section);
                if (flashHash != 0) move = (int)((flashHash >> 4) + (uint)person.Offset * 7u) % moves;
                else if (cd != null)
                {
                    float danceBpm = section.Bpm > 0f ? section.Bpm : cd.Bpm;   // a hard drop's kicks are at twice its grid
                    scale = DanceTempo.Scale(danceBpm, HumanMeshBuilder.TempoOf(style, move)) * (danceBpm / cd.Bpm);
                }
                DanceClock.At(gridBeats, scale, out _, out float barPhase, out int moveBar);
                // the frame within the move's two bars, snapped; the lead's is not
                double smooth = flashHash != 0 ? (flashFrame + 0.5) / PerBeat : (moveBar & 1) * 4f + barPhase * 4f;
                frame = flashHash != 0 ? flashFrame : (int)MathF.Floor(((moveBar & 1) * 4f + barPhase * 4f) * PerBeat) % (8 * PerBeat);
                float beats = walks ? (float)smooth : (frame + 0.5f) / PerBeat;
                barCount = (int)(beats / 4f);
                barNow = beats / 4f - barCount;
                phaseNow = beats - MathF.Floor(beats);
            }
            if (!walks)
            {
                // a DJ's move as drawn, for a duet with them (#2888)
                if (p == Singer && dancing && !musician)
                    LeadDanceNow = new DanceParams(style, move, phaseNow, barNow, barCount, 1f, Level: cd != null ? 0.65f + 0.15f * energyStep : 0.8f, Section: section.SectionKind);
                int instrQ = musician ? (int)(beatFrac * 8f) & 7 : 0;
                long look = ((long)style << 40) | ((long)(move + 1) << 24) | ((long)(section.SectionKind & 3) << 22) | ((long)energyStep << 20)
                    | (long)frame | ((long)instrQ << 16);
                long stepKey = (long)(stepQ * PerBeat);
                // a tracked lead moves every frame, and is posed once more when it is over
                bool posed = p == Singer && _pose != null;
                if (_showing[p] == (look, stepKey) && !posed) continue;
                _showing[p] = posed ? (long.MinValue, 0) : (look, stepKey);
                if (person.Path is { } roam)
                {
                    var at = roam.At(stepQ);
                    node.Position = _plan.StagePoint(at.X, deckY, at.Z);
                    step = HumanMeshBuilder.StageStep.From(StageFeet.At(roam, stepQ, 1.0), at);
                    // the lead's turn is the gaze's; a musician sways on the beat
                    if (p != Singer)
                    {
                        var basis = new Basis(Vector3.Up, person.Yaw - at.Yaw);
                        if (musician && dancing)
                            basis *= new Basis(Vector3.Back, 0.045f * MathF.Sin((float)(roamT * (swayBpm / 60f) * Math.PI % Math.Tau) + person.Phase));
                        node.Basis = basis;
                    }
                }
            }
            else
            {
                step = LeadStep();
                PlantTracked(step.Value, dt);
                StepNow = step;
                LeadMove(dancing, ref move, ref phaseNow, ref barNow, ref barCount);
            }
            // a restyle to or from a lit style (#311) is a new look; a pose only moves the bones
            var held = p == Singer && HeadsetOn ? GripId.None : p == Singer && _micOther ? GripId.MicrophoneOther : person.Grip;
            // (a tracked microphone leaves the other hand to the video: its fingers move)
            node.Show(new FigureLook(person.Palette, Grip: held) { Fingers = p == Singer && (held == GripId.None || _micSeen) });
            if (p == Singer) node.SetFingers(_pose?.HandL ?? HumanMeshBuilder.RelaxedHand, _pose?.HandR ?? HumanMeshBuilder.RelaxedHand);
            var dance = dancing && !musician
                ? new DanceParams(style, move, phaseNow, barNow, barCount, 1f, Level: cd != null ? 0.65f + 0.15f * energyStep : 0.8f, Section: section.SectionKind)
                : (DanceParams?)null;
            if (walks)
            {
                var lead = LeadDance(style, move, phaseNow, barNow, barCount, dance, song, heardT, dt);
                // a spin turns the figure itself; applied by Turn from the next frame on
                _spin = HumanMeshBuilder.SpinYaw(lead) * (1f - (_pose?.Weight ?? 0f));
                // a duet's guests copy the dance, not whose hand the microphone is in
                if (dancing) LeadDanceNow = lead with { MicOther = false, MicPass = 0f, MicSeen = false };
                dance = lead;
            }
            HumanMeshBuilder.InstrumentPlay? play = person.Play is { } pk ? new HumanMeshBuilder.InstrumentPlay(pk, beatFrac) : null;
            if (play is { Kind: HumanMeshBuilder.InstrumentKind.Drums } pd)
            {
                // the drummer keeps to the kit: seated at it, the arms solved to the sticks on the beat
                HumanMeshBuilder.PoseDrummer(node, pd);
                var mounts = HumanMeshBuilder.MountsForDrummer(pd);
                if (person.StickItem is { } si) si.Transform = HumanMeshBuilder.StickNodeAt(mounts, true);
                if (person.StickOther is { } so) so.Transform = HumanMeshBuilder.StickNodeAt(mounts, false);
            }
            else
            {
                HumanMeshBuilder.PoseStride(node, 0f, 0f, ItemArmPose.None, 0f, dance: dance, instrument: play, step: step, tracked: p == Singer ? _pose : null);
                if (walks) PlaceMic(node, dance, step);
                if (play is { } pl)
                {
                    // the instrument placed from the hand's grip frame at this pose (rule 2: the object is the hand's child)
                    var mounts = HumanMeshBuilder.MountsFor(0f, 0f, ItemArmPose.None, 0f, dance, null, null, pl, step);
                    if (person.Held is { } item) item.Transform = HumanMeshBuilder.GuitarNodeAt(mounts);
                }
            }
        }
    }

    /// <summary>
    /// The table move artist <paramref name="person"/> does in move slot <paramref name="slot"/>: with a song, picked by what the
    /// song is there (section, feel, tempo) and never the last two again; without, by the slot alone. Kept while the music is the same.
    /// </summary>
    private int PickMove(int person, Audio.Cd.MusicStyle style, int slot, Audio.Cd.CdInfo? cd, in DanceSlotMusic section)
    {
        var key = new PickKey(cd?.Id ?? 0, slot, section.SectionIndex, section.Bpm);
        while (_picks.Count <= person) { _pickKeys.Add(default); _picks.Add(-1); }
        if (_picks[person] >= 0 && _pickKeys[person] == key) return _picks[person];
        var energy = HumanMeshBuilder.MoveEnergy(style);
        int move = cd != null
            ? DancePick.Pick(slot, (int)style, SeedOf(person), false, section, new Items.RadioBody.Slots(cd.Id), energy, HumanMeshBuilder.MoveTempo(style), breaks: false).Index
            : DancePick.Pick(slot, (int)style, SeedOf(person), false, section, section, section, energy).Index;
        _pickKeys[person] = key;
        return _picks[person] = move;
    }
}
