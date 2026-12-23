using Godot;

namespace UnitSport.Interiors;

/// <summary>
/// The views through open doors. Client only.
///
/// <para>
/// Each open door has a quad in both of its doorways (<see cref="DoorLink"/>). The doorways the
/// camera sees get portals: a second camera, moved through the door's map to where the viewer
/// would stand on the other side, rendering at the screen's resolution into a <see cref="SubViewport"/>
/// that the quad shows in screen space. Portals nest: a portal camera sees doorways too, and one
/// of them gets a portal of its own, so a building with two doors open is seen through, from the
/// street back out onto the street. Budget: <see cref="Width"/> doorways seen directly, each with
/// one doorway seen through it. Beyond that a doorway shows a dark hall.
/// </para>
///
/// <para>
/// <b>Depth.</b> A quad has one picture, but the same doorway can be seen by cameras at different
/// depths. So every doorway has one quad per depth, each on its own visual layer, and a camera
/// draws only its own depth's quads: the view from the screen (depth 0), from a portal (1), from
/// a portal in a portal (2, always dark). A view's cameras draw after the views nested in them,
/// which is what makes their quads show this frame's picture and not the last one: Godot renders
/// a <see cref="SubViewport"/> before the viewport it is a child of.
/// </para>
///
/// <para>
/// Each quad is a short tunnel into the doorway, not a flat card: stepping through, the lens
/// passes the quad's plane and the near plane clips it, and the tunnel's walls behind still show
/// the other side. Seen from well behind, a quad draws nothing (<c>door_portal.gdshader</c>): that
/// is a portal camera looking out through that very doorway.
/// </para>
///
/// <para>
/// The screen's camera never stands in a doorway itself: there its near plane cuts the quad, and
/// the view goes black or shows the wall behind. For the frame being drawn, its near plane is
/// shortened and it is moved to the nearer side (<see cref="KeepOutOfDoorways"/>), then both are
/// put back once the frame is drawn, since whatever placed it keeps placing it relative to itself.
/// </para>
///
/// <para>
/// Looking out from inside, a portal camera stands inside the building's closed shell. The world
/// shaders drop everything behind that doorway's plane for that camera only
/// (<c>portal_clip.gdshaderinc</c>, one slot per camera).
/// </para>
///
/// <para>
/// <b>In a headset</b> (#244) one picture cannot line up with two eyes. The same four cameras are
/// then door × eye instead of door × depth: each doorway seen gets a picture per eye, from where
/// that eye is mapped through the door, with that eye's own asymmetric frustum, and the quad picks
/// its eye's picture by <c>VIEW_INDEX</c>. No doorway is seen through another one in VR. The
/// headset's camera cannot be moved out of a doorway (the tracking places it): it only gets the
/// short near plane there, and the short far distance indoors.
/// </para>
/// </summary>
public partial class DoorPortals : Node3D, Core.IOriginContainer
{
    /// <summary>Visual layers 18, 19, 20: doorway quads for depth 0, 1 and 2.</summary>
    public static readonly uint[] QuadLayers = { 1u << 17, 1u << 18, 1u << 19 };
    public const uint AllQuadLayers = (1u << 17) | (1u << 18) | (1u << 19);
    /// <summary>What portal cameras draw: not the first-person viewmodel, already drawn by the screen's camera, nor the body of an eye in its head.</summary>
    private const uint WorldLayers = 0xFFFFFu & ~AllQuadLayers & ~Items.HeldItemVisual.ViewmodelLayer & ~Avatar.OwnBody.Layer;

    /// <summary>Doorways seen directly that get a portal each.</summary>
    private const int Width = 2;
    /// <summary>A doorway further than this from the camera looking at it gets no portal.</summary>
    private const float Range = 45f;
    /// <summary>Resolution of a portal picture relative to the screen, per depth.</summary>
    // a phone renders the room behind a door at half size: two more cameras at full size are too much (#63)
    private static readonly float[] Scale = Core.Platform.IsMobile ? new[] { 0.5f, 0.5f } : new[] { 1f, 1f };

    private readonly Func<IEnumerable<DoorLink>> _links;
    private readonly Func<Vector3, string?> _planAt;
    private readonly View[] _views = new View[Width];
    private ShaderMaterial _darkMaterial = null!;
    private Shader _shader = null!;
    private readonly HashSet<DoorLink> _shown = new();
    /// <summary>The screen's camera changed near a doorway for this frame, and how it was.</summary>
    private (Camera3D Camera, Transform3D Local, float Near)? _restore;

    /// <summary>
    /// The camera a doorway's lens holds this frame, and its own near plane (#1811): set in <c>_Process</c>, cleared once
    /// the frame is drawn. <c>Styles.CameraGlobal</c> leaves that camera's planes to the lens, which keeps them within
    /// <see cref="MaxDepthRatio"/>: it used to take the lens's 5 mm as the camera's own near plane and write it back for
    /// good, under a 160 km far plane (far / near 3.2e7, past what the renderer's float frustum takes: nothing drew).
    /// </summary>
    private static (Camera3D Camera, float Near)? _lens;

