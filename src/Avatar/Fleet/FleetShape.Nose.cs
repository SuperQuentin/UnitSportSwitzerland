using System;
using Godot;

namespace UnitSport.Avatar.Fleet;

// Linked into the unit tests: nothing of the engine but its maths.

/// <summary>
/// The nose of a family of airliners in the realistic styles (#3351): what one knows a type by. The outline from the side and the flight deck's
/// panes were laid over a photo square from the side of one of the family (scratch pictures, none in the repository); the width from above
/// is one smooth curve through where photos from straight ahead have the panes' corners (the Saab's and the A330's are estimated).
/// </summary>
/// <param name="Width">Of the aircraft in the photo: another of the family has it larger or smaller.</param>
/// <param name="Length">Metres behind the tip from where on the hull is constant.</param>
/// <param name="Radome">Metres behind the tip of the radome's joint.</param>
/// <param name="Top">The crown, a share of the half height, by even steps of the root of the distance behind the tip.</param>
/// <param name="Low">The keel.</param>
/// <param name="Wide">The half width, a share.</param>
/// <param name="Panes">Of one side, the front one first (it goes round to the middle post): four corners each against the clock with the nose on the
/// left, metres behind the tip and share of the half height.</param>
internal sealed record FleetNose(float Width, float Length, float Radome, float[] Top, float[] Low, float[] Wide, Vector2[] Panes)
{
    /// <summary>A corner of the last pane that is cut off: a line's two points, the glass on its left; zero: none.</summary>
    public Vector4 Cut { get; init; }
    /// <summary>The dark surround of the panes, and the radius of their corners, metres.</summary>
    public float Rim { get; init; }
    public float Round { get; init; } = 0.045f;

    public static FleetNose Of(string code) => code switch
    {
        "SF34" => Saab,
        "DH8D" => Dash8,
        "CRJ2" or "CRJ9" => Crj,
        "E75S" or "E195" or "E295" => Embraer,
        "BCS3" => A220,
        "B738" => B737,
        "B763" => B767,
        "B77W" => B777,
        "A359" => A350,
        "A388" => A380,
        _ => Airbus,   // the A320s; the A330 and A340 have the same flight deck on a wider hull
    };

    /// <summary>A monotone curve through a row of the table, at a distance behind the tip in the photo's metres.</summary>
    public float At(float[] v, float d)
    {
        int n = v.Length;
        float x = Mathf.Sqrt(Mathf.Max(0f, d) / Length) * (n - 1);
        if (x >= n - 1) return v[n - 1];
        float Slope(int i) => v[i + 1] - v[i];
        float Tangent(int i)
        {
            if (i == 0) return Slope(0);
            if (i == n - 1) return 0f;
            float a = Slope(i - 1), b = Slope(i);
            return a * b <= 0f ? 0f : 2f * a * b / (a + b);
        }
        int k = (int)x;
        float t = x - k, t2 = t * t, t3 = t2 * t;
        return v[k] * (2 * t3 - 3 * t2 + 1) + Tangent(k) * (t3 - 2 * t2 + t) + v[k + 1] * (3 * t2 - 2 * t3) + Tangent(k + 1) * (t3 - t2);
    }

    // ---- laid over photos ----

