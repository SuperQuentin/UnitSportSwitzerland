using System.Globalization;
using System.Text;
using UnitSport.Airports.Flights;
using UnitSport.Airports.Info;
using UnitSport.Terrain.Format;

// AirportVoice list <clips-to-record.tsv>   every clip the recorded weeks of flights need, and what they come to
// AirportVoice beeps <folder>               the same as tones in a folder, as a voice would fill it: for --airportvoice <folder>
// (tools/AirportVoice/render.py makes the real ones from the list, with a voice given to it)

CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
if (args.Length != 2 || args[0] is not ("list" or "beeps")) { Console.WriteLine("AirportVoice list <file.tsv> | beeps <folder>"); return 1; }

var clips = VoiceList.OfRecordedWeeks(typeof(VoiceList).Assembly);
if (args[0] == "beeps") SpokenBeeps.Write(args[1], clips);
else File.WriteAllText(args[1], ClipTable.Write(null, clips.Select(c => (c, SpokenCut.About(c)))), new UTF8Encoding(false));
foreach (var l in clips.GroupBy(c => c.Language))
    Console.WriteLine($"{l.Key,-8} {l.Count(),5} clips {l.Sum(SpokenCut.About),7:F0} s   {string.Join(", ", l.GroupBy(c => c.Kind).OrderBy(g => g.Key).Select(g => $"{g.Key} {g.Count()}"))}");
Console.WriteLine($"{"all",-8} {clips.Count,5} clips {clips.Sum(SpokenCut.About),7:F0} s");
return 0;