    /// <summary>The own near plane of <paramref name="cam"/> while a doorway's lens holds it this frame, else null.</summary>
    public static float? LensHolds(Camera3D cam) => _lens is { } l && l.Camera == cam ? l.Near : null;

    /// <summary>A lens takes <paramref name="cam"/> for this frame (its own near plane <paramref name="ownNear"/>); the first one counts.</summary>
    internal static void TakeLens(Camera3D cam, float ownNear) => _lens ??= (cam, ownNear);

    /// <summary>The frame is drawn: no lens holds a camera.</summary>
    internal static void DropLens() => _lens = null;
    /// <summary>Within this of an open doorway, the screen's camera gets <see cref="DoorwayNear"/>.</summary>
    private const float NearZone = 1f;
    /// <summary>
    /// The near plane by a doorway: small enough that the jump across it is ~5 cm, not ~45 cm as
    /// with the usual 8 cm. Only as small as the lens's distance to the doorway needs.
    /// </summary>
    private const float DoorwayNear = 0.005f;

    /// <summary>
    /// The far plane over the near plane the depth buffer still resolves: the usual 8 cm and
    /// 160 km. With the near plane at 5 mm on the street (far 160 km, a 3·10⁷ ratio) nothing
    /// was drawn but the background: a whole screen of sky by an open door (#388). While the
    /// near plane is cut, the far one is cut with it.
    /// </summary>
    private const float MaxDepthRatio = 2e6f;

    /// <summary>The screen's camera's far plane cut for this frame (<see cref="MaxDepthRatio"/>), and how it was.</summary>
    private (Camera3D Camera, float Far)? _restoreFar;

    /// <summary>One portal camera and the viewport it renders into.</summary>
    private sealed class View
    {
        public required SubViewport Port { get; init; }
        public required Camera3D Camera { get; init; }
        public required int Depth { get; init; }
        public required int Slot { get; init; }
        public View? Nested { get; init; }
        public DoorLink? Link { get; set; }
    }

    /// <summary>
    /// Takes the doors whose portal shows (see <c>open_door_box</c> in <c>ps1_building.gdshader</c>),
    /// nearest the screen's camera first, at most <see cref="MaxOpenDoors"/>: their baked leaf and
    /// handle are not drawn. Called when the list changes.
    /// </summary>
    public Action<Vector4[], Vector4[], int>? OpenDoors { get; set; }
    public const int MaxOpenDoors = 16;

    public DoorPortals(Func<IEnumerable<DoorLink>> links, Func<Vector3, string?> planAt)
    {
        _links = links;
        _planAt = planAt;
    }

    /// <summary>Whether a door's doorway is shown with a live picture this frame (for probes).</summary>
    public bool IsShown(DoorLink link) => _shown.Contains(link);

    /// <summary>
    /// Why a door is or is not shown from the current camera (for probes): its swing, plan, side,
    /// distance and whether it is in view, as <see cref="Seen"/> judges them.
    /// </summary>
    public string Why(DoorLink link)
    {
        var cam = GetViewport().GetCamera3D();
        if (cam == null) return "no camera";
        var eye = cam.GlobalPosition;
        bool inside = eye.Y < InteriorManager.InteriorBaseY + 1000f;
        var frame = inside ? link.Inside : link.Outside;
        var local = frame.AffineInverse() * eye;
        bool inView = InView(cam, cam.GlobalTransform, frame, inside ? link.InsideWidth : link.OutsideWidth,
            inside ? link.InsideHeight : link.OutsideHeight);
        var mid = frame * new Vector3(0, (inside ? link.InsideHeight : link.OutsideHeight) / 2, 0);
        float off = Mathf.RadToDeg((-cam.GlobalBasis.Z).AngleTo(mid - eye));
        return $"{link.Door}: swing {link.Swing:F2}, plan {link.Plan} (eye's {(inside ? _planAt(eye) : "outside")}), "
            + $"local ({local.X:F1}, {local.Y:F1}, {local.Z:F1}), {local.Length():F1} m of {Range}, in view {inView} "
            + $"({off:F0}° off the view's middle, fov {cam.Fov:F0} {cam.KeepAspect}, screen {GetViewport().GetVisibleRect().Size}, "
            + $"near {cam.Near:F3} far {cam.Far:F0}), shown {IsShown(link)}";
    }

    /// <summary>Whether a door is seen through another door this frame (for probes).</summary>
    public bool IsShownThrough(DoorLink link) => _views.Any(v => v.Nested?.Link == link);

    public override void _Ready()
    {
        // after the player has placed its camera for this frame, and the XR rig its headset (1000)
        ProcessPriority = 1001;
        RenderingServer.FramePostDraw += PutCameraBack;
        _shader = GD.Load<Shader>("res://shaders/door_portal.gdshader");
        _darkMaterial = new ShaderMaterial { Shader = _shader };
        for (int i = 0; i < Width; i++)
        {
            // the nested view is a child: it renders first, and the outer view's quad shows it
            var outer = Port($"Portal{i}");
            AddChild(outer);
            var inner = Port($"Portal{i}Through");
            outer.AddChild(inner);
            var nested = new View { Port = inner, Camera = Lens(inner, 2), Depth = 2, Slot = Width + i };
            _views[i] = new View { Port = outer, Camera = Lens(outer, 1), Depth = 1, Slot = i, Nested = nested };
        }
    }

