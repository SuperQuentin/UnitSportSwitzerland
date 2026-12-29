using Godot;
using UnitSport.Core;
using UnitSport.Styles;
using UnitSport.Terrain;
using UnitSport.Terrain.Format.Airports;

namespace UnitSport.Airports.Airfield;

/// <summary>
/// One airport's paint, lights and furniture in the world, made of <see cref="AirfieldMeshes"/> a few nodes a frame. It is rigid: the airport's
/// own frame is its transform. Only the floodlights near the camera are real lights, at most <see cref="RealLights"/>.
/// </summary>
public partial class AirfieldStanding : Node3D
{
    public const int RealLights = 6;
    private const float RealFrom = 190, RealFull = 130;
    /// <summary>The ground is solid on this layer, as the trees' trunks are.</summary>
    private const uint Layer = 1;

    private readonly AirfieldMeshes _made;
    private readonly bool _solidOnly;
    private readonly IEnumerator<bool>? _work;
    private readonly List<SpotLight3D> _spots = [];
    private readonly List<ShaderMaterial> _socks = [];
    private readonly List<Node3D> _sockNodes = [];
    private readonly int[] _barsOff = new int[8];
    private ShaderMaterial? _lights;
    private readonly List<MeshInstance3D> _realOnly = [];

    public AirfieldStanding(AirfieldMeshes made, bool solidOnly)
    {
        (_made, _solidOnly, _work) = (made, solidOnly, Work(made, solidOnly));
        Name = $"Airfield_{made.Site.Code}";
    }

    public AirfieldStanding() : this(new() { Site = new(), Plan = new() }, true) { }

    public bool Complete { get; private set; }
    public AirfieldMeshes Made => _made;

    /// <summary>Makes some of what is left, for at most so many seconds.</summary>
    public void Go(double seconds)
    {
        if (Complete || _work == null) return;
        double end = RealClock.Now + seconds;
        do if (!_work.MoveNext()) { Complete = true; return; }
        while (RealClock.Now < end);
    }

