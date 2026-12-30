using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using OverhaulCore;
using OverhaulCore.Planet;
using WorldLayout.Plan;

int sizeX = 800000, sizeZ = 400000;
string folder = args.Length > 0 ? args[0] : ".";
Directory.CreateDirectory(folder);
var seeds = args.Skip(1).Select(long.Parse).DefaultIfEmpty(1).ToArray();
// GAPS=n: how far apart continents are, on n seeds.
if (Environment.GetEnvironmentVariable("GAPS") is string gapSeeds)
{
    if (Environment.GetEnvironmentVariable("SIZE") is string gs) { sizeX = int.Parse(gs.Split('x')[0]); sizeZ = int.Parse(gs.Split('x')[1]); }
    var allPairs = new System.Collections.Generic.List<float>();
    var allSeen = new System.Collections.Generic.List<int>();
    var allCoast = new System.Collections.Generic.List<float>();
    var caps = new System.Collections.Generic.List<float>();
    var belts = new float[10];
    float ice = 0;
    var wide = new System.Collections.Generic.List<float>();
    var deep = new System.Collections.Generic.List<float>();
    double coastSeen = 0, coastAll = 0, narrowest = 1e9;
    int from = int.Parse(Environment.GetEnvironmentVariable("FROM") ?? "0");
    for (int n = 0; n < int.Parse(gapSeeds); n++)
    {
        var plan = Make(n + from < 3 ? n + from + 1 : 1 + (n + from) * 7919L);
        var pairs = plan.Gaps(out var coast);
        var widest = plan.Widest();
        wide.Add(widest.Ocean); deep.Add(widest.Interior);
        var polar = plan.Polar();
        caps.AddRange(polar.Gaps); ice += polar.Ice;
        for (int b = 0; b < 10; b++) belts[b] += polar.Belts[b];
        int seen = pairs.Count(p => p <= 1536);
        allPairs.AddRange(pairs); allSeen.Add(seen); allCoast.AddRange(coast);
        coastSeen += coast.Count(c => c <= 1536); coastAll += coast.Count;
        narrowest = Math.Min(narrowest, pairs.Min());
        if (n < 3) Console.WriteLine($"seed {plan.Seed}: {pairs.Count} neighbouring pairs, {seen} in sight, narrowest {pairs.Min():0}, median {pairs.OrderBy(p => p).ElementAt(pairs.Count / 2):0}");
    }
    Console.WriteLine($"polar ocean from ice to the nearest continent: {string.Join(" ", caps.OrderBy(c => c).Select(c => $"{c / 1000:0}k"))}; ice {ice / int.Parse(gapSeeds):P1} of the planet; land in ten belts north to south {string.Join(" ", belts.Select(b => $"{b / int.Parse(gapSeeds):P0}"))}");
    wide.Sort(); deep.Sort();
    Console.WriteLine($"widest open ocean: {wide[0] / 1000:0}k to {wide[^1] / 1000:0}k, median {wide[wide.Count / 2] / 1000:0}k; deepest interior: {deep[0] / 1000:0}k to {deep[^1] / 1000:0}k, median {deep[deep.Count / 2] / 1000:0}k");
    allPairs.Sort(); allCoast.Sort();
    Console.WriteLine($"{gapSeeds} worlds {sizeX}x{sizeZ}: pairs in sight per world average {allSeen.Average():0.0} (0 to {allSeen.Max()}; {string.Join(" ", Enumerable.Range(0, 6).Select(k => allSeen.Count(s => s == k)))}), neighbouring pairs {allPairs.Count / double.Parse(gapSeeds):0.0}, narrowest {narrowest:0}, pair median {allPairs[allPairs.Count / 2]:0}, quarter {allPairs[allPairs.Count / 4]:0}; from a coast to the next continent median {allCoast[allCoast.Count / 2]:0}; coast with another in sight {coastSeen / coastAll:P1}");
    return;
}
// CHECK=n: only test the rules every planet must keep, on n seeds.
if (Environment.GetEnvironmentVariable("CHECK") is string check)
{
    if (Environment.GetEnvironmentVariable("SIZE") is string cs) { sizeX = int.Parse(cs.Split('x')[0]); sizeZ = int.Parse(cs.Split('x')[1]); }
    int bad = 0;
    var wanted = new[] { LandType.Compact, LandType.Broken, LandType.Island, LandType.Archipelago, LandType.Polar };
    for (int n = 0; n < int.Parse(check); n++)
    {
        long seed = 1 + (n + int.Parse(Environment.GetEnvironmentVariable("FROM") ?? "0")) * 7919L;
        var plan = Make(seed);
        var counts = wanted.Select(t => plan.Landmasses.Count(l => l.Type == t && l.Area > 0)).ToArray();
        bool ok = counts.All(c => c >= 1) && (Environment.GetEnvironmentVariable("DRIFT") != null || counts.Sum() == PlanetPlan.Continents + 2) && plan.TouchingContinents().Count == 0 && Math.Abs(plan.LandShare() - plan.LandTarget) < 0.03;
        if (!ok) bad++;
        Console.WriteLine($"{(ok ? "ok " : "BAD")} seed {seed}: compact, broken, island, archipelago, polar = {string.Join(" ", counts)}, land {plan.LandShare():P1}, touching {plan.TouchingContinents().Count}, smallest {plan.Landmasses.Where(l => wanted.Contains(l.Type)).Min(l => l.Area) / 1e9:0.0}");
    }
    Console.WriteLine($"{bad} of {check} broke a rule");
    return;
}
// TIGHT=n: how much of the coast has another landmass close by, world by world, in percent within 8,000, 12,000 and 16,000 blocks.
if (Environment.GetEnvironmentVariable("TIGHT") is string tight)
{
    int from = int.Parse(Environment.GetEnvironmentVariable("FROM") ?? "1");
    for (int n = from; n < from + int.Parse(tight); n++)
    {
        var plan = Make(n);
        plan.Gaps(out var coast);
        string Share(float d) => $"{100.0 * coast.Count(c => c < d) / coast.Count:0.0}";
        Console.WriteLine($"{plan.Pattern} {n} {Share(8000)} {Share(12000)} {Share(16000)} land {100 * plan.LandShare():0.0}");
    }
    return;
}
// SWIRL=n: how clearly spirals swirl, on n seeds.
if (Environment.GetEnvironmentVariable("SWIRL") is string swirls)
{
    int from = int.Parse(Environment.GetEnvironmentVariable("FROM") ?? "1");
    for (int n = from; n < from + int.Parse(swirls); n++) Console.WriteLine($"{n} {Make(n).Swirl():0.000}");
    return;
}
bool all = Environment.GetEnvironmentVariable("ALL") == "1";
if (Environment.GetEnvironmentVariable("SIZE") is string s) { sizeX = int.Parse(s.Split('x')[0]); sizeZ = int.Parse(s.Split('x')[1]); }