    private static SubViewport Port(string name) => new()
    {
        Name = name,
        RenderTargetUpdateMode = SubViewport.UpdateMode.Disabled,
        Size = new Vector2I(320, 240),
        HandleInputLocally = false,
        // linear and unclamped (#388): the screen's camera tonemaps the doorway quad, so the
        // picture must not be tonemapped and squeezed into 0..1 first
        UseHdr2D = true,
    };

    /// <summary>A portal camera for a depth: the world, and that depth's doorway quads.</summary>
    private static Camera3D Lens(SubViewport port, int depth)
    {
        var cam = new Camera3D { Name = "Camera", CullMask = WorldLayers | QuadLayers[depth] };
        port.AddChild(cam);
        cam.MakeCurrent();
        return cam;
    }

    public override void _ExitTree()
    {
        OpenDoors?.Invoke(new Vector4[MaxOpenDoors], new Vector4[MaxOpenDoors], 0);
        RenderingServer.FramePostDraw -= PutCameraBack;
        PutCameraBack();
        for (int slot = 0; slot < 2 * Width; slot++) SetClip(slot, null, null, false);
    }

    /// <summary>Gives a link its doorway quads, one per depth on each side.</summary>
    public void Attach(DoorLink link)
    {
        var outsideMesh = Tunnel(link.OutsideWidth, link.OutsideHeight, DoorLink.OutsideQuadOffset, -0.8f);
        var insideMesh = Tunnel(link.InsideWidth, link.InsideHeight, DoorLink.InsideQuadOffset, 0.8f);
        for (int d = 0; d < QuadLayers.Length; d++)
        {
            link.OutsideQuads[d] = Quad(outsideMesh, link.Outside, d, facing: link.Outside.Basis.Z, DoorLink.OutsideQuadOffset);
            link.InsideQuads[d] = Quad(insideMesh, link.Inside, d, facing: -link.Inside.Basis.Z, DoorLink.InsideQuadOffset);
        }
    }

    public void Detach(DoorLink link)
    {
        foreach (var v in _views)
        {
            if (v.Link == link) v.Link = null;
            if (v.Nested?.Link == link) v.Nested.Link = null;
        }
        for (int d = 0; d < QuadLayers.Length; d++)
        {
            link.OutsideQuads[d]?.QueueFree();
            link.InsideQuads[d]?.QueueFree();
            link.OutsideQuads[d] = link.InsideQuads[d] = null;
        }
    }

    /// <summary>
    /// A doorway-sized tunnel in a doorway frame: its mouth at <paramref name="front"/> on the
    /// viewer's side, running to <paramref name="back"/> on the far side.
    /// </summary>
    private static ArrayMesh Tunnel(float width, float height, float front, float back)
    {
        float hw = width / 2;
        var v = new List<Vector3>();
        void Face(Vector3 a, Vector3 b, Vector3 c, Vector3 d) { v.Add(a); v.Add(b); v.Add(c); v.Add(a); v.Add(c); v.Add(d); }
        Vector3 P(float x, float y, float z) => new(x, y, z);
        Face(P(-hw, 0, front), P(hw, 0, front), P(hw, height, front), P(-hw, height, front)); // mouth
        Face(P(-hw, 0, back), P(hw, 0, back), P(hw, height, back), P(-hw, height, back));     // end
        Face(P(-hw, 0, front), P(-hw, 0, back), P(-hw, height, back), P(-hw, height, front));  // sides
        Face(P(hw, 0, front), P(hw, 0, back), P(hw, height, back), P(hw, height, front));
        Face(P(-hw, height, front), P(hw, height, front), P(hw, height, back), P(-hw, height, back));
        Face(P(-hw, 0, front), P(hw, 0, front), P(hw, 0, back), P(-hw, 0, back));

        using var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = v.ToArray();
        var mesh = new ArrayMesh();
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
        return mesh;
    }

    /// <summary>The side a quad is seen from, in world space: from behind its mouth, not the doorway's plane (between the two, a camera is in the tunnel).</summary>
    private static void Face(ShaderMaterial material, Transform3D frame, Vector3 facing, float mouth) =>
        material.SetShaderParameter("facing", new Vector4(facing.X, facing.Y, facing.Z, facing.Dot(frame * new Vector3(0, 0, mouth))));

    /// <summary>
    /// The origin moved and <paramref name="link"/>'s doorways with it (#2342): its quads are nodes and have moved too, but the plane
    /// each is seen from is in its material. Left where it was, the camera stood behind it and the open doorway drew nothing.
    /// </summary>
    public static void Moved(DoorLink link)
    {
        for (int d = 0; d < QuadLayers.Length; d++)
        {
            if (link.OutsideQuads[d]?.MaterialOverride is ShaderMaterial o) Face(o, link.Outside, link.Outside.Basis.Z, DoorLink.OutsideQuadOffset);
            if (link.InsideQuads[d]?.MaterialOverride is ShaderMaterial i) Face(i, link.Inside, -link.Inside.Basis.Z, DoorLink.InsideQuadOffset);
        }
    }

