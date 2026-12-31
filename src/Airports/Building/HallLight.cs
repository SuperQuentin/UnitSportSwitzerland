using Godot;
using UnitSport.Styles;

namespace UnitSport.Airports.Terminal;

/// <summary>
/// The light of a terminal's halls on what stands in them (#3349): people, their bags, the players. The halls work out their own
/// light in their shader (<c>shaders/real_terminal.gdshader</c>); a figure is drawn with the world's materials and would have the
/// night's light at night in a bright hall. Lights without a shadow that reach only what is on <see cref="Layer"/>: the
/// ceiling's, a little from one side so that a figure has a shape, and what the walls and the floor give back from the other. By
/// day the sky's light fills the sides these two leave; at night two more do, from low and a third of a turn apart.
/// An airliner's cabin is lit as a hall is (#3497): its people and the players in it take the same light.
/// The realistic styles only: PS1's and Cartoon's figures keep the light they had. See <c>docs/notes/styles/realistic-halls.md</c>.
/// </summary>
public partial class HallLight : Node3D
{
    /// <summary>The visual layer of what stands in a hall, beside the world's: every camera draws the world's, so it changes nothing else.</summary>
    public const uint Layer = 1u << 9;

    /// <summary>How near a terminal's outline the eye is for its people to be lit, metres.</summary>
    private const float ReachM = 250;

    // the same white as the shader's lamps, and what they give a face turned up: lamp_light times 1.2 with the walls' share
    private static readonly Color Lamp = new(1f, 0.95f, 0.87f);
    private const float Above = 0.42f, Beside = 0.2f, Fill = 0.28f;

    private readonly DirectionalLight3D _above = Make("Above", new Vector3(0.45f, -1f, 0.3f)), _beside = Make("Beside", new Vector3(-0.8f, -0.25f, -0.55f)),
        _fillA = Make("FillA", new Vector3(0.9f, 0.45f, -0.43f)), _fillB = Make("FillB", new Vector3(-0.08f, 0.45f, 1f));

    public HallLight()
    {
        Name = "HallLight";
        TopLevel = true;
        Visible = false;
        AddChild(_above);
        AddChild(_beside);
        AddChild(_fillA);
        AddChild(_fillB);
    }

    private static DirectionalLight3D Make(string name, Vector3 shines) => new()
    {
        Name = name, LightColor = Lamp, ShadowEnabled = false, LightCullMask = Layer, LightSpecular = 0.4f, LightAngularDistance = 0, SkyMode = DirectionalLight3D.SkyModeEnum.LightOnly,
        Basis = Basis.LookingAt(shines.Normalized(), Vector3.Up),
    };

    /// <summary>Twice a second: on while a terminal is near the eye, in a style that wants it.</summary>
    public void Follow(AirportTerminals terminals, Vector3? eye)
    {
        bool on = StyleKit.Realistic && eye is { } at && (terminals.At(at, ReachM) != null || People.AirportCabins.Instance is { Any: true });
        if (Visible != on) Visible = on;
        if (!on) return;
        // by day the sky's own light falls on them too; at night the hall is as bright, so the lamps and the fill make up for it
        float night = World.DayNight.Instance?.Night ?? 0f, gain = StyleKit.HallGain * (1f + 0.2f * night), fill = Fill * StyleKit.HallGain * night;
        if (Mathf.Abs(_above.LightEnergy - Above * gain) < 0.002f && Mathf.Abs(_fillA.LightEnergy - fill) < 0.004f) return;
        (_above.LightEnergy, _beside.LightEnergy) = (Above * gain, Beside * gain);
        (_fillA.LightEnergy, _fillB.LightEnergy) = (fill, fill);
        _fillA.Visible = _fillB.Visible = fill > 0.004f;
    }

    /// <summary>The layers of something at a place, beside the world's own.</summary>
    public static uint LayerAt(Vector3 at) => StyleKit.Realistic && (AirportTerminals.Inside(at) || People.AirportCabins.Instance?.Holds(at) == true) ? Layer : 0u;
}