    private IEnumerator<bool> Work(AirfieldMeshes m, bool solidOnly)
    {
        // ---- what bodies touch ----
        var body = new StaticBody3D { Name = "Solid", CollisionLayer = Layer, CollisionMask = 0 };
        AddChild(body);
        foreach (var (at, height) in m.Masts)
            body.AddChild(new CollisionShape3D { Shape = new CylinderShape3D { Radius = 0.45f, Height = height }, Transform = at * new Transform3D(Basis.Identity, new(0, height / 2, 0)) });
        yield return true;
        foreach (var w in m.Windsocks)
            body.AddChild(new CollisionShape3D { Shape = new CylinderShape3D { Radius = 0.12f, Height = 6 }, Position = w + Vector3.Up * 3 });
        foreach (var (at, t) in m.Towers)
        {
            Cab(body, at, t);
            if (t.Shaft > 0)
            {
                float foot = (float)t.Foot, tall = (float)t.CabFloor - 1f - foot;
                body.AddChild(new CollisionShape3D { Shape = new CylinderShape3D { Radius = (float)t.Shaft, Height = tall }, Transform = at * new Transform3D(Basis.Identity, new(0, foot + tall / 2, 0)) });
            }
        }
        foreach (var (at, f) in m.FireStations)
        {
            if (f.Building >= 0) continue;
            foreach (var (middle, size) in AirfieldModels.Walls(f)) body.AddChild(new CollisionShape3D { Shape = new BoxShape3D { Size = size }, Transform = at * new Transform3D(Basis.Identity, middle) });
            body.AddChild(new CollisionShape3D { Shape = new BoxShape3D { Size = new((float)f.Width, 0.36f, (float)f.Depth) }, Transform = at * new Transform3D(Basis.Identity, new(0, (float)f.Height + 0.12f, (float)f.Depth / 2)) });
        }
        yield return true;
        if (solidOnly) yield break;

        // ---- paint ----
        var paint = StyleKit.Material(MaterialRole.Road);
        paint.SetShaderParameter("paint_depth_bias", 0.004f);
        foreach (var cell in m.Paint)
        {
            Show(ChunkNode.ToArrayMesh(cell.Data, paint), Transform3D.Identity, cell.Fine ? AirfieldMeshes.FineEnd : AirfieldMeshes.BroadEnd);
            yield return true;
        }

        // ---- the realistic styles' ground (#3366) ----
        if (m.Surface is { } surface)
        {
            var concrete = StyleKit.Own("res://shaders/real_apron.gdshader");
            RealTowns.Apply(concrete, StyleKit.Applied == VisualStyle.RealisticLow);
            var asphalt = StyleKit.Own("res://shaders/real_pavement.gdshader");
            RealTowns.Apply(asphalt, StyleKit.Applied == VisualStyle.RealisticLow);
            foreach (var d in m.Asphalt) { Real(d, asphalt, 9000).Name = "Asphalt"; yield return true; }
            foreach (var d in surface.Slabs) { Real(d, concrete, 5000).Name = "Slabs"; yield return true; }
            var wear = StyleKit.Own("res://shaders/real_apron_wear.gdshader");
            wear.RenderPriority = -1;
            foreach (var d in surface.Wear) { Real(d, wear, 2400).Name = "Wear"; yield return true; }
            MeshInstance3D Real(ApronSheet.Data d, ShaderMaterial of, float end)
            {
                using var arrays = new Godot.Collections.Array();
                arrays.Resize((int)Mesh.ArrayType.Max);
                arrays[(int)Mesh.ArrayType.Vertex] = d.Vertices;
                arrays[(int)Mesh.ArrayType.Color] = d.Colors;
                arrays[(int)Mesh.ArrayType.TexUV] = d.Uvs;
                arrays[(int)Mesh.ArrayType.TexUV2] = d.Uv2s;
                arrays[(int)Mesh.ArrayType.Index] = d.Indices;
                var mesh = new ArrayMesh();
                mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
                mesh.SurfaceSetMaterial(0, of);
                var node = Show(mesh, Transform3D.Identity, end);
                return OnlyReal(node);
            }

            if (m.FloodPool is { } light)
            {
                _floodPool = new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/real_apron_flood.gdshader") };
                _floodPool.SetShaderParameter("lamp_colour", ApronFloods.ColourOf(m.Site));
                _floodPool.SetShaderParameter("lamp", new Vector4(ApronFloods.Range, Mathf.Cos(Mathf.DegToRad(ApronFloods.Angle)), ApronFloods.Tilt, ApronFloods.Energy));
                _floodPool.SetShaderParameter("real_lamps", _shares);
                Real(light, _floodPool, 9000).Name = "FloodPools";
                var lamps = new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/airfield_light.gdshader") };
                lamps.SetShaderParameter("size_m", 2.4f);
                lamps.SetShaderParameter("size_px", 5f);
                OnlyReal(Show(LightMesh(ApronFloods.Lamps(m.Floods, ApronFloods.ColourOf(m.Site)), lamps), Transform3D.Identity, 0)).Name = "FloodLamps";
                yield return true;
                var steel = AirfieldModels.Material();
                foreach (var f in m.Floods)
                {
                    if (f.Roof <= 0) continue;
                    var b = new PropBuilder();
                    AirfieldModels.RoofFlood(b, f.Roof, f.Height);
                    OnlyReal(Show(ChunkNode.ToPropMesh(b.Data(), steel), f.At, 3500));
                    yield return true;
                }
            }

            MeshInstance3D OnlyReal(MeshInstance3D node)
            {
                node.Visible = StyleKit.Realistic;
                _realOnly.Add(node);
                return node;
            }
        }

        // ---- lights ----
        if (m.Lights is { } l)
        {
            _lights = new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/airfield_light.gdshader") };
            _lights.SetShaderParameter("bars_off", _barsOff);
            Show(LightMesh(l, _lights), Transform3D.Identity, 0).Name = "Lights";
            yield return true;
        }
        if (m.Pools is { } p)
        {
            using var arrays = new Godot.Collections.Array();
            arrays.Resize((int)Mesh.ArrayType.Max);
            arrays[(int)Mesh.ArrayType.Vertex] = p.Vertices;
            arrays[(int)Mesh.ArrayType.Color] = p.Colors;
            arrays[(int)Mesh.ArrayType.TexUV] = p.Uvs;
            arrays[(int)Mesh.ArrayType.Index] = p.Indices;
            var mesh = new ArrayMesh();
            mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
            var pool = new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/street_light_pool.gdshader") };
            pool.SetShaderParameter("strength", 0.27f);
            mesh.SurfaceSetMaterial(0, pool);
            (_pools = Show(mesh, Transform3D.Identity, 6000)).Name = "Pools";
            _pools.Visible = !Realistic;
            yield return true;
        }

        // ---- furniture ----
        var props = AirfieldModels.Material();
        foreach (var f in m.Furniture) { Show(ChunkNode.ToPropMesh(f, props), Transform3D.Identity, AirfieldMeshes.FurnitureEnd); yield return true; }
        foreach (var (at, mesh) in m.Signs) { Show(ChunkNode.ToPropMesh(mesh, props), at, 900); yield return true; }
        foreach (var group in m.Masts.GroupBy(x => x.Height))
        {
            var b = new PropBuilder();
            AirfieldModels.Mast(b, group.Key);
            var mesh = ChunkNode.ToPropMesh(b.Data(), props);
            foreach (var (at, _) in group) Show(mesh, at, 3500);
            yield return true;
        }
        foreach (var (at, t) in m.Towers)
        {
            var b = new PropBuilder();
            AirfieldModels.Tower(b, t);
            Show(ChunkNode.ToPropMesh(b.Data(), props), at, 0);
            b = new PropBuilder();
            AirfieldModels.TowerGlass(b, t);
            _panes.Add(Show(ChunkNode.ToPropMesh(b.Data(), props), at, 0));
            yield return true;
            // (seen only from inside: the panes are dark)
            b = new PropBuilder();
            AirfieldModels.TowerCab(b, t);
            Show(ChunkNode.ToPropMesh(b.Data(), props), at, 60);
            yield return true;
        }
        foreach (var at in m.TowerDoors)
        {
            var b = new PropBuilder();
            AirfieldModels.TowerDoor(b);
            Show(ChunkNode.ToPropMesh(b.Data(), props), at, 400);
            yield return true;
        }
        foreach (var (at, f) in m.FireStations)
        {
            var b = new PropBuilder();
            AirfieldModels.FireStation(b, f);
            Show(ChunkNode.ToPropMesh(b.Data(), props), at, 4000);
            yield return true;
        }
        foreach (var w in m.Windsocks)
        {
            var sock = AirfieldModels.Windsock(5, props);
            sock.Position = w;
            AddChild(sock);
            _sockNodes.Add(sock);
            _socks.Add((ShaderMaterial)sock.GetNode<MeshInstance3D>("Sock").MaterialOverride);
            yield return true;
        }
        Blow(_from, _speed);
    }

