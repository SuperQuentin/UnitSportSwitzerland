using System;
using System.Numerics;
using UnitSport.Concert;
using Xunit;

namespace UnitSport.Tests;

/// <summary>The broadcast cameras' motion (#2597): whatever jumps in the goal, the camera travels within its limits.</summary>
public class CameraMotionTests
{
    /// <summary>A rig's channels through 250 cuts to random places, repeats included; the worst speeds and accelerations over its limits.</summary>
    private static (float Speed, float Accel, float Pan, float Zoom) Worst(RigKind kind, int seed, float fps = 60f)
    {
        var rng = new Random(seed);
        var motion = new RigMotion();
        var limits = RigMotion.Limits(kind);
        float R(float a) => (float)(rng.NextDouble() * 2 - 1) * a;
        var goal = Vector3.Zero;
        float yaw = 0, pitch = 0, fov = 40;
        motion.Reset(goal, yaw, pitch, fov);
        float dt = 1f / fps;
        Vector3 last = goal, lastV = Vector3.Zero;
        float lastYaw = 0, lastPitch = 0, lastFov = fov;
        float speed = 0, accel = 0, pan = 0, zoom = 0;
        for (int cut = 0; cut < 250; cut++)
        {
            // every third cut keeps the goal near where it was: the same camera asked twice running
            goal = cut % 3 == 2 ? goal + new Vector3(R(1f), 0, R(1f)) : new Vector3(R(20f), R(5f), R(20f));
            yaw = R(3.1f);
            pitch = R(1f);
            fov = 3f + (float)rng.NextDouble() * 60f;
            int frames = rng.Next((int)(0.3f * fps), (int)(2.5f * fps));
            for (int i = 0; i < frames; i++)
            {
                var p = motion.Move(goal, limits.Move, dt);
                var (y, x) = motion.Aim(yaw, pitch, limits.Pan, dt);
                float f = motion.Zoom(fov, limits.Zoom, dt);
                var v = (p - last) / dt;
                speed = MathF.Max(speed, v.Length() / limits.Move.Speed);
                accel = MathF.Max(accel, (v - lastV).Length() / dt / limits.Move.Accel);
                pan = MathF.Max(pan, new Vector2(y - lastYaw, x - lastPitch).Length() / dt / limits.Pan.Speed);
                zoom = MathF.Max(zoom, MathF.Abs(MathF.Log(f / lastFov)) / dt / limits.Zoom.Speed);
                (last, lastV, lastYaw, lastPitch, lastFov) = (p, v, y, x, f);
            }
        }
        return (speed, accel, pan, zoom);
    }

    [Theory]
    [InlineData(RigKind.Rail, 30f)]
    [InlineData(RigKind.Rail, 60f)]
    [InlineData(RigKind.Wire, 144f)]
    [InlineData(RigKind.Jib, 60f)]
    [InlineData(RigKind.Drone, 20f)]
    [InlineData(RigKind.Steadicam, 60f)]
    public void CutsNeverBreakTheLimits(RigKind kind, float fps)
    {
        for (int seed = 0; seed < 5; seed++)
        {
            var w = Worst(kind, seed, fps);
            Assert.True(w.Speed <= 1.02f, $"speed x{w.Speed}");
            Assert.True(w.Accel <= 1.05f, $"acceleration x{w.Accel}");
            Assert.True(w.Pan <= 1.02f, $"pan x{w.Pan}");
            Assert.True(w.Zoom <= 1.02f, $"zoom x{w.Zoom}");
        }
    }

    [Fact]
    public void WithoutTheFollowerTheSameCutsBreakThem()
    {
        RigMotion.Unlimited = true;
        try
        {
            var w = Worst(RigKind.Rail, 1);
            Assert.True(w.Speed > 10f && w.Accel > 100f && w.Pan > 10f && w.Zoom > 10f, $"{w}");
        }
        finally { RigMotion.Unlimited = false; }
    }

    [Fact]
    public void ItArrivesAndStays()
    {
        var f = new Follower();
        f.Reset(Vector3.Zero);
        var limit = new MotionLimit(3.5f, 1.5f);
        float over = 0f;
        for (int i = 0; i < 600; i++)
        {
            f.Follow(10f, limit, 1f / 60f);
            over = MathF.Max(over, f.Value.X - 10f);
        }
        Assert.InRange(over, 0f, 0.02f);
        Assert.InRange(f.Value.X, 9.99f, 10.01f);
    }

    [Fact]
    public void AMovingGoalIsRiddenAlongWith()
    {
        var f = new Follower();
        f.Reset(Vector3.Zero);
        var limit = new MotionLimit(1.2f, 3f);
        float goal = 0f;
        for (int i = 0; i < 600; i++)
        {
            goal += 0.4f / 60f;
            f.Follow(goal, limit, 1f / 60f);
        }
        Assert.InRange(goal - f.Value.X, -0.02f, 0.02f);
    }