    private static readonly FleetNose Airbus = new(3.95f, 6.0f, 0.95f,
        [-0.22f, -0.139f, -0.061f, 0.011f, 0.08f, 0.148f, 0.223f, 0.325f, 0.577f, 0.766f, 0.876f, 0.94f, 0.983f, 0.998f, 1f],
        [-0.22f, -0.31f, -0.405f, -0.513f, -0.595f, -0.66f, -0.717f, -0.775f, -0.826f, -0.871f, -0.911f, -0.945f, -0.98f, -0.997f, -1f],
        [0f, 0.104f, 0.214f, 0.325f, 0.433f, 0.537f, 0.635f, 0.724f, 0.804f, 0.872f, 0.927f, 0.967f, 0.991f, 1f, 1f],
        [new(0.95f, 0.280f), new(1.46f, 0.235f), new(1.85f, 0.485f), new(1.40f, 0.505f),
         new(1.50f, 0.230f), new(1.96f, 0.225f), new(2.10f, 0.485f), new(1.89f, 0.490f),
         new(2.10f, 0.225f), new(2.45f, 0.215f), new(2.55f, 0.485f), new(2.20f, 0.485f)]) { Cut = new(2.53f, 0.40f, 2.44f, 0.485f) };
    private static readonly FleetNose B737 = new(3.76f, 7.5f, 1.39f,
        [-0.172f, -0.101f, -0.032f, 0.039f, 0.119f, 0.19f, 0.262f, 0.383f, 0.59f, 0.726f, 0.823f, 0.892f, 0.956f, 0.993f, 1f],
        [-0.172f, -0.262f, -0.371f, -0.461f, -0.53f, -0.599f, -0.673f, -0.758f, -0.857f, -0.921f, -0.963f, -0.989f, -0.997f, -0.999f, -1f],
        [0f, 0.092f, 0.181f, 0.259f, 0.323f, 0.386f, 0.464f, 0.556f, 0.663f, 0.785f, 0.922f, 1f, 1f, 1f, 1f],
        [new(1.32f, 0.252f), new(2.18f, 0.222f), new(2.46f, 0.408f), new(1.68f, 0.437f),
         new(2.30f, 0.232f), new(2.80f, 0.173f), new(2.95f, 0.399f), new(2.53f, 0.403f),
         new(2.90f, 0.179f), new(3.54f, 0.271f), new(3.53f, 0.406f), new(3.03f, 0.405f)]);
    private static readonly FleetNose Embraer = new(3.01f, 6.0f, 0.58f,
        [-0.577f, -0.491f, -0.4f, -0.302f, -0.197f, -0.083f, 0.048f, 0.209f, 0.395f, 0.593f, 0.793f, 0.911f, 0.973f, 0.997f, 1f],
        [-0.577f, -0.648f, -0.703f, -0.746f, -0.787f, -0.823f, -0.857f, -0.899f, -0.933f, -0.956f, -0.972f, -0.984f, -0.995f, -0.999f, -1f],
        [0f, 0.085f, 0.165f, 0.246f, 0.336f, 0.443f, 0.562f, 0.68f, 0.783f, 0.86f, 0.907f, 0.944f, 0.976f, 0.995f, 1f],
        [new(1.36f, 0.277f), new(2.21f, 0.262f), new(2.65f, 0.566f), new(2.03f, 0.537f),
         new(2.44f, 0.272f), new(3.23f, 0.251f), new(3.22f, 0.550f), new(2.74f, 0.552f)]) { Round = 0.1f };
    private static readonly FleetNose Dash8 = new(2.69f, 4.4f, 0.57f,
        [-0.699f, -0.632f, -0.563f, -0.482f, -0.389f, -0.285f, -0.161f, -0.018f, 0.158f, 0.31f, 0.552f, 0.785f, 0.948f, 0.993f, 1f],
        [-0.699f, -0.742f, -0.784f, -0.822f, -0.853f, -0.879f, -0.9f, -0.919f, -0.936f, -0.951f, -0.964f, -0.98f, -0.996f, -1f, -1f],
        [0f, 0.055f, 0.111f, 0.169f, 0.231f, 0.299f, 0.377f, 0.465f, 0.559f, 0.655f, 0.75f, 0.836f, 0.906f, 0.96f, 1f],
        [new(1.59f, 0.333f), new(2.40f, 0.294f), new(2.79f, 0.607f), new(2.04f, 0.599f),
         new(2.47f, 0.300f), new(3.53f, 0.301f), new(3.53f, 0.603f), new(2.86f, 0.600f)]);
    private static readonly FleetNose B777 = new(6.2f, 10.5f, 1.02f,
        [-0.233f, -0.143f, -0.058f, 0.017f, 0.092f, 0.182f, 0.363f, 0.501f, 0.616f, 0.72f, 0.808f, 0.89f, 0.962f, 0.994f, 1f],
        [-0.233f, -0.31f, -0.375f, -0.436f, -0.501f, -0.582f, -0.66f, -0.73f, -0.794f, -0.854f, -0.912f, -0.958f, -0.986f, -0.998f, -1f],
        [0f, 0.084f, 0.159f, 0.224f, 0.284f, 0.351f, 0.434f, 0.532f, 0.645f, 0.754f, 0.848f, 0.921f, 0.97f, 0.997f, 1f],
        [new(0.85f, 0.156f), new(1.82f, 0.146f), new(1.99f, 0.294f), new(1.23f, 0.276f),
         new(1.86f, 0.141f), new(2.37f, 0.095f), new(2.53f, 0.298f), new(2.02f, 0.299f),
         new(2.49f, 0.095f), new(3.00f, 0.109f), new(3.05f, 0.292f), new(2.61f, 0.298f)]);
    private static readonly FleetNose Crj = new(2.69f, 4.6f, 0.69f,
        [-0.523f, -0.469f, -0.41f, -0.348f, -0.277f, -0.171f, -0.042f, 0.077f, 0.232f, 0.451f, 0.608f, 0.785f, 0.936f, 0.992f, 1f],
        [-0.523f, -0.581f, -0.625f, -0.663f, -0.706f, -0.753f, -0.802f, -0.853f, -0.903f, -0.941f, -0.972f, -0.993f, -0.998f, -1f, -1f],
        [0f, 0.041f, 0.11f, 0.194f, 0.289f, 0.391f, 0.496f, 0.601f, 0.703f, 0.798f, 0.882f, 0.949f, 0.992f, 1f, 1f],
        [new(1.34f, 0.285f), new(2.25f, 0.267f), new(2.61f, 0.525f), new(1.83f, 0.538f),
         new(2.39f, 0.286f), new(3.47f, 0.278f), new(3.45f, 0.534f), new(2.73f, 0.520f)]);
    private static readonly FleetNose A350 = new(5.96f, 10.5f, 0.94f,
        [-0.466f, -0.393f, -0.315f, -0.225f, -0.121f, 0.018f, 0.222f, 0.402f, 0.578f, 0.724f, 0.828f, 0.898f, 0.958f, 0.993f, 1f],
        [-0.466f, -0.542f, -0.605f, -0.658f, -0.708f, -0.769f, -0.827f, -0.871f, -0.916f, -0.946f, -0.968f, -0.982f, -0.992f, -0.998f, -1f],
        [0f, 0.09f, 0.172f, 0.245f, 0.309f, 0.37f, 0.443f, 0.531f, 0.632f, 0.746f, 0.849f, 0.926f, 0.976f, 1f, 1f],
        [new(1.46f, 0.116f), new(2.36f, 0.144f), new(2.70f, 0.354f), new(2.12f, 0.321f),
         new(2.44f, 0.144f), new(3.10f, 0.090f), new(3.11f, 0.358f), new(2.81f, 0.367f),
         new(3.14f, 0.090f), new(3.74f, 0.134f), new(3.58f, 0.331f), new(3.20f, 0.362f)]) { Rim = 0.10f, Round = 0.16f };
    private static readonly FleetNose A380 = new(7.14f, 13.0f, 0.64f,
        [-0.5f, -0.4f, -0.3f, -0.201f, -0.102f, -0.007f, 0.184f, 0.336f, 0.505f, 0.642f, 0.759f, 0.847f, 0.931f, 0.985f, 1f],
        [-0.5f, -0.58f, -0.659f, -0.727f, -0.773f, -0.817f, -0.861f, -0.903f, -0.933f, -0.956f, -0.972f, -0.983f, -0.995f, -1f, -1f],
        [0f, 0.109f, 0.213f, 0.3f, 0.359f, 0.43f, 0.516f, 0.619f, 0.738f, 0.858f, 0.948f, 0.991f, 1f, 1f, 1f],
        [new(1.46f, 0.030f), new(2.12f, 0.030f), new(2.40f, 0.131f), new(1.84f, 0.091f),
         new(2.27f, 0.025f), new(2.59f, 0.000f), new(2.72f, 0.136f), new(2.53f, 0.131f),
         new(2.78f, -0.005f), new(3.23f, 0.005f), new(3.08f, 0.136f), new(2.87f, 0.141f)]);
    private static readonly FleetNose B767 = new(5.03f, 8.0f, 1.10f,
        [-0.177f, -0.094f, -0.018f, 0.057f, 0.144f, 0.223f, 0.382f, 0.541f, 0.667f, 0.771f, 0.853f, 0.922f, 0.974f, 0.996f, 1f],
        [-0.177f, -0.262f, -0.335f, -0.4f, -0.45f, -0.499f, -0.573f, -0.662f, -0.737f, -0.808f, -0.874f, -0.929f, -0.974f, -0.996f, -1f],
        [0f, 0.09f, 0.172f, 0.245f, 0.309f, 0.37f, 0.443f, 0.531f, 0.632f, 0.746f, 0.849f, 0.926f, 0.976f, 1f, 1f],
        [new(0.87f, 0.262f), new(1.80f, 0.255f), new(2.15f, 0.437f), new(1.36f, 0.422f),
         new(1.97f, 0.268f), new(2.48f, 0.216f), new(2.65f, 0.437f), new(2.25f, 0.433f),
         new(2.62f, 0.203f), new(3.14f, 0.229f), new(3.11f, 0.437f), new(2.74f, 0.442f)]);
    private static readonly FleetNose Saab = new(2.31f, 3.8f, 0.59f,
        [-0.64f, -0.56f, -0.483f, -0.409f, -0.327f, -0.235f, -0.121f, 0.022f, 0.156f, 0.399f, 0.644f, 0.838f, 0.945f, 0.987f, 1f],
        [-0.64f, -0.716f, -0.78f, -0.831f, -0.853f, -0.867f, -0.883f, -0.898f, -0.917f, -0.94f, -0.961f, -0.98f, -0.994f, -0.997f, -1f],
        [0f, 0.079f, 0.163f, 0.25f, 0.338f, 0.427f, 0.516f, 0.605f, 0.694f, 0.781f, 0.867f, 0.949f, 1f, 1f, 1f],
        [new(0.97f, 0.208f), new(1.71f, 0.182f), new(2.11f, 0.541f), new(1.41f, 0.533f),
         new(1.82f, 0.189f), new(2.68f, 0.143f), new(2.60f, 0.528f), new(2.22f, 0.523f)]);
    private static readonly FleetNose A220 = new(3.51f, 7.2f, 0.85f,
        [-0.479f, -0.388f, -0.3f, -0.212f, -0.103f, 0.014f, 0.177f, 0.351f, 0.51f, 0.67f, 0.795f, 0.9f, 0.969f, 0.995f, 1f],
        [-0.479f, -0.546f, -0.611f, -0.674f, -0.736f, -0.795f, -0.844f, -0.894f, -0.934f, -0.96f, -0.979f, -0.993f, -1f, -1f, -1f],
        [0f, 0.082f, 0.163f, 0.246f, 0.337f, 0.44f, 0.552f, 0.668f, 0.772f, 0.848f, 0.908f, 0.956f, 0.987f, 1f, 1f],
        [new(0.92f, 0.102f), new(1.92f, 0.131f), new(2.39f, 0.416f), new(1.46f, 0.308f),
         new(2.16f, 0.134f), new(3.12f, 0.079f), new(3.13f, 0.415f), new(2.57f, 0.410f)]) { Cut = new(2.89f, 0.079f, 3.13f, 0.17f), Rim = 0.015f, Round = 0.13f };
}