    private MeshInstance3D Quad(ArrayMesh mesh, Transform3D frame, int depth, Vector3 facing, float mouth)
    {
        // its own material: which picture it shows is decided per quad, every frame
        var material = new ShaderMaterial { Shader = _shader };
        Face(material, frame, facing, mouth);
        var quad = new MeshInstance3D
        {
            Name = "Doorway",
            Mesh = mesh,
            Layers = QuadLayers[depth],
            MaterialOverride = material,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            TopLevel = true,
            Visible = false,
        };
        AddChild(quad);
        quad.GlobalTransform = frame;
        return quad;
    }

    public override void _Process(double delta)
    {
        var links = _linkList;
        links.Clear();
        links.AddRange(_links());
        foreach (var l in links)
            for (int d = 0; d < QuadLayers.Length; d++)
            {
                bool shown = l.Swing > 0.001f;
                if (l.OutsideQuads[d] is { } o) o.Visible = shown;
                if (l.InsideQuads[d] is { } i) i.Visible = shown;
            }
        _shown.Clear();
        // the quads given a picture last frame: any not given one again this frame goes dark below
        (_wasLive, _live) = (_live, _wasLive);
        _live.Clear();

        var cam = GetViewport().GetCamera3D();
        SendOpenDoors(links, cam);
        if (cam != null)
        {
            // first: which side it ends up on decides everything below
            KeepOutOfDoorways(cam, links);
            // the screen's camera draws depth-0 quads only
            if ((cam.CullMask & AllQuadLayers) != QuadLayers[0])
                cam.CullMask = (cam.CullMask & ~AllQuadLayers) | QuadLayers[0];
            ClipFar(cam, cam.GlobalPosition.Y < InteriorManager.InteriorBaseY + 1000f);
            // after ClipFar, which must never take this frame's cut for the camera's own far plane
            if (_restore is { } r && r.Camera == cam && cam.Near < r.Near && cam.Far > cam.Near * MaxDepthRatio)
            {
                _restoreFar ??= (cam, cam.Far);
                cam.Far = cam.Near * MaxDepthRatio;
            }
        }
        var head = XR.XrSession.Rig?.Head;
        if (head != null && IsInstanceValid(head))
        {
            FitHead(head, links);
            if (StereoInterface() is { } xr)
            {
                Stereo(links, head, xr);
                DarkenDropped();
                return;
            }
        }
        // a portal camera takes the screen's near plane, so a far plane cut with it stays cut
        // (MaxDepthRatio): the street seen from a lens in the doorway was the sky alone
        float far = cam == null ? 4000f : _shortened == cam ? Mathf.Min(_far, cam.Near * MaxDepthRatio) : cam.Far;

        var direct = _direct;
        direct.Clear();
        if (cam != null) Seen(cam, cam.GlobalTransform, links, null, Width, direct);
        // the 3D's own pixels (the window's, at the render scale), not the UI canvas's
        var screen = (Vector2)GetWindow().Size * GetViewport().Scaling3DScale;
        var main = GetViewport();
        foreach (var v in _views) { Match(v.Port, main); Match(v.Nested!.Port, main); }
        for (int i = 0; i < Width; i++)
        {
            var view = _views[i];
            if (i < direct.Count && cam != null)
            {
                var (link, fromInside) = direct[i];
                var lens = (fromInside ? link.ToOutside : link.ToInside) * cam.GlobalTransform;
                Aim(view, link, fromInside, lens, cam, far, screen);
                // a camera sent in through a door is in that door's building, whatever is nearest
                var through = _through;
                through.Clear();
                Seen(view.Camera, lens, links, link, 1, through, fromInside ? null : link.Plan);
                if (through.Count > 0)
                {
                    var (next, nextInside) = through[0];
                    Aim(view.Nested!, next, nextInside, (nextInside ? next.ToOutside : next.ToInside) * lens, cam, far, screen);
                }
                else Idle(view.Nested!);
            }
            else
            {
                Idle(view);
                Idle(view.Nested!);
            }
        }
        DarkenDropped();
    }

    // Reused every frame (#221): the frame used to allocate its lists through LINQ.
    private readonly List<DoorLink> _linkList = new(), _openList = new();
    private readonly List<(DoorLink Link, bool Inside)> _direct = new(), _through = new();
    private readonly List<(float D, DoorLink Link)> _found = new();
    private HashSet<MeshInstance3D> _live = new(), _wasLive = new();
    private readonly HashSet<DoorLink> _openSet = new();
    private static readonly StringName LiveParam = "live", ViewParam = "view", StereoParam = "stereo", ViewRightParam = "view_right",
        GainParam = "view_gain";

    /// <summary>
    /// What undoes a portal camera's exposure: its flat environment
    /// (<see cref="World.DayNight.PortalEnvironmentAt"/>) halves the picture to keep its highlights;
    /// with none (no day/night, the portal demo) it saw by the world's own.
    /// </summary>
    private static float Gain(Camera3D c) => c.Environment != null ? 1f / World.DayNight.PortalExposure : 1f;
    private static readonly StringName[] ClipEye = Enumerable.Range(0, 4).Select(i => new StringName($"portal_clip_eye_{i}")).ToArray();
    private static readonly StringName[] ClipPlane = Enumerable.Range(0, 4).Select(i => new StringName($"portal_clip_plane_{i}")).ToArray();

