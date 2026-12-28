using System;
using System.Collections.Generic;
using Godot;
using UnitSport.Avatar;
using UnitSport.Core;

namespace UnitSport.Airports.Ramp;

/// <summary>What a drawn vehicle is doing.</summary>
/// <param name="Lift">What it raises to, over the ground, m; 0: down.</param>
/// <param name="Up">How far it is raised, 0..1.</param>
/// <param name="Works">Its belt runs, its deck goes up and down, its water is on, its brush turns.</param>
/// <param name="Out">What is on the belt comes out of the aircraft.</param>
/// <param name="Full">How many of its carts are loaded, from the first.</param>
public readonly record struct RampShow(float Rolled, float Bend, float Lift, float Up, bool Works, bool Out, int Full);

/// <summary>
/// A drawn vehicle of the ramp (#2818): shared meshes on nodes, moved, turned and stretched, never built again. Origin and front as its
/// <see cref="RampPose"/>: the rear axle's middle, −Z forward. Its carts are nodes of their own beside it (<see cref="Carts"/>).
/// </summary>
public partial class RampRig : Node3D
{
    public RampVehicle Vehicle { get; private init; }
    public readonly List<Node3D> Carts = [];
    private readonly List<(MeshInstance3D Node, RampWheel Wheel, int Side)> _wheels = [];
    private readonly List<MeshInstance3D> _cartWheels = [], _loads = [], _bags = [];
    private MeshInstance3D? _boom, _basket, _jet, _nozzle, _blade, _brush, _snow;
    private MeshInstance3D? _belt, _box, _plate, _deck, _bridge, _arms, _arms2, _ride;
    private float _length;
    private static Material? _look;
    internal static Material Look => _look ??= HumanMeshBuilder.Material();

    private static MeshInstance3D Part(Node3D to, Mesh mesh, Vector3 at = default)
    {
        var n = new MeshInstance3D { Mesh = mesh, MaterialOverride = Look, Position = at };
        to.AddChild(n);
        return n;
    }

    /// <summary>One whose shadow would fall in its vehicle's: it casts none.</summary>
    private static MeshInstance3D Small(MeshInstance3D n)
    {
        n.CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
        return n;
    }

    /// <summary>A bus's inside, doors and people; null for any other, and for a plain one.</summary>
    public BusCabin? Cabin { get; private set; }

    /// <summary>Nothing to be seen, only where it is: a server's.</summary>
    public static RampRig Bare(RampVehicle v)
    {
        var r = new RampRig { Vehicle = v, Name = v.ToString() };
        r.SetProcess(false);
        return r;
    }

