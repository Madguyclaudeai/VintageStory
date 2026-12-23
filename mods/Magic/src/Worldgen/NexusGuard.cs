using Magic.Ley;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.ServerMods;

namespace Magic.Worldgen
{
    /// <summary>Keeps the game's ponds, springs, rivulets and ruins out of nexuses, the way story locations do.</summary>
    class NexusGuard : IStructureProvider
    {
        readonly MagicWorldgen gen;

        public NexusGuard(MagicWorldgen gen) { this.gen = gen; }

        public IStructureLocation GetBlockingStructureAt(int x, int z, int category)
        {
            bool ponds = category == ModStdWorldGen.PondsHashCode;
            if (gen.Planner == null || !ponds && category != ModStdWorldGen.HotSpringsHashCode && category != ModStdWorldGen.RivuletsHashCode && category != ModStdWorldGen.StructuresHashCode) return null;
            // The game asks for the middle of a chunk; a pond can spread from there into the next one.
            double margin = ponds ? 44 : 20;
            const double widest = 80 + 44;
            foreach (var n in gen.Planner.NexusesBetween(x - widest, z - widest, x + widest, z + widest))
            {
                double r = n.Radius + margin;
                if ((n.X - x) * (n.X - x) + (n.Z - z) * (n.Z - z) > r * r || gen.FindSite(n)?.Blocked == true) continue;
                return new GeneratedStructure { Code = "magic-nexus", Location = new Cuboidi((int)(n.X - r), 0, (int)(n.Z - r), (int)(n.X + r), 1, (int)(n.Z + r)) };
            }
            return null;
        }
    }
}
