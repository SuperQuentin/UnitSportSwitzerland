using UnitSport.Airports.Terminal;

namespace UnitSport.Airports.People;

// Plain C# (linked into the unit tests).

/// <summary>
/// When somebody is at a counter, told from the plan and the flights alone (#3224): the crowd draws them by it, and the guards are called
/// by it on a server, which has no crowd. Of a control's lanes and booths and of a flight's further desks the crowd alone says which are open.
/// </summary>
public static class StaffHours
{
    private const int Minute = CrowdFlight.Minute;

    /// <summary>The desk of a gate, for a departure from it: from before its boarding until it leaves.</summary>
    public static (int From, int To) Gate(CrowdFlight f) => (f.Boarding - 18 * Minute, f.OffBlocks - 3 * Minute);

    /// <summary>The customs' officer, for a flight that comes in through the passports: until its last passengers have their bags. Null for any other.</summary>
    public static (int From, int To)? Customs(CrowdFlight f) =>
        f is { Arrives: true, Border: true } ? (f.DoorsOpen, Math.Max(f.DoorsOpen + 20 * Minute, f.LastBag + 12 * Minute)) : null;

    /// <summary>The one bench of a customs hall that has an officer.</summary>
    public static bool HasOfficer(TerminalPlan plan, TerminalAnchor bench) => plan.Anchors.Find(a => a.Kind == AnchorKind.CustomsBench && a.Zone == bench.Zone) == bench;

    /// <summary>
    /// Whether somebody certainly is at a counter at a moment, by the clock the flights' times are in. Of the desks a flight checks in at,
    /// the first: the others open as they are needed.
    /// </summary>
    public static bool There(TerminalPlan plan, TerminalAnchor a, IReadOnlyList<CrowdFlight> flights, int t)
    {
        if (flights.Count == 0) return false;
        switch (a.Kind)
        {
            // one of each control is open as long as there are flights, and its hall is one room
            case AnchorKind.Lane or AnchorKind.PassportBooth or AnchorKind.InfoDesk or AnchorKind.TicketDesk or AnchorKind.RentalDesk: return true;
            case AnchorKind.GateDesk:
                foreach (var f in flights)
                    if (!f.Arrives && f.Gate >= 0 && plan.Gates[f.Gate].Zone == a.Zone && Gate(f) is var g && t >= g.From && t < g.To) return true;
                return false;
            case AnchorKind.CustomsBench:
                if (!HasOfficer(plan, a)) return false;
                foreach (var f in flights) if (f.Second == (Land(a) != null) && Customs(f) is { } c && t >= c.From && t < c.To) return true;
                return false;
            case AnchorKind.Desk or AnchorKind.BagDrop:
                string? land = Land(a);
                var row = plan.Anchors.Where(d => d.Kind is AnchorKind.Desk or AnchorKind.BagDrop && Land(d) == land).ToList();
                // (numbered as the crowd numbers them)
                int number = plan.Second != null ? row.IndexOf(a) + 1 : int.TryParse(a.Ref, out int n) ? n : 0;
                foreach (var f in flights)
                    if (!f.Arrives && !f.Strolls && f.Second == (land != null) && t >= f.CheckInOpens && t < f.CheckInCloses && (Math.Max(1, f.FirstDesk) - 1) % row.Count + 1 == number) return true;
                return false;
            default: return false;
        }

        string? Land(TerminalAnchor d) => plan.Second == null || d.Zone < 0 ? null : plan.Zones[d.Zone].Land;
    }
}
