using Godot;

namespace UnitSport.Avatar;

/// <summary>
/// A figure drawn from its look's skinned mesh (#1202, docs/notes/avatar/skinned-figures.md): the
/// mesh is built once per look (<see cref="HumanMeshBuilder.Skin"/>) and a pose only sets its bones
/// (<see cref="HumanMeshBuilder.PoseStride"/> and the other <c>Pose…</c>), which the GPU deforms it
/// by. The bones are a rendering-server skeleton of its own, attached to this instance and to any
/// copy that should move with it (<see cref="Share"/>: the own body's shadow twin, a doorway's ghost).
/// </summary>
public partial class SkinnedFigure : MeshInstance3D
{
    public SkinnedFigure() => SetProcess(false);

    private static readonly StringName FlutterParam = "skirt_flutter";

    private Rid _skeleton;
    private readonly Transform3D[] _bones = new Transform3D[HumanMeshBuilder.MaxBones];
    private int _boneCount;
    private bool _posed;
    private Vector2 _flutter;

    /// <summary>The look it draws; null until <see cref="Show"/>.</summary>
    public FigureSkin? Skin { get; private set; }

    /// <summary>How many times its bones were set (a check counts them; nothing rebuilds a mesh for it).</summary>
    public int Poses { get; private set; }

    /// <summary>
    /// Its head's frame in the figure's own space as last posed (#2059): origin at the head's base, Y up the head
    /// (scaled by its length), −Z the way it faces (the mesh's forward). Read by a head-cam; identity until posed.
    /// </summary>
    public Transform3D HeadPose { get; private set; } = Transform3D.Identity;
    public bool HasHead { get; private set; }

    /// <summary>Draws <paramref name="skin"/>: its mesh, posed by this figure's bones (held as they were).</summary>
    public void Show(FigureSkin skin)
    {
        if (Skin == skin) return;
        Skin = skin;
        Mesh = skin.Mesh;
        var leader = Leader;
        leader.EnsureSkeleton(skin.BoneCount);
        leader.Attach(this);
        if (!skin.Flutters && _flutter != Vector2.Zero) SetFlutter(Vector2.Zero);
    }

    /// <summary>The figure whose bones this one moves by: itself, or the one it was <see cref="Share"/>d by.</summary>
    private SkinnedFigure Leader => _follow is { } f && IsInstanceValid(f) ? f : this;

    /// <summary>Shows the look of <paramref name="look"/> (<see cref="HumanMeshBuilder.Skin"/>).</summary>
    public void Show(in FigureLook look)
    {
        Show(HumanMeshBuilder.Skin(look));
        // a fursuit's colours and paint come with its own material variant (#2178); back to the plain one when the suit comes off
        if (look.Palette.Fursuit is { } suit)
        {
            if (!_furred) { _plain = MaterialOverride; _furred = true; }
            if (!ReferenceEquals(_seeded, suit)) SeedTail(suit);
            var variant = FursuitPaint.MaterialFor(suit);
            if (MaterialOverride != variant) MaterialOverride = variant;
        }
        else if (_furred)
        {
            MaterialOverride = _plain;
            _furred = false;
        }
    }

    private bool _furred;
    private Material? _plain;

