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
    public bool CanToggleDance => PhoneState == PhonePocketState && (DanceId != 0 || DanceMusic(Items.RadioManager.DanceRadius, heard: true));

    /// <summary>
    /// Whether <paramref name="dance"/> (a <see cref="DanceId"/>) goes with the phone as it is held now (#2342): in the pocket any; raised as a
    /// camera, an emote that leaves its hand alone (<see cref="Avatar.HumanMeshBuilder.EmoteFitsPhone"/>); folded or open, none, so taking the phone out
    /// ends the song or the dance and putting the camera away ends the emote. The owner lets go of what does not fit (<see cref="DanceAllowed"/>); every copy draws by the same rule, so
    /// the order the two properties arrive in never shows.
    /// </summary>
    public bool DanceFitsPhone(int dance) => PhoneState == PhonePocketState
        || PhoneState >= PhoneCameraState && dance >= EmoteDanceBase && Avatar.HumanMeshBuilder.EmoteFitsPhone(dance - EmoteDanceBase);

    private void ToggleDance() => DanceId = DanceId == 0 ? 1 : 0;
}
