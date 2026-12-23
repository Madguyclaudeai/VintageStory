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
// CHECK=n: only test the rules every planet must keep, on n seeds.
if (Environment.GetEnvironmentVariable("CHECK") is string check)
{
    if (Environment.GetEnvironmentVariable("SIZE") is string cs) { sizeX = int.Parse(cs.Split('x')[0]); sizeZ = int.Parse(cs.Split('x')[1]); }
    int bad = 0;
    var wanted = new[] { LandType.Compact, LandType.Broken, LandType.Island, LandType.Archipelago, LandType.Polar };
    for (int n = 0; n < int.Parse(check); n++)
    {
        long seed = 1 + (n + int.Parse(Environment.GetEnvironmentVariable("FROM") ?? "0")) * 7919L;
        var plan = new PlanetPlan(seed, sizeX, sizeZ);
        var counts = wanted.Select(t => plan.Landmasses.Count(l => l.Type == t && l.Area > 0)).ToArray();
        bool ok = counts.All(c => c >= 2) && plan.TouchingContinents().Count == 0 && Math.Abs(plan.LandShare() - 0.5) < 0.03;
        if (!ok) bad++;
        Console.WriteLine($"{(ok ? "ok " : "BAD")} seed {seed}: compact, broken, island, archipelago, polar = {string.Join(" ", counts)}, land {plan.LandShare():P1}, touching {plan.TouchingContinents().Count}, smallest {plan.Landmasses.Where(l => wanted.Contains(l.Type)).Min(l => l.Area) / 1e9:0.0}");
    }
    Console.WriteLine($"{bad} of {check} broke a rule");
    return;
}
bool all = Environment.GetEnvironmentVariable("ALL") == "1";
if (Environment.GetEnvironmentVariable("SIZE") is string s) { sizeX = int.Parse(s.Split('x')[0]); sizeZ = int.Parse(s.Split('x')[1]); }

foreach (long seed in seeds)
{
    var watch = Stopwatch.StartNew();
    var plan = new PlanetPlan(seed, sizeX, sizeZ);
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
