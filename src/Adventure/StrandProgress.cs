namespace UnitSport.Adventure;

// Plain C#, no Godot: linked into the unit tests (docs/notes/items/likes.md).

/// <summary>The <c>strand</c> section (#3291): likes received and given in all, and the most liked gadget. Kept when a gadget is taken back.</summary>
public sealed class StrandProgress
{
    public static readonly SectionKey<StrandProgress> Section = new("strand", Version: 1);

    public int Received { get; set; }
    public int Given { get; set; }
    public string BestGadget { get; set; } = "";
    public string BestPlace { get; set; } = "";
    public int BestLikes { get; set; }
    /// <summary>The last "while you were away" line, for the Journal.</summary>
    public string Away { get; set; } = "";

    /// <summary><paramref name="likes"/> more for a gadget that now has <paramref name="total"/>.</summary>
    public void Receive(int likes, string gadget, string place, int total)
    {
        Received += likes;
        if (total < BestLikes) return;
        BestGadget = gadget;
        BestPlace = place;
        BestLikes = total;
    }
}
