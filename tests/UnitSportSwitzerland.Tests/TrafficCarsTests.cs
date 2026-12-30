using Godot;
using UnitSport.Avatar;
using UnitSport.Terrain.Format;
using Xunit;

namespace UnitSport.Tests;

/// <summary>The AI traffic's cars (#2746): a mix of the game's own models by country, one look on every peer.</summary>
public class TrafficCarsTests
{
    [Fact]
    public void Every_model_is_another_vehicle() =>
        Assert.Equal(TrafficCars.Models.Length, TrafficCars.Models.Select(m => m.Kind).Distinct().Count());

    [Fact]
    public void A_look_says_its_model_and_paint_and_an_unknown_one_still_draws()
    {
        for (int m = 0; m < TrafficCars.Models.Length; m++)
            foreach (byte p in TrafficCars.PaintsOf(TrafficCars.Models[m]))
                Assert.Equal((m, (int)p), (TrafficCars.ModelOf(TrafficCars.Look(m, p)), TrafficCars.PaintOf(TrafficCars.Look(m, p))));
        Assert.Equal((0, 0), (TrafficCars.ModelOf(0xFFFF), TrafficCars.PaintOf(0xFFFF)));
    }

    [Fact]
    public void The_mix_is_the_countrys_and_varied()
    {
        float Pickups(RulesProfileId rules) => Share(rules, RoadClass.Major, "F-150");
        Assert.InRange(Pickups(RulesProfileId.Ontario), 0.12f, 0.3f);
        Assert.InRange(Pickups(RulesProfileId.Switzerland), 0f, 0.01f);
        Assert.True(Share(RulesProfileId.Switzerland, RoadClass.Minor, "G-Class") > 1.5f * Share(RulesProfileId.Switzerland, RoadClass.Major, "G-Class"));
        // no model is more than a third of what a street shows
        foreach (var m in TrafficCars.Models) Assert.True(Share(RulesProfileId.Switzerland, RoadClass.Road, m.Name) < 0.33f, m.Name);
    }

    private static float Share(RulesProfileId rules, RoadClass road, string name)
    {
        const int n = 5000;
        int hits = 0;
        for (int i = 0; i < n; i++)
            if (TrafficCars.Models[TrafficCars.ModelOf(TrafficCars.Pick(rules, road, (i + 0.5) / n, i * 31))].Name == name) hits++;
        return hits / (float)n;
    }

    /// <summary>A box within a box: the inner one is hidden, the outer one seen.</summary>
    [Fact]
    public void Only_what_an_eye_outside_sees_is_kept()
    {
        var tris = new List<Vector3>();
        Box(tris, new Vector3(0f, 0.7f, 0f), new Vector3(1.7f, 1.2f, 4f));
        Box(tris, new Vector3(0f, 0.7f, 0f), new Vector3(0.5f, 0.5f, 0.5f));
        var seen = CarRaster.Seen(tris.ToArray());
        Assert.All(seen.Skip(12), s => Assert.False(s));
        // all but the outer one's two underneath
        Assert.Equal(10, seen.Take(12).Count(s => s));
    }

    [Fact]
    public void An_outline_measures_the_shape_it_is_given()
    {
        // a bonnet and a taller cabin, narrower: front at −Z
        var tris = new List<Vector3>();
        Box(tris, new Vector3(0f, 0.55f, 0f), new Vector3(1.7f, 0.7f, 4f));
        Box(tris, new Vector3(0f, 1.15f, 0.5f), new Vector3(1.4f, 0.5f, 2f));
        var o = new CarOutline(tris.ToArray(), tris.Select((_, i) => (new Color(i < 36 ? 1f : 0f, 0f, 0f), 0f)).ToArray());
        Assert.InRange(o.FrontZ, -2.03f, -1.97f);
        Assert.InRange(o.BackZ, 1.97f, 2.03f);
        Assert.InRange(o.Bottom, 0.18f, 0.24f);
        Assert.InRange(o.TopAt(-1.5f), 0.87f, 0.93f);
        Assert.InRange(o.TopAt(0.5f), 1.37f, 1.43f);
        Assert.InRange(o.Belt, 0.84f, 0.97f);
        Assert.InRange(o.HalfWidth(-1.5f, 0.6f), 0.84f, 0.86f);
        Assert.InRange(o.HalfWidth(0.5f, 1.2f), 0.69f, 0.71f);
        // the two steps in its line, and its ends
        Assert.InRange(o.Stations(0.03f).Length, 4, 8);
        Assert.InRange(o.SideColour(0f, 1f, 1f, 1.3f, 1f, 1.3f).Item1.R, 0f, 0.01f);
        Assert.InRange(o.SideColour(0f, 1f, 0.3f, 0.7f, 0.3f, 0.7f).Item1.R, 0.99f, 1f);
    }

