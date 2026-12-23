namespace UnitSport.Interiors;

/// <summary>
/// Which rooms of a building can be seen from where (#2342): the rooms are the nodes, the ways between them the links, and what can be seen is
/// everything reached from the rooms the eyes are in without crossing a shut door. Deliberately without a view cone: a room is never missing from a
/// picture, at worst one too many is drawn. The outside is a node too (<see cref="Outside"/>), linked by the street doors. Plain C#, unit-tested.
/// </summary>
public sealed class RoomGraph
{
    /// <summary>A way between two nodes: always open when <see cref="Door"/> is negative, else only while that door is.</summary>
    public readonly record struct Link(int A, int B, int Door = -1);

    private readonly List<Link>[] _from;
    private readonly int[] _queue;

    /// <summary>The node of the street, after the rooms.</summary>
    public int Outside => _from.Length - 1;

    public RoomGraph(int rooms, IEnumerable<Link> links)
    {
        _from = new List<Link>[rooms + 1];
        for (int i = 0; i < _from.Length; i++) _from[i] = [];
        foreach (var l in links)
        {
            _from[l.A].Add(l);
            _from[l.B].Add(new Link(l.B, l.A, l.Door));
        }
        _queue = new int[_from.Length];
    }

    /// <summary>Marks in <paramref name="shown"/> every node reached from the <paramref name="seeds"/> through the ways that are open. Allocates nothing.</summary>
    public void Flood(bool[] seeds, bool[] open, bool[] shown)
    {
        int n = 0;
        for (int i = 0; i < _from.Length; i++)
            if (shown[i] = seeds[i]) _queue[n++] = i;
        for (int k = 0; k < n; k++)
            foreach (var l in _from[_queue[k]])
            {
                if (shown[l.B] || l.Door >= 0 && !open[l.Door]) continue;
                shown[l.B] = true;
                _queue[n++] = l.B;
            }
    }
}
