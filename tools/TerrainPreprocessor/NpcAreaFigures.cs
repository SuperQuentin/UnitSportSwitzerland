using UnitSport.Terrain.Format;

namespace UnitSport.Tools.Preprocessor;

/// <summary>What the GWR buildings of one area add up to.</summary>
public sealed class NpcAreaCounts
{
    public int Buildings, Dwellings, Residential, Known, Before1919, Since2000, SingleFamily, Churches, Schools, Hotels, Farms;
    public double SumLat, SumLon;

    public void Add(NpcBuilding b, double lat, double lon)
    {
        Buildings++;
        Dwellings += b.Dwellings;
        SumLat += lat;
        SumLon += lon;
        if (b.Residential)
        {
            Residential++;
            if (b.SingleFamily) SingleFamily++;
            if (b.PeriodKnown)
            {
                Known++;
                if (b.Before1919) Before1919++;
                if (b.Since2000) Since2000++;
            }
        }
        switch (b.Klas)
        {
            case 1272: Churches++; break;
            case 1263: Schools++; break;
            case 1211: Hotels++; break;
            case 1271: Farms++; break;
        }
    }
}

/// <summary>The figures an area gets from the hectares (STATPOP, STATENT) and the GWR (#2346); the rest of its figures come from figures.tsv.</summary>
public static class NpcAreaFigures
{
    public const string SourcePop = "statpop", SourceJobs = "statent", SourceGwr = "gwr";
    public const int SmallResidents = 100, SmallJobs = 50;

    /// <summary>Sums per hectare group: pop, age 0-19, 20-29, 65+, long stay, new stay, households, single households, jobs, farming, industry, hospitality, education, inhabited hectares, hectares.</summary>
    public const int Slots = 15;

    public static void Add(long[] sums, NpcHectare h)
    {
        sums[0] += h.Pop; sums[1] += h.Age0; sums[2] += h.Age20; sums[3] += h.Age65; sums[4] += h.LongStay; sums[5] += h.NewStay;
        sums[6] += h.Households; sums[7] += h.Single; sums[8] += h.Jobs; sums[9] += h.Farming; sums[10] += h.Industry;
        sums[11] += h.Hospitality; sums[12] += h.Education;
        if (h.Pop > 0) sums[13]++;
        sums[14]++;
    }

    public static double Round(double v, int digits) => Math.Round(v, digits, MidpointRounding.AwayFromZero);

    /// <summary>
    /// The hectare files turn every published 1 or 2 into a 3 (STATENT's 1-3 into a 4) per column, so a hectare's age bands add up to more
    /// than its population. Every column is calibrated alone: area value = hectare sum x (the municipality's published value / the
    /// municipality's hectare sum of that column), factor 1 when either is 0. A share is calibrated part / calibrated total, clamped to 0..1.
    /// An area under <see cref="SmallResidents"/> residents (or <see cref="SmallJobs"/> jobs for the job shares) takes its municipality's published
    /// shares instead, level Municipality.
    /// </summary>
    public static List<NpcFigure> FromHectares(long[] area, long[] muni, NpcMunicipality? published, int popYear, int jobsYear)
    {
        var f = new List<NpcFigure>();
        var a = new double[13];
        var m = new double[13];
        for (int c = 0; c < 13; c++)
        {
            long pub = published?.Values[c] ?? 0;
            a[c] = area[c] * (pub > 0 && muni[c] > 0 ? (double)pub / muni[c] : 1);
            m[c] = published != null ? pub : muni[c];
        }
        double pop = Round(a[0], 0), jobs = Round(a[8], 0);
        void Put(NpcFigureLevel level, string key, double v, int year, string source) => f.Add(new NpcFigure(key, v, year, source, level));
        void Share(NpcFigureLevel level, string key, double part, double total, int year, string source)
        {
            if (total > 0) Put(level, key, Round(Math.Clamp(part / total, 0, 1), 4), year, source);
        }

        if (area[14] > 0)
        {
            Put(NpcFigureLevel.Area, "population", pop, popYear, SourcePop);
            if (area[13] > 0) Put(NpcFigureLevel.Area, "density_per_ha", Round(pop / area[13], 1), popYear, SourcePop);
            Put(NpcFigureLevel.Area, "jobs", jobs, jobsYear, SourceJobs);
        }

        bool ownResidents = pop >= SmallResidents;
        var s = ownResidents ? a : m;
        var level = ownResidents ? NpcFigureLevel.Area : NpcFigureLevel.Municipality;
        Share(level, "share_under_20", s[1], s[0], popYear, SourcePop);
        Share(level, "share_20_29", s[2], s[0], popYear, SourcePop);
        Share(level, "share_65_plus", s[3], s[0], popYear, SourcePop);
        Share(level, "share_long_stay", s[4], s[0], popYear, SourcePop);
        Share(level, "share_new_stay", s[5], s[0], popYear, SourcePop);
        Share(level, "share_single_households", s[7], s[6], popYear, SourcePop);

        if (ownResidents && s[0] > 0) Put(NpcFigureLevel.Area, "jobs_per_resident", Round(a[8] / a[0], 3), jobsYear, SourceJobs);
        else if (m[0] > 0) Put(NpcFigureLevel.Municipality, "jobs_per_resident", Round(m[8] / m[0], 3), jobsYear, SourceJobs);

        bool ownJobs = jobs >= SmallJobs;
        var j = ownJobs ? a : m;
        var jlevel = ownJobs ? NpcFigureLevel.Area : NpcFigureLevel.Municipality;
        Share(jlevel, "share_jobs_farming", j[9], j[8], jobsYear, SourceJobs);
        Share(jlevel, "share_jobs_industry", j[10], j[8], jobsYear, SourceJobs);
        Share(jlevel, "share_jobs_hospitality", j[11], j[8], jobsYear, SourceJobs);
        Share(jlevel, "share_jobs_education", j[12], j[8], jobsYear, SourceJobs);
        return f;
    }

    public static List<NpcFigure> FromGwr(NpcAreaCounts c, int year)
    {
        var f = new List<NpcFigure>
        {
            new("buildings", c.Buildings, year, SourceGwr, NpcFigureLevel.Area),
            new("dwellings", c.Dwellings, year, SourceGwr, NpcFigureLevel.Area),
        };
        if (c.Known > 0)
        {
            f.Add(new NpcFigure("share_before_1919", Round((double)c.Before1919 / c.Known, 4), year, SourceGwr, NpcFigureLevel.Area));
            f.Add(new NpcFigure("share_since_2000", Round((double)c.Since2000 / c.Known, 4), year, SourceGwr, NpcFigureLevel.Area));
        }
        if (c.Residential > 0) f.Add(new NpcFigure("share_single_family", Round((double)c.SingleFamily / c.Residential, 4), year, SourceGwr, NpcFigureLevel.Area));
        return f;
    }
}
