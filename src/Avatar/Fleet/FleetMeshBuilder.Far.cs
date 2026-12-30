using System.Collections.Concurrent;
using Godot;
using UnitSport.Airports.Fleet;

namespace UnitSport.Avatar.Fleet;

/// <summary>An aircraft seen from afar (#2637): the same outline in about a thousand triangles, one mesh with nothing that moves, its gear in another.</summary>
public sealed partial class FleetMeshBuilder
{
    private static readonly ConcurrentDictionary<(string, string, int), ArrayMesh> FarModels = new();
    private static readonly ConcurrentDictionary<(string, int), ArrayMesh> FarGears = new();
    private static readonly Color WindowBand = new(0.55f, 0.58f, 0.63f);

    /// <summary>Built once for a type in an airline's colours. Node space, the ground between the main wheels.</summary>
    public static ArrayMesh Far(AircraftType type, AirlineScheme scheme)
    {
        // (read once: the style may change while a worker is at it)
        int tier = Tier;
        return FarModels.TryGetValue((type.Code, scheme.Code, tier), out var m) ? m : FarModels[(type.Code, scheme.Code, tier)] = new FleetMeshBuilder(type, scheme, tier).FarHull();
    }

    /// <summary>Its gear, down.</summary>
    public static ArrayMesh FarGear(AircraftType type)
    {
        int tier = Tier;
        return FarGears.TryGetValue((type.Code, tier), out var m) ? m : FarGears[(type.Code, tier)] = new FleetMeshBuilder(type, AirlineSchemes.Plain, tier).FarLegs();
    }

    private ArrayMesh FarHull()
    {
        if (_tier > 0) return RealFarHull();
        var m = new MeshScratch();
        float[] stations =
        [
            _k.HullEnd, Mathf.Lerp(_k.BarrelRear, _k.HullEnd, 0.7f), Mathf.Lerp(_k.BarrelRear, _k.HullEnd, 0.35f), _k.BarrelRear, _k.BarrelFront,
            Mathf.Lerp(_k.BarrelFront, _k.NoseZ, 0.35f), Mathf.Lerp(_k.BarrelFront, _k.NoseZ, 0.62f), Mathf.Lerp(_k.BarrelFront, _k.NoseZ, 0.85f), _k.NoseZ,
        ];
        int rows = _k.Levels.Length - 1;
        // one ring round both sides, cut across where a colour changes: the tail's, the windscreen's
        float fin = _s.Rear ? _k.FinFront(_k.CentreY) : float.NegativeInfinity;
        void Part(float from, float to, bool rear, bool glass)
        {
            var zs = new List<float> { from };
            foreach (float z in stations) if (z > from + 0.01f && z < to - 0.01f) zs.Add(z);
            zs.Add(to);
            var colours = new Color[rows * 2];
            for (int k = 0; k < rows; k++)
                colours[k] = colours[rows * 2 - 1 - k] = rear ? _fin[0] : glass ? InSight(k, (from + to) / 2) ? Glass : RowColour(k) : k == _k.WindowRow || k == _k.UpperRow ? WindowBand : RowColour(k);
            var rings = new Vector3[zs.Count][];
            for (int i = 0; i < zs.Count; i++)
            {
                var r = rings[i] = new Vector3[rows * 2];
                for (int k = 0; k < rows; k++) (r[k], r[rows + k]) = (_k.Out(zs[i], _k.H[k], 1), _k.Out(zs[i], _k.H[rows - k], -1));
            }
            m.Loft(rings, colours, rear ? _fin[0] : _body);
        }
        float nose = _k.NoseZ - _k.BarrelFront, screen = _k.BarrelFront + 0.6f * nose, tip = _k.BarrelFront + 0.965f * nose, start = _k.HullEnd;
        if (fin > start) Part(start, start = fin, true, false);
        Part(start, screen, false, false);
        Part(screen, tip, false, true);
        Part(tip, _k.NoseZ, false, true);
        Underside(m);
        foreach (int sg in new[] { 1, -1 })
        {
            m.Loft([WingRing(sg, _k.RootX * 0.7f, 1f), WingRing(sg, _k.RootX, 1f), WingRing(sg, _k.KinkX, 1f), WingRing(sg, _k.TipX, 1f)], WingEdges, Edge);
            if (_t.Tip == WingTip.Winglet) Winglet(m, sg, 2);
            Vector3[] Across(float x) => [_k.Stab(sg, x, 0f, 0), _k.Stab(sg, x, 0.3f, 1), _k.Stab(sg, x, 1f, 1), _k.Stab(sg, x, 1f, -1), _k.Stab(sg, x, 0.3f, -1)];
            m.Loft([Across(0f), Across(_k.StabTipX)], StabEdges, Edge);
            foreach (var e in _t.Engines) FarEngine(m, e, sg);
        }
        Vector3[] Fin(float y) => [_k.Fin(y, 0f, 0), _k.Fin(y, 0.3f, 1), _k.Fin(y, 1f, 1), _k.Fin(y, 1f, -1), _k.Fin(y, 0.3f, -1)];
        foreach (var (a, b, c) in Bands(_k.FinRoot, _k.FinTop)) m.Loft([Fin(a), Fin(b)], Rep(c, 5), c);
        return m.Build();
    }

