using Godot;

namespace UnitSport.Player;

/// <summary>
/// Where music is danced to with E (#261, #370, #2342): one rule for the prompt (<see cref="Core.ClientWorld"/>), for E
/// (<see cref="TryInteract"/>) and for how long the dance lasts (<see cref="DanceAllowed"/>), so none offers what another refuses.
/// </summary>
public partial class FootPlayer
{
    /// <summary>
    /// Music within <paramref name="radius"/> that this player may dance to here: any of it outdoors and in a room with a dance floor
    /// (the convention's ballroom, a club, <see cref="Interiors.InteriorManager.OnDanceFloor"/>); in any other room the chess type
    /// beat alone (#370), so E in a living room, a shop or a church stays the door's.
    /// </summary>
    private bool DanceMusic(float radius, bool heard) =>
        Items.RadioManager.Instance?.NearestMusic(GlobalPosition, radius, heard) is { } music
        && (!Indoors || Audio.Cd.CdLibrary.IsRatBeat(music.CdId) || Interiors.InteriorManager.Instance?.OnDanceFloor(this) == true);

    /// <summary>Whether E, with nothing else in its reach, starts a dance here (music this machine hears) or stops the one on.</summary>
    public bool CanToggleDance => DanceId != 0 || DanceMusic(Items.RadioManager.DanceRadius, heard: true);

    private void ToggleDance() => DanceId = DanceId == 0 ? 1 : 0;
}
