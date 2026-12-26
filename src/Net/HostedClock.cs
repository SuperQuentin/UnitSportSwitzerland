using System.Globalization;

namespace UnitSport.Net;

/// <summary>
/// The world's clock of a game hosted from the menu (#2962): the host's Start time and Day length, as the flags its server
/// starts with. A server reads its command line only, never the settings file (<c>GameSettings.LoadServer</c>): what is not
/// passed here stays at the code's default for everyone in the game.
/// </summary>
public static class HostedClock
{
    /// <summary><c>--time</c> stops the clock, so the day length comes after it. Invariant: a French "7,5" would be no number.</summary>
    public static string[] Args(float startHour, float dayLengthMinutes) =>
        ["--time", startHour.ToString("0.###", CultureInfo.InvariantCulture),
            "--daylength", dayLengthMinutes.ToString("0.##", CultureInfo.InvariantCulture)];
}
