using UnitSport.Terrain.Format;

namespace UnitSport.Tools.Preprocessor;

/// <summary>
/// The trees of a Swiss leaf where they stand (#3565, docs/notes/tools/swiss-canopy.md): one at every crown top of <see cref="SwissCanopy"/>
/// (<see cref="GeoTrees"/>' search), and the classic trees only where the canopy agrees or has no data:
/// scatter where low growth stands in a wooded class, planted rows where something grows, a surveyed single where no crown was found.
/// </summary>
public sealed class SwissTrees
{
    /// <summary>A surface smoother than this is a roof or a deck, not a crown (<see cref="SwissCanopy.Roughness"/>).</summary>
    public const double MinRoughness = 0.25;

    /// <summary>Growth from here to the smallest tree is scrub or a young stand.</summary>
    public const float LowGrowthM = 1f;

    /// <summary>In an orchard the planted rows are the trees up to this height; a taller crown is a tree of its own.</summary>
    public const float OrchardTopM = 7f;

    /// <summary>A surveyed single and a crown nearer than this are the same tree.</summary>
    public const double SameTreeM = 4;

    private readonly SwissCanopy _canopy;
    private readonly GeoTrees.Rules _rules;
    private readonly int _maxPerHa;

    public SwissTrees(SwissCanopy canopy, GeoTrees.Rules rules, int maxPerHa)
    {
        _canopy = canopy;
        _rules = rules;
        _maxPerHa = maxPerHa;
    }

    /// <summary>The crowns of a leaf, thinned to the cap, and the rule for the classic trees round them.</summary>
    public (List<TreeInstance> Crowns, LeafRule Rule) Grow(FramePlan plan, CubeKey key, CubeTile tile, byte[] cover, bool[] blocked, BuildingTile? buildings, GeoTrees.Stats stats)
    {
        var t = plan.Transform(key);
        int n = t.Cells;
        (double E, double N) Lv95(double i, double j)
        {
            var (x, y) = t.LatticeToPlane(i, j);
            var (lat, lon) = plan.Frame.Plane.FromPlane(x, y);
            return Lv95Source.Instance.FromLatLon(lat, lon);
        }
        var crowns = GeoTrees.Grow(plan, key, tile, cover, blocked, buildings, (i, j) =>
        {
            var (e, nn) = Lv95(i, j);
            float h = _canopy.Top(e, nn);
            return float.IsNaN(h) ? 0f : h;
        }, (i, j, h) =>
        {
            int k = j * (n + 1) + i;
            var cls = (CoverClass)cover[k];
            if (cls is CoverClass.Orchard or CoverClass.Nursery && h < OrchardTopM) return null;
            var (e, nn) = Lv95(i, j);
            if (!(_canopy.Roughness(e, nn) >= MinRoughness)) return null;
            double share = ConiferShare(cls, tile.Heights[k] - 50);
            return TreeSeed.Unit(TreeSeed.Of(key.Face, (long)key.X * n + i, (long)key.Y * n + j)) < share
                ? CoverExtractor.KindConiferTree : CoverExtractor.KindSolitaryTree;
        }, _rules, stats);
        if (_maxPerHa > 0) crowns = Thin(crowns, _maxPerHa);
        return (crowns, new LeafRule(this, t, crowns, Lv95));
    }

    /// <summary>
    /// How likely a crown is a conifer: no open data read here says which it is, so it is a rule of thumb by altitude (broadleaf in the valleys,
    /// nearly all conifers from 1,500 m up), halved outside closed forest, where people plant.
    /// </summary>
    public static double ConiferShare(CoverClass cls, double altitudeM)
    {
        double s = Math.Clamp((altitudeM - 500) / 1000, 0.1, 0.95);
        return cls is CoverClass.Forest or CoverClass.OpenForest || altitudeM > 1400 ? s : s / 2;
    }

    /// <summary>At most <paramref name="perHa"/> trees a hectare, by quarter hectares of the leaf: the lowest go first.</summary>
    public static List<TreeInstance> Thin(List<TreeInstance> trees, int perHa)
    {
        int keep = Math.Max(1, perHa / 4);
        return trees.Select((tree, k) => (tree, k))
            .GroupBy(p => ((int)Math.Floor(p.tree.X / 50), (int)Math.Floor(p.tree.Z / 50)))
            .SelectMany(g => g.OrderByDescending(p => p.tree.Height).ThenBy(p => p.k).Take(keep))
            .OrderBy(p => p.k).Select(p => p.tree).ToList();
    }

    /// <summary>What the canopy says about the classic trees of one leaf.</summary>
    public sealed class LeafRule
    {
        private readonly SwissTrees _s;
        private readonly LeafTransform _t;
        private readonly List<TreeInstance> _crowns;
        private readonly Func<double, double, (double E, double N)> _lv95;

        internal LeafRule(SwissTrees s, LeafTransform t, List<TreeInstance> crowns, Func<double, double, (double, double)> lv95) => (_s, _t, _crowns, _lv95) = (s, t, crowns, lv95);

        private float Top(double fi, double fj)
        {
            var (e, n) = _lv95(fi, fj);
            return _s._canopy.Top(e, n);
        }

        /// <summary>A scattered tree: kept where there is no data, and as scrub where low growth stands; the crowns are the trees.</summary>
        public bool Scattered(double fi, double fj, ref float height, ref byte kind)
        {
            float h = Top(fi, fj);
            if (float.IsNaN(h)) return true;
            if (h < LowGrowthM || h >= _s._rules.MinHeight) return false;
            (height, kind) = (h, CoverExtractor.KindShrubTree);
            return true;
        }

        /// <summary>A tree of an orchard's row: kept where something grows within a row's width.</summary>
        public bool Planted(double fi, double fj)
        {
            foreach (var (di, dj) in new[] { (0, 0), (2, 0), (-2, 0), (0, 2), (0, -2) })
                if (!(Top(fi + di, fj + dj) < LowGrowthM)) return true;   // NaN too: no data, no doubt
            return false;
        }

        /// <summary>A surveyed single: its own height where the canopy gives one; gone where nothing stands any more or a crown is already there.</summary>
        public bool Surveyed(double fi, double fj, double x, double z, ref float height)
        {
            float h = Top(fi, fj);
            if (float.IsNaN(h)) return true;
            if (h < 2) return false;
            // next to the leaf's edge the crown may be the neighbour's: where the canopy is high, it is
            double edge = SameTreeM / 1.1;
            if (h >= _s._rules.MinHeight && (fi < edge || fj < edge || fi > _t.Cells - edge || fj > _t.Cells - edge)) return false;
            foreach (var c in _crowns)
                if ((c.X - x) * (c.X - x) + (c.Z - z) * (c.Z - z) < SameTreeM * SameTreeM) return false;
            height = Math.Min(h, _s._rules.MaxHeight);
            return true;
        }
    }
}