    // ---- the towers' cabs (#2642) ----

    private readonly List<MeshInstance3D> _panes = [];

    /// <summary>A cab one can stand in: its floor, its eight walls, the roof, the desks and the lift.</summary>
    private static void Cab(StaticBody3D body, Transform3D at, TowerPlan t)
    {
        float floor = (float)t.CabFloor, radius = (float)t.CabRadius, side = AirfieldModels.CabSide(t);
        void Box(Vector3 middle, Vector3 size, float turn = 0) =>
            body.AddChild(new CollisionShape3D { Shape = new BoxShape3D { Size = size }, Transform = at * new Transform3D(new Basis(Vector3.Up, turn), middle) });
        void Drum(float from, float to, float r) =>
            body.AddChild(new CollisionShape3D { Shape = new CylinderShape3D { Radius = r, Height = to - from }, Transform = at * new Transform3D(Basis.Identity, new(0, (from + to) / 2, 0)) });
        Drum(floor - 1.2f, floor + AirfieldModels.CabSlab, radius + 0.8f);
        Drum(floor + 3.4f, floor + 3.85f, radius + 0.8f);
        float wide = 2 * radius * Mathf.Sin(Mathf.Pi / 8) + 0.3f;
        for (int i = 0; i < 8; i++)
        {
            float turn = -Mathf.Tau * (i + 0.5f) / 8;
            Box(new Basis(Vector3.Up, turn) * new Vector3(0, 0, -(side + 0.15f)) + Vector3.Up * (floor + 1.8f), new(wide, 3.6f, 0.3f), turn);
        }
        foreach (float angle in AirfieldModels.CabDesks)
        {
            var (middle, size, turn) = AirfieldModels.CabDesk(t, angle);
            Box(middle, size, turn);
        }
        var (lift, box) = AirfieldModels.CabLift(t);
        Box(lift + Vector3.Up * (box.Y / 2), box);
    }

    /// <summary>The tower whose cab a place of the world is in, -1 for none.</summary>
    public int CabAt(Vector3 world)
    {
        for (int i = 0; i < _made.Towers.Count; i++)
        {
            var (at, t) = _made.Towers[i];
            var p = (GlobalTransform * at).AffineInverse() * world;
            if (p.Y > t.CabFloor - 0.5 && p.Y < t.CabFloor + 3.6 && p.X * p.X + p.Z * p.Z < (t.CabRadius + 0.6) * (t.CabRadius + 0.6)) return i;
        }
        return -1;
    }

