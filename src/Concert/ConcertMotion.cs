using UnitSport.Audio.Cd;
using UnitSport.Audio.Cd.Motion;

namespace UnitSport.Concert;

/// <summary>Which parts of a CD's tracked performance a show uses; a part that is off, or was not seen, is the game's own. Sent as a byte: append only.</summary>
[System.Flags]
public enum MotionUse : byte { None = 0, Dance = 1, Lips = 2, Stage = 4 }

/// <summary>What the concert's performers and the desk both ask about tracked performances (<see cref="MotionTrack"/>).</summary>
public static class ConcertMotion
{
    /// <summary>The CD's track once it is on this machine; null when it has none or while it is being fetched (asking starts the fetch). Main thread, cheap to call every frame.</summary>
    public static MotionTrack? For(CdInfo? cd) => null;

    /// <summary>What the show hosted at a stadium uses now, the same on every peer. None (all the game's own) until the desk turns something on.</summary>
    public static MotionUse UseAt(int stadium) => MotionUse.None;

    /// <summary>Asks the server to turn a part on or off, with the rights of any other desk cue.</summary>
    public static void Ask(int stadium, MotionUse part, bool on) { }
}