    /// <summary>The far levels keep the size, the paint and the lamps of the car they are made from, and a plate on its tail does not colour it.</summary>
    [Fact]
    public void The_further_levels_are_the_same_car()
    {
        var car = new CarTriangles();
        void Add(List<CarCorner> to, Vector3 at, Vector3 size, Color rest, float paint)
        {
            var box = new List<Vector3>();
            Box(box, at, size);
            to.AddRange(box.Select(p => new CarCorner(p, CarTriangles.NoNormal, rest, paint)));
        }
        Add(car.Solid, new(0f, 0.55f, 0f), new(1.7f, 0.7f, 4f), default, 1f);
        Add(car.Solid, new(0f, 1.15f, 0.5f), new(1.4f, 0.5f, 2f), new Color(0.02f, 0.02f, 0.02f), 0f);
        Add(car.Solid, new(0f, 0.6f, 2.01f), new(0.5f, 0.05f, 0.02f), Colors.White, 0f);
        foreach (float x in new[] { -0.6f, 0.6f })
        {
            Add(car.Head, new(x, 0.6f, -2f), new(0.3f, 0.12f, 0.02f), Colors.White, 0f);
            Add(car.Tail, new(x, 0.75f, 2f), new(0.3f, 0.12f, 0.02f), Colors.Red, 0f);
            foreach (float z in new[] { -1.3f, 1.3f })
            {
                var wheel = new List<CarCorner>();
                Add(wheel, Vector3.Zero, new(0.2f, 0.6f, 0.6f), new Color(0.01f, 0.01f, 0.01f), 0f);
                car.Wheels.Add((wheel, new Vector3(x * 1.25f, 0.3f, z)));
            }
        }
        car.Simplify();
        foreach (var level in new[] { car.Mid, car.Far, car.Speck })
        {
            Assert.InRange(level.Max(c => c.At.Y), 1.36f, 1.44f);
            Assert.InRange(level.Max(c => c.At.Z) - level.Min(c => c.At.Z), 3.94f, 4.06f);
            Assert.InRange(level.Max(c => c.At.X), 0.84f, 0.92f);
        }
        Assert.True(car.Far.Count < 600 && car.Speck.Count <= car.Far.Count, $"{car.Far.Count / 3} and {car.Speck.Count / 3} triangles");
        // the tail: painted, whatever is screwed to it
        var tail = car.Far.Where(c => c.At.Z > 1.95f && c.At.Y > 0.3f).ToList();
        Assert.NotEmpty(tail);
        Assert.All(tail, c => Assert.InRange(c.Paint, 0.9f, 1f));
        // a head lamp, a tail lamp and both indicators, near and far
        foreach (var lamps in new[] { car.LampsReal, car.LampsFar })
            Assert.Equal(new[] { 0f, 1f, 2f, 3f }, lamps.Select(c => c.Lamp).Distinct().Order());
    }

    /// <summary>A model built coarser for mid (#2952) is what mid is cut from, lamps too; the levels past it still come from the model.</summary>
    [Fact]
    public void A_coarse_model_is_the_mid_level_only()
    {
        static CarTriangles Car(float width, CarTriangles? coarse)
        {
            var car = new CarTriangles { Coarse = coarse };
            void Add(List<CarCorner> to, Vector3 at, Vector3 size)
            {
                var box = new List<Vector3>();
                Box(box, at, size);
                to.AddRange(box.Select(p => new CarCorner(p, CarTriangles.NoNormal, default, 1f)));
            }
            Add(car.Solid, new(0f, 0.7f, 0f), new(width, 1f, 4f));
            foreach (float x in new[] { -0.6f, 0.6f })
                foreach (var (lamps, z) in new[] { (car.Head, -2f), (car.Tail, 2f) })
                    Add(lamps, new(x, 0.6f, z), new(0.3f, coarse == null ? 0.1f : 0.2f, 0.02f));
            return car;
        }
        var car = Car(1.8f, Car(1.6f, null));
        car.Simplify();
        Assert.InRange(car.Mid.Max(c => c.At.X), 0.79f, 0.81f);
        Assert.InRange(car.Far.Max(c => c.At.X), 0.87f, 0.93f);
        Assert.InRange(car.LampsReal.Max(c => c.At.Y), 0.69f, 0.71f);
        Assert.InRange(car.LampsMid.Max(c => c.At.Y), 0.64f, 0.66f);
        Assert.Equal(new[] { 0f, 1f, 2f, 3f }, car.LampsMid.Select(c => c.Lamp).Distinct().Order());
    }