    /// <summary>
    /// Sets the bones from frames (author space, <see cref="HumanMeshBuilder"/>'s): each bone moves
    /// its vertices from the rest frame to this one. Only bones that moved go to the server.
    /// </summary>
    internal void Pose(ReadOnlySpan<Transform3D> frames)
    {
        if (Leader is var leader && leader != this) { leader.Pose(frames); return; }
        if (Skin is not { } skin) return;
        EnsureSkeleton(skin.BoneCount);
        if (skin.BoneCount > HumanMeshBuilder.BoneCollar)
            (_headRaw, _neckRaw, _collarRaw) = (frames[HumanMeshBuilder.BoneHead], frames[HumanMeshBuilder.BoneNeck], frames[HumanMeshBuilder.BoneCollar]);
        for (int i = 0; i < skin.BoneCount; i++)
        {
            // author space (+Z forward) to the mesh's (−Z): a half turn either side
            var frame = frames[i];
            if (Turned && i is HumanMeshBuilder.BoneHead or HumanMeshBuilder.BoneNeck or HumanMeshBuilder.BoneCollar) frame = Gazed(i, frame);
            if (i == HumanMeshBuilder.BoneHead && _headSquash != 1f) frame *= new Transform3D(Basis.FromScale(new Vector3(1f, _headSquash, 1f)), Vector3.Zero);
            var m = Flip * (frame * skin.BindInverse[i]) * Flip;
            if (_posed && m.IsEqualApprox(_bones[i])) continue;
            _bones[i] = m;
            RenderingServer.SkeletonBoneSetTransform(_skeleton, i, m);
        }
        if (skin.BoneCount > HumanMeshBuilder.BoneHead)
        {
            HeadPose = Flip * (Turned ? Gazed(HumanMeshBuilder.BoneHead, frames[HumanMeshBuilder.BoneHead]) : frames[HumanMeshBuilder.BoneHead]) * Flip;
            HasHead = true;
        }
        _posed = true;
        Poses++;
    }

    /// <summary>What the head bone does to the mesh as last posed: the transform of something laid on the head at rest.</summary>
    internal Transform3D HeadBone => Leader is var l && l._posed && l._bones.Length > HumanMeshBuilder.BoneHead ? l._bones[HumanMeshBuilder.BoneHead] : Transform3D.Identity;

    /// <summary>What a bone does to the mesh as last posed (rest to now): the transform of a rigid part built at rest on that bone.</summary>
    internal Transform3D BoneMove(int bone) => Leader is var l && l._posed && bone < l._bones.Length ? l._bones[bone] : Transform3D.Identity;

    /// <summary>A copy of the bones as last posed, for <see cref="Replay"/>.</summary>
    internal Transform3D[] CopyBones() => (Transform3D[])Leader._bones.Clone();

    /// <summary>
    /// A pose kept from a figure of the same look (<see cref="CopyBones"/>), set again without solving it: for a motion that repeats
    /// (a cyclist's pedalling, #2746). Only the bones that differ go to the server.
    /// </summary>
    internal void Replay(Transform3D[] bones)
    {
        if (Leader is var leader && leader != this) { leader.Replay(bones); return; }
        int n = Math.Min(bones.Length, _bones.Length);
        for (int i = 0; i < n; i++)
        {
            if (bones[i] == _bones[i]) continue;
            _bones[i] = bones[i];
            RenderingServer.SkeletonBoneSetTransform(_skeleton, i, bones[i]);
        }
        Poses++;
    }

    /// <summary>Where a bone's joint is as last posed, in the figure's own space: for the checks.</summary>
    internal Vector3 BoneAt(int bone)
    {
        var leader = Leader;
        return Skin is { } skin && leader._posed && bone < leader._bones.Length
            ? leader._bones[bone] * (Flip * skin.BindInverse[bone].AffineInverse()).Origin : Vector3.Zero;
    }

    // ---- where the head looks (#2501): the neck and head turned on top of whatever pose is set

    private Transform3D _headRaw, _neckRaw, _collarRaw;
    private float _gaze, _lift;

    private bool Turned => _gaze != 0f || _lift != 0f;

    /// <summary>How far the head is turned from where the pose has it, rad about the figure's up axis, positive to its left (see <see cref="SetGaze"/>).</summary>
    public float Gaze => _gaze;

    /// <summary>How far the face is tipped up over the pose, rad (<see cref="SetGaze"/>).</summary>
    public float Lift => _lift;

