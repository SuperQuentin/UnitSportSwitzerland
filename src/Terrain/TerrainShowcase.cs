using Godot;
using UnitSport.Core;
using UnitSport.Styles;
using UnitSport.Terrain.Format;

namespace UnitSport.Terrain;

/// <summary>
/// Samples of what the terrain pipeline places from map data, built from one hand-made record each
/// (a tree, a sign, a traffic light, a pier) with the game's own builders and materials, for the
/// model viewer (--models, docs/notes/avatar/model-viewer.md). Every enum value is one entry.
/// </summary>
public static class TerrainShowcase
{
    [Showcase("Terrain", "Tree")]
    private static IEnumerable<(string, Func<Node3D>)> Trees()
    {
        // TreeFormat's kinds: 0 conifer, 1 shrub, 2 fruit, 3 broadleaf
        (byte Kind, string Name, float Height)[] kinds = { (0, "conifer", 22f), (1, "shrub", 3f), (2, "fruit", 6f), (3, "broadleaf", 12f) };
        foreach (var detail in Enum.GetValues<MeshDetail>())
            foreach (var (kind, name, height) in kinds)
                yield return ($"{name}, {detail}", () => Tree(kind, height, detail));
    }

    /// <summary>The imported trees of a style that has them (the realistic ones, #2734), every species and shape.</summary>
    [Showcase("Terrain", "Tree species")]
    private static IEnumerable<(string, Func<Node3D>)> SpeciesTrees()
    {
        float[] heights = [28f, 26f, 18f, 26f, 20f, 16f, 7f, 3f];
        for (int i = 0; i < TreeKinds.Count; i++)
        {
            int tree = i;
            if (ModelCatalog.Resolve(StyleKit.Applied, ModelCatalog.TreeId(tree)) == null) continue;
            yield return (TreeKinds.Name(tree), () =>
            {
                float h = heights[tree / TreeKinds.Shapes];
                var multi = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseColors = true, Mesh = ModelCatalog.Tree(tree), InstanceCount = 1 };
                multi.SetInstanceTransform(0, new Transform3D(Basis.FromScale(new Vector3(h * 0.4f, h, h * 0.4f)), Vector3.Zero));
                multi.SetInstanceColor(0, new Color(0.2f, 0.3f, 0.1f, tree + 0.5f));
                return new MultiMeshInstance3D { Multimesh = multi };
            });
        }
    }

    private static Node3D Tree(byte kind, float height, MeshDetail detail)
    {
        var material = StyleKit.Material(MaterialRole.Tree);
        FogUniforms.Apply(material);
        var buffers = ChunkNode.BuildTreeBuffers(new[] { new TreeInstance(0, 0, 0, height, kind) });
        var meshes = ChunkNode.BuildTreeMeshes(buffers, material, new Aabb(new Vector3(-20, 0, -20), new Vector3(40, 40, 40)), detail);
        return new MultiMeshInstance3D { Multimesh = kind is 0 or 1 ? meshes.Conifers : meshes.Broadleaves };
    }

    [Showcase("Terrain", "Road prop")]
    private static IEnumerable<(string, Func<Node3D>)> PointProps()
    {
        foreach (var type in Enum.GetValues<PointPropType>().Where(t => t != PointPropType.None))
        {
            byte[] variants = type switch
            {
                PointPropType.TicketBarrier => [0, 1],   // boom down, up
                // the test region's zones (#1038): the default one, Geneva, Vaud
                PointPropType.CantonSign => [0, RoadSigns.CantonVariant("GE"), RoadSigns.CantonVariant("VD")],
                // Ontario's signs (#2223): every kind, and a MAXIMUM 50
                PointPropType.OtmSign => [.. Enum.GetValues<OtmSignKind>().Select(k => (byte)k), OtmSigns.Speed(50)],
                // Ontario's crossovers with overhead signs (#2242): Level 1 (Type A) and Type B, two-way and one-way
                PointPropType.Pxo => [PxoVariant.TypeA | PxoVariant.Beacons, PxoVariant.TypeB | PxoVariant.Beacons,
                    PxoVariant.TypeA | PxoVariant.Beacons | PxoVariant.OneWayAlong],
                _ => [0],
            };
            foreach (byte variant in variants)
            {
                float height = type == PointPropType.OtmSign ? OtmSigns.Height(variant) : type == PointPropType.Pxo ? 10f : PropHeight(type);   // a crossover: its road's width
                var tile = Tile(new RoadPointProp(type, variant, PropFlags.Solid, 0, 0, 0, 0f, height));
                if (Arrays(tile).Vertices.Length == 0) continue;   // a type no builder draws yet
                string name = type == PointPropType.OtmSign ? $"Ontario sign {OtmSigns.KindOf(variant)?.ToString() ?? $"MAXIMUM {OtmSigns.SpeedOf(variant)}"}"
                    : type == PointPropType.CantonSign ? $"{type} {RoadSigns.CantonCode(variant) ?? "default"}"
                    : variants.Length > 1 ? $"{type} {variant}" : type.ToString();
                yield return (name, () => RoadProps(tile));
            }
        }
    }

    // the heights the preprocessor gives them (FormatCheck, FixtureChunkSource); a new type gets a sign's
    private static float PropHeight(PointPropType type) => type switch
    {
        PointPropType.ParkingSign => RoadSigns.LowerEdge + RoadSigns.PlateHeight(type, RoadSigns.Normal),
        PointPropType.TicketBarrier => 1.1f,
        PointPropType.TicketKiosk => 1.5f,
        PointPropType.CartShelter => 2.4f,
        PointPropType.CantonSign => RoadSigns.LowerEdge + RoadSigns.CantonSignHeight,
        PointPropType.TramStop or PointPropType.BusStop => 2.6f,
        _ => 2.2f,
    };

    /// <summary>
    /// A crossroads' main pole: left arrow, car head, bike head, pedestrian head, lenses cycling on
    /// the clock; with a three-lens pedestrian head (Vaud) and Geneva's side-by-side one (#759).
    /// </summary>
    [Showcase("Terrain", "Traffic light")]
    private static IEnumerable<(string, Func<Node3D>)> TrafficLights() =>
    [
        // Vaud: three-lens pedestrian heads, arrows on the plates; Geneva: neither (#759)
        ("Vaud", () => TrafficLight(pedestrianAmber: true, arrowPlates: true)),
        ("Geneva", () => TrafficLight(pedestrianAmber: false)),
        // riders may turn right on red (#711, signal 5.18): beside the bike head's red lamp, else the car head's
        ("Bike right on red", () => TrafficLight(pedestrianAmber: true, rightOnRed: true)),
        ("Bike right on red, no bike head", () => TrafficLight(pedestrianAmber: true, rightOnRed: true, bikeHead: false)),
        // a right-turn-only bike lane's own head (#1165, the user): right of the through riders' head, its right arrow on its plate;
        // alone where the through riders follow the cars (layout b); with signal 5.18 beside its red
        ("Bike right-turn head", () => TrafficLight(pedestrianAmber: true, rightPocket: true, riderRight: true)),
        ("Bike right-turn head, Vaud plates", () => TrafficLight(pedestrianAmber: true, arrowPlates: true, rightPocket: true, riderRight: true)),
        ("Bike right-turn head alone", () => TrafficLight(pedestrianAmber: true, bikeHead: false, rightPocket: true, riderRight: true)),
        ("Bike right-turn head, right on red", () => TrafficLight(pedestrianAmber: true, rightOnRed: true, rightPocket: true, riderRight: true)),
        // giving way to the exit's walkers all through its green (#1165, the user): an amber lens in the green's place, flashing
        ("Bike right-turn head, giving way", () => TrafficLight(pedestrianAmber: true, bikeHead: false, leftPockets: false, rightPocket: true, riderRight: true)),
        // the canton's pole colour (#1037): Basel-Landschaft's anthracite, Bern's RAL 7042
        ("Basel-Landschaft", () => TrafficLight(pedestrianAmber: true, colour: SignalPoleColour.Anthracite)),
        ("Bern", () => TrafficLight(pedestrianAmber: true, colour: SignalPoleColour.TrafficGrey)),
        // heads over the lanes (#1037): a mast arm over two lanes (a tie rod past 7 m), a portal over three, a span wire between two
        // facades where a tram street is too wide for an arm
        ("Mast arm", () => TrafficLight(pedestrianAmber: true, overhead: OverheadKind.Arm)),
        ("Portal", () => TrafficLight(pedestrianAmber: true, overhead: OverheadKind.Portal)),
        ("Span wire", () => TrafficLight(pedestrianAmber: true, overhead: OverheadKind.Span)),
        // a gantry of lane signs with a horizontal head in each lane's band (#1110, Geneva, the user's photos): a green sign over the
        // left lane to the motorway and a blue one over two lanes straight on; three signs over three lanes, one white
        ("Gantry, lane signs", () => TrafficLight(pedestrianAmber: false, gantry: 2)),
        ("Gantry, three signs", () => TrafficLight(pedestrianAmber: false, gantry: 3)),
        // a two-stage crossing's island pole (#1030): the left repeater over two pedestrian heads back to back, one per half
        ("Two-stage island", () => TrafficLight(pedestrianAmber: true, island: true)),
        ("Two-stage island, Geneva", () => TrafficLight(pedestrianAmber: false, island: true)),
        // the trams' bar head (#1057) beside the car heads: the bar across, the dot, the bar upright, lit on the clock
        ("Tram", () => TrafficLight(pedestrianAmber: true, tram: true)),
        // Romandy's head (#1105, the user's photos): a one-lens car head module, a solid white T lit in its lens, packed against the car heads
        ("Tram, Romandy", () => TrafficLight(pedestrianAmber: false, tram: true, tramT: true)),
        // trams going two ways (#1057, the user): a head per direction, its arrow on its plate; Romandy's in a row on top of the car heads
        ("Tram, two ways", () => TrafficLight(pedestrianAmber: true, tram: true, tramTwo: true)),
        ("Tram, Romandy, two ways", () => TrafficLight(pedestrianAmber: false, tram: true, tramT: true, tramTwo: true)),
        // the plate under the flasher (#1109, the user): its turns cross walkers, riders, or both (the arrow of the turn crossing both)
        ("Flasher, pedestrian plate", () => TrafficLight(pedestrianAmber: true, bikeHead: false)),
        ("Flasher, bike plate", () => TrafficLight(pedestrianAmber: true, peds: false)),
        ("Flasher, arrow plate", () => TrafficLight(pedestrianAmber: true)),
        // a permissive left (#1109, the user): no left pockets, the ball's yellow flashes while the oncoming cars are green; beside a
        // right pocket the head shows straight on and left, an arrow: a flasher on its left with a left arrow on its plate
        ("Permissive left, ball", () => TrafficLight(pedestrianAmber: true, bikeHead: false, leftPockets: false)),
        // a ball whose turns both cross walkers (#1109, the user: "right flasher here, left flasher on a pole next to the left
        // crosswalk"): the right turn's lamp beside the head, the left turn's on the approach's left pole across the road
        ("Flasher, left turn on the left pole", () => TrafficLight(pedestrianAmber: true, bikeHead: false, leftPockets: false, leftPole: true)),
        ("Permissive left, arrow", () => TrafficLight(pedestrianAmber: true, bikeHead: false, leftPockets: false, rightPocket: true)),
        // an uncombined arrow (the turn alone) giving way all through its green: an amber lens in the green's place, flashing, its
        // middle yellow steady (#1165, the user; was #1109's middle yellow): the mast arm's head over the left lane of an approach
        // without a left pocket, the right lane's head beside the pole
        ("Permissive left, uncombined arrow", () => TrafficLight(pedestrianAmber: true, bikeHead: false, leftPockets: false, rightPocket: true,
            overhead: OverheadKind.Arm)),
        // Ontario (#2223, OTM Book 12; #2242 the user's heads): the far-right corner's galvanised pole, its mast arm over three lanes
        // beyond the junction with the approach's two heads (a left arrow under the left one's ball where a left arrow group runs),
        // the walkers' head with its countdown on the pole, the push button; a corner pole with a walkers' head only
        ("Ontario, mast arm", () => TrafficLight(pedestrianAmber: false, bikeHead: false, ontario: true)),
        ("Ontario, permissive left", () => TrafficLight(pedestrianAmber: false, bikeHead: false, leftPockets: false, ontario: true)),
        ("Ontario, corner pole", () => TrafficLight(pedestrianAmber: false, bikeHead: false, ontario: true, ontarioCorner: true)),
        // #2242, the user's Ontario heads (the MTO Driver's Handbook's "Traffic lights" pictures 2-5): two heads over the approach, the
        // left arrow in a 4th section under the left head's ball, each held on its display; a BRT approach's own left-arrow head and
        // its bus lane's transit pair under their TRANSIT SIGNAL plaque
        ("Ontario heads, 2: green ball + green arrow", () => OntarioHeads(OntarioDisplay.Advance)),
        ("Ontario heads, 3: red ball + amber arrow", () => OntarioHeads(OntarioDisplay.ArrowAmber)),
        ("Ontario heads, 4: green ball, arrow off", () => OntarioHeads(OntarioDisplay.Permissive)),
        ("Ontario heads, 5: red ball + green arrow", () => OntarioHeads(OntarioDisplay.DualLeft)),
        ("Ontario heads, BRT: own left head, transit pair", () => OntarioHeads(OntarioDisplay.Brt)),
    ];

    private enum OntarioDisplay { Advance, ArrowAmber, Permissive, DualLeft, Brt }

    /// <summary>
    /// An Ontario approach's mast arm (#2242) held on one of the MTO displays: the plan is #2246's (<see cref="SignalTiming.Ontario"/>),
    /// the lamps frozen at the first moment its ball and arrow show it (the BRT one where its own left arrow is green).
    /// </summary>
    private static Node3D OntarioHeads(OntarioDisplay display)
    {
        double[] headings = [0, Math.PI / 2, Math.PI, -Math.PI / 2];
        List<SignalArm> arms;
        if (display == OntarioDisplay.Brt)
        {
            // Highbury Ave N (#2246's test): the divided road's arriving carriageways with a centre bus lane, a left lane and two through lanes
            const double D = 0.06;
            arms =
            [
                new(D, true, false, LeftPocket: true, Pedestrians: true, CrossingM: 10, ThroughLanes: 2, BusMoves: SignalMoves.Through, BusSide: -1),
                new(-D, false, true, Pedestrians: true, CrossingM: 10),
                new(Math.PI / 2, true, true, Pedestrians: true, CrossingM: 10, ThroughLanes: 1),
                new(Math.PI + D, true, false, LeftPocket: true, Pedestrians: true, CrossingM: 10, ThroughLanes: 2, BusMoves: SignalMoves.Through, BusSide: -1),
                new(Math.PI - D, false, true, Pedestrians: true, CrossingM: 10),
                new(-Math.PI / 2, true, true, Pedestrians: true, CrossingM: 10, ThroughLanes: 1),
            ];
        }
        else
        {
            // a big junction (two through lanes everywhere); the advance's opposite approach has no left lane
            bool[] lefts = display == OntarioDisplay.Advance ? [true, true, false, true] : [true, true, true, true];
            arms = Enumerable.Range(0, 4).Select(i => new SignalArm(headings[i], true, true, LeftPocket: lefts[i], Pedestrians: true,
                SpeedKmh: 60, CrossingM: 14, ThroughLanes: 2)).ToList();
        }
        var plan = SignalPlan.Build(arms, seed: 5, timing: SignalTiming.Ontario);
        plan.FarSide = true;
        plan.PoleColour = SignalPoleColour.Galvanised;
        var heads = plan.HeadsOf(0);
        var (ball, arrow) = display switch
        {
            OntarioDisplay.Advance => (SignalAspect.Green, SignalAspect.Green),
            OntarioDisplay.ArrowAmber => (SignalAspect.Red, SignalAspect.Amber),
            OntarioDisplay.Permissive => (SignalAspect.Green, SignalAspect.Off),
            _ => (SignalAspect.Red, SignalAspect.Green),
        };
        int shown = display == OntarioDisplay.Brt ? heads.OwnLeft : heads.LeftArrow;
        double at = 0;
        for (double t = 0.05; t < plan.Cycle; t += 0.1)
            if (display == OntarioDisplay.Brt ? plan.State(shown, t) == SignalAspect.Green
                : plan.State(heads.Ball, t) == ball && SignalPlan.ArrowSection(plan.State(shown, t)) == arrow)
            {
                at = t;
                break;
            }
        // the lanes to the pole's left (+X): two lanes under the two heads; on Highbury the left lane's own head and the bus lane's pair
        var o = new SignalOverhead
        {
            Kind = OverheadKind.MastArm, Arm = 0, EndX = display == OntarioDisplay.Brt ? 14f : 7.6f, Bottom = 5.0f,
            Heads = display == OntarioDisplay.Brt
                ? [new OverheadHead(2.6f, NaHeadKind.RightHead), new OverheadHead(5.4f, NaHeadKind.LeftHead), new OverheadHead(8.75f, NaHeadKind.OwnLeft),
                   new OverheadHead(11.75f, NaHeadKind.Transit), new OverheadHead(12.75f, NaHeadKind.Transit)]
                : [new OverheadHead(3.2f, NaHeadKind.RightHead), new OverheadHead(6.6f, NaHeadKind.LeftHead)],
        };
        var tile = Tile();
        var far = new RoadSignal { Stops = new float[3 * arms.Count], Plan = plan };
        far.Poles.Add(new SignalPole(0, 0, 0, 0f, Mathf.Pi / 2, 0, SignalPoleFlags.Pedestrian));
        far.Overheads.Add(o);
        tile.Signals.Add(far);
        var node = RoadProps(tile, hold: at);
        GD.Print($"[models] Ontario {display}: held at {at:0.0} s of a {plan.Cycle:0} s cycle");
        return node;
    }

    private static Node3D TrafficLight(bool pedestrianAmber, bool arrowPlates = false, bool rightOnRed = false, bool bikeHead = true,
        SignalPoleColour colour = SignalPoleColour.SilverGrey, OverheadKind? overhead = null, bool island = false, bool tram = false,
        bool tramT = false, bool tramTwo = false, bool peds = true, bool leftPockets = true, bool rightPocket = false, bool leftPole = false,
        int gantry = 0, bool riderRight = false, bool ontario = false, bool ontarioCorner = false)
    {
        var plan = SignalPlan.Build(
        [
            new SignalArm(0, true, true, LeftPocket: leftPockets, RightPocket: rightPocket, Pedestrians: peds, BikeSignal: bikeHead, Rank: 2, BikeRightOnRed: rightOnRed,
                HalfInM: island ? 4 : 0, HalfOutM: island ? 3.5f : 0, TramMoves: !tram ? SignalMoves.None : tramTwo ? SignalMoves.Left | SignalMoves.Through : SignalMoves.Through,
                RiderRight: riderRight, BikeBetween: riderRight),
            new SignalArm(Math.PI / 2, true, true, Pedestrians: peds),
            new SignalArm(Math.PI, true, true, LeftPocket: leftPockets, Pedestrians: peds, Rank: 2),
            new SignalArm(-Math.PI / 2, true, true, Pedestrians: peds),
        ], 353, pedestrianAmber, tramT);
        plan.ArrowPlates = arrowPlates;
        plan.PoleColour = colour;
        var tile = Tile();
        if (ontario)
        {
            plan.FarSide = true;
            plan.PoleColour = SignalPoleColour.Galvanised;
            var far = new RoadSignal { Stops = new float[12], Plan = plan };
            if (ontarioCorner) far.Poles.Add(new SignalPole(0, 0, 0, 0f, Mathf.Pi / 2, 0, SignalPoleFlags.Pedestrian));
            else
            {
                far.Poles.Add(new SignalPole(0, 0, 0, 0f, Mathf.Pi / 2, 0, SignalPoleFlags.Pedestrian));
                // three lanes to the pole's left (+X), the approach's two heads over its halves (#2242)
                far.Overheads.Add(new SignalOverhead
                {
                    Kind = OverheadKind.MastArm, Arm = 0, EndX = 9.6f, Bottom = 5.0f,
                    Heads = [new OverheadHead(3.2f, NaHeadKind.RightHead), new OverheadHead(8.4f, NaHeadKind.LeftHead)],
                });
            }
            tile.Signals.Add(far);
            return RoadProps(tile);
        }
        var signal = new RoadSignal
        {
            Stops = new float[12],
            Plan = plan,
            Poles =
            {
                island
                    ? new SignalPole(0, 0, 0, 0f, Mathf.Pi / 2, 0, SignalPoleFlags.Second | SignalPoleFlags.Pedestrian | SignalPoleFlags.ArrivingHalf | SignalPoleFlags.DepartingHalf)
                    : new SignalPole(0, 0, 0, 0f, Mathf.Pi / 2, 0, SignalPoleFlags.Main | SignalPoleFlags.Pedestrian | (tram ? SignalPoleFlags.Transit : 0)),
            },
        };
        // the approach's left pole across a 7 m road (#1109: the left turn's flasher stands on it)
        if (leftPole) signal.Poles.Add(new SignalPole(7f, 0, 0, 0f, -Mathf.Pi / 2, 0, SignalPoleFlags.Second));
        // the heads face -Z, the driver's left is +X: the lanes to the pole's left
        // (an arm's or portal's post on the pole, carrying its heads; a span wire from the facade 3 m outside it to one across the street)
        float from = overhead == OverheadKind.Span ? -3f : 0f;
        const float P = SignalOverhead.ClusterPitch;
        if (overhead is { } kind)
            signal.Overheads.Add(new SignalOverhead
            {
                Kind = kind, Arm = 0, X = from, EndX = kind switch { OverheadKind.Arm => 4.4f, OverheadKind.Span => 15f, _ => 12f }, Bottom = 5f,
                // one cluster over the middle of the lanes, a head per direction (#1110): over two lanes the main head and the left
                // arrow (an arm), over three the right arrow, the main head and the left arrow (a portal, a span wire)
                Heads = kind == OverheadKind.Arm
                    ? [new OverheadHead(3.5f - from - P * 0.5f, SignalMoves.Through | SignalMoves.Right), new OverheadHead(3.5f - from + P * 0.5f, SignalMoves.Left)]
                    : [new OverheadHead(6.0f - from - P, SignalMoves.Right), new OverheadHead(6.0f - from, SignalMoves.Through),
                       new OverheadHead(6.0f - from + P, SignalMoves.Left)],
            });
        if (gantry > 0) signal.Gantries.Add(ShowcaseGantry(gantry));
        tile.Signals.Add(signal);
        var node = RoadProps(tile);
        if (overhead == OverheadKind.Span)
            foreach (float x in (ReadOnlySpan<float>)[from - 0.5f, 15.5f])
                node.AddChild(new MeshInstance3D
                {
                    Mesh = new BoxMesh { Size = new Vector3(1f, 9f, 8f) }, Position = new Vector3(x, 4.5f, 0f),
                    MaterialOverride = new StandardMaterial3D { AlbedoColor = new Color(0.78f, 0.74f, 0.66f) },
                });
        return node;
    }

    /// <summary>
    /// A gantry over the approach the pole serves (#1110): its posts 1 m out of the pole (the lanes to its left, +X) and 11.5 m
    /// across; two signs over three lanes (the user's photo 1, Route de Lausanne) or a sign over each of three.
    /// </summary>
    private static SignGantry ShowcaseGantry(int signs)
    {
        const SignalMoves L = SignalMoves.Left, T = SignalMoves.Through, R = SignalMoves.Right;
        const char M = SignGantry.MotorwayMark;
        return new SignGantry
        {
            Arm = 0, Lit = true, X = -1f, EndX = 10.5f, Bottom = 5f,
            Signs = signs == 2
                ?
                [
                    new GantrySign { Along = 4.5f, Width = 5.4f, Colour = SignColour.Blue, Lines = ["Versoix", "Lausanne"], Lanes = [new(3f, T), new(6f, T)] },
                    new GantrySign { Along = 9f, Width = 2.7f, Colour = SignColour.Green, Lines = [M + "Aéroport", "France", "Palexpo"], Lanes = [new(9f, L)] },
                ]
                :
                [
                    new GantrySign { Along = 3f, Width = 2.7f, Colour = SignColour.White, Lines = ["Vernier"], Lanes = [new(3f, R)] },
                    new GantrySign { Along = 6f, Width = 2.7f, Colour = SignColour.Blue, Lines = ["France", "Vernier"], Lanes = [new(6f, T)] },
                    new GantrySign { Along = 9f, Width = 2.7f, Colour = SignColour.Green, Lines = [M + "Lausanne", "Aéroport"], Lanes = [new(9f, L)] },
                ],
        };
    }

    private static RoadTile Tile(params RoadPointProp[] props)
    {
        var tile = new RoadTile { Id = new TileId(0, 0), Segments = new() };
        tile.PointProps.AddRange(props);
        return tile;
    }

    // what ChunkNode does with a tile's props, without the roads
    private static RoadMeshBuilder.MeshData Arrays(RoadTile tile)
    {
        var v = new List<Vector3>(); var c = new List<Color>(); var uv = new List<Vector2>(); var uv2 = new List<Vector2>(); var ix = new List<int>();
        RoadSignBuilder.Append(tile, v, c, uv, uv2, ix);
        ParkingBuilder.Append(tile, v, c, uv, uv2, ix);
        SignalBuilder.Append(tile, v, c, uv, uv2, ix, rounded: StyleKit.Detail == MeshDetail.High);
        CatenaryBuilder.Append(tile, v, c, uv, uv2, ix);
        return new RoadMeshBuilder.MeshData(v.ToArray(), c.ToArray(), uv.ToArray(), uv2.ToArray(), ix.ToArray());
    }

    /// <param name="hold">The plans' second the lamps stand still at (#2242: a display held for the viewer), null running.</param>
    private static Node3D RoadProps(RoadTile tile, double? hold = null)
    {
        var material = StyleKit.Material(MaterialRole.Road);
        FogUniforms.Apply(material);
        var node = new MeshInstance3D { Mesh = ChunkNode.ToArrayMesh(Arrays(tile), material) };
        if (SignalBuilder.BuildLamps(tile) is { } lamps)
        {
            var lit = SignalLamps.Create(lamps);
            // --modelscycle <s>: the viewer runs a whole signal cycle in that long, for a clip of every lamp's states (#1105)
            if (CmdArgs.Float("--modelscycle") is { } cycle && cycle > 0 && lit.LongestCycle > 0)
            {
                lit.PlanSpeed = lit.LongestCycle / cycle;
                GD.Print($"[models] signal cycle {lit.LongestCycle:0.#} s run in {cycle:0.#} s ({lit.PlanSpeed:0.##}x)");
            }
            // --modelscyclefrom <s>: the plans start at that second of their time (a clip of a chosen part of the cycle, #1105)
            if (CmdArgs.Float("--modelscyclefrom") is { } from)
                lit.PlanShift = from - SignalLamps.Clock() * lit.PlanSpeed;
            if (hold is { } still) (lit.PlanSpeed, lit.PlanShift) = (0, still);
            node.AddChild(lit);
        }
        foreach (var label in RoadSignBuilder.Labels(tile) ?? []) node.AddChild(RoadSignBuilder.Make(label));
        foreach (var label in RoadSignBuilder.GantryLabels(tile) ?? []) node.AddChild(RoadSignBuilder.Make(label));   // #1110
        return node;
    }

    /// <summary>
    /// Lane arrows as RoadGen paints them (#123, #2513): each of the SSV 6.06 shapes the Swiss rules draw, and Ontario's from
    /// OTM Book 11 Fig. 53 (<c>MarkingRules.OtmArrows</c>), on a 3.5 m strip of lane, its tail toward the viewer.
    /// </summary>
    [Showcase("Terrain", "Lane arrow")]
    private static IEnumerable<(string, Func<Node3D>)> LaneArrows()
    {
        foreach (bool ontario in new[] { false, true })
            foreach (var kind in new[] { PaintArrow.Straight, PaintArrow.Left, PaintArrow.Right,
                         PaintArrow.Straight | PaintArrow.Left, PaintArrow.Straight | PaintArrow.Right })
            {
                string moves = kind switch
                {
                    PaintArrow.Straight | PaintArrow.Left => "straight+left",
                    PaintArrow.Straight | PaintArrow.Right => "straight+right",
                    _ => kind.ToString().ToLowerInvariant(),
                };
                yield return ($"{(ontario ? "Ontario (OTM Fig. 53)" : "Swiss (SSV 6.06)")} {moves}", () => LaneArrow(kind, ontario));
            }
    }

    private static Node3D LaneArrow(PaintArrow kind, bool ontario)
    {
        // the tail at z = 5, pointing north (-Z), over a lane of asphalt a little under it: the SSV front 6.5 m on, an OTM
        // through+turn's tail 3.2 m back
        const float half = 1.75f, near = 9.5f, far = -2.5f, under = -0.05f;
        var tile = new RoadTile { Id = new TileId(0, 0), Segments = new() };
        tile.Paint.Add(new RoadPaint
        {
            Shape = PaintShape.Triangles, Type = PaintType.Arrow, Rgba = 0x3A3A3CFF,
            Vertices = [-half, under, near, half, under, near, half, under, far, -half, under, far], Indices = [0, 1, 2, 0, 2, 3],
        });
        var paint = new List<RoadPaint> { Tools.RoadGen.Meshing.PaintEmitter.Arrow(0, 0, 5, 0, -1, kind, 0) };
        if (ontario) Tools.RoadGen.Meshing.MarkingRules.Ontario.Finish(paint);
        tile.Paint.AddRange(paint);
        var material = StyleKit.Material(MaterialRole.Road);
        FogUniforms.Apply(material);
        return new MeshInstance3D { Mesh = ChunkNode.ToArrayMesh(RoadPaintBuilder.Build(tile)!, material) };
    }

    /// <summary>Motorway tubes after ASTRA (#2193): the entrance zone, each fitting in a short piece, the cut-and-cover box.</summary>
    [Showcase("Terrain", "Motorway tunnel")]
    private static IEnumerable<(string, Func<Node3D>)> MotorwayTunnels() =>
    [
        ("tube, entrance zone", () => Tube(TunnelBoreBuilder.Sample(160f, true, TunnelBoreBuilder.Fitting.None))),
        ("SOS niche", () => Tube(TunnelBoreBuilder.Sample(24f, false, TunnelBoreBuilder.Fitting.Niche))),
        ("emergency exit", () => Tube(TunnelBoreBuilder.Sample(24f, false, TunnelBoreBuilder.Fitting.Exit))),
        ("exit-distance signs", () => Tube(TunnelBoreBuilder.Sample(16f, false, TunnelBoreBuilder.Fitting.Signs))),
        ("lane-signal gantry", () => Tube(TunnelBoreBuilder.Sample(24f, false, TunnelBoreBuilder.Fitting.Gantry))),
        ("jet fans", () => Tube(TunnelBoreBuilder.Sample(24f, false, TunnelBoreBuilder.Fitting.Fans))),
        ("cut-and-cover box", () => Tube(TunnelBoreBuilder.Sample(40f, false, TunnelBoreBuilder.Fitting.None, twin: 10f))),
    ];

    private static Node3D Tube((Vector3[] V, Color[] C, Vector2[] Uv, Vector2[] Uv2, int[] Ix) sample)
    {
        var data = new RoadMeshBuilder.MeshData(sample.V, sample.C, sample.Uv, sample.Uv2, sample.Ix);
        var material = StyleKit.Material(MaterialRole.Road);
        FogUniforms.Apply(material);
        return new MeshInstance3D { Mesh = ChunkNode.ToArrayMesh(data, material) };
    }

    /// <summary>
    /// Motorway signs round an interchange (#2196, SSV Anhang 2): one of each signal as RoadGen stands it, with the A1's
    /// Nyon (11) and the Verzweigung at Villars-Sainte-Croix (19) as their words.
    /// </summary>
    [Showcase("Terrain", "Motorway sign")]
    private static IEnumerable<(string, Func<Node3D>)> MotorwaySigns()
    {
        foreach (var signal in Enum.GetValues<MotorwaySignal>())
            yield return ($"4.{(int)signal:00} {signal}", () => RoadProps(MotorwaySignTile(signal)));
    }

    private static RoadTile MotorwaySignTile(MotorwaySignal signal)
    {
        bool branch = signal is MotorwaySignal.Split or MotorwaySignal.Branch or MotorwaySignal.BranchFirst or MotorwaySignal.BranchSecond or MotorwaySignal.LaneSigns;
        var sign = new MotorwaySign
        {
            Signal = signal, Language = signal == MotorwaySignal.ExitGore ? SignLanguage.French : SignLanguage.German,
            Side = (sbyte)(signal is MotorwaySignal.ExitGore or MotorwaySignal.Split ? 0 : 1),
            // a gantry over a 2-lane carriageway: foot A 1.4 m past its right edge (x 0), B past its left (x -12.9)
            EndX = signal == MotorwaySignal.LaneSigns ? -12.9f : 0f,
            Bottom = signal == MotorwaySignal.LaneSigns ? 5.2f : signal is MotorwaySignal.Motorway or MotorwaySignal.MotorwayEnd
                or MotorwaySignal.Expressway or MotorwaySignal.ExpresswayEnd ? 1.8f : 2.0f,
            Distance = signal switch
            {
                MotorwaySignal.NextExit or MotorwaySignal.BranchFirst => 1000, MotorwaySignal.ExitAdvance or MotorwaySignal.BranchSecond => 500,
                MotorwaySignal.Branch => 1500, _ => 0,
            },
            Number = branch ? "19" : "11", Name = branch ? "Villars-Sainte-Croix" : "Nyon",
            Exit = branch ? ["Simplon", "Lausanne-Nord", "Vevey"] : ["Nyon", "St-Cergue"], ExitRefs = branch ? ["A9"] : [],
            Through = branch ? ["Genève", "Lausanne-Sud"] : ["Gland"], ThroughRefs = branch ? ["A1"] : [],
            ExitAlong = 3.3f, ThroughAlong = 7.2f,
        };
        var tile = new RoadTile { Id = new TileId(0, 0), Segments = new() };
        tile.MotorwaySigns.Add(sign);
        return tile;
    }

    /// <summary>Overhead lines (#1052): a tram's span between facades and between masts, its cantilever, its centre mast, a main line's pair.</summary>
    [Showcase("Terrain", "Overhead line")]
    private static IEnumerable<(string, Func<Node3D>)> OverheadLines() =>
    [
        ("Tram span on facades", () => OverheadLine(CatenaryLine.Tram, span: true, walls: true)),
        ("Tram span on masts", () => OverheadLine(CatenaryLine.Tram, span: true, walls: false)),
        ("Tram cantilever", () => OverheadLine(CatenaryLine.Tram, span: false, walls: false)),
        ("Tram centre mast", () => OverheadLine(CatenaryLine.Tram, span: false, walls: false, centre: true)),
        ("Main line cantilevers", () => OverheadLine(CatenaryLine.Main, span: false, walls: false)),
        ("Trolleybus span on facades", () => TrolleyLine(junction: false)),
        ("Trolleybus frog and crossing", () => TrolleyLine(junction: true)),
    ];

    /// <summary>
    /// A two-way trolleybus street along X (#1107): a 7 m carriageway, a pair of wires over each direction's lane, a span on facades
    /// at x = -12; with <paramref name="junction"/>, the eastbound pair splits at a frog past x = 0 into straight on and a left turn
    /// whose pair crosses the westbound pair at a crossing piece, as RoadGen strings a junction core.
    /// </summary>
    private static Node3D TrolleyLine(bool junction)
    {
        float y = RoadCatenary.TrolleyWire, half = RoadCatenary.TrolleyGap * 0.5f, lane = 1.75f;
        var tile = Tile();
        // eastbound (+X) keeps right: +Z; westbound: -Z
        foreach (float c in (ReadOnlySpan<float>)[lane, -lane])
            foreach (float side in (ReadOnlySpan<float>)[-half, half])
                tile.CatenaryWires.Add(new CatenaryWire { Line = CatenaryLine.Trolley, Points = [-25f, y, c + side, 0f, y, c + side, 25f, y, c + side] });
        tile.CatenarySupports.Add(new CatenarySupport
        {
            Kind = CatenarySupportKind.Span, Line = CatenaryLine.Trolley, AX = -12f, AZ = -9f, AWall = true, BX = -12f, BZ = 9f, BWall = true, WireY = y,
            Over = [-12f, lane - half, -12f, lane + half, -12f, -lane - half, -12f, -lane + half],
        });
        if (junction)
        {
            // from the eastbound pair at x = 0 a left turn (to -Z), across the westbound pair, a quarter circle of 10 m
            foreach (float side in (ReadOnlySpan<float>)[-half, half])
            {
                var pts = new List<float>();
                for (int i = 0; i <= 12; i++)
                {
                    float ang = i / 12f * MathF.PI * 0.5f, r = 10f + lane - side;
                    pts.AddRange([MathF.Sin(ang) * r, y, lane - 10f - lane + MathF.Cos(ang) * r]);
                }
                tile.CatenaryWires.Add(new CatenaryWire { Line = CatenaryLine.Trolley, Points = [.. pts] });
            }
            tile.CatenarySupports.Add(new CatenarySupport
            {
                Kind = CatenarySupportKind.Frog, Line = CatenaryLine.Trolley, AX = 1.2f, AZ = lane, AWall = true, BX = 2.2f, BZ = lane, BWall = true, WireY = y, Over = [],
            });
            // where the turn (radius 10 + lane round (0, -10)) meets z = -lane
            float r0 = 10f + lane, cz = -10f, dz = -lane - cz, x = MathF.Sqrt(r0 * r0 - dz * dz);
            var tangent = new Vector2(dz, -x).Normalized();
            tile.CatenarySupports.Add(new CatenarySupport
            {
                Kind = CatenarySupportKind.Crossing, Line = CatenaryLine.Trolley, AX = x, AZ = -lane, AWall = true,
                BX = x + tangent.X, BZ = -lane + tangent.Y, BWall = true, WireY = y, Over = [],
            });
        }
        var node = RoadProps(tile);
        foreach (float z in (ReadOnlySpan<float>)[-9.5f, 9.5f])
            node.AddChild(new MeshInstance3D
            {
                Mesh = new BoxMesh { Size = new Vector3(14f, 10f, 1f) }, Position = new Vector3(-12f, 5f, z),
                MaterialOverride = new StandardMaterial3D { AlbedoColor = new Color(0.78f, 0.74f, 0.66f) },
            });
        return node;
    }

    // a double track along X (tracks at z = -2.2 and +2.2, the rails' top at y 0), 40 m of wire, its supports at x = 0
    private static Node3D OverheadLine(CatenaryLine line, bool span, bool walls, bool centre = false)
    {
        float wireY = (line == CatenaryLine.Tram ? 5.8f : 5.5f) + 0.18f;
        var tile = Tile();
        foreach (float z in (ReadOnlySpan<float>)[-2.2f, 2.2f])
        {
            tile.CatenaryWires.Add(new CatenaryWire { Line = line, Points = [-20f, wireY, z, 0f, wireY, z, 20f, wireY, z] });
            if (!span && !centre)
                tile.CatenarySupports.Add(new CatenarySupport
                {
                    Kind = CatenarySupportKind.Cantilever, Line = line, AZ = z + MathF.Sign(z) * 3f, BZ = z, WireY = wireY, Over = [0f, z],
                });
        }
        if (centre)
            tile.CatenarySupports.Add(new CatenarySupport
            {
                Kind = CatenarySupportKind.CentreMast, Line = line, BZ = -2.2f, WireY = wireY, Over = [0f, -2.2f, 0f, 2.2f],
            });
        if (span)
            tile.CatenarySupports.Add(new CatenarySupport
            {
                Kind = CatenarySupportKind.Span, Line = line, AZ = -9f, AWall = walls, BZ = 9f, BWall = walls, WireY = wireY, Over = [0f, -2.2f, 0f, 2.2f],
            });
        var node = RoadProps(tile);
        if (walls)
            foreach (float z in (ReadOnlySpan<float>)[-9.5f, 9.5f])
                node.AddChild(new MeshInstance3D
                {
                    Mesh = new BoxMesh { Size = new Vector3(14f, 10f, 1f) }, Position = new Vector3(0f, 5f, z),
                    MaterialOverride = new StandardMaterial3D { AlbedoColor = new Color(0.78f, 0.74f, 0.66f) },
                });
        return node;
    }

    [Showcase("Terrain", "Landing")]
    private static IEnumerable<(string, Func<Node3D>)> Piers() =>
        Enum.GetValues<PierKind>().Select(kind => (kind.ToString(), (Func<Node3D>)(() => Pier(kind))));

    // 30 m out from the shore, in tile (0, 0)'s LV95 frame: the camera finds it wherever it lands
    private static Node3D Pier(PierKind kind)
    {
        var index = new LandingIndex();
        var landing = new Landing { Name = "Showcase" };
        landing.Ribbons.Add(new PierRibbon
        {
            Kind = kind, Width = kind == PierKind.Pier ? 4 : 2, Rails = kind == PierKind.Pier,
            Points = { new[] { 500.0, 500, 1.5 }, new[] { 500.0, 530, 1.5 } },
        });
        landing.Bollards.Add(new[] { 501.5, 528, 1.5 });
        index.Landings.Add(landing);
        var data = PierMeshBuilder.Build(index, new TileId(0, 0), null, mesh: true, collision: false)!.Value.Mesh!;
        var material = StyleKit.Material(MaterialRole.Prop);
        material.SetShaderParameter("flicker", 0f);
        FogUniforms.Apply(material);
        return new MeshInstance3D { Mesh = ChunkNode.WithPiers(null, data, material) };
    }
}
