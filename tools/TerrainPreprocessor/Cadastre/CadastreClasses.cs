using System.Text;
using UnitSport.Terrain.Format;

namespace UnitSport.Tools.Preprocessor;

/// <summary>
/// The land cover type of the official cadastral survey -> <see cref="CoverClass"/> (#3565): the DM.01-AV-CH
/// enumeration in German, French and Italian, and the DMAV names. A value may be a dotted path
/// (<c>befestigt.Strasse_Weg</c>); case, accents and punctuation do not matter.
/// </summary>
public static class CadastreClasses
{
    public enum Kind { Cover, Building, Water, Unknown }

    private static readonly Dictionary<string, (Kind, CoverClass)> Table = Build();

    private static Dictionary<string, (Kind, CoverClass)> Build()
    {
        var table = new Dictionary<string, (Kind, CoverClass)>(StringComparer.Ordinal);
        void Add(Kind kind, CoverClass cover, params string[] names)
        {
            foreach (var n in names) table[n] = (kind, cover);
        }
        void Cover(CoverClass cover, params string[] names) => Add(Kind.Cover, cover, names);

        // left to the building data and the water pass
        Add(Kind.Building, CoverClass.Open, "gebaeude", "batiment", "edificio");
        Add(Kind.Water, CoverClass.Open, "stehendes", "stehendes_gewaesser", "fliessendes", "fliessendes_gewaesser",
            "eau_stagnante", "cours_eau", "specchio_acqua", "corso_acqua");

        Cover(CoverClass.PavedArea, "strasse_weg", "route_chemin", "strada_sentiero",
            "trottoir", "marciapiede",
            "bahn", "chemin_de_fer", "ferrovia",
            "uebrige_befestigte", "autre_revetement_dur", "altro_rivestimento_duro");
        Cover(CoverClass.TownPaving, "verkehrsinsel", "ilot", "spartitraffico");
        Cover(CoverClass.Runway, "flugplatz", "place_aviation", "aeroporto");
        Cover(CoverClass.Pool, "wasserbecken", "bassin", "bacino_idrico");
        Cover(CoverClass.Park, "gartenanlage", "jardin", "giardino");
        Cover(CoverClass.Open, "acker_wiese_weide", "champ_pre_paturage", "campo_prato_pascolo",
            "uebrige_humusierte", "autre_verte", "altro_humus");
        Cover(CoverClass.Vineyard, "reben", "vigne", "vigna");
        Cover(CoverClass.Orchard, "uebrige_intensivkultur", "autre_culture_intensive", "altra_coltura_intensiva");
        Cover(CoverClass.Wetland, "hoch_flachmoor", "tourbiere", "torbiera", "schilfguertel", "roseliere", "canneti");
        Cover(CoverClass.Forest, "geschlossener_wald", "foret_dense", "bosco_fitto");
        Cover(CoverClass.OpenForest, "wytweide_dicht", "wytweide_offen", "paturage_boise_dense", "paturage_boise_ouvert",
            "pascolo_boscato_fitto", "pascolo_boscato_rado");
        Cover(CoverClass.Woodland, "uebrige_bestockte", "autre_boisee", "altro_bosco");
        Cover(CoverClass.Rock, "fels", "rocher", "roccia");
        Cover(CoverClass.Glacier, "gletscher_firn", "glacier_neve", "ghiacciaio_nevaio");
        Cover(CoverClass.Scree, "geroell_sand", "eboulis_sable", "pietraia_sabbia");
        Cover(CoverClass.Quarry, "abbau_deponie", "graviere_decharge", "cava_di_ghiaia_discarica");
        Cover(CoverClass.LooseRock, "uebrige_vegetationslose", "autre_sans_vegetation", "altra_senza_vegetazione");
        return table;
    }

    public static Kind Map(string value, out CoverClass cover)
    {
        var (kind, mapped) = Table.TryGetValue(Key(value), out var hit) ? hit : (Kind.Unknown, CoverClass.Open);
        cover = mapped;
        return kind;
    }

    /// <summary>The last part of a dotted path, lower case ASCII, any run of other characters as one '_'.</summary>
    private static string Key(string value)
    {
        value = value.Trim();
        value = value[(value.TrimEnd('.').LastIndexOf('.') + 1)..];
        var sb = new StringBuilder(value.Length);
        foreach (char c in value.ToLowerInvariant())
        {
            // by hand: the tool runs with invariant globalization, where String.Normalize does nothing
            string s = c switch
            {
                'ä' => "ae", 'ö' => "oe", 'ü' => "ue",
                'é' or 'è' or 'ê' => "e", 'à' or 'â' => "a", 'î' => "i", 'ô' => "o", 'û' => "u", 'ç' => "c",
                _ => char.IsAsciiLetterOrDigit(c) ? c.ToString() : "_",
            };
            if (s != "_" || (sb.Length > 0 && sb[^1] != '_')) sb.Append(s);
        }
        return sb.ToString().TrimEnd('_');
    }

    /// <summary>Text from a file, made safe to print: no control or formatting characters, 60 at most.</summary>
    public static string Sanitise(string text)
    {
        var sb = new StringBuilder();
        foreach (char c in text)
        {
            if (sb.Length == 60) break;
            var kind = char.GetUnicodeCategory(c);
            sb.Append(char.IsControl(c) || kind is System.Globalization.UnicodeCategory.Format
                or System.Globalization.UnicodeCategory.LineSeparator or System.Globalization.UnicodeCategory.ParagraphSeparator
                or System.Globalization.UnicodeCategory.Surrogate ? '?' : c);
        }
        return sb.ToString();
    }
}
