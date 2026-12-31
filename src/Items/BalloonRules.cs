namespace UnitSport.Items;

/// <summary>Why a sky balloon is not tied (#3293). The values go over the wire: append at the end.</summary>
public enum BalloonRefusal
{
    None = 0,
    NoTarget,
    TooFar,
    NotAPerson,
    NoConsent,
    NotReady,
    InVehicle,
    Seated,
    Aboard,
    Indoors,
    Roof,
    Downed,
    Swimming,
    Racing,
    InMatch,
    Busy,
    AlreadyUp,
    Cooldown,
    NoAnswer,
}

/// <summary>What is known of the one a balloon would be tied to; the server fills it from what that body publishes.</summary>
public readonly record struct BalloonFacts(bool Exists, bool Self, double Distance, bool Person, int Consent, bool InVehicle, bool Seated,
    bool Aboard, bool Indoors, bool Downed, bool Swimming, bool Racing, bool InMatch, bool Busy, bool Up, double CooldownLeft, float Speed = 0f);

/// <summary>
/// The sky balloon's rules (#3293), no engine in them: who may be tied to one, and the flight's curve. Docs:
/// <c>docs/notes/items/sky-balloon.md</c>.
/// </summary>
public static class BalloonRules
{
    /// <summary>How near the player in front must be, and the server's allowance for what a body published a moment ago.</summary>
    public const float Reach = 2.5f;
    public const float ReachSlack = 1.5f;
    /// <summary>
    /// The one who uses it sees the other where they were: their own link there and back plus the drawing delay, while the
    /// server measures with the newest state. So a moving target is allowed this long at its speed further, capped.
    /// </summary>
    public const float LagSeconds = 0.6f, LagCapM = 4f;

    /// <summary>The furthest the server lets a balloon reach a target moving at <paramref name="speed"/> m/s.</summary>
    public static double ServerReach(float speed) => Reach + ReachSlack + Math.Min(Math.Max(speed, 0f) * LagSeconds, LagCapM);
    /// <summary>Seconds before the same person can be tied again.</summary>
    public const double Cooldown = 60;
    /// <summary>Consent as a body publishes it: 0 not said yet, then these.</summary>
    public const int ConsentYes = 1, ConsentNo = 2;

    public static BalloonRefusal Check(in BalloonFacts f)
    {
        if (!f.Exists) return BalloonRefusal.NoTarget;
        if (!f.Self && !(f.Distance <= ServerReach(f.Speed))) return BalloonRefusal.TooFar;
        if (!f.Person) return BalloonRefusal.NotAPerson;
        if (!f.Self && f.Consent != ConsentYes) return f.Consent == ConsentNo ? BalloonRefusal.NoConsent : BalloonRefusal.NotReady;
        if (f.InMatch) return BalloonRefusal.InMatch;
        if (f.Racing) return BalloonRefusal.Racing;
        if (f.Up) return BalloonRefusal.AlreadyUp;
        if (f.Downed) return BalloonRefusal.Downed;
        if (f.InVehicle) return BalloonRefusal.InVehicle;
        if (f.Aboard) return BalloonRefusal.Aboard;
        if (f.Seated) return BalloonRefusal.Seated;
        if (f.Indoors) return BalloonRefusal.Indoors;
        if (f.Swimming) return BalloonRefusal.Swimming;
        if (f.Busy) return BalloonRefusal.Busy;
        return f.CooldownLeft > 0 ? BalloonRefusal.Cooldown : BalloonRefusal.None;
    }

    /// <summary>What the one who used it reads.</summary>
    public static string Message(BalloonRefusal why, bool self)
    {
        string who = self ? "You are" : "They are";
        return why switch
        {
            BalloonRefusal.NoTarget => "Nobody there to tie it to.",
            BalloonRefusal.TooFar => "Too far away.",
            BalloonRefusal.NotAPerson => "Only people go up.",
            BalloonRefusal.NoConsent => "They do not let others tie balloons to them.",
            BalloonRefusal.NotReady => "They have only just arrived. Try again.",
            BalloonRefusal.InVehicle => $"{who} in a vehicle or on a mount.",
            BalloonRefusal.Seated => $"{who} sitting down.",
            BalloonRefusal.Aboard => $"{who} aboard a vehicle.",
            BalloonRefusal.Indoors => $"{who} indoors.",
            BalloonRefusal.Roof => "There is a roof overhead: step into the open.",
            BalloonRefusal.Downed => $"{who} down.",
            BalloonRefusal.Swimming => $"{who} in the water.",
            BalloonRefusal.Racing => $"{who} in a race.",
            BalloonRefusal.InMatch => "Not during a match.",
            BalloonRefusal.Busy => $"{who} busy with something else.",
            BalloonRefusal.AlreadyUp => $"{who} already tied to a balloon.",
            BalloonRefusal.Cooldown => self ? "Catch your breath: not again so soon." : "They only just came down: not again so soon.",
            BalloonRefusal.NoAnswer => "No answer: try again.",
            _ => "",
        };
    }

    // ---- the flight -----------------------------------------------------------------------------

    /// <summary>Seconds the balloon fills, the feet leaving the ground by <see cref="HoverM"/>.</summary>
    public const float InflateSeconds = 2f, HoverM = 0.4f;
    /// <summary>The yank's speed, then the climb speeds up to <see cref="MaxSpeed"/> (m/s, m/s²).</summary>
    public const float YankSpeed = 6f, Accel = 5f, MaxSpeed = 40f;
    /// <summary>It pops this far above where it was tied.</summary>
    public const float TopM = 1000f;

    private const float SpeedUp = (MaxSpeed - YankSpeed) / Accel;
    private const float SpeedUpHeight = HoverM + YankSpeed * SpeedUp + 0.5f * Accel * SpeedUp * SpeedUp;

    /// <summary>Metres above the start, <paramref name="t"/> seconds after it was tied.</summary>
    public static float Height(float t)
    {
        if (t <= 0f) return 0f;
        if (t < InflateSeconds)
        {
            float k = t / InflateSeconds;
            return HoverM * k * k * (3f - 2f * k);
        }
        float u = t - InflateSeconds;
        return u < SpeedUp ? HoverM + YankSpeed * u + 0.5f * Accel * u * u : SpeedUpHeight + MaxSpeed * (u - SpeedUp);
    }

    /// <summary>The share of the wind it drifts with: none while it fills, all of it a few seconds after the yank.</summary>
    public static float Drift(float t) => Math.Clamp((t - InflateSeconds) / 3f, 0f, 1f);
}

/// <summary>Who may not be tied again yet. The server's (offline, the player's own).</summary>
public sealed class BalloonCooldowns
{
    private readonly Dictionary<long, double> _until = new();

    public double Left(long who, double now) => _until.TryGetValue(who, out double until) && until > now ? until - now : 0;
    public void Start(long who, double now) => _until[who] = now + BalloonRules.Cooldown;
    public void Forget(long who) => _until.Remove(who);
}
