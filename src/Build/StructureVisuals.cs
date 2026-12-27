using Godot;
using UnitSport.Items;

namespace UnitSport.Build;

/// <summary>
/// What a client draws of <see cref="Structures"/>: a node per structure at its LV95 origin, under it
/// a <see cref="StaticBody3D"/> per piece (its cached mesh, its colliders, tagged with the structure
/// and slot so a shot or the build tool can tell what it hit), legs down to the terrain under
/// grounded pieces, a short pop with a puff of dust when a piece goes up live, a darker tint as it takes damage, and a
/// burst of debris when it breaks or falls. A dedicated server builds none of this.
/// </summary>
public partial class StructureVisuals : Node3D, Core.IOriginContainer
{
    /// <summary>Recorded for the movie studio (#775).</summary>
    public override void _EnterTree() => Movie.ReplayWatch.Container(this);

    private readonly Structures _owner;
    private readonly Dictionary<long, Node3D> _roots = new();
    private readonly Dictionary<(long, Slot), StaticBody3D> _pieces = new();
    /// <summary>Grounded pieces whose legs still wait for the terrain under them to load.</summary>
    private readonly HashSet<(long, Slot)> _legless = new();
    private double _sinceLegs;
    private static readonly StandardMaterial3D?[] Worn = new StandardMaterial3D?[4];
    private static readonly StandardMaterial3D?[] Chips = new StandardMaterial3D?[4];
    private static readonly Random Rng = new();

    public StructureVisuals(Structures owner) => _owner = owner;
    public StructureVisuals() : this(null!) { }

    public void AddStructure(Structure s)
    {
        var root = new Node3D { Name = $"S{s.Id}" };
        AddChild(root);
        root.GlobalTransform = s.WorldTransform(_owner.Origin);
        _roots[s.Id] = root;
    }

    public void RemoveStructure(Structure s)
    {
        if (_roots.Remove(s.Id, out var root)) root.QueueFree();
        foreach (var key in _pieces.Keys.Where(k => k.Item1 == s.Id).ToList()) _pieces.Remove(key);
        _legless.RemoveWhere(k => k.Item1 == s.Id);
    }

    public void AddPiece(Structure s, Placed p, bool live)
    {
        if (!_roots.TryGetValue(s.Id, out var root)) return;
        var key = (s.Id, p.Piece.Slot);
        if (_pieces.Remove(key, out var old)) old.QueueFree();

        var body = new StaticBody3D { Name = $"{p.Piece.Kind}_{p.Piece.Slot.X}_{p.Piece.Slot.Y}_{p.Piece.Slot.Z}_{p.Piece.Slot.Side}" };
        body.AddToGroup(UnitSport.Player.FootPlayer.NoClimbGroup);   // placed things are never free-climbed (#1225)
        body.SetMeta(Structures.StructureMeta, s.Id);
        body.SetMeta(Structures.SlotMeta, new[] { p.Piece.Slot.X, p.Piece.Slot.Y, p.Piece.Slot.Z, (int)p.Piece.Slot.Class, p.Piece.Slot.Side });
        body.Transform = Structures.LocalTransform(p.Piece);
        var mesh = new MeshInstance3D { Name = "Mesh", Mesh = StructureMeshes.Mesh(p.Piece.Kind, p.Piece.Material), MaterialOverride = ItemDefs.Material };
        body.AddChild(mesh);
        Items.BeatField.Add(mesh, 0.12f, 0.5f);   // near music, a faint pulse (#734); the colliders stay
        foreach (var (shape, at) in StructureMeshes.Colliders(p.Piece.Kind, p.Piece.Material))
            body.AddChild(new CollisionShape3D { Shape = shape, Transform = at });
        root.AddChild(body);
        _pieces[key] = body;
        if (p.Piece.Grounded && !Legs(s, p.Piece, body)) _legless.Add(key);
        Damaged(s, p);

        if (live)
        {
            Pop(mesh, p.Piece);
            Sound(body.GlobalPosition, Audio.SfxSynth.TickBank.Pick(Rng).Stream, 0.55f, -2f);
        }
    }

    /// <summary>How long a piece takes to settle when it goes up, and how many may be settling at once.</summary>
    private const float PopSeconds = 0.3f;
    private const int MaxPops = 6;
    private static readonly NodePath PopPosition = "position", PopScale = "scale";
    private readonly List<Tween> _pops = new();

    /// <summary>How many pops have started here, and how many are under way (for probes).</summary>
    public int PopsStarted { get; private set; }
    public int Popping => _pops.Count(t => t.IsValid() && t.IsRunning());

