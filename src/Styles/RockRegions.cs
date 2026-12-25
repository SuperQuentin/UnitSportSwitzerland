using Godot;
using UnitSport.Core;

namespace UnitSport.Styles;

/// <summary>
/// Which rock a Swiss mountain is made of, for the realistic styles' cliffs (#2732, docs/notes/styles/realistic.md):
/// pale bedded limestone in the Jura, the Prealps and the north of the Alps, grey-brown gneiss and granite south of a
/// line from the Mont Blanc over Sion and the Jungfrau to the Calanda. A small map of it, made once, and two shader
/// globals that take a world point to its place on the map, set again whenever the world's origin moves.
/// </summary>
public static partial class RockRegions
{
    private const double West = 5.8, East = 10.7, South = 45.6, North = 47.9;
    private const int Wide = 128, High = 96;

    private static readonly StringName ToU = "real_rock_x", ToV = "real_rock_y";
    private static ImageTexture? _map;

    /// <summary>The map: red the kind, green 1 inside it and 0 along its border, past which the shader takes its default.</summary>
    internal static Texture2D Map()
    {
        if (_map != null) return _map;
        var image = Image.CreateEmpty(Wide, High, false, Image.Format.Rg8);
        for (int y = 0; y < High; y++)
            for (int x = 0; x < Wide; x++)
            {
                double lon = West + (East - West) * (x + 0.5) / Wide, lat = North - (North - South) * (y + 0.5) / High;
                bool rim = x == 0 || y == 0 || x == Wide - 1 || y == High - 1;
                image.SetPixel(x, y, new Color((float)Gneiss(lon, lat), rim ? 0 : 1, 0));
            }
        return _map = ImageTexture.CreateFromImage(image);
    }

    /// <summary>Keeps the globals right for a world, from now on. Main thread, once a world.</summary>
    public static void Follow(WorldOrigin origin)
    {
        if (DisplayServer.GetName() == "headless") return;
        Place(origin.Frame);
        origin.Shifted += _ => Place(origin.Frame);
    }

    private static void Place(OriginFrame frame)
    {
        // the map is flat and the world round: right at the origin, a few hundred metres off 100 km away
        const float Arm = 10_000;
        var (u0, v0) = At(frame, Vector3.Zero);
        var (ux, vx) = At(frame, new Vector3(Arm, 0, 0));
        var (uz, vz) = At(frame, new Vector3(0, 0, Arm));
        RenderingServer.GlobalShaderParameterSet(ToU, new Vector3((float)((ux - u0) / Arm), (float)((uz - u0) / Arm), (float)u0));
        RenderingServer.GlobalShaderParameterSet(ToV, new Vector3((float)((vx - v0) / Arm), (float)((vz - v0) / Arm), (float)v0));
    }

    private static (double U, double V) At(OriginFrame frame, Vector3 world)
    {
        var p = frame.ToGlobal(world);
        // off the Earth: a point outside the map
        if (p.Body != BodyId.Earth) return (-9, -9);
        var g = p.Geodetic;
        return ((g.LonDeg - West) / (East - West), (North - g.LatDeg) / (North - South));
    }
}