    /// <summary>The head (all of <paramref name="yaw"/>), the neck and what is worn round it (0.45 of it) turned about their own axes, over the pose's own head movement.</summary>
    private Transform3D Gazed(int bone, in Transform3D frame)
    {
        float yaw = bone == HumanMeshBuilder.BoneHead ? _gaze : _gaze * 0.45f;
        var up = frame.Basis.Y;
        if (up.LengthSquared() < 1e-8f) return frame;
        var turned = new Basis(up.Normalized(), yaw) * frame.Basis;
        if (_lift != 0f)
        {
            // the face up (#2945): back about the ears' axis
            var ears = turned.X;
            if (ears.LengthSquared() > 1e-8f) turned = new Basis(ears.Normalized(), -(bone == HumanMeshBuilder.BoneHead ? _lift : _lift * 0.45f)) * turned;
        }
        return new Transform3D(turned, frame.Origin);
    }

    /// <summary>How far the pose itself has the head turned from the figure's front, rad, positive to its left, without the gaze.</summary>
    internal float PoseHeadYaw
    {
        get
        {
            var ahead = -HeadPose.Basis.Z;
            return HasHead ? Mathf.Wrap(Mathf.Atan2(-ahead.X, -ahead.Z) - _gaze, -Mathf.Pi, Mathf.Pi) : 0f;
        }
    }

    /// <summary>
    /// Turns the head <paramref name="yaw"/> radians to the figure's left (negative: right) on top of its pose: the head's bone about its up
    /// axis, the neck's and collar's by 0.45 of it. Bones only, from the frames the last pose set (a new pose carries the turn on): no mesh,
    /// nothing allocated. A concert's lead turning to a guest on the stage. 0 puts the head back where the pose has it.
    /// <paramref name="lift"/> tips the face up the same way, rad: a passer-by looking at the northern lights (#2945).
    /// </summary>
    public void SetGaze(float yaw, float lift = 0f)
    {
        if (MathF.Abs(yaw - _gaze) < 0.002f && MathF.Abs(lift - _lift) < 0.002f) return;
        _gaze = yaw;
        _lift = lift;
        if (_follow != null || Skin is not { } skin || !_skeleton.IsValid || !_posed || skin.BoneCount <= HumanMeshBuilder.BoneCollar) return;
        var head = Turned ? Gazed(HumanMeshBuilder.BoneHead, _headRaw) : _headRaw;
        HeadPose = Flip * head * Flip;
        if (_headSquash != 1f) head *= new Transform3D(Basis.FromScale(new Vector3(1f, _headSquash, 1f)), Vector3.Zero);
        SetBone(skin, HumanMeshBuilder.BoneHead, head);
        SetBone(skin, HumanMeshBuilder.BoneNeck, Turned ? Gazed(HumanMeshBuilder.BoneNeck, _neckRaw) : _neckRaw);
        SetBone(skin, HumanMeshBuilder.BoneCollar, Turned ? Gazed(HumanMeshBuilder.BoneCollar, _collarRaw) : _collarRaw);
    }

    private float _lastYaw, _turn;
    private double _lastYawAt = -1.0;

    /// <summary>
    /// A fursuit's tail sway for this pose (#2178): the gait's wag, a slow idle sway, and a lean against the turn this figure is making
    /// (read from its own heading between poses). Allocation-free; presentation time, like the skirt's flutter.
    /// </summary>
    internal HumanMeshBuilder.TailSway NextTailSway(float speed, float phase, float tuck = 0f)
    {
        double now = TailClock ?? Core.RealClock.Now;
        if (TailClock == null && IsInsideTree())
        {
            float yaw = GlobalTransform.Basis.GetEuler().Y;
            double dt = now - _lastYawAt;
            if (_lastYawAt >= 0.0 && dt > 0.001 && dt < 0.5)
            {
                float rate = Mathf.Wrap(yaw - _lastYaw, -Mathf.Pi, Mathf.Pi) / (float)dt;
                _turn = Mathf.Lerp(_turn, Mathf.Clamp(rate * 0.25f, -0.6f, 0.6f), 0.3f);
            }
            _lastYaw = yaw;
            _lastYawAt = now;
        }
        return new HumanMeshBuilder.TailSway(1f, Mathf.Clamp(speed / 3f, 0f, 1f), phase * Mathf.Tau,
            (float)(now % 3600.0) * 1.3f * _idleRate + _idleOffset, -_turn, tuck, _idleAmp);
    }