    private int _within = -1;

    /// <summary>Whoever looks from inside a cab looks out of it: its panes are not drawn.</summary>
    public void Within(Vector3 eye)
    {
        if (_realOnly.Count > 0 && _realOnly[0].Visible != StyleKit.Realistic)   // the player chose another style
        {
            foreach (var n in _realOnly) n.Visible = StyleKit.Realistic;
            if (_pools != null) _pools.Visible = !Realistic;
        }
        if (_panes.Count == 0) return;
        int now = CabAt(eye);
        if (now == _within) return;
        if (_within >= 0 && _within < _panes.Count) _panes[_within].Visible = true;
        if (now >= 0 && now < _panes.Count) _panes[now].Visible = false;
        _within = now;
    }

    private static ArrayMesh LightMesh(AirfieldMeshes.LightData l, Material of)
    {
        using var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = l.Vertices;
        arrays[(int)Mesh.ArrayType.Normal] = l.Normals;
        arrays[(int)Mesh.ArrayType.Color] = l.Colors;
        arrays[(int)Mesh.ArrayType.TexUV] = l.Uvs;
        arrays[(int)Mesh.ArrayType.TexUV2] = l.Uv2s;
        arrays[(int)Mesh.ArrayType.Index] = l.Indices;
        var mesh = new ArrayMesh();
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
        mesh.SurfaceSetMaterial(0, of);
        return mesh;
    }