    /// <summary>
    /// Near an open doorway (<see cref="NearZone"/>), the screen's camera gets a near plane of
    /// <see cref="DoorwayNear"/>, so the slab it must stay out of is barely wider than the gap
    /// between the two quads. Standing in that slab (<see cref="DoorLink.LensSlabMin"/> ..
    /// <see cref="DoorLink.LensSlabMax"/>, and the opening widened as much), it is moved to whichever
    /// side is nearer: back out on its own side, or carried through by the door's map. Through only
    /// within the opening, never through the wall beside or above it.
    /// </summary>
    private void KeepOutOfDoorways(Camera3D cam, List<DoorLink> links)
    {
        var eye = cam.GlobalTransform;
        bool inside = eye.Origin.Y < InteriorManager.InteriorBaseY + 1000f;
        foreach (var l in links)
        {
            if (l.Swing <= 0.001f) continue;
            var frame = inside ? l.Inside : l.Outside;
            var local = frame.AffineInverse() * eye.Origin;
            float hw = (inside ? l.InsideWidth : l.OutsideWidth) / 2;
            float top = inside ? l.InsideHeight : l.OutsideHeight;
            if (!Around(local, hw, top, DoorLink.LensSlabMin(NearZone), DoorLink.LensSlabMax(NearZone), NearZone)) continue;

            _restore ??= (cam, cam.Transform, cam.Near);
            TakeLens(cam, _restore.Value.Near);
            // as small as the distance to the nearer quad needs: its corners must not reach it
            float perNear = NearReach(cam) / Mathf.Max(cam.Near, 1e-4f) * 1.2f;
            float gap = local.Z > DoorLink.OutsideQuadOffset ? local.Z - DoorLink.OutsideQuadOffset
                : local.Z < DoorLink.InsideQuadOffset ? DoorLink.InsideQuadOffset - local.Z : 0f;
            cam.Near = Mathf.Clamp(gap / perNear, DoorwayNear, cam.Near);
            float margin = NearReach(cam) * 1.2f;
            float min = DoorLink.LensSlabMin(margin), max = DoorLink.LensSlabMax(margin);
            if (!Around(local, hw, top, min, max, margin)) return;

            // Z is shared by both frames (the map keeps it): the room below 0, the street above
            bool inOpening = Mathf.Abs(local.X) < l.HalfPass && local.Y > 0 && local.Y < l.PassHeight;
            bool towardStreet = local.Z > (min + max) / 2;
            if (!inOpening) towardStreet = !inside;
            var moved = eye with { Origin = frame * new Vector3(local.X, local.Y, towardStreet ? max : min) };
            if (towardStreet == inside) moved = (inside ? l.ToOutside : l.ToInside) * moved;
            cam.GlobalTransform = moved;
            return;
        }
    }

    /// <summary>
    /// The doors whose quads show, for the building shader to drop their baked leaf: the same
    /// test as the quads' own (a swing started), so the leaf and the quad change over together.
    /// </summary>
    private void SendOpenDoors(List<DoorLink> links, Camera3D? cam)
    {
        if (OpenDoors == null) return;
        var eye = cam?.GlobalPosition ?? Vector3.Zero;
        var open = _openList;
        open.Clear();
        foreach (var l in links) if (l.Swing > 0.001f) open.Add(l);
        if (open.Count > MaxOpenDoors)
        {
            open.Sort((a, b) => a.Outside.Origin.DistanceSquaredTo(eye).CompareTo(b.Outside.Origin.DistanceSquaredTo(eye)));
            open.RemoveRange(MaxOpenDoors, open.Count - MaxOpenDoors);
        }
        // the same doors as last time: nothing to send
        bool same = open.Count == _openSet.Count;
        if (same) foreach (var l in open) if (!_openSet.Contains(l)) { same = false; break; }
        if (same) return;
        _openSet.Clear();
        foreach (var l in open) _openSet.Add(l);
        var boxes = new Vector4[MaxOpenDoors];
        var axes = new Vector4[MaxOpenDoors];
        for (int i = 0; i < open.Count; i++)
        {
            var o = open[i].Outside;
            boxes[i] = new Vector4(o.Origin.X, o.Origin.Y, o.Origin.Z, open[i].OutsideWidth / 2);
            axes[i] = new Vector4(o.Basis.Z.X, o.Basis.Z.Z, open[i].OutsideHeight, 0);
        }
        OpenDoors(boxes, axes, open.Count);
    }

    /// <summary>Whether a point in a doorway frame is within the slab, and the opening widened by <paramref name="margin"/>.</summary>
    private static bool Around(Vector3 local, float halfWidth, float top, float min, float max, float margin) =>
        local.Z > min && local.Z < max && Mathf.Abs(local.X) < halfWidth + margin
        && local.Y > -margin && local.Y < top + margin;

