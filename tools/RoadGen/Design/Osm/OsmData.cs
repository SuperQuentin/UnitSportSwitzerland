namespace UnitSport.Tools.RoadGen.Design.Osm;

using System.Globalization;
using System.Text.Json;
using System.Xml;

/// <summary>An OSM node: its id, WGS84 position (degrees) and tags (empty when it has none).</summary>
public sealed record OsmNode(long Id, double Lat, double Lon, IReadOnlyDictionary<string, string> Tags);

/// <summary>An OSM way: its id, its nodes in order and its tags.</summary>
public sealed record OsmWay(long Id, long[] Nodes, IReadOnlyDictionary<string, string> Tags)
{
    public string? Tag(string key) => Tags.TryGetValue(key, out var v) ? v : null;
    public bool Closed => Nodes.Length > 3 && Nodes[0] == Nodes[^1];
}

/// <summary>
/// OpenStreetMap data as the importer reads it (#2090): nodes and ways, the box the data says it covers, and its date. Read from
/// Overpass JSON (<c>out body</c> with the ways' nodes, or <c>out geom</c>: the ways' own geometry gives their nodes) or a
/// <c>.osm</c> XML file (an openstreetmap.org export, Overpass <c>[out:xml]</c>). No file system and no reflection: it runs in
/// WebAssembly as natively. Relations are not read.
/// </summary>
public sealed class OsmData
{
    public Dictionary<long, OsmNode> Nodes { get; } = [];
    public List<OsmWay> Ways { get; } = [];
    /// <summary>The box the data says it covers (a .osm file's <c>bounds</c>), south, west, north, east; null when it says none.</summary>
    public (double South, double West, double North, double East)? Bounds { get; set; }
    /// <summary>The data's date: Overpass's <c>timestamp_osm_base</c>, a .osm file's <c>meta osm_base</c>, or null.</summary>
    public string? Timestamp { get; set; }

    private static readonly IReadOnlyDictionary<string, string> NoTags = new Dictionary<string, string>();

    /// <summary>JSON or XML, told apart by the first character that is not white space.</summary>
    public static OsmData Parse(string text)
    {
        foreach (char c in text)
        {
            if (char.IsWhiteSpace(c) || c == '﻿') continue;
            return c == '<' ? ParseXml(text) : ParseJson(text);
        }
        throw new FormatException("empty OSM data");
    }

    /// <summary>Overpass JSON: <c>elements</c> of nodes and ways (and relations, skipped).</summary>
    public static OsmData ParseJson(string json)
    {
        var data = new OsmData();
        using var doc = JsonDocument.Parse(json, new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("elements", out var elements) || elements.ValueKind != JsonValueKind.Array)
            throw new FormatException("not Overpass JSON: no \"elements\" array");
        if (root.TryGetProperty("osm3s", out var osm3s) && osm3s.TryGetProperty("timestamp_osm_base", out var ts) && ts.ValueKind == JsonValueKind.String)
            data.Timestamp = ts.GetString();
        if (root.TryGetProperty("bounds", out var b) && b.ValueKind == JsonValueKind.Object)
            data.Bounds = (b.GetProperty("minlat").GetDouble(), b.GetProperty("minlon").GetDouble(), b.GetProperty("maxlat").GetDouble(), b.GetProperty("maxlon").GetDouble());
        var geometry = new List<(long[] Nodes, JsonElement Geometry)>();
        foreach (var e in elements.EnumerateArray())
        {
            string? type = e.TryGetProperty("type", out var t) ? t.GetString() : null;
            long id = e.TryGetProperty("id", out var i) ? i.GetInt64() : 0;
            var tags = Tags(e);
            if (type == "node" && e.TryGetProperty("lat", out var lat) && e.TryGetProperty("lon", out var lon))
                data.AddNode(new OsmNode(id, lat.GetDouble(), lon.GetDouble(), tags));
            else if (type == "way")
            {
                long[] nodes = e.TryGetProperty("nodes", out var n) && n.ValueKind == JsonValueKind.Array
                    ? n.EnumerateArray().Select(x => x.GetInt64()).ToArray() : [];
                if (e.TryGetProperty("geometry", out var g) && g.ValueKind == JsonValueKind.Array)
                {
                    if (nodes.Length == 0)   // out geom without ids: synthetic negative ids, shared by position
                        nodes = g.EnumerateArray().Select(p => SyntheticId(p)).ToArray();
                    geometry.Add((nodes, g));
                }
                if (nodes.Length >= 2) data.Ways.Add(new OsmWay(id, nodes, tags));
            }
        }
        // out geom: the ways' points are their nodes' positions (an untagged node is in no element of its own)
        foreach (var (nodes, g) in geometry)
        {
            int k = 0;
            foreach (var p in g.EnumerateArray())
            {
                if (k >= nodes.Length) break;
                long id = nodes[k++];
                if (p.ValueKind != JsonValueKind.Object || data.Nodes.ContainsKey(id)) continue;   // null: outside an out geom(bbox)
                data.Nodes[id] = new OsmNode(id, p.GetProperty("lat").GetDouble(), p.GetProperty("lon").GetDouble(), NoTags);
            }
        }
        return data;

        static IReadOnlyDictionary<string, string> Tags(JsonElement e)
        {
            if (!e.TryGetProperty("tags", out var tags) || tags.ValueKind != JsonValueKind.Object) return NoTags;
            var d = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var p in tags.EnumerateObject())
                if (p.Value.ValueKind == JsonValueKind.String) d[p.Name] = p.Value.GetString()!;
            return d;
        }

