namespace UnitSport.Terrain.Format;

/// <summary>
/// Where two wall runs of a building only bend into each other (#2733): no corner stones stand there. A real corner turns
/// by about 90 degrees; a front that follows a street's curve turns by 20 or 40.
/// </summary>
public static class WallBends
{
    /// <summary>The cosine of 50 degrees: walls whose facings are closer meet at a bend (130 degrees or more inside).</summary>
    public const float Bend = 0.643f;

    /// <summary>
    /// By run: 1 when it only bends at its start, 2 at its far end, 3 at both.
    /// </summary>
    /// <param name="along">Each run's unit direction in plan; either way round.</param>
    /// <param name="ends">The mesh corners at the runs' ends: the run, 1 its start or 2 its far end, the place in plan (metres).</param>
    public static int[] Of(IReadOnlyList<(float X, float Z)> along, IEnumerable<(int Run, int End, float X, float Z)> ends)
    {
        var bends = new int[along.Count];
        // by place, to the centimetre, as the runs were joined
        var places = new Dictionary<(int, int), List<(int Run, int End)>>();
        foreach (var (run, end, x, z) in ends)
        {
            var key = ((int)MathF.Round(x * 100f), (int)MathF.Round(z * 100f));
            if (!places.TryGetValue(key, out var here)) places[key] = here = new(2);
            foreach (var (other, otherEnd) in here)
            {
                if (other == run || MathF.Abs(along[other].X * along[run].X + along[other].Z * along[run].Z) < Bend) continue;
                bends[run] |= end;
                bends[other] |= otherEnd;
            }
            if (!here.Contains((run, end))) here.Add((run, end));
        }
        return bends;
    }
}
