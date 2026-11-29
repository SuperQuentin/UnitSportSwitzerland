using Godot;
using UnitSport.World.Steamers;
using Xunit;

namespace UnitSport.Tests;

/// <summary>The timetabled steamer's captain (#379) on a simple model of the paddle steamer: shaft lag, drag, a rudder working on way.</summary>
public class SteamerPilotTests
{
    /// <summary>
    /// A point boat: the telegraph's order steps as pressed (as <c>Steamer.StepTelegraph</c>), the speed follows the order's
    /// steady speed with a ~25 s lag (ahead) and stops harder astern, the heading turns with the wheel at a rate growing with speed.
    /// </summary>
    private sealed class Model
    {
        public Vector2 At;
        public float Yaw, Speed, YawRate;
        public int Order;
        private bool _ahead, _astern;

        public void Step(SteamerPilot.Helm h, float dt)
        {
            bool up = h.Ahead > 0.5f, down = h.Astern > 0.5f && !up;
            if (up && !_ahead) Order = Math.Min(4, Order + 1);
            if (down && !_astern) Order = Math.Max(-4, Order - 1);
            (_ahead, _astern) = (up, down);
            float target = Order >= 0 ? SteamerPilot.OrderSpeed[Order] : -SteamerPilot.OrderSpeed[-Order] * 0.65f;
            float k = target < Speed ? 0.08f : 0.04f;
            Speed += (target - Speed) * k * dt;
            // the real ship: 395 m turning circle at 24 km/h (0.034 rad/s at full rudder, less slower), ~12 s to take up a turn
            float wantRate = h.Steer * 0.034f * Math.Min(Math.Abs(Speed), 6.7f) / 6.7f;
            YawRate += (wantRate - YawRate) * dt / 12f;
            Yaw += YawRate * dt;
            At += new Vector2(Mathf.Sin(Yaw), Mathf.Cos(Yaw)) * Speed * dt;
        }
    }

    private static List<Vector2> Bend()
    {
        // 1.2 km north, then a wide turn east, then 1.5 km east
        var r = new List<Vector2>();
        for (float y = 0; y <= 1200; y += 20) r.Add(new Vector2(0, y));
        for (int i = 1; i <= 20; i++)
        {
            float a = Mathf.Pi / 2 * i / 20;
            r.Add(new Vector2(400 - 400 * Mathf.Cos(a), 1200 + 400 * Mathf.Sin(a)));
        }
        for (float x = 420; x <= 1900; x += 20) r.Add(new Vector2(x, 1600));
        return r;
    }

    [Fact]
    public void It_follows_a_bend_and_comes_alongside_its_landing_without_overrunning_it()
    {
        var route = Bend();
        var pilot = new SteamerPilot(route);
        var boat = new Model();
        float stopAt = pilot.Length - 100;
        float worstOff = 0, dt = 0.1f;
        bool alongside = false;
        for (int i = 0; i < 20000 && !alongside; i++)
        {
            var h = pilot.Step(boat.At, boat.Yaw, boat.Speed, boat.Order, stopAt, dt);
            boat.Step(h, dt);
            // off the route: the distance to the route's nearest point
            worstOff = Math.Max(worstOff, Math.Abs(pilot.Offset));   // off the route, across it
            alongside = h.Alongside;
        }
        Assert.True(alongside, $"never alongside: at {pilot.Progress:F0} of {stopAt:F0} m, {boat.Speed:F1} m/s");
        Assert.InRange(pilot.Progress - stopAt, -SteamerPilot.Berthed, SteamerPilot.Berthed);
        Assert.True(worstOff < 5, $"{worstOff:F0} m off the route");
    }

    [Fact]
    public void It_cruises_at_half_ahead_between_landings()
    {
        var pilot = new SteamerPilot(Bend());
        var boat = new Model();
        for (int i = 0; i < 3000; i++) boat.Step(pilot.Step(boat.At, boat.Yaw, boat.Speed, boat.Order, float.NaN, 0.1f), 0.1f);
        Assert.Equal(3, boat.Order);
        Assert.InRange(boat.Speed, 4f, SteamerPilot.Cruise + 0.3f);
    }
}