    /// <summary>
    /// The piece is all there at once (colliders, support: nothing waits); only what is drawn drops the last few
    /// centimetres into place with a small overshoot, in a puff of dust (#3092). Its strength still takes its build
    /// time on the server. Off with "Reduce motion", and past <see cref="MaxPops"/> at once.
    /// </summary>
    private void Pop(MeshInstance3D mesh, Piece piece)
    {
        _pops.RemoveAll(t => !t.IsValid() || !t.IsRunning());
        if (Core.GameSettings.Current.ReduceMotion || _pops.Count >= MaxPops) return;
        // a floor comes up from just below (nobody stands in it), everything else drops from just above
        bool floor = BuildGrid.ClassOf(piece.Kind) == SlotClass.Floor;
        // shrunk about the piece's middle, not its own corner of the grid (corner stairs reach two cells from their origin)
        var middle = StructureMeshes.Middle(piece.Kind);
        mesh.Position = new Vector3(0, floor ? -0.07f : 0.14f, 0) + middle * new Vector3(0.07f, 0, 0.07f);
        mesh.Scale = new Vector3(0.93f, 0.88f, 0.93f);
        var tween = mesh.CreateTween().SetParallel();
        tween.TweenProperty(mesh, PopPosition, Vector3.Zero, PopSeconds).SetTrans(Tween.TransitionType.Back).SetEase(Tween.EaseType.Out);
        tween.TweenProperty(mesh, PopScale, Vector3.One, PopSeconds).SetTrans(Tween.TransitionType.Back).SetEase(Tween.EaseType.Out);
        _pops.Add(tween);
        PopsStarted++;
        Dust(mesh.GetParent<Node3D>().GlobalTransform.TranslatedLocal(middle), piece);
    }

    private static readonly Color DustColour = new(0.74f, 0.70f, 0.62f);
    private static BoxMesh? _puff;
    private static Curve? _puffShrink;

    private static BoxMesh PuffMesh() => _puff ??= new BoxMesh
    {
        Size = new Vector3(0.16f, 0.16f, 0.16f),
        Material = Styles.StyleKit.Figure(new StandardMaterial3D { AlbedoColor = DustColour }),
    };

    /// <summary>A few pale puffs along the piece's foot, shrinking away.</summary>
    private void Dust(Transform3D at, Piece piece)
    {
        if (_puffShrink == null)
        {
            _puffShrink = new Curve();
            _puffShrink.AddPoint(new Vector2(0, 1));
            _puffShrink.AddPoint(new Vector2(1, 0));
        }
        bool edge = BuildGrid.ClassOf(piece.Kind) == SlotClass.Edge;
        var puff = new CpuParticles3D
        {
            Name = "Dust", Emitting = true, OneShot = true, Amount = 14, Lifetime = 0.45f, Explosiveness = 0.95f,
            Direction = Vector3.Up, Spread = 85f, InitialVelocityMin = 0.4f, InitialVelocityMax = 1.3f, Gravity = new Vector3(0, -1.5f, 0),
            ScaleAmountMin = 0.6f, ScaleAmountMax = 1.3f, ScaleAmountCurve = _puffShrink,
            EmissionShape = CpuParticles3D.EmissionShapeEnum.Box,
            EmissionBoxExtents = new Vector3(BuildGrid.Cell / 2, 0.05f, edge ? 0.45f : BuildGrid.Cell / 2),
            Mesh = PuffMesh(), TopLevel = true,
        };
        AddChild(puff);
        puff.GlobalTransform = at.Translated(Vector3.Up * 0.05f);
        GetTree().CreateTimer(0.8).Timeout += puff.QueueFree;
    }

    public void RemovePiece(Structure s, Placed p, bool broken)
    {
        if (!_pieces.Remove((s.Id, p.Piece.Slot), out var body)) return;
        _legless.Remove((s.Id, p.Piece.Slot));
        if (broken && IsInstanceValid(body))
        {
            // what is seen and heard waits for the end of the frame: the pieces of one collapse are one event
            if (_broken.Count == 0) Callable.From(Crash).CallDeferred();
            _broken.Add((body.GlobalTransform * (StructureMeshes.Middle(p.Piece.Kind) + new Vector3(0, BuildGrid.Storey * 0.4f, 0)), p.Piece.Material));
        }
        body.QueueFree();
    }

    /// <summary>At most this many bursts of debris and crashes for the pieces that broke in one frame (#3110).</summary>
    public const int MaxBursts = 12, MaxCrashes = 4;
    private const float CrashGap = 0.09f;
    private const int ChipsPerBurst = 22;
    private readonly List<(Vector3 At, BuildMaterial Material)> _broken = new();