    /// <summary>How far the near plane's corners reach from the lens.</summary>
    private static float NearReach(Camera3D cam)
    {
        var size = cam.GetViewport().GetVisibleRect().Size;
        float aspect = size.Y > 0 ? size.X / size.Y : 16f / 9f;
        float t = Mathf.Tan(Mathf.DegToRad(cam.Fov) / 2);
        // Fov is along the kept axis: the other one is wider or narrower by the aspect
        float across = cam.KeepAspect == Camera3D.KeepAspectEnum.Height ? aspect : 1 / aspect;
        return cam.Near * Mathf.Sqrt(1 + t * t * (1 + across * across));
    }

    /// <summary>Once the frame is drawn, the screen's camera goes back where whatever placed it put it.</summary>
    private void PutCameraBack()
    {
        DropLens();
        if (_restoreFar is { } f)
        {
            _restoreFar = null;
            if (IsInstanceValid(f.Camera)) f.Camera.Far = f.Far;
        }
        if (_restore is not { } r) return;
        _restore = null;
        if (!IsInstanceValid(r.Camera)) return;
        r.Camera.Transform = r.Local;
        r.Camera.Near = r.Near;
    }

    /// <summary>
    /// The open doorways a camera at <paramref name="lens"/> sees on its own side, nearest first:
    /// the door, and whether the camera is inside its building.
    /// </summary>
    private void Seen(Camera3D cam, Transform3D lens, List<DoorLink> links, DoorLink? through, int max,
        List<(DoorLink Link, bool Inside)> into, string? inPlan = null)
    {
        var eye = lens.Origin;
        bool inside = eye.Y < InteriorManager.InteriorBaseY + 1000f;
        string? plan = inside ? inPlan ?? _planAt(eye) : null;
        var found = _found;
        found.Clear();
        foreach (var l in links)
        {
            if (l == through || l.Swing <= 0.001f || (inside && l.Plan != plan)) continue;
            if (inside && InteriorManager.Instance?.BuiltNode(l.Plan)?.Sight?.ShowsDoor(l.Door) == false) continue;   // behind a shut room door (#2342)
            var frame = inside ? l.Inside : l.Outside;
            var local = frame.AffineInverse() * eye;
            // on the doorway's own side (a little slack for a lens right in the doorway)
            if (inside ? local.Z > 0.3f : local.Z < -0.3f) continue;
            float d = local.Length();
            if (d >= Range || !InView(cam, lens, frame, inside ? l.InsideWidth : l.OutsideWidth,
                    inside ? l.InsideHeight : l.OutsideHeight)) continue;
            found.Add((d, l));
        }
        if (found.Count > 1) found.Sort(static (a, b) => a.D.CompareTo(b.D));
        for (int i = 0; i < found.Count && i < max; i++) into.Add((found[i].Link, inside));
    }

    /// <summary>A portal picture per eye, relative to the headset's own render size per eye.</summary>
    private const float StereoScale = 0.5f;

    /// <summary>The headset's interface when it draws two eyes (not <c>--xrsim</c>, which draws none).</summary>
    private static XRInterface? StereoInterface()
    {
        if (XR.XrSession.Simulated) return null;
        var xr = XRServer.PrimaryInterface;
        return xr != null && xr.IsInitialized() && xr.GetViewCount() == 2 ? xr : null;
    }

    /// <summary>
    /// The headset's camera by the doorways: depth-0 quads only, as the screen's camera, the short
    /// near plane within <see cref="NearZone"/> of an open doorway, the short far distance indoors.
    /// </summary>
    private static void FitHead(Camera3D head, List<DoorLink> links)
    {
        if ((head.CullMask & AllQuadLayers) != QuadLayers[0])
            head.CullMask = (head.CullMask & ~AllQuadLayers) | QuadLayers[0];
        var eye = head.GlobalPosition;
        bool inside = eye.Y < InteriorManager.InteriorBaseY + 1000f;
        bool byDoorway = links.Any(l =>
        {
            if (l.Swing <= 0.001f) return false;
            var local = (inside ? l.Inside : l.Outside).AffineInverse() * eye;
            return Around(local, (inside ? l.InsideWidth : l.OutsideWidth) / 2, inside ? l.InsideHeight : l.OutsideHeight,
                DoorLink.LensSlabMin(NearZone), DoorLink.LensSlabMax(NearZone), NearZone);
        });
        head.Near = byDoorway ? DoorwayNear : XR.XrRig.HeadNear;
        float far = inside ? InsideFar : Core.GameSettings.Current.CameraFar;
        if (!Mathf.IsEqualApprox(head.Far, far)) head.Far = far;
    }