    [Fact]
    public void TheSamePathAtAnyFrameRate()
    {
        float At(int fps)
        {
            var f = new Follower();
            f.Reset(Vector3.Zero);
            for (int i = 0; i < 2 * fps; i++) f.Follow(20f, new MotionLimit(7f, 2f), 1f / fps);
            return f.Value.X;
        }
        Assert.InRange(At(30) - At(144), -0.1f, 0.1f);
    }

    [Fact]
    public void ThePanGoesTheShortWayRound()
    {
        var m = new RigMotion();
        m.Reset(Vector3.Zero, 3f, 0f, 40f);
        for (int i = 0; i < 120; i++) Assert.True(MathF.Abs(m.Aim(-3f, 0f, new MotionLimit(1.2f, 3f), 1f / 60f).Yaw) >= 2.99f);
    }

    [Fact]
    public void ABoxedCameraNeverLeavesItsBox()
    {
        var rng = new Random(11);
        var f = new Follower();
        f.Reset(Vector3.Zero);
        var limit = RigMotion.Limits(RigKind.Wire).Move;
        Vector3 last = default;
        float Edge() => rng.Next(3) - 1;   // goals on the walls, often
        for (int cut = 0; cut < 400; cut++)
        {
            var goal = new Vector3(30f * Edge(), 8f * Edge(), 45f * Edge());
            int frames = rng.Next(10, 400);
            for (int i = 0; i < frames; i++)
            {
                f.Follow(goal, limit, 1f / 60f, boxed: true);
                Assert.True(MathF.Abs(f.Value.X) <= 30.01f && MathF.Abs(f.Value.Y) <= 8.01f && MathF.Abs(f.Value.Z) <= 45.01f, $"{f.Value}");
                Assert.True(f.Velocity.Length() <= limit.Speed * 1.1f);
                Assert.True((f.Velocity - last).Length() * 60f <= limit.Accel * 1.8f, $"acceleration {(f.Velocity - last).Length() * 60f}");
                last = f.Velocity;
            }
        }
    }

    [Fact]
    public void AGoalRiddenIntoAWallIsNotRunPast()
    {
        var f = new Follower();
        f.Reset(Vector3.Zero);
        var limit = RigMotion.Limits(RigKind.Wire).Move;
        var box = (new Vector3(-30f, -8f, -45f), new Vector3(30f, 8f, 45f));
        var last = Vector3.Zero;
        for (int i = 0; i < 1800; i++)
        {
            // a shot clamped to the box: it slides at 3 m/s and stops dead on the face
            f.Follow(new Vector3(MathF.Min(30f, i * 0.05f), 0f, 0f), limit, 1f / 60f, boxed: true, box);
            Assert.True(f.Value.X <= 30.01f, $"{f.Value}");
            Assert.True((f.Velocity - last).Length() * 60f <= limit.Accel * 1.8f, $"acceleration {(f.Velocity - last).Length() * 60f} at {i}");
            last = f.Velocity;
        }
        Assert.InRange(f.Value.X, 29.9f, 30.01f);
    }

    [Fact]
    public void TheColumnIsNeverEntered()
    {
        var rng = new Random(3);
        var m = new RigMotion();
        var column = new Vector3(2f, 0f, -1f);
        const float radius = 17f;
        var limit = RigMotion.Limits(RigKind.Wire).Move;
        m.Reset(column + new Vector3(radius + 3f, 12f, 0), 0, 0, 40);
        Vector3 last = default, lastV = default;
        for (int cut = 0; cut < 200; cut++)
        {
            float a = (float)rng.NextDouble() * MathF.Tau, r = (float)rng.NextDouble() * 30f;   // some asked for inside it
            var goal = column + new Vector3(r * MathF.Cos(a), 8f + (float)rng.NextDouble() * 15f, r * MathF.Sin(a));
            for (int i = 0; i < 90; i++)
            {
                var p = m.MoveRound(goal, column, radius, limit, 1f / 60f);
                Assert.True(new Vector2(p.X - column.X, p.Z - column.Z).Length() >= radius - 0.01f);
                var v = (p - last) * 60f;
                if (cut > 0 || i > 1)
                {
                    Assert.True(v.Length() <= limit.Speed * 1.05f, $"speed {v.Length()}");
                    Assert.True((v - lastV).Length() * 60f <= limit.Accel * 1.9f, $"acceleration {(v - lastV).Length() * 60f} cut {cut} frame {i} r {new Vector2(p.X - column.X, p.Z - column.Z).Length()} v {v} was {lastV}");
                }
                (last, lastV) = (p, v);
            }
        }
    }
}