    /// <param name="plain">As it is seen from afar: a bus is not to be looked into.</param>
    public static RampRig Create(RampVehicle v, bool plain = false)
    {
        var r = new RampRig { Vehicle = v, Name = v.ToString() };
        r.SetProcess(false);
        if (v == RampVehicle.Bus && !plain) r.AddChild(r.Cabin = BusCabin.Create());
        else Part(r, RampModels.Body(v));
        var wheels = RampModels.Wheels(v);
        foreach (var w in wheels)
        {
            r._length = MathF.Max(r._length, w.Z);
            // what steers turns wheel by wheel, any other axle is one piece
            if (!w.Steers) r._wheels.Add((Part(r, RampModels.Wheel(w.Radius, w.Width, w.Out), new Vector3(0, w.Radius, -w.Z)), w, 0));
            else foreach (int side in new[] { -1, 1 }) r._wheels.Add((Part(r, RampModels.Wheel(w.Radius, w.Width), new Vector3(side * w.Out, w.Radius, -w.Z)), w, side));
        }
        switch (v)
        {
            case RampVehicle.BeltLoader:
                r._belt = Part(r, RampModels.Belt(), Node(RampModels.BeltFoot));
                for (int i = 0; i < 3; i++) { var b = Small(Part(r._belt, RampModels.Bag(i))); b.Visible = false; r._bags.Add(b); }
                break;
            case RampVehicle.ContainerLoader:
                r._deck = Part(r, RampModels.LoaderDeck());
                r._bridge = Part(r, RampModels.LoaderBridge());
                r._arms = Part(r, RampModels.Scissor(1.1f, 3.4f), Node(new Vector3(0, 0.2f, (RampModels.DeckBack + RampModels.DeckFront) / 2)));
                r._arms2 = Part(r, RampModels.Scissor(1.1f, 2.2f), Node(new Vector3(0, 0.2f, 4.3f)));
                r._ride = Part(r._deck, RampModels.Load(true), Node(new Vector3(0, 0.006f, 0.35f)));
                r._ride.RotationDegrees = new Vector3(0, 90, 0);
                r._ride.Visible = false;
                break;
            case RampVehicle.Catering:
                r._box = Part(r, RampModels.CateringBox());
                r._plate = Part(r, RampModels.CateringPlate());
                r._arms = Part(r, RampModels.Scissor(0.85f, 3.6f), Node(new Vector3(0, 0.96f, 1.1f)));
                break;
            case RampVehicle.FireEngine:
                r._nozzle = Part(r, RampModels.Nozzle(), Node(RampModels.Monitor));
                r._jet = Part(r, RampModels.Jet(), Node(RampModels.Monitor + new Vector3(0, 0.33f, 0.68f)));
                break;
            case RampVehicle.Deicer:
                r._boom = Part(r, RampModels.Boom(), Node(RampModels.BoomFoot));
                r._basket = Part(r, RampModels.Basket());
                r._jet = Part(r._basket, RampModels.Spray(), Node(new Vector3(0.3f, -0.1f, 1.6f)));
                break;
            case RampVehicle.Plough:
                r._blade = Part(r, RampModels.PloughBlade());
                r._blade.Rotation = new Vector3(0, RampModels.Askew, 0);
                r._brush = Part(r, RampModels.PloughBrush());
                r._snow = Small(Part(r, RampModels.PloughSnow()));
                break;
        }
        if (RampDoing.Moves(v) != (r._belt ?? r._deck ?? r._box ?? r._boom ?? r._nozzle ?? r._blade) is { }) GD.PushError($"[airramp] {v}: RampDoing does not know what it moves");
        var size = RampKit.Of(v);
        bool container = v == RampVehicle.ContainerTrain;
        for (int i = 0; i < size.Carts; i++)
        {
            var cart = new Node3D { Name = $"Cart{i}", TopLevel = false };
            r.AddChild(cart);
            Part(cart, RampModels.Cart(container));
            foreach (var w in RampModels.CartWheels)
                r._cartWheels.Add(Small(Part(cart, RampModels.Wheel(w.Radius, w.Width, w.Out), new Vector3(0, w.Radius, -w.Z))));
            var load = Part(cart, RampModels.Load(container), new Vector3(0, container ? 0.49f : RampModels.CartDeck, 0));
            if (!container) Small(load);   // under the cart's roof
            r._loads.Add(load);
            r.Carts.Add(cart);
            cart.Position = new Vector3(0, 0, size.CartAt(i));
        }
        r.Show(default);
        return r;
    }

    /// <summary>An authored place as its node's: half a turn about Y.</summary>
    private static Vector3 Node(Vector3 authored) => new(-authored.X, authored.Y, -authored.Z);

    /// <summary>Metres a minute of the belt; seconds the deck takes up and down.</summary>
    private const float BeltSpeed = 18, Trip = 60;

    /// <summary>How high somebody stands who works on it: on the loader's stand, on the galley truck's plate.</summary>
    public float Stand { get; private set; }

    private RampShow _was;
    private bool _shown;