    /// <summary>
    /// The doorways the headset sees, each with a picture per eye: <c>_views[i]</c> for the left
    /// eye, its <c>Nested</c> for the right one.
    /// </summary>
    private void Stereo(List<DoorLink> links, XRCamera3D head, XRInterface xr)
    {
        if (head.GetParent() is not Node3D origin) return;
        var direct = _direct;
        direct.Clear();
        Seen(head, head.GlobalTransform, links, null, Width, direct);
        var target = xr.GetRenderTargetSize() * StereoScale;
        float aspect = target.Y > 0 ? target.X / target.Y : 1f;
        float far = Core.GameSettings.Current.CameraFar;
        for (int i = 0; i < Width; i++)
        {
            var left = _views[i];
            var right = left.Nested!;
            if (i >= direct.Count)
            {
                Idle(left);
                Idle(right);
                continue;
            }
            var (link, fromInside) = direct[i];
            var map = fromInside ? link.ToOutside : link.ToInside;
            foreach (var (view, e) in new[] { (left, 0u), (right, 1u) })
                AimEye(view, link, fromInside, map * xr.GetTransformForView(e, origin.GlobalTransform),
                    xr.GetProjectionForView(e, aspect, head.Near, far), head.Near, far, target.Y);
            var quad = (fromInside ? link.InsideQuads : link.OutsideQuads)[0];
            if (quad != null) Show(quad, Gain(left.Camera), left.Port.GetTexture(), right.Port.GetTexture());
            _shown.Add(link);
        }
    }

    /// <summary>
    /// Points one eye's portal camera through a doorway, with that eye's frustum (the projection
    /// as a frustum at the near plane, as <see cref="XR.XrMonitor"/> draws the eyes), so the quad's
    /// screen-space lookup lines up in that eye.
    /// </summary>
    private void AimEye(View view, DoorLink link, bool fromInside, Transform3D lens, Projection p, float near, float far, float height)
    {
        view.Link = link;
        var c = view.Camera;
        // nudged back as in Aim: the clip tells the cameras apart by position
        c.GlobalTransform = lens.Translated(lens.Basis.Z.Normalized() * 0.05f * (view.Slot + 1));
        c.Environment = World.DayNight.PortalEnvironmentAt(c.GlobalPosition);
        float h = 2f * near / p.Y.Y, w = 2f * near / p.X.X;
        c.KeepAspect = Camera3D.KeepAspectEnum.Height;
        c.HOffset = c.VOffset = 0f;
        c.SetFrustum(h, new Vector2(p.Z.X * near / p.X.X, p.Z.Y * near / p.Y.Y), near, far);
        // the picture has the frustum's own aspect, or the frustum is stretched to fit it
        int ph = Math.Max(16, (int)height);
        var want = new Vector2I(Math.Max(16, (int)Mathf.Round(ph * w / h)), ph);
        if (view.Port.Size != want) view.Port.Size = want;
        view.Port.RenderTargetUpdateMode = SubViewport.UpdateMode.Always;
        SetClip(view.Slot, link, c, outward: fromInside);
    }

    /// <summary>Points a view through a doorway, and shows its picture in that doorway's quad of the depth above.</summary>
    private void Aim(View view, DoorLink link, bool fromInside, Transform3D lens, Camera3D screenCam, float far, Vector2 screen)
    {
        view.Link = link;
        var c = view.Camera;
        // nudged back along its view: through two doors in line, the map can put a portal camera
        // exactly on the screen's, and the clip tells cameras apart by position (portal_clip).
        // Back, not forward: a lens by a doorway would put its portal camera through the far one,
        // in that doorway's tunnel, and its picture would be the tunnel's dark hall.
        c.GlobalTransform = lens.Translated(lens.Basis.Z.Normalized() * 0.05f * (view.Slot + 1));
        // lit like the space it stands in: a view into a room shows its people lit by the room
        c.Environment = World.DayNight.PortalEnvironmentAt(c.GlobalPosition);
        c.Projection = screenCam.Projection;
        c.Fov = screenCam.Fov;
        c.Near = screenCam.Near;
        c.Far = far;
        c.KeepAspect = screenCam.KeepAspect;
        c.HOffset = screenCam.HOffset;
        c.VOffset = screenCam.VOffset;
        var size = screen * Scale[view.Depth - 1];
        var want = new Vector2I(Math.Max(16, (int)size.X), Math.Max(16, (int)size.Y));
        if (view.Port.Size != want) view.Port.Size = want;
        view.Port.RenderTargetUpdateMode = SubViewport.UpdateMode.Always;

        var quad = (fromInside ? link.InsideQuads : link.OutsideQuads)[view.Depth - 1];
        if (quad != null) Show(quad, Gain(c), view.Port.GetTexture());
        if (view.Depth == 1) _shown.Add(link);
        // whatever is on the camera's side of the doorway it looks through is not in its picture:
        // the facade's closed shell looking out, other interiors in the shared space looking in
        SetClip(view.Slot, link, c, outward: fromInside);
    }

    /// <summary>Same anti-aliasing and debanding as the screen, so the two pictures read alike.</summary>
    private static void Match(SubViewport port, Viewport main)
    {
        if (port.Msaa3D != main.Msaa3D) port.Msaa3D = main.Msaa3D;
        if (port.ScreenSpaceAA != main.ScreenSpaceAA) port.ScreenSpaceAA = main.ScreenSpaceAA;
        if (port.UseTaa != main.UseTaa) port.UseTaa = main.UseTaa;
        if (port.UseDebanding != main.UseDebanding) port.UseDebanding = main.UseDebanding;
    }

    private void Idle(View view)
    {
        view.Link = null;
        view.Port.RenderTargetUpdateMode = SubViewport.UpdateMode.Disabled;
        SetClip(view.Slot, null, null, false);
    }