    private MeshInstance3D Show(ArrayMesh mesh, Transform3D at, float end)
    {
        var node = new MeshInstance3D { Mesh = mesh, Transform = at, VisibilityRangeEnd = end, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
        AddChild(node);
        return end > 0 ? ZoomRanges.Track(node) : node;
    }

    // ---- the wind ----

    private float _from = 270, _speed = 5;

    public (float From, float Speed) Wind => (_from, _speed);

    /// <summary>The wind the windsocks stand in: where it comes from, degrees, and its speed, m/s.</summary>
    public void Blow(float fromDeg, float speed)
    {
        (_from, _speed) = (fromDeg, speed);
        foreach (var s in _sockNodes) s.Rotation = new(0, -Mathf.DegToRad(fromDeg + 180), 0);
        foreach (var m in _socks) m.SetShaderParameter("wind", speed);
    }

    // ---- stop bars ----

    /// <summary>Switches a stop bar (its number in <see cref="AirfieldPlan.StopBars"/>); they all stand lit.</summary>
    public void SetStopBar(int bar, bool lit)
    {
        if (bar < 0 || bar >= 256) return;
        int was = _barsOff[bar / 32], now = lit ? was & ~(1 << (bar % 32)) : was | 1 << (bar % 32);
        if (was == now) return;
        _barsOff[bar / 32] = now;
        _lights?.SetShaderParameter("bars_off", _barsOff);
    }

    public bool StopBarLit(int bar) => (_barsOff[bar / 32] >> (bar % 32) & 1) == 0;

    // ---- floodlights that light things ----

    private readonly int[] _nearest = new int[RealLights];
    private readonly float[] _distance = new float[RealLights];

    /// <summary>Hands the real lights to the masts nearest the eye; the rest of the aprons' light is on the ground alone.</summary>
    public void Flood(Vector3 eye, float night)
    {
        bool real = Realistic && _floodPool != null;
        RealFlood(eye, real ? night : 0);
        if (real) night = 0;
        int found = 0;
        if (night > 0.02f && _made.Masts.Count > 0)
        {
            var at = ToLocal(eye);
            for (int i = 0; i < _made.Masts.Count; i++)
            {
                float d = _made.Masts[i].At.Origin.DistanceTo(at);
                if (d > RealFrom) continue;
                int k = Math.Min(found, RealLights - 1);
                if (found == RealLights && d >= _distance[k]) continue;
                for (; k > 0 && _distance[k - 1] > d; k--) (_nearest[k], _distance[k]) = (_nearest[k - 1], _distance[k - 1]);
                (_nearest[k], _distance[k]) = (i, d);
                if (found < RealLights) found++;
            }
        }
        for (int i = 0; i < found; i++)
        {
            if (i == _spots.Count)
            {
                var spot = new SpotLight3D { SpotRange = 75, SpotAngle = 58, SpotAttenuation = 0.8f, LightColor = new(1f, 0.93f, 0.8f), ShadowEnabled = false, LightSpecular = 0.1f };
                AddChild(spot);
                _spots.Add(spot);
            }
            var s = _spots[i];
            var (mast, height) = _made.Masts[_nearest[i]];
            s.Visible = true;
            s.Transform = mast * new Transform3D(new Basis(Vector3.Right, -0.85f), new(0, height, -0.5f));
            s.LightEnergy = 7f * night * Mathf.Clamp((RealFrom - _distance[i]) / (RealFrom - RealFull), 0, 1);
        }
        for (int i = found; i < _spots.Count; i++) _spots[i].Visible = false;
    }

    // ---- and in the realistic styles (#3366) ----

    /// <summary>Real lights at most, as many as the Mobile renderer gives one mesh; how far off they shine; and their shadows, in Realistic+.</summary>
    public const int RealFloods = 8;
    private const float FloodFrom = 300, FloodShadow = 95;

    /// <summary>Whether it is drawn in a realistic style, and was made for one.</summary>
    private bool Realistic => _made.Surface != null && StyleKit.Realistic;

    /// <summary>For measuring what they cost (<c>--floodcost</c>): 1 without their shadows, 2 without the real lights.</summary>
    internal static int FloodsLess { get; set; }

    private readonly List<SpotLight3D> _floods = [];
    private readonly Vector2[] _shares = Enumerable.Repeat(new Vector2(-1, 0), RealFloods).ToArray(), _were = Enumerable.Repeat(new Vector2(-1, 0), RealFloods).ToArray();
    private readonly int[] _near = new int[RealFloods + 1];
    private readonly float[] _off = new float[RealFloods + 1];
    private MeshInstance3D? _pools;
    private ShaderMaterial? _floodPool;

    /// <summary>The nearest floodlights shine on aircraft and people too. A lamp comes in and goes out with the distance, none at once: the ground's own light makes up the rest.</summary>
    private void RealFlood(Vector3 eye, float night)
    {
        int found = 0;
        if (night > 0.02f)
        {
            var at = ToLocal(eye);
            for (int i = 0; i < _made.Floods.Count; i++)
            {
                float d = _made.Floods[i].At.Origin.DistanceTo(at);
                if (d > FloodFrom || (found == _near.Length && d >= _off[^1])) continue;
                int k = Math.Min(found, _near.Length - 1);
                for (; k > 0 && _off[k - 1] > d; k--) (_near[k], _off[k]) = (_near[k - 1], _off[k - 1]);
                (_near[k], _off[k]) = (i, d);
                if (found < _near.Length) found++;
            }
        }
        // the one too many is where the last goes out
        float end = found > RealFloods ? _off[RealFloods] : FloodFrom;
        bool shadows = StyleKit.EffectsOn && GameSettings.Current.RealShadows != EffectLevel.Off && FloodsLess == 0, moved = false;
        for (int i = 0; i < RealFloods; i++)
        {
            float share = i < found && FloodsLess < 2 ? Mathf.Clamp((end - _off[i]) / (end * 0.3f), 0, 1) : 0;
            _shares[i] = share > 0 ? new(_near[i], share) : new(-1, 0);
            moved |= _shares[i].X != _were[i].X || Math.Abs(_shares[i].Y - _were[i].Y) > 0.004f;
            if (i >= _floods.Count)
            {
                if (share <= 0) continue;   // nor has any after it
                var spot = new SpotLight3D
                {
                    SpotRange = ApronFloods.Range, SpotAngle = ApronFloods.Angle, SpotAttenuation = ApronFloods.Decay, SpotAngleAttenuation = 1, LightColor = ApronFloods.ColourOf(_made.Site), LightSpecular = 0.5f,
                    DistanceFadeEnabled = true, DistanceFadeBegin = 4000, DistanceFadeShadow = FloodShadow, ShadowBias = 0.06f, ShadowNormalBias = 1.5f, ShadowBlur = 2,
                };
                AddChild(spot);
                _floods.Add(spot);
            }
            var s = _floods[i];
            s.Visible = share > 0;
            if (share <= 0) continue;
            var f = _made.Floods[_near[i]];
            s.Transform = f.At * new Transform3D(new Basis(Vector3.Right, -ApronFloods.Tilt), new Vector3(0, f.Height, 0) + ApronFloods.Out);
            s.LightEnergy = ApronFloods.Energy * night * share;
            if (s.ShadowEnabled != shadows) s.ShadowEnabled = shadows;
        }
        if (!moved) return;
        _shares.CopyTo(_were, 0);
        _floodPool?.SetShaderParameter("real_lamps", _shares);
    }
}
