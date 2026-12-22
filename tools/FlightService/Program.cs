using UnitSport.FlightService;
var ap = new List<Watched> { new("CYXU", 43.0356, -81.1539, 912), new("LSGG", 46.2381, 6.10895, 1411), new("LSZH", 47.4647, 8.54917, 1416) };
if (args is ["--extract", var file]) { var (n, k) = await ArchiveExtract.Run(Console.OpenStandardInput(), file, ap, 4, default); Console.WriteLine($"{n} files, {k} kept"); return n > 0 ? 0 : 1; }
return 2;
