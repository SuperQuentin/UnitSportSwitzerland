using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using UnitSport.Avatar;
using UnitSport.Styles;

namespace UnitSport.Player;

/// <summary>
/// Part of <c>--truckcheck</c> (#2967): what one hits is the same on every client, whatever style it draws in. Every box a mount
/// collides or is shot with, under each style, against the Cartoon one: standing in the world (<see cref="Rideable.ParkedBox"/>,
/// <see cref="Rideable.ExtraBoxes"/>), driven and shot at (<see cref="Rideable.HitBoxes"/>).
/// </summary>
internal static class StyleBoxCheck
{
    /// <summary>Two boxes are the same within this, m: rounding, not a different body.</summary>
    private const float Same = 0.001f;
    private static readonly VisualStyle[] Others = { VisualStyle.RealisticLow, VisualStyle.RealisticHigh, VisualStyle.Ps1 };

    /// <summary>One line per mount through <paramref name="check"/>.</summary>
    public static void Run(Action<bool, string> check)
    {
        GD.Print("[truck] what one hits is the same in every style (the largest shift of a box's side against Cartoon)");
        var was = StyleKit.Applied;
        try
        {
            StyleKit.Pretend(VisualStyle.Cartoon);
            Rideable.ForgetMeasured();
            var cartoon = Measure();
            var worst = cartoon.Keys.ToDictionary(k => k, _ => (Off: 0f, What: ""));
            foreach (var style in Others)
            {
                StyleKit.Pretend(style);
                Rideable.ForgetMeasured();
                foreach (var (mount, boxes) in Measure())
                    foreach (var (part, box) in boxes)
                    {
                        float off = cartoon[mount].TryGetValue(part, out var plain) ? Off(plain, box) : float.PositiveInfinity;
                        if (off > worst[mount].Off) worst[mount] = (off, $", {part} in {style}");
                    }
            }
            foreach (var (mount, (off, what)) in worst.OrderByDescending(w => w.Value.Off))
                check(off <= Same, $"{mount}: {(off * 100f).ToString("F1", System.Globalization.CultureInfo.InvariantCulture)} cm{(off > Same ? what : "")}, {cartoon[mount].Count} boxes");
        }
        finally
        {
            StyleKit.Pretend(was);
            Rideable.ForgetMeasured();
        }
    }

    private static float Off(Aabb a, Aabb b)
    {
        var (from, to) = ((a.Position - b.Position).Abs(), (a.End - b.End).Abs());
        return Mathf.Max(from[(int)from.MaxAxisIndex()], to[(int)to.MaxAxisIndex()]);
    }

    private static Dictionary<string, Dictionary<string, Aabb>> Measure()
    {
        var all = new Dictionary<string, Dictionary<string, Aabb>>();
        foreach (var spec in HeavyCatalog.All) all[spec.Label] = Boxes(new Truck(spec, 0, 0.5f));
        // behind the first that takes it, and dropped, empty and full
        for (int i = 0; i < TrailerCatalog.All.Count; i++)
        {
            var trailer = TrailerCatalog.All[i];
            var boxes = all[trailer.Label] = new();
            foreach (float load in new[] { 0f, 1f })
            {
                int code = TrailerCatalog.Code(i, load);
                if (HeavyCatalog.All.FirstOrDefault(h => h.Takes == trailer.Sections[0].Pivot) is { } host)
                    foreach (var (part, box) in Boxes(new Truck(host, code, load))) boxes[$"behind {host.Label}, load {load:F0}, {part}"] = box;
                foreach (var (part, box) in Boxes(new ParkedTrailer(code, Vector3.Zero))) boxes[$"dropped, load {load:F0}, {part}"] = box;
            }
        }
        for (int i = 1; i < 256; i++)   // every other mount there is, the catalogues' too
            if ((RideKind)i != RideKind.Trailer && HeavyCatalog.For((RideKind)i) is null && Rideable.Create((RideKind)i) is { IsVehicle: true } and not Train and { } ride)
                // (a car, a bicycle, a craft and whoever rides a motorbike are shot at as they are drawn)
                all[$"{ride.Label} ({i})"] = ride is Motorbike ? Boxes(ride) : new() { ["parked"] = Of(ride.ParkedBox) };
        all["street traffic bus"] = new() { ["box"] = TrafficBusMeshBuilder.Solid() };
        return all;
    }

    private static Aabb Of((Vector3 Centre, Vector3 Size) box) => new(box.Centre - box.Size * 0.5f, box.Size);

    private static Dictionary<string, Aabb> Boxes(Rideable ride)
    {
        var boxes = new Dictionary<string, Aabb> { ["parked"] = Of(ride.ParkedBox) };
        int k = 0;
        foreach (var (_, centre, size) in ride.ExtraBoxes()) boxes[$"parked part {++k}"] = Of((centre, size));
        void Hit(string part, Node3D drawn, Func<Node3D, (Aabb, Aabb)> of)
        {
            (boxes[$"{part}, low"], boxes[$"{part}, high"]) = of(drawn);
            drawn.Free();
        }
        Hit("shot at, parked", ride.BuildParkedVisual(1), v => ride.HitBoxes(v, parked: true));
        if (ride is not Truck truck) return boxes;
        Hit("driven", ride.BuildVisual(1), v => ride.HitBoxes(v, parked: false));
        for (int s = 1; s < truck.SectionCount; s++) Hit($"driven section {s}", truck.SectionRig(s), v => truck.SectionBoxes(v, s));
        return boxes;
    }
}
