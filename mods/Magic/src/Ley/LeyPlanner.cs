using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;

namespace Magic.Ley
{
    /// <summary>What the leylines give at one place.</summary>
    public struct LeyReading
    {
        /// <summary>The strongest line within reach, or null.</summary>
        public LeyLine Line;
        /// <summary>Blocks to that line, and the place along it.</summary>
        public double Distance, At;
        /// <summary>The nexus whose influence reaches this place, or null.</summary>
        public Nexus Nexus;
        /// <summary>0 to 1.</summary>
        public double Magic;
        /// <summary>Energy per hour that could be drawn right here.</summary>
        public double PowerPerHour;
        /// <summary>That energy comes from the nexus rather than from the line.</summary>
        public bool FromNexus;
    }

    /// <summary>
    /// Works out every leyline and nexus from the world seed alone, for any place in the world and in any order. The world
    /// is divided into large cells with one planned nexus each; the lines that meet there run far enough to cross lines of
    /// the neighbouring cells, which makes further, minor nexuses.
    /// </summary>
    public class LeyPlanner
    {
        /// <summary>Beyond this a line can't be felt.</summary>
        public const double LineReach = 48;
        /// <summary>Two nexuses are never closer than this.</summary>
        internal const double MinNexusSpacing = 280;

        readonly long seed;
        readonly double cell, maxHalf, minHalf;
        readonly MagicConfig config;
        readonly ConcurrentDictionary<(int, int), Cell> cells = new ConcurrentDictionary<(int, int), Cell>();
        readonly ConcurrentDictionary<(int, int), List<Nexus>> crossings = new ConcurrentDictionary<(int, int), List<Nexus>>();
        readonly ConcurrentDictionary<(int, int), List<Nexus>> nexuses = new ConcurrentDictionary<(int, int), List<Nexus>>();

        class Cell { public Nexus Nexus; public LeyLine[] Lines; }

        public LeyPlanner(long worldSeed, MagicConfig config)
        {
            seed = worldSeed * 31 + 0x1E71;
            this.config = config;
            cell = Math.Max(800, Math.Min(20000, config.NexusSpacing));
            // A line may only reach the cells next to its own, so three by three cells hold everything that matters at a place.
            maxHalf = cell * 1.05;
            minHalf = cell * 0.55;
        }

        int CellOf(double v) => (int)Math.Floor(v / cell);

        Cell GetCell(int i, int j) => cells.GetOrAdd((i, j), k => MakeCell(k.Item1, k.Item2));

        Cell MakeCell(int i, int j)
        {
            var rand = new Hash(seed, i, j, 1);
            double x = (i + rand.Range(0.15, 0.85)) * cell, z = (j + rand.Range(0.15, 0.85)) * cell;
            double roll = rand.Next() * 100;
            NexusTier tier = roll < config.OverloadedPercent ? NexusTier.Overloaded
                : roll < config.OverloadedPercent + config.GreatPercent ? NexusTier.Great
                : roll < config.OverloadedPercent + config.GreatPercent + config.MajorPercent ? NexusTier.Major
                : NexusTier.Minor;
            int count = tier == NexusTier.Overloaded ? Aspects.Count : tier == NexusTier.Great ? 4 : tier == NexusTier.Major ? 3 : 2;

            var aspects = Enumerable.Range(0, Aspects.Count).ToArray();
            for (int n = aspects.Length - 1; n > 0; n--)
            {
                int m = rand.Int(n + 1);
                (aspects[n], aspects[m]) = (aspects[m], aspects[n]);
            }

            double start = rand.Range(0, Math.PI);
            var lines = new LeyLine[count];
            for (int n = 0; n < count; n++)
            {
                double heading = start + (n + rand.Range(-0.22, 0.22)) * Math.PI / count;
                lines[n] = new LeyLine(new Hash(seed, i, j, 100 + n).Long(), aspects[n], x, z, heading,
                    rand.Range(minHalf, maxHalf), rand.Range(minHalf, maxHalf), rand.Range(0.25, 0.6), new Hash(seed, i, j, 200 + n));
            }
            var nexus = new Nexus(new Hash(seed, i, j, 2).Long(), x, z, tier, lines.Select(l => (l.Aspect, l.Strength(l.Anchor))));
            return new Cell { Nexus = nexus, Lines = lines };
        }

        /// <summary>The line with this id that passes near a place, or null.</summary>
        public LeyLine Find(long lineId, double x, double z, double range = 64) => LinesTouching(x - range, z - range, x + range, z + range).FirstOrDefault(l => l.Id == lineId);