    /// <summary>A fixed time for the idle sway (the model viewer's stills at two moments); null = the real clock.</summary>
    internal double? TailClock { get; set; }

    // a suit's own idle sway, seeded from its code so every peer sees the same tail: a rate, a phase offset and an amplitude
    private Fursuit? _seeded;
    private float _idleRate = 1f, _idleOffset, _idleAmp = 1f;

    private void SeedTail(Fursuit suit)
    {
        _seeded = suit;
        uint h = 2166136261u;
        foreach (char c in suit.Encode()) h = (h ^ c) * 16777619u;
        _idleRate = 0.8f + (h & 0xFF) / 255f * 0.45f;
        _idleOffset = ((h >> 8) & 0xFF) / 255f * Mathf.Tau;
        _idleAmp = 0.85f + ((h >> 16) & 0xFF) / 255f * 0.4f;
    }

    // what the last pose set the tail from, so the idle sway can go on while the pose does not change
    private Transform3D _tailHip;
    private float _tailSpeed, _tailPhase, _tailTuck;
    private ulong _tailFrame;
    private float _headSquash = 1f;

    internal void NoteTail(in Transform3D hip, float speed, float phase, float tuck)
    {
        _tailHip = hip; _tailSpeed = speed; _tailPhase = phase; _tailTuck = tuck;
        // a suit's big head and ears are shortened by their own bone while someone sits (under a roof, a canopy)
        _headSquash = tuck >= 1f ? 0.8f : 1f;
        if (Skin?.Body.Tail == null) return;
        _tailFrame = Engine.GetProcessFrames();
        SetProcess(true);
    }

    /// <summary>
    /// A standing figure is posed once (<c>FootPoseKey</c>), so its tail goes on swaying here, by its five bones only (no mesh,
    /// nothing allocated): the same idle sway, smaller and tucked when seated.
    /// </summary>
    public override void _Process(double delta)
    {
        if (TailClock != null || Skin?.Body.Tail is not { } tail || _follow != null || !_skeleton.IsValid || _tailFrame == Engine.GetProcessFrames()) return;
        if (Net.NetworkManager.DedicatedServer) return;
        var sway = NextTailSway(_tailSpeed, _tailPhase, _tailTuck);
        var bones = (_tailScratch ??= new Transform3D[HumanMeshBuilder.TailBones]);
        HumanMeshBuilder.TailPose(_tailHip, tail, sway, bones);
        int at = Skin.Body.TailAt;
        for (int i = 0; i < HumanMeshBuilder.TailBones; i++)
        {
            var m = Flip * (bones[i] * Skin.BindInverse[at + i]) * Flip;
            if (m.IsEqualApprox(_bones[at + i])) continue;
            _bones[at + i] = m;
            RenderingServer.SkeletonBoneSetTransform(_skeleton, at + i, m);
        }
    }

    private Transform3D[]? _tailScratch;

    /// <summary>How far each paw of a suit is off its hand, 0 on to 1 hanging from its wrist strap (the rig's left, then right hand; #2178).</summary>
    internal float GloveOffL { get; private set; }
    internal float GloveOffR { get; private set; }
    private Transform3D _handL, _handR;

    /// <summary>The hand bones' frames as last posed, so a paw's easing can move its two bones alone, with no new pose.</summary>
    internal void NoteHands(in Transform3D left, in Transform3D right) => (_handL, _handR) = (left, right);

    /// <summary>
    /// Takes a suit's paws off their hands (0 on .. 1 off: the phone is out, #2178): only the two paw bones move, from the hands' last pose; a
    /// new pose carries the amounts on. Nothing is allocated and nothing ticks: the caller eases the amounts and calls this when they change.
    /// </summary>
    public void SetGloves(float left, float right)
    {
        if (left == GloveOffL && right == GloveOffR) return;
        (GloveOffL, GloveOffR) = (left, right);
        if (_follow != null || Skin is not { Body.Gloves: true } skin || !_skeleton.IsValid || !_posed) return;
        int at = skin.Body.GloveAt;
        SetBone(skin, at, HumanMeshBuilder.GloveFrame(_handL, -1f, left));
        SetBone(skin, at + 1, HumanMeshBuilder.GloveFrame(_handR, 1f, right));
    }

