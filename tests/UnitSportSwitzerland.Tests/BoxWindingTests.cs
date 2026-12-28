using Godot;
using UnitSport.Terrain;
using Xunit;

namespace UnitSport.Tests;

/// <summary>Every triangle of a furniture box faces out: clockwise from outside, Godot's front face.</summary>
public class BoxWindingTests
{
    [Theory]
    [InlineData(0f, 0f)]
    [InlineData(0.3f, 0.7f)]
    public void BoxFacesOut(float pitch, float yaw)
    {
        var part = new StopFurniture.Part(new Vector3(0.4f, 2f, -0.2f), new Vector3(1f, 0.6f, 0.3f), Colors.White, Pitch: pitch, Yaw: yaw);
        var foot = new Vector3(5f, 1f, 3f);
        // the frame every caller gives: right = up x front
        foreach (var front in new[] { Vector3.Back, Vector3.Right, new Vector3(0.6f, 0f, -0.8f) })
        {
            var right = Vector3.Up.Cross(front);
            var faces = new List<Vector3>();
            StopFurniture.CollisionBox(part, foot, front, right, 0f, faces);
            Assert.Equal(36, faces.Count);
            var centre = foot + right * part.Centre.X + Vector3.Up * part.Centre.Y + front * part.Centre.Z;
            for (int i = 0; i < faces.Count; i += 3)
            {
                var (a, b, c) = (faces[i], faces[i + 1], faces[i + 2]);
                // the right-hand normal of a clockwise triangle points in
                Assert.True((b - a).Cross(c - a).Dot((a + b + c) / 3f - centre) < 0f, $"triangle {i / 3} faces in");
            }
        }
    }
}