        /// <summary>Whether a line can run this way without leaving the cells in which it is looked for.</summary>
        public bool Allows(LeyLine line)
        {
            int i = CellOf(line.X[line.Anchor]), j = CellOf(line.Z[line.Anchor]);
            return CellOf(line.MinX) >= i - 1 && CellOf(line.MaxX) <= i + 1 && CellOf(line.MinZ) >= j - 1 && CellOf(line.MaxZ) <= j + 1;
        }

        /// <summary>Puts a changed line in the place of the one with the same id. The nexus it belongs to stays as it is.</summary>
        public void Replace(LeyLine line)
        {
            int i = CellOf(line.X[line.Anchor]), j = CellOf(line.Z[line.Anchor]);
            var old = GetCell(i, j);
            cells[(i, j)] = new Cell { Nexus = old.Nexus, Lines = old.Lines.Select(l => l.Id == line.Id ? line : l).ToArray() };
            Forget();
        }

        /// <summary>Works out all crossings again when they are next asked for.</summary>
        public void Forget()
        {
            crossings.Clear();
            nexuses.Clear();
        }

        /// <summary>The line of a planned nexus, by the nexus's place and the line's id. For changes read from the savegame.</summary>
        public LeyLine Own(double anchorX, double anchorZ, long lineId) => GetCell(CellOf(anchorX), CellOf(anchorZ)).Lines.FirstOrDefault(l => l.Id == lineId);

        IEnumerable<LeyLine> LinesAround(int i, int j)
        {
            for (int a = i - 1; a <= i + 1; a++)
                for (int b = j - 1; b <= j + 1; b++)
                    foreach (var line in GetCell(a, b).Lines) yield return line;
        }

        /// <summary>Every place in this cell where lines of different nexuses cross, too close to others or not.</summary>
        List<Nexus> Crossings(int i, int j) => crossings.GetOrAdd((i, j), k =>
        {
            var found = new List<Nexus>();
            var lines = LinesAround(k.Item1, k.Item2).ToArray();
            for (int a = 0; a < lines.Length; a++)
                for (int b = a + 1; b < lines.Length; b++)
                {
                    LeyLine la = lines[a], lb = lines[b];
                    // Equal energies pass through each other quietly.
                    if (la.Aspect == lb.Aspect) continue;
                    bool kin = la.X[la.Anchor] == lb.X[lb.Anchor] && la.Z[la.Anchor] == lb.Z[lb.Anchor];
                    LeyLine.Cross(la, lb, (x, z, atA, atB) =>
                    {
                        if (CellOf(x) != k.Item1 || CellOf(z) != k.Item2) return;
                        bool made = la.Moved(atA) || lb.Moved(atB);
                        // Lines of one nexus already meet there, and only again if players bend them.
                        if (kin && !made) return;
                        double sa = la.Strength(atA), sb = lb.Strength(atB);
                        if (Math.Min(sa, sb) < 0.12) return;   // too faint to collide
                        long id = new Hash(la.Id ^ lb.Id, (long)Math.Floor(x), (long)Math.Floor(z)).Long();
                        found.Add(new Nexus(id, x, z, NexusTier.Minor, new[] { (la.Aspect, sa), (lb.Aspect, sb) }, made));
                    });
                }
            return found;
        });

        /// <summary>All nexuses in one cell.</summary>
        List<Nexus> NexusesIn(int i, int j) => nexuses.GetOrAdd((i, j), k =>
        {
            var rivals = new List<Nexus>();
            var planned = new List<Nexus>();
            for (int a = k.Item1 - 1; a <= k.Item1 + 1; a++)
                for (int b = k.Item2 - 1; b <= k.Item2 + 1; b++)
                {
                    planned.Add(GetCell(a, b).Nexus);
                    rivals.AddRange(Crossings(a, b));
                }
            var result = new List<Nexus> { GetCell(k.Item1, k.Item2).Nexus };
            foreach (var n in Crossings(k.Item1, k.Item2))
            {
                // Of crossings close together one becomes a nexus. What players make never takes the place of one that was there.
                if (planned.Any(p => Near(p, n)) || rivals.Any(r => r.Made == n.Made && r.Id < n.Id && Near(r, n))) continue;
                if (n.Made && rivals.Any(r => !r.Made && Near(r, n) && Stands(r))) continue;
                result.Add(n);
            }
            return result;
        });

