namespace UnitSport.Player;

// What is put on the figure's head for a while and follows it (#2342: the DJ's headphones, Occasions.Festivals.Furcon.FurconPhones).
public partial class FootPlayer
{
    /// <summary>The figure drawn for this player while it has a posed head to put something on, else null (riding, hidden, not built yet).</summary>
    internal Avatar.SkinnedFigure? HeadFigure => _walker is Avatar.SkinnedFigure { Visible: true, HasHead: true, Skin: not null } w && w.IsInsideTree() ? w : null;
}