    /// <summary>How many bursts and crashing sounds have started here (for probes).</summary>
    public int BurstsStarted { get; private set; }
    public int CrashesStarted { get; private set; }

    /// <summary>
    /// The debris and sound of everything that broke this frame. A few pieces get their own each; a collapse gets
    /// <see cref="MaxBursts"/> bursts spread over the heap and <see cref="MaxCrashes"/> crashes a moment apart (the
    /// pieces and their colliders are already gone). Without the caps the frame grows with the heap.
    /// </summary>
    private void Crash()
    {
        int n = _broken.Count;
        if (!IsInsideTree()) { _broken.Clear(); return; }
        for (int i = 0, bursts = Math.Min(n, MaxBursts); i < bursts; i++)
        {
            var (at, material) = _broken[i * n / bursts];
            // a burst standing for several pieces throws their chips too (up to four pieces' worth): the particles are
            // cheap, the emitters are what cost
            Debris(at, material, ChipsPerBurst * Math.Clamp(n / bursts, 1, 4));
        }
        for (int i = 0, crashes = Math.Min(n, MaxCrashes); i < crashes; i++)
        {
            var (at, material) = _broken[i * n / crashes];
            float pitch = material == BuildMaterial.Metal ? 1.3f : 0.7f;
            if (i == 0) CrashSound(at, pitch);
            else GetTree().CreateTimer(i * CrashGap).Timeout += () => { if (IsInstanceValid(this) && IsInsideTree()) CrashSound(at, pitch); };
        }
        _broken.Clear();
    }

    /// <summary>Darkens a piece as it loses strength: four steps, shared materials.</summary>
    public void Damaged(Structure s, Placed p)
    {
        if (!_pieces.TryGetValue((s.Id, p.Piece.Slot), out var body) || body.GetNodeOrNull<MeshInstance3D>("Mesh") is not { } mesh) return;
        float max = BuildGrid.MaxHp(p.Piece.Kind, p.Piece.Material);
        int step = Math.Clamp((int)(p.Damage / max * 4f), 0, 3);
        mesh.MaterialOverride = step == 0 ? ItemDefs.Material : WornMaterial(step);
    }

    private static StandardMaterial3D WornMaterial(int step)
    {
        if (Worn[step] is { } m) return m;
        // built like ItemDefs.Material (a duplicate would carry the style's shading as its plain one)
        float k = 1f - 0.18f * step;
        return Worn[step] = Styles.StyleKit.Figure(new StandardMaterial3D
        {
            VertexColorUseAsAlbedo = true,
            AlbedoColor = new Color(k, k, k),
            ShadingMode = BaseMaterial3D.ShadingModeEnum.PerPixel,
            SpecularMode = BaseMaterial3D.SpecularModeEnum.Disabled,
            Roughness = 1f,
        });
    }

    public override void _Process(double delta)
    {
        // terrain streams in after a structure can be drawn: retry the missing legs now and then
        if (_legless.Count == 0) return;
        _sinceLegs += delta;
        if (_sinceLegs < 2) return;
        _sinceLegs = 0;
        foreach (var key in _legless.ToList())
            if (_owner.All.TryGetValue(key.Item1, out var s) && s.Pieces.TryGetValue(key.Item2, out var p)
                && _pieces.TryGetValue(key, out var body) && Legs(s, p.Piece, body))
                _legless.Remove(key);
    }

    /// <summary>Puts legs under a grounded piece down to the terrain. False if the terrain there is not loaded yet.</summary>
    private bool Legs(Structure s, Piece p, StaticBody3D body)
    {
        if (_owner.GroundAt == null) return false;
        var feet = StructureMeshes.Feet(p.Kind);
        var heights = new float[feet.Length];
        for (int i = 0; i < feet.Length; i++)
        {
            if (_owner.GroundAt(body.GlobalTransform * feet[i]) is not { } h) return false;
            heights[i] = h;
        }
        var stilt = StructureMeshes.Stilt(p.Material == BuildMaterial.Sandbag ? BuildMaterial.Wood : p.Material);
        for (int i = 0; i < feet.Length; i++)
        {
            var foot = body.GlobalTransform * feet[i];
            float gap = foot.Y - heights[i];
            if (gap < 0.05f) continue;
            var leg = new MeshInstance3D { Name = $"Leg{i}", Mesh = stilt, MaterialOverride = ItemDefs.Material };
            body.AddChild(leg);
            leg.Position = feet[i];
            leg.Scale = new Vector3(1, gap + 0.2f, 1);
            // a leg holds you up as much as it looks like it does
            body.AddChild(new CollisionShape3D
            {
                Shape = new BoxShape3D { Size = new Vector3(0.2f, gap, 0.2f) },
                Position = feet[i] - new Vector3(0, gap / 2, 0),
            });
        }
        return true;
    }