        /// <summary>Whether a crossing that players had no hand in is a nexus.</summary>
        bool Stands(Nexus n)
        {
            for (int a = CellOf(n.X) - 1; a <= CellOf(n.X) + 1; a++)
                for (int b = CellOf(n.Z) - 1; b <= CellOf(n.Z) + 1; b++)
                    if (Near(GetCell(a, b).Nexus, n) || Crossings(a, b).Any(r => !r.Made && r.Id < n.Id && Near(r, n))) return false;
            return true;
        }

        /// <summary>Places where players crossed lines, whether a nexus came of it or not.</summary>
        public IEnumerable<Nexus> MadeCrossings(double x1, double z1, double x2, double z2)
        {
            for (int i = CellOf(x1); i <= CellOf(x2); i++)
                for (int j = CellOf(z1); j <= CellOf(z2); j++)
                    foreach (var n in Crossings(i, j))
                        if (n.Made && n.X >= x1 && n.X <= x2 && n.Z >= z1 && n.Z <= z2) yield return n;
        }

        static bool Near(Nexus a, Nexus b) => (a.X - b.X) * (a.X - b.X) + (a.Z - b.Z) * (a.Z - b.Z) < MinNexusSpacing * MinNexusSpacing;

        /// <summary>Nexuses with their centre in this area.</summary>
        public IEnumerable<Nexus> NexusesBetween(double x1, double z1, double x2, double z2)
        {
            for (int i = CellOf(x1); i <= CellOf(x2); i++)
                for (int j = CellOf(z1); j <= CellOf(z2); j++)
                    foreach (var n in NexusesIn(i, j))
                        if (n.X >= x1 && n.X <= x2 && n.Z >= z1 && n.Z <= z2) yield return n;
        }

        /// <summary>Lines that pass through or near this area.</summary>
        public List<LeyLine> LinesTouching(double x1, double z1, double x2, double z2)
        {
            var found = new List<LeyLine>();
            for (int i = CellOf(x1) - 1; i <= CellOf(x2) + 1; i++)
                for (int j = CellOf(z1) - 1; j <= CellOf(z2) + 1; j++)
                    foreach (var line in GetCell(i, j).Lines)
                        if (line.Touches(x1, z1, x2, z2)) found.Add(line);
            return found;
        }

        public LeyReading Read(double x, double z)
        {
            const double r = LineReach;
            const double widest = 150;   // twice the radius of the largest nexus
            return Read(x, z, LinesTouching(x - r, z - r, x + r, z + r), NexusesBetween(x - widest, z - widest, x + widest, z + widest));
        }

        /// <summary>The same with the lines and nexuses of the area already looked up.</summary>
        public LeyReading Read(double x, double z, List<LeyLine> lines, IEnumerable<Nexus> near)
        {
            var reading = new LeyReading { Distance = LineReach };
            double best = 0;
            foreach (var line in lines)
            {
                if (!line.Closest(x, z, LineReach, out double d, out double at)) continue;
                double fade = 1 - d / LineReach;
                double felt = line.Strength(at) * fade * fade;
                if (felt <= best) continue;
                best = felt;
                reading.Line = line; reading.Distance = d; reading.At = at;
            }
            double nexusInfluence = 0;
            foreach (var n in near)
            {
                double f = n.Influence(x, z);
                if (f <= nexusInfluence) continue;
                nexusInfluence = f;
                reading.Nexus = n;
            }
            // A bare line reaches about a third; a nexus fills the rest by its tier.
            double nexusMagic = reading.Nexus == null ? 0 : nexusInfluence * (0.6 + 0.4 * (int)reading.Nexus.Tier / 3.0);
            reading.Magic = Math.Min(1, Math.Max(best * 0.35, nexusMagic));
            double linePower = best * config.LinePowerPerHour;
            double nexusPower = reading.Nexus == null ? 0 : nexusInfluence * NexusPower(reading.Nexus);
            reading.PowerPerHour = Math.Max(linePower, nexusPower);
            reading.FromNexus = nexusPower > linePower;
            return reading;
        }

        /// <summary>Energy per hour in the middle of a nexus: its lines together, and more than their sum the more collide. Even faint lines make a nexus better than a bare line.</summary>
        public double NexusPower(Nexus n) => Math.Max(n.LineStrength, 0.6 * n.Aspects.Length) * config.LinePowerPerHour * (1 + 0.5 * (n.Aspects.Length - 1));
    }
}
