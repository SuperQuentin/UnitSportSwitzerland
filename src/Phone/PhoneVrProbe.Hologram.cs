using System.Threading.Tasks;
using Godot;
using UnitSport.Player;
using UnitSport.XR;

namespace UnitSport.Phone;

/// <summary>
/// The Map's hologram in VR (#1827): the default map there, 20 cm over the held phone; the free hand's grip in it turns it
/// as the hand goes round, the two hands parting zoom it in, no mesh built for either; the free fingertip on the relief
/// picks a place, the glass offers Travel; the glass's Hologram button turns it off and on.
/// </summary>
public partial class PhoneVrProbe
{
    private async Task HoloVrChecks(FootPlayer me, PhoneController phone)
    {
        Log("-- the Map's hologram in VR (#1827)");
        BeforeEyes(low: 0.42f);
        await Wait(0.4);
        if (phone.Screens.Shown != PhoneScreens.Page.Map) phone.Open(PhoneScreens.Page.Map);
        var holo = phone.Hologram;
        for (int i = 0; i < 600 && !(holo.Builds > 0 && !holo.Building && holo.Revealed >= 1f); i++) await Wait(0.05);
        Check(phone.HoloUp && holo.Shown && holo.Builds > 0, $"the Map's hologram is VR's default map, built ({holo.Builds} build(s))");
        Check(!phone.MapUp, "no flat map over the view");
        if (!holo.Shown || me.PhoneModel is not { } model) return;
        await Wait(0.3);
        var glass = model.GlobalTransform * PhoneModel.InnerScreenCentre;
        float above = holo.GlobalPosition.Y - glass.Y;
        Check(above is > 0.15f and < 0.25f && new Vector2(holo.GlobalPosition.X - glass.X, holo.GlobalPosition.Z - glass.Z).Length() < 0.05f,
            $"it floats over the phone ({above:F2} m above the glass)");
        Shot("hologram/vr_open.png");

        // the free hand grips in it and goes a sixth of a turn round its middle: it turns with the hand
        int builds = holo.Builds;
        float yaw = holo.Yaw, zoom = holo.ZoomLevel;
        var c = holo.GlobalPosition;
        Vector3 Round(float a, float r) => c + new Vector3(Mathf.Sin(a) * r, 0.06f, Mathf.Cos(a) * r);
        XrPhone.SimFree = Round(0f, 0.1f);
        XrPhone.SimFreeGrip = false;
        await Wait(0.1);
        XrPhone.SimFreeGrip = true;
        await Wait(0.1);
        Check(holo.Grabbed, "the free hand's grip in the hologram holds it");
        for (int i = 1; i <= 10; i++)
        {
            XrPhone.SimFree = Round(i * Mathf.Pi / 30f, 0.1f);
            await Wait(0.04);
        }
        await Wait(0.1);
        float turned = Mathf.RadToDeg(Mathf.AngleDifference(yaw, holo.Yaw));
        Check(Mathf.Abs(Mathf.Abs(turned) - 60f) < 8f, $"and turns with the hand ({turned:F0}° for 60°)");
        Check(model.Fold >= 0.99f, $"the hinge stays open (the grip is the hologram's, fold {model.Fold:F2})");
        // the hands part: the free one twice as far from the holding one, about one and a half bands in
        var hold = XrPhone.SimHold?.Origin ?? glass;
        var from = XrPhone.SimFree!.Value;
        var to = hold + (from - hold) * 2f;
        for (int i = 1; i <= 10; i++)
        {
            XrPhone.SimFree = from.Lerp(to, i / 10f);
            await Wait(0.04);
        }
        await Wait(0.6);
        Check(holo.ZoomLevel > zoom + 1f, $"the two hands parting zoom it in ({zoom:F2} -> {holo.ZoomLevel:F2})");
        Log($"builds while turning and zooming: {builds} -> {holo.Builds} (band {holo.Band}: a new band builds once)");
        XrPhone.SimFreeGrip = false;
        await Wait(0.1);
        XrPhone.SimFree = null;
        Check(!holo.Grabbed, "let go, it stays as it is");
        for (int i = 0; i < 600 && holo.Building; i++) await Wait(0.05);
        await Wait(0.5);
        Shot("hologram/vr_zoomed.png");

        // the free fingertip touches the relief: a place is picked, the glass offers its Travel
        var spot = me.Global.Moved(holo.ShownHalfM * 0.3, -holo.ShownHalfM * 0.2);
        if (holo.WorldOf(spot) is { } ground)
        {
            XrPhone.SimTip = ground + Vector3.Up * 0.03f;
            await Wait(0.15);
            XrPhone.SimTip = ground + Vector3.Up * 0.002f;
            await Wait(0.3);
            XrPhone.SimTip = null;
            await Wait(0.3);
            Check(holo.Selected != null, $"the fingertip on the relief picks a place ({holo.Selected?.Title})");
            Check(phone.Screens.HoloTravelShown, "and the glass offers to travel there");
            Shot("hologram/vr_picked.png");
        }
        else Check(false, "the test spot is on the disc");

        // the glass's Hologram button: off, the list on the glass; on again
        phone.ToggleHologram();
        await Wait(0.6);
        Check(!phone.HoloUp && !holo.Shown, "the glass's Hologram button turns it off");
        phone.ToggleHologram();
        await Wait(0.6);
        Check(phone.HoloUp, "and on again");
    }
}