    private static Color DebrisColour(BuildMaterial m) => m switch
    {
        BuildMaterial.Stone => new Color(0.58f, 0.58f, 0.54f),
        BuildMaterial.Metal => new Color(0.46f, 0.50f, 0.54f),
        BuildMaterial.Sandbag => new Color(0.72f, 0.64f, 0.44f),
        _ => new Color(0.60f, 0.42f, 0.24f),
    };

    private void Debris(Vector3 at, BuildMaterial m, int chips)
    {
        var burst = new CpuParticles3D
        {
            Emitting = true, OneShot = true, Amount = chips, Lifetime = 1.6f, Explosiveness = 1f,
            Direction = Vector3.Up, Spread = 80f, InitialVelocityMin = 2f, InitialVelocityMax = 6f, Gravity = new Vector3(0, -9.8f, 0),
            AngularVelocityMin = -360f, AngularVelocityMax = 360f, EmissionShape = CpuParticles3D.EmissionShapeEnum.Box,
            EmissionBoxExtents = new Vector3(1f, 0.8f, 0.3f),
            Mesh = ChipMesh(m), TopLevel = true,
        };
        BurstsStarted++;
        AddChild(burst);
        burst.GlobalPosition = at;
        GetTree().CreateTimer(2.2).Timeout += burst.QueueFree;
    }

    private static readonly BoxMesh?[] ChipMeshes = new BoxMesh?[4];

    /// <summary>One chip mesh a material, shared by every burst.</summary>
    private static BoxMesh ChipMesh(BuildMaterial m) =>
        ChipMeshes[(int)m] ??= new BoxMesh { Size = ChipSize(m), Material = ChipMaterial(m) };

    private static Vector3 ChipSize(BuildMaterial m) =>
        m == BuildMaterial.Wood ? new Vector3(0.4f, 0.04f, 0.1f) : new Vector3(0.18f, 0.14f, 0.16f);

    private static StandardMaterial3D ChipMaterial(BuildMaterial m) =>
        Chips[(int)m] ??= Styles.StyleKit.Figure(new StandardMaterial3D { AlbedoColor = DebrisColour(m) });

    /// <summary>The worn tints and a heap of debris chips (they only show in game when a piece is hit or breaks), in the model viewer.</summary>
    [Core.Showcase("Build", "Wear")]
    private static IEnumerable<(string, Func<Node3D>)> ShowcaseWear()
    {
        for (int step = 1; step < 4; step++)
        {
            int s = step;
            yield return ($"Wall - Wood, worn {s}/3", () => new MeshInstance3D { Mesh = StructureMeshes.Mesh(PieceKind.Wall, BuildMaterial.Wood), MaterialOverride = WornMaterial(s) });
        }
        yield return ("Dust - a piece going up", () =>
        {
            var root = new Node3D();
            var rng = new Random(7);
            for (int i = 0; i < 14; i++)
                root.AddChild(new MeshInstance3D
                {
                    Mesh = PuffMesh(),
                    Position = new Vector3((float)rng.NextDouble() * 2f - 1f, (float)rng.NextDouble() * 0.3f, (float)rng.NextDouble() * 2f - 1f),
                    Scale = Vector3.One * (0.6f + (float)rng.NextDouble() * 0.7f),
                });
            return root;
        });
        foreach (var m in Enum.GetValues<BuildMaterial>())
            yield return ($"Debris - {m}", () =>
            {
                var root = new Node3D();
                var size = ChipSize(m);
                var rng = new Random(7);
                for (int i = 0; i < 14; i++)
                    root.AddChild(new MeshInstance3D
                    {
                        Mesh = ChipMesh(m),
                        Position = new Vector3((float)rng.NextDouble() - 0.5f, size.Y * 0.5f, (float)rng.NextDouble() - 0.5f),
                        RotationDegrees = new Vector3(0, (float)rng.NextDouble() * 360f, 0),
                    });
                return root;
            });
    }

    private void CrashSound(Vector3 at, float pitch)
    {
        CrashesStarted++;
        Sound(at, Audio.SfxSynth.ImpactBank.Pick(Rng).Stream, pitch, 2f);
    }

    private void Sound(Vector3 at, AudioStream stream, float pitch, float db)
    {
        var s = new AudioStreamPlayer3D { Stream = stream, PitchScale = pitch, VolumeDb = db, UnitSize = 10f, MaxDistance = 200f, Bus = Audio.SfxBus.Name, TopLevel = true };
        AddChild(s);
        s.GlobalPosition = at;
        s.Finished += s.QueueFree;
        s.Play();
    }
}