foreach (long seed in seeds)
{
    var watch = Stopwatch.StartNew();
    var plan = Make(seed);
    long ms = watch.ElapsedMilliseconds;
    var sizes = plan.CountBySize();
    Console.WriteLine($"seed {seed}: {ms} ms, {plan.Cols}x{plan.Rows} cells of {plan.Cell}, land {plan.LandShare():P1}, continents {sizes[4]}, subcontinents {sizes[3]}, large islands {sizes[2]}, small islands {sizes[1]}, touching {string.Join(" ", plan.TouchingContinents())}");
    foreach (var l in plan.Landmasses)
        Console.WriteLine($"  {l.Id,2} {l.Type,-12} at {l.X / 1000,4}k {l.Z / 1000,4}k  area {l.Area / 1e9,6:0.0} (main {l.MainlandArea / 1e9:0.0}) billion m2, {l.Pieces} pieces, mountains {l.MountainShare:P0}");
    int w = 1568, h = (int)(1568L * sizeZ / sizeX);
    foreach (PlanetMapMode mode in Enum.GetValues<PlanetMapMode>())
    {
        if (!all && mode != PlanetMapMode.Land) continue;
        File.WriteAllBytes(Path.Combine(folder, $"{seed}-{mode}.png"), PngWriter.Encode(w, h, PlanetRenderer.Draw(plan, w, h, mode)));
    }
}

// DRIFT=0..1: made by continental drift, from the supercontinent (0) to the finished planet (1).
PlanetPlan Make(long seed) => new PlanetPlan(seed, sizeX, sizeZ, float.Parse(Environment.GetEnvironmentVariable("LAND") ?? "0.35", System.Globalization.CultureInfo.InvariantCulture),
    Environment.GetEnvironmentVariable("DRIFT") is string d ? float.Parse(d, System.Globalization.CultureInfo.InvariantCulture) : null,
    Environment.GetEnvironmentVariable("PATTERN") is string way ? Enum.Parse<DriftPattern>(way) : null,
    int.Parse(Environment.GetEnvironmentVariable("PLAN") ?? PlanetPlan.Version.ToString()));