    /// <summary>
    /// A quad's picture this frame; with <paramref name="right"/>, one per eye. <c>live</c> is
    /// written only when it turns on; <see cref="DarkenDropped"/> turns it off (#221).
    /// </summary>
    private void Show(MeshInstance3D quad, float gain, Texture2D picture, Texture2D? right = null)
    {
        if (quad.MaterialOverride is not ShaderMaterial m) return;
        if (_live.Add(quad) && !_wasLive.Contains(quad)) m.SetShaderParameter(LiveParam, true);
        m.SetShaderParameter(GainParam, gain);
        m.SetShaderParameter(ViewParam, picture);
        m.SetShaderParameter(StereoParam, right != null);
        if (right != null) m.SetShaderParameter(ViewRightParam, right);
    }

    /// <summary>The quads given a picture last frame and not this one: a dark hall again.</summary>
    private void DarkenDropped()
    {
        foreach (var q in _wasLive)
            if (!_live.Contains(q) && IsInstanceValid(q) && q.MaterialOverride is ShaderMaterial m)
            {
                m.SetShaderParameter(LiveParam, false);
                m.SetShaderParameter(StereoParam, false);
            }
    }

    /// <summary>
    /// A lens inside an interior draws out to <see cref="InsideFar"/> only. The outside world stays
    /// visible while a door is open, for the portal cameras, and node visibility is the same for
    /// every viewport: without this the main camera drew the whole landscape 3 km overhead, behind
    /// the ceiling. The portal cameras keep the real far distance.
    /// </summary>
    private void ClipFar(Camera3D cam, bool inside)
    {
        if (_shortened != null && (_shortened != cam || !inside))
        {
            if (IsInstanceValid(_shortened) && Mathf.IsEqualApprox(_shortened.Far, InsideFar)) _shortened.Far = _far;
            _shortened = null;
        }
        // a settings change sets the far distance again while inside: take the new one
        if (inside && !Mathf.IsEqualApprox(cam.Far, InsideFar))
        {
            _far = cam.Far;
            _shortened = cam;
            cam.Far = InsideFar;
        }
    }

    private const float InsideFar = 400f;
    private Camera3D? _shortened;
    private float _far;

    /// <summary>
    /// Whether a doorway is in a camera's view. <paramref name="lens"/> is where the camera is
    /// about to be, which for a nested view is not where it was last frame.
    /// </summary>
    private static bool InView(Camera3D cam, Transform3D lens, Transform3D frame, float width, float height)
    {
        float hw = width / 2;
        // Near the opening itself, not its sill's middle: a lens 0.6 m behind a doorway up by the
        // lintel is 2 m from the sill, sees the doorway fill the screen with no sample point in its
        // frustum, and the doorway drew its dark hall (#388).
        var local = frame.AffineInverse() * lens.Origin;
        var nearest = new Vector3(Mathf.Clamp(local.X, -hw, hw), Mathf.Clamp(local.Y, 0f, height), 0f);
        if ((local - nearest).Length() < 2f) return true;
        // the view's middle on the opening: it fills the screen
        var forward = frame.Basis.Inverse() * -lens.Basis.Z;
        if (Mathf.Abs(forward.Z) > 1e-4f)
        {
            float t = -local.Z / forward.Z;
            var hit = local + forward * t;
            if (t > 0f && Mathf.Abs(hit.X) <= hw && hit.Y >= 0f && hit.Y <= height) return true;
        }
        var saved = cam.GlobalTransform;
        cam.GlobalTransform = lens;
        bool seen = false;
        for (int i = 0; i < 9 && !seen; i++)
            seen = cam.IsPositionInFrustum(frame * new Vector3(hw * (i % 3 - 1), height * (i / 3) / 2f, 0f));
        cam.GlobalTransform = saved;
        return seen;
    }

    private readonly bool[] _clipping = new bool[4];

    /// <summary>
    /// A portal camera's clip: the doorway it looks through, keeping what is beyond it. Looking
    /// out, the plane is the facade, out past the leaf baked on it; looking in, the interior's
    /// doorway, keeping the room (and its reveal).
    /// </summary>
    private void SetClip(int slot, DoorLink? link, Camera3D? cam, bool outward)
    {
        if (link == null || cam == null)
        {
            if (!_clipping[slot]) return;
            _clipping[slot] = false;
            RenderingServer.GlobalShaderParameterSet(ClipEye[slot], new Vector3(0, 1e9f, 0));
            return;
        }
        _clipping[slot] = true;
        Vector3 n;
        float w;
        if (outward)
        {
            n = link.Outside.Basis.Z;
            w = n.Dot(link.Outside.Origin) + DoorLink.OutsideQuadOffset;
        }
        else
        {
            n = -link.Inside.Basis.Z;
            w = n.Dot(link.Inside.Origin) - 0.02f;
        }
        RenderingServer.GlobalShaderParameterSet(ClipEye[slot], cam.GlobalPosition);
        RenderingServer.GlobalShaderParameterSet(ClipPlane[slot], new Vector4(n.X, n.Y, n.Z, w));
    }
}