    /// <param name="t">Seconds on the clock everybody has: the belt and the deck are where they are by it.</param>
    public void Show(in RampShow a, double t = 0)
    {
        if (_shown && a == _was && !a.Works) return;
        if (!_shown || a.Rolled != _was.Rolled || a.Bend != _was.Bend)
        {
            foreach (var (node, w, side) in _wheels)
            {
                // each front wheel round the same point
                float turn = w.Steers && a.Bend != 0 ? MathF.Atan2(_length * a.Bend, 1 - side * w.Out * a.Bend) : 0;
                node.Basis = new Basis(Vector3.Up, -turn) * new Basis(Vector3.Right, -a.Rolled / w.Radius % MathF.Tau);
            }
            if (_cartWheels.Count > 0)
            {
                var roll = new Basis(Vector3.Right, -a.Rolled / RampModels.CartWheels[0].Radius % MathF.Tau);
                foreach (var w in _cartWheels) w.Basis = roll;
            }
        }
        for (int i = 0; i < _loads.Count; i++) if (_loads[i].Visible != i < a.Full) _loads[i].Visible = i < a.Full;
        float up = Mathf.SmoothStep(0f, 1f, a.Up);
        if (_belt != null)
        {
            float rise = Mathf.Lerp(0.95f, MathF.Max(0.95f, a.Lift - 0.02f), up) - RampModels.BeltFoot.Y;
            _belt.Rotation = new Vector3(MathF.Asin(Mathf.Clamp(rise / (RampModels.BeltLength - 0.3f), 0, 0.7f)), 0, 0);
            float gone = (float)(t * BeltSpeed / 60 % RampModels.BeltLength);
            for (int i = 0; i < _bags.Count; i++)
            {
                if (_bags[i].Visible != a.Works) _bags[i].Visible = a.Works;
                if (!a.Works) continue;
                float at = (gone + i * RampModels.BeltLength / _bags.Count) % RampModels.BeltLength;
                if (a.Out) at = RampModels.BeltLength - at;
                _bags[i].Position = new Vector3(0, 0.022f, -Mathf.Clamp(at - 0.3f, -0.1f, RampModels.BeltLength - 0.7f));
            }
        }
        if (_deck != null)
        {
            float sill = Mathf.Lerp(1.3f, MathF.Max(1.3f, a.Lift), up), deck = RampModels.DeckLow;
            _bridge!.Position = new Vector3(0, sill, 0);
            Stand = sill - 0.04f;
            _ride!.Visible = a.Works;
            if (a.Works)
            {
                // up (or down) with a container, a rest at either end, back without
                float k = (float)(t / Trip % 1);
                float height = k < 0.5f ? Mathf.SmoothStep(0.08f, 0.42f, k) : 1 - Mathf.SmoothStep(0.58f, 0.92f, k);
                if (a.Out) height = 1 - height;
                deck = Mathf.Lerp(RampModels.DeckLow, sill, height);
                _ride.Visible = k < 0.5f;
            }
            _deck.Position = new Vector3(0, deck, 0);
            Reach(_arms!, deck - 0.24f - 0.2f);
            Reach(_arms2!, sill - 0.24f - 0.2f);
        }
        if (_box != null)
        {
            float floor = Mathf.Lerp(RampModels.BoxLow, MathF.Max(RampModels.BoxLow, a.Lift), up);
            _box.Position = new Vector3(0, floor, 0);
            Stand = floor;
            // the plate slides out over the cab once it is above it
            float out_ = Mathf.Clamp((up - 0.9f) / 0.1f, 0, 1) * (floor >= RampModels.PlateLow ? 1 : 0);
            _plate!.Position = new Vector3(0, floor, -(RampModels.BoxFront - 2.7f * (1 - out_)));
            _plate.Visible = out_ > 0.02f;
            Reach(_arms!, floor - 0.24f - 0.96f);
        }
        if (_jet != null && _jet.Visible != a.Works) _jet.Visible = a.Works;
        if (_nozzle != null)
        {
            // the monitor raised as steep as its water leaves it: over a height at a distance twice as far as to the middle
            float far = Throw, high = far < 30 ? 1.8f : MathF.Max(4, a.Lift);
            _nozzle.Rotation = new Vector3(a.Works ? MathF.Atan2(4 * high, far) : 0, 0, 0);
            float lift = a.Works ? _nozzle.Rotation.X : 0;
            _jet!.Position = Node(RampModels.Monitor) + new Vector3(0, MathF.Sin(lift), -MathF.Cos(lift)) * 0.78f;
            // to something near it falls to the ground there
            _jet.Rotation = new Vector3(far < 30 ? -MathF.Atan2(RampModels.Monitor.Y - 0.8f, far) : 0, 0, 0);
            _jet.Scale = new Vector3(1.6f, high, far);
        }
        if (_boom != null)
        {
            // level over the cab when it drives; at work the basket is up at what it sprays
            float rise = Mathf.Lerp(0, MathF.Max(0, a.Lift + 1.2f - RampModels.BoomFoot.Y), up);
            float angle = MathF.Asin(Mathf.Clamp(rise / RampModels.BoomLength, 0, 0.95f));
            _boom.Rotation = new Vector3(angle, 0, 0);
            _basket!.Position = Node(RampModels.BoomFoot) + new Vector3(0, MathF.Sin(angle), -MathF.Cos(angle)) * RampModels.BoomLength;
            if (a.Works) _basket.Rotation = new Vector3(-0.25f, 0.5f * MathF.Sin((float)(t % 14 / 14) * MathF.Tau), 0);
            else _basket.Rotation = Vector3.Zero;
        }
        if (_blade != null)
        {
            _blade.Position = Node(RampModels.Blade) + new Vector3(0, a.Works ? 0 : 0.3f, 0);
            _brush!.Position = Node(RampModels.Brush) + new Vector3(0, a.Works ? 0 : 0.12f, 0);
            // behind its trailing end, and never twice the same
            if (_snow!.Visible != a.Works) _snow.Visible = a.Works;
            if (a.Works)
            {
                float k = (float)(t * 3.1 % 1);
                _snow.Position = Node(RampModels.Blade + new Vector3(2.5f, 0, -1.1f));
                _snow.Basis = Basis.FromScale(new Vector3(0.85f + 0.15f * MathF.Sin(k * MathF.Tau), 0.9f + 0.2f * MathF.Cos(k * MathF.Tau), 1));
            }
            _brush.Basis = new Basis(Vector3.Up, RampModels.Askew * 0.6f) * new Basis(Vector3.Right, a.Works ? (float)(t % 1) * MathF.Tau : 0);
        }
        (_was, _shown) = (a, true);
    }

