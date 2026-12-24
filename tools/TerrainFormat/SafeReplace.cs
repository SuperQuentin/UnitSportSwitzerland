namespace UnitSport.Terrain.Format;

/// <summary>
/// A finished file moved over the one it replaces while others may be reading that one (#2680: a download writes the leaves
/// and its state while a world is open). Windows refuses the move for as long as a reader has the old file open, so it is
/// tried again for a few seconds; a reader sees the old file or the new one, never half of either.
/// </summary>
public static class SafeReplace
{
    public static void Move(string from, string to, int waitMs = 10_000)
    {
        for (int waited = 0; ; waited += 50)
        {
            try
            {
                File.Move(from, to, overwrite: true);
                return;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException && waited < waitMs && File.Exists(from))
            {
                Thread.Sleep(50);
            }
        }
    }
}
