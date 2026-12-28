using System.Globalization;
using System.Runtime.CompilerServices;

namespace UnitSportSwitzerland.Tests;

/// <summary>
/// The whole suite as on a PC of another language (#3148): <c>UNITSPORT_TEST_CULTURE=fr-FR dotnet test ...</c>. On Windows nothing outside
/// the process sets it, and a PC whose own numbers have a decimal point never shows a text written with a comma.
/// </summary>
internal static class TestCulture
{
#pragma warning disable CA2255   // a test assembly has no other place that runs before every test
    [ModuleInitializer]
#pragma warning restore CA2255
    internal static void Set()
    {
        if (Environment.GetEnvironmentVariable("UNITSPORT_TEST_CULTURE") is not { Length: > 0 } name) return;
        CultureInfo.DefaultThreadCurrentCulture = CultureInfo.CurrentCulture = new CultureInfo(name);
    }
}
