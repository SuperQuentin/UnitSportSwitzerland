using Godot;

namespace UnitSport.Avatar.Transit;

/// <summary>Stub (#2071): the tram models' builder, filled in by its own change. Layouts and a far box only.</summary>
public static class TransitTrams
{
    public static TransitVehicleSpec Spec(TransitVehicleKind kind) => kind switch
    {
        TransitVehicleKind.Bus12 => new(kind, [12f], 0f, 2.55f, 3.1f, [3]),
        TransitVehicleKind.Bus18 or TransitVehicleKind.Trolleybus18 => new(kind, [11f, 6.6f], 0.6f, 2.55f, 3.1f, [2, 2]),
        TransitVehicleKind.TramTango => new(kind, [14.4f, 14.4f, 14.4f], 0.6f, 2.3f, 3.6f, [2, 2, 2]),
        _ => new(kind, [9f, 7f, 9f, 7f, 9f], 0.4f, 2.3f, 3.5f, [1, 1, 1, 1, 1]),
    };

    public static TransitVehicle Create(TransitVehicleKind kind, int livery)
    {
        var v = new TransitVehicle(Spec(kind));
        for (int i = 0; i < v.Sections.Length; i++)
            v.AddFar(i, new MeshInstance3D { Mesh = new BoxMesh { Size = new Vector3(v.Spec.Width, v.Spec.Height, v.Spec.SectionLengths[i]) }, Position = new Vector3(0, v.Spec.Height * 0.5f, 0) });
        return v;
    }
}