        static long SyntheticId(JsonElement p) => p.ValueKind != JsonValueKind.Object ? 0
            : -((long)Math.Round((p.GetProperty("lat").GetDouble() + 90) * 1e7) * 4_000_000_000L + (long)Math.Round((p.GetProperty("lon").GetDouble() + 180) * 1e7) + 1);
    }

    /// <summary>A .osm XML file: <c>bounds</c>, <c>node</c> (with <c>tag</c>s), <c>way</c> (<c>nd</c> refs and <c>tag</c>s).</summary>
    public static OsmData ParseXml(string xml)
    {
        var data = new OsmData();
        var inv = CultureInfo.InvariantCulture;
        using var reader = XmlReader.Create(new StringReader(xml), new XmlReaderSettings { DtdProcessing = DtdProcessing.Ignore, IgnoreComments = true, IgnoreWhitespace = true });
        long id = 0;
        double lat = 0, lon = 0;
        string? element = null;
        Dictionary<string, string>? tags = null;
        List<long>? refs = null;

        void Finish()
        {
            if (element == "node") data.AddNode(new OsmNode(id, lat, lon, tags is { Count: > 0 } ? tags : NoTags));
            else if (element == "way" && refs is { Count: >= 2 }) data.Ways.Add(new OsmWay(id, refs.ToArray(), tags is { Count: > 0 } ? tags : NoTags));
            element = null;
        }

        while (reader.Read())
        {
            if (reader.NodeType == XmlNodeType.EndElement)
            {
                if (reader.Name is "node" or "way" or "relation") Finish();
                continue;
            }
            if (reader.NodeType != XmlNodeType.Element) continue;
            switch (reader.Name)
            {
                case "bounds":
                    data.Bounds = (D("minlat"), D("minlon"), D("maxlat"), D("maxlon"));
                    break;
                case "meta":
                    data.Timestamp ??= reader.GetAttribute("osm_base");
                    break;
                case "node" or "way" or "relation":
                    element = reader.Name;
                    id = long.Parse(reader.GetAttribute("id") ?? "0", inv);
                    tags = null;
                    refs = element == "way" ? [] : null;
                    if (element == "node") (lat, lon) = (D("lat"), D("lon"));
                    if (reader.IsEmptyElement) Finish();
                    break;
                case "tag" when element is not null && reader.GetAttribute("k") is { } k && reader.GetAttribute("v") is { } v:
                    (tags ??= new(StringComparer.Ordinal))[k] = v;
                    break;
                case "nd" when refs is not null && reader.GetAttribute("ref") is { } r:
                    refs.Add(long.Parse(r, inv));
                    break;
            }
        }
        return data;

        double D(string name) => double.Parse(reader.GetAttribute(name) ?? throw new FormatException($"<{reader.Name}> without {name}"), inv);
    }

    /// <summary>A node, keeping the tags of whichever copy has them (a set printed twice, once without tags).</summary>
    private void AddNode(OsmNode node)
    {
        if (Nodes.TryGetValue(node.Id, out var had) && had.Tags.Count >= node.Tags.Count) return;
        Nodes[node.Id] = node;
    }
}