    /// <summary>How open its hands are drawn, 0 a fist .. 1 open wide (the rig's left, then right hand).</summary>
    internal float FingersL { get; private set; } = HumanMeshBuilder.RelaxedHand;
    internal float FingersR { get; private set; } = HumanMeshBuilder.RelaxedHand;

    /// <summary>Opens and closes the hands from the next pose on; seen on a look with <see cref="FigureLook.Fingers"/>.</summary>
    public void SetFingers(float left, float right) => (FingersL, FingersR) = (left, right);

    /// <summary>A point <paramref name="along"/> metres up a bone's Y as last posed, in the figure's own space: for the checks.</summary>
    internal Vector3 TipOf(int bone, float along)
    {
        var leader = Leader;
        return Skin is { } skin && leader._posed && bone < leader._bones.Length
            ? leader._bones[bone] * (Flip * skin.BindInverse[bone].AffineInverse()) * new Vector3(0f, along, 0f) : Vector3.Zero;
    }

    private void SetBone(FigureSkin skin, int i, in Transform3D frame)
    {
        var m = Flip * (frame * skin.BindInverse[i]) * Flip;
        if (m.IsEqualApprox(_bones[i])) return;
        _bones[i] = m;
        RenderingServer.SkeletonBoneSetTransform(_skeleton, i, m);
    }

    /// <summary>The lowest a skirt hangs, model space (the shader's <c>skirt_floor</c>), set only when it changes.</summary>
    public void SetFloor(float floor)
    {
        if (floor == _floor) return;
        _floor = floor;
        SetInstanceShaderParameter(FloorParam, floor);
    }

    private float _floor = float.NaN;
    private static readonly StringName FloorParam = "skirt_floor";

    /// <summary>The hem's ripple and phase for the figure's shader (<see cref="HumanMeshBuilder.SkirtFlutter"/>), set only when it changes.</summary>
    public void SetFlutter(Vector2 flutter)
    {
        if (flutter == _flutter) return;
        _flutter = flutter;
        SetInstanceShaderParameter(FlutterParam, flutter);
    }

    /// <summary>
    /// Moves <paramref name="copy"/> (drawing this figure's mesh) by this figure's bones: the own
    /// body's shadow twin, a ghost through a doorway. A copy that is itself a <see cref="SkinnedFigure"/>
    /// keeps following across being taken out of the tree and put back.
    /// </summary>
    public void Share(MeshInstance3D copy)
    {
        var leader = Leader;
        if (copy == leader) return;
        leader.EnsureSkeleton(leader.Skin?.BoneCount ?? HumanMeshBuilder.BodyBones);
        if (copy is SkinnedFigure f) f._follow = leader;
        leader.Attach(copy);
        if (Skin is { Flutters: true }) copy.SetInstanceShaderParameter(FlutterParam, _flutter);
    }

    /// <summary>Stops <paramref name="copy"/> following any figure's bones (it draws another mesh now).</summary>
    public static void Unshare(MeshInstance3D copy)
    {
        if (copy is SkinnedFigure f) f._follow = null;
        if (copy.IsInsideTree()) RenderingServer.InstanceAttachSkeleton(copy.GetInstance(), default);
    }

    private SkinnedFigure? _follow;

    private ArrayMesh? _baked;
    private int _bakedAt = -1;