    private void FarEngine(MeshScratch m, TypeEngine e, int sg)
    {
        var (at, r) = EngineAt(e, sg);
        Vector3 V(float u) => new(at.X, at.Y, at.Z - u * e.Length);
        if (_t.Propellers)
        {
            m.Tube(V(0f), V(0.7f), 0.6f * r, r, _engine, 8);
            m.Tube(V(0.7f), V(1f), r, 0.2f * r, _engine, 8);
            for (int i = 0; i < _t.Blades; i++)
            {
                float a = Mathf.Tau * i / _t.Blades;
                var d = new Vector3(Mathf.Cos(a), Mathf.Sin(a), 0f);
                m.Tube(V(-0.01f) + d * (0.3f * r), V(-0.01f) + d * (_t.Propeller / 2), 0.09f, 0.06f, Dark, 3);
            }
            return;
        }
        m.Tube(V(0f), V(0.45f), 0.95f * r, r, _engine, 10);
        m.Tube(V(0.45f), V(0.8f), r, 0.6f * r, _engine, 10);
        m.Tube(V(0.8f), V(1.02f), 0.46f * r, 0.1f * r, Hull, 6);
        m.Tube(V(-0.012f), V(0.05f), 0.86f * r, 0.86f * r, Dark, 10);
        if (_t.Mount == EngineMount.Tail) m.Box(new Vector3(sg * (_k.HalfW * 0.5f + e.Out * 0.5f), at.Y, V(0.55f).Z), new Vector3(e.Out - _k.HalfW * 0.8f, 0.25f * r, 0.45f * e.Length), _body);
        else
        {
            float wing = _k.WingSurface(e.Out, 0.12f, 0), foot = at.Y + 0.7f * r;
            m.Box(new Vector3(at.X, (foot + Mathf.Max(wing, foot + 0.4f * r)) / 2, V(0.6f).Z), new Vector3(0.22f * r, Mathf.Max(wing - foot, 0.4f * r), 0.55f * e.Length), Hull);
        }
    }

    private ArrayMesh FarLegs()
    {
        if (_tier > 0) return RealFarLegs();
        var m = new MeshScratch();
        void Leg(Vector3 top, Vector3 foot, float r, int axles)
        {
            float k = r / 0.57f, w = 0.66f * k;
            m.Tube(top, foot, 0.15f * k, 0.1f * k, Grey, 5);
            for (int a = 0; a < axles; a++)
            {
                var at = foot + new Vector3(0, 0, (a - (axles - 1) * 0.5f) * 2.35f * r);
                m.Tube(at - Vector3.Right * w, at + Vector3.Right * w, r, r, Dark, 8);
            }
        }
        foreach (int sg in new[] { 1, -1 }) Leg(MainTop(sg), new Vector3(sg * _t.Track / 2, _t.WheelRadius, 0f), _t.WheelRadius, Mathf.Max(1, _t.Wheels / 2));
        Leg(NoseTop, new Vector3(0, NoseRadius, _t.Wheelbase), NoseRadius, 1);
        float z = -2f * _t.WheelRadius;
        if (_t.BellyWheels > 0)
            foreach (float x in _t.BellyWheels > 2 ? new[] { -0.2f * _t.Track, 0.2f * _t.Track } : new[] { 0f })
                Leg(new Vector3(x, _k.BellyY + 0.1f, z), new Vector3(x, _t.WheelRadius, z), _t.WheelRadius, _t.BellyWheels / 2);
        return m.Build();
    }
}
