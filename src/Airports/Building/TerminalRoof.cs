using Godot;

namespace UnitSport.Airports.Terminal;

/// <summary>
/// Where a terminal keeps the weather out (#2579), for the falling snow's shader: metres to its walls over its box, below 0
/// inside. A distance, not a mask: read between its points it follows a wall to a few centimetres.
/// </summary>
public sealed class TerminalRoof
{
    private const int Side = 256;
    private const float Margin = 4;

    private readonly Transform3D _toTexture;

    public ImageTexture Distance { get; }
    /// <summary>Over the ground floor, metres.</summary>
    public float Height { get; }
    /// <summary>The one that stands now.</summary>
    public TerminalBuilding Building { get; set; } = null!;

    /// <summary>This world into the texture: x and z 0 to 1, y metres over the floor.</summary>
    public Transform3D IntoTexture => _toTexture * Building.GlobalTransform.AffineInverse();

    public TerminalRoof(TerminalPlace place)
    {
        Height = place.Input.RoofY;
        var (lo, size) = (place.Outline.Min - new Vector2(Margin, Margin), place.Outline.Max - place.Outline.Min + new Vector2(Margin, Margin) * 2);
        _toTexture = new Transform3D(Basis.FromScale(new Vector3(1 / size.X, 1, 1 / size.Y)), new Vector3(-lo.X / size.X, 0, -lo.Y / size.Y));
        var data = new byte[Side * Side * 4];
        for (int j = 0; j < Side; j++)
            for (int i = 0; i < Side; i++)
            {
                var p = lo + new Vector2((i + 0.5f) / Side * size.X, (j + 0.5f) / Side * size.Y);
                float d = place.Outline.EdgeDistance(p);
                BitConverter.TryWriteBytes(data.AsSpan((j * Side + i) * 4), place.Outline.Contains(p) ? -d : d);
            }
        Distance = ImageTexture.CreateFromImage(Image.CreateFromData(Side, Side, false, Image.Format.Rf, data));
    }
}