    /// <summary>
    /// The figure as its bones pose it now, as a plain mesh in its own space: for what measures or
    /// copies a mesh (bounds, the z-fight scan, a still). Skinned on the CPU, so never per frame;
    /// the same one until the next pose.
    /// </summary>
    public ArrayMesh Baked()
    {
        var leader = Leader;
        if (Mesh is not ArrayMesh mesh || Skin == null) return Mesh as ArrayMesh ?? new ArrayMesh();
        if (_baked != null && _bakedAt == leader.Poses + (leader == this ? 0 : 1 << 30)) return _baked;
        // a new one per pose: what reads it may key on the mesh (the z-fight scan's cache)
        var baked = _baked = new ArrayMesh();
        for (int s = 0; s < mesh.GetSurfaceCount(); s++)
        {
            var arrays = mesh.SurfaceGetArrays(s);
            var format = mesh.SurfaceGetFormat(s);
            if (arrays[(int)Mesh.ArrayType.Bones].VariantType != Variant.Type.Nil)
            {
                var vertices = arrays[(int)Mesh.ArrayType.Vertex].AsVector3Array();
                var bones = arrays[(int)Mesh.ArrayType.Bones].AsInt32Array();
                var weights = arrays[(int)Mesh.ArrayType.Weights].AsFloat32Array();
                bool normals = arrays[(int)Mesh.ArrayType.Normal].VariantType != Variant.Type.Nil;
                var n = normals ? arrays[(int)Mesh.ArrayType.Normal].AsVector3Array() : null;
                // a realistic figure's (#309): its shader turns the face's moves by them
                var tangents = n != null && arrays[(int)Mesh.ArrayType.Tangent].VariantType != Variant.Type.Nil ? arrays[(int)Mesh.ArrayType.Tangent].AsFloat32Array() : null;
                for (int v = 0; v < vertices.Length; v++)
                {
                    var p = Vector3.Zero;
                    var q = Vector3.Zero;
                    var g = Vector3.Zero;
                    var tangent = tangents != null ? new Vector3(tangents[v * 4], tangents[v * 4 + 1], tangents[v * 4 + 2]) : g;
                    for (int k = 0; k < 4; k++)
                    {
                        float w = weights[v * 4 + k];
                        if (w <= 0f) continue;
                        var m = leader._bones[bones[v * 4 + k]];
                        p += m * vertices[v] * w;
                        if (n != null) q += m.Basis * n[v] * w;
                        if (tangents != null) g += m.Basis * tangent * w;
                    }
                    vertices[v] = p;
                    if (n != null) n[v] = q.Normalized();
                    if (tangents == null) continue;
                    g = g.Normalized();
                    (tangents[v * 4], tangents[v * 4 + 1], tangents[v * 4 + 2]) = (g.X, g.Y, g.Z);
                }
                arrays[(int)Mesh.ArrayType.Vertex] = vertices;
                if (n != null) arrays[(int)Mesh.ArrayType.Normal] = n;
                if (tangents != null) arrays[(int)Mesh.ArrayType.Tangent] = tangents;
                arrays[(int)Mesh.ArrayType.Bones] = default;
                arrays[(int)Mesh.ArrayType.Weights] = default;
            }
            baked.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays, null,
                s == 0 && Skin.Thin is { } thin ? new Godot.Collections.Dictionary { [Real.RealThin.Edge] = thin } : null,
                format & ~(Mesh.ArrayFormat.FormatBones | Mesh.ArrayFormat.FormatWeights));
            baked.SurfaceSetName(s, mesh.SurfaceGetName(s));
        }
        _bakedAt = leader.Poses + (leader == this ? 0 : 1 << 30);
        return baked;
    }

    private ArrayMesh? _still;
    private FigureSkin? _stillOf;

    /// <summary>
    /// The figure as posed when its look was first asked for, kept while the look is: what the movie
    /// recorder keeps of a skinned figure in the recorded world (#775), which would otherwise replay
    /// its bare rest pose. A look per pose would be a new copy kept twice a second.
    /// </summary>
    public ArrayMesh Still()
    {
        if (_still == null || _stillOf != Skin) (_still, _stillOf) = (Baked(), Skin);
        return _still;
    }

    /// <summary>The figure's bounds as its bones pose it now, in its own space (a skinned mesh's own are its rest pose's).</summary>
    public Aabb PosedAabb() => Skin == null ? GetAabb() : Baked().GetAabb();

    /// <summary>A drawn thing's bounds in its own space: a skinned figure's as posed (<see cref="PosedAabb"/>), else its own.</summary>
    public static Aabb BoundsOf(VisualInstance3D v) => v is SkinnedFigure f ? f.PosedAabb() : v.GetAabb();

    /// <summary>The mesh a drawn thing shows now: a skinned figure's posed (<see cref="Baked"/>), else its mesh.</summary>
    public static Mesh? MeshOf(MeshInstance3D m) => m is SkinnedFigure { Skin: not null } f ? f.Baked() : m.Mesh;

    /// <summary>The figure whose bones this copy moves by (<see cref="Share"/>), or null.</summary>
    public SkinnedFigure? Following => _follow;

    private static readonly Transform3D Flip = new(new Basis(Vector3.Up, Mathf.Pi), Vector3.Zero);

    /// <summary>A skeleton of at least <paramref name="bones"/> (a look with a skirt has more), its bones at rest.</summary>
    private void EnsureSkeleton(int bones)
    {
        if (_skeleton.IsValid && _boneCount >= bones) return;
        if (!_skeleton.IsValid) _skeleton = RenderingServer.SkeletonCreate();
        _boneCount = bones;
        RenderingServer.SkeletonAllocateData(_skeleton, bones);
        for (int i = 0; i < bones; i++)
        {
            _bones[i] = Transform3D.Identity;
            RenderingServer.SkeletonBoneSetTransform(_skeleton, i, Transform3D.Identity);
        }
        _posed = false;
    }

    private static readonly HashSet<SkinnedFigure> Shown = new();

    /// <summary>
    /// The style in use draws figures otherwise now (<see cref="HumanMeshBuilder.FigureDetail"/>): every figure in the tree gets its look's mesh
    /// of this style, in the pose it has. One style's shader cannot draw another's (a realistic figure's vertices say what they are, #309).
    /// Called by <see cref="Styles.StyleKit.Restyle"/>; main thread.
    /// </summary>
    internal static void Restyled()
    {
        foreach (var f in Shown.ToArray())
            if (IsInstanceValid(f)) f.InStyle();
    }

    private void InStyle()
    {
        if (Skin is not { } old || old.Look.Detail == HumanMeshBuilder.DetailOf(HumanMeshBuilder.SmoothFigures, HumanMeshBuilder.RealOf(old.Look))) return;
        var skin = HumanMeshBuilder.Skin(old.Look.InStyle());
        Show(skin);
        if (_follow != null || !_posed) return;
        for (int i = 0; i < Math.Min(old.BoneCount, skin.BoneCount); i++)
        {
            // the frame the last pose gave this bone, from the new mesh's rest
            _bones[i] = _bones[i] * (Flip * old.BindInverse[i].AffineInverse() * skin.BindInverse[i] * Flip);
            RenderingServer.SkeletonBoneSetTransform(_skeleton, i, _bones[i]);
        }
    }

    private void Attach(MeshInstance3D to)
    {
        if (to.IsInsideTree()) RenderingServer.InstanceAttachSkeleton(to.GetInstance(), _skeleton);
    }

    public override void _Notification(int what)
    {
        // a MeshInstance3D attaches its skeleton path's (none) when it enters the tree; a script's
        // notification comes after the engine's, so the bones are put back here
        if (what == NotificationExitTree) Shown.Remove(this);
        if (what == NotificationEnterTree)
        {
            Shown.Add(this);
            InStyle();
            if (_follow is { } leader && IsInstanceValid(leader)) leader.Attach(this);
            else if (Skin != null && _skeleton.IsValid) Attach(this);
        }
        else if (what == NotificationPredelete && _skeleton.IsValid)
        {
            RenderingServer.FreeRid(_skeleton);
            _skeleton = default;
        }
    }
}