    /// <summary>How far an engine's water falls, m: over the middle of an aircraft's way at half of it.</summary>
    public float Throw { get; set; } = Furthest;
    public const float Furthest = 48;

    /// <summary>Crossed arms up to what they lift; folded away under it they are not seen.</summary>
    private static void Reach(MeshInstance3D arms, float high)
    {
        arms.Visible = high > 0.12f;
        arms.Scale = new Vector3(1, MathF.Max(0.12f, high), 1);
    }

    [Showcase("Airport")]
    private static IEnumerable<(string, Func<Node3D>)> ShowcaseRamp()
    {
        foreach (var v in Enum.GetValues<RampVehicle>())
        {
            yield return ($"Ramp: {v}", () => Create(v));
            if (v is RampVehicle.FireEngine or RampVehicle.Deicer or RampVehicle.Plough)
                yield return ($"Ramp: {v} at work", () =>
                {
                    var r = Create(v);
                    r.Show(new RampShow(0.4f, 0.05f, v == RampVehicle.FireEngine ? 13 : 5, 1, true, false, 0), 3);
                    return r;
                });
            if (v is RampVehicle.BeltLoader or RampVehicle.ContainerLoader or RampVehicle.Catering or RampVehicle.BagTrain or RampVehicle.ContainerTrain)
                yield return ($"Ramp: {v} at work", () =>
                {
                    var r = Create(v);
                    r.Show(new RampShow(0.4f, 0.12f, v == RampVehicle.BeltLoader ? 2f : v == RampVehicle.Catering ? 3.3f : 2.6f, 1, true, false, 3), 14);
                    return r;
                });
        }
        yield return ("Ramp: smoke of a bird control cracker", () => { var root = new Node3D(); Part(root, RampModels.Puff(), new Vector3(0, 1, 0)); return root; });
        yield return ("Ramp: towbar, chocks and cones", () =>
        {
            var root = new Node3D();
            var bar = Part(root, RampModels.Towbar(), new Vector3(0, 0, 2));
            bar.Scale = new Vector3(1, 1, 5);
            Part(root, RampModels.TowHead(), new Vector3(0, 0, -3.35f));
            Part(root, RampModels.Wheel(0.57f, 0.4f), new Vector3(1.6f, 0.57f, 0));
            Part(root, RampModels.Chocks(0.57f, 0.5f), new Vector3(1.6f, 0, 0));
            Part(root, RampModels.Cone(), new Vector3(-1.4f, 0, 0));
            return root;
        });
    }
}