    /// <summary>A box's twelve triangles, clockwise from outside.</summary>
    private static void Box(List<Vector3> to, Vector3 at, Vector3 size)
    {
        var h = size * 0.5f;
        foreach (int axis in new[] { 0, 1, 2 })
            foreach (float s in new[] { -1f, 1f })
            {
                Vector3 n = Vector3.Zero, u = Vector3.Zero, v = Vector3.Zero;
                n[axis] = s; u[(axis + 1) % 3] = 1f; v[(axis + 2) % 3] = 1f;
                Vector3 P(float a, float b) => at + n * h + u * h * a + v * h * b;
                var q = new[] { P(-1, -1), P(1, -1), P(1, 1), P(-1, 1) };
                foreach (var (a, b, c) in new[] { (0, 1, 2), (0, 2, 3) })
                {
                    bool outward = (q[c] - q[a]).Cross(q[b] - q[a]).Dot(n) > 0f;
                    to.Add(q[a]); to.Add(outward ? q[b] : q[c]); to.Add(outward ? q[c] : q[b]);
                }
            }
    }

    [Fact]
    public void About_half_the_Swiss_cars_are_grey_silver_black_or_white()
    {
        // (#3546) by weight, not by how many paints a list has: it was three quarters
        var rng = new Random(3546);
        int neutral = 0, coloured = 0;
        for (int i = 0; i < 20000; i++)
        {
            ushort look = TrafficCars.Pick(RulesProfileId.Switzerland, RoadClass.Road, rng.NextDouble(), rng.Next());
            if (TrafficCars.Neutral(TrafficCars.PaintOf(look))) neutral++; else coloured++;
        }
        Assert.InRange(neutral / (float)(neutral + coloured), 0.45f, 0.58f);
    }

    [Fact]
    public void A_car_never_looks_like_the_ones_it_queues_with()
    {
        // (#3546) neither the model in the same paint nor the same person at the wheel as any of its neighbours
        var rng = new Random(2917);
        var near = new List<ushort>();
        for (int i = 0; i < 5000; i++)
        {
            if (near.Count == 6) near.RemoveAt(0);
            ushort look = TrafficCars.Pick(RulesProfileId.Switzerland, RoadClass.Road, rng.NextDouble(), rng.Next(), near.ToArray());
            foreach (var other in near)
            {
                Assert.NotEqual(TrafficCars.Body(other), TrafficCars.Body(look));
                Assert.NotEqual(TrafficCars.PersonOf(TrafficCars.ModelOf(other), TrafficCars.DriverOf(other)),
                    TrafficCars.PersonOf(TrafficCars.ModelOf(look), TrafficCars.DriverOf(look)));
            }
            near.Add(look);
        }
    }

    [Fact]
    public void A_look_carries_its_driver_and_the_meshes_do_not()
    {
        for (int d = 0; d < TrafficCars.Drivers; d++)
        {
            ushort look = TrafficCars.Look(3, 6, d);
            Assert.Equal((3, 6, d), (TrafficCars.ModelOf(look), TrafficCars.PaintOf(look), TrafficCars.DriverOf(look)));
            Assert.Equal(TrafficCars.Look(3, 6), TrafficCars.Body(look));
        }
        // each model's drivers are people of their own: no two of one model alike
        for (int m = 0; m < TrafficCars.Models.Length; m++)
            Assert.Equal(TrafficCars.Drivers, Enumerable.Range(0, TrafficCars.Drivers).Select(d => TrafficCars.PersonOf(m, d)).Distinct().Count());
    }
}
