using System;
using System.Collections.Generic;
using OverhaulCore.Planet;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.ServerMods;
using Vintagestory.ServerMods.NoObf;
using WorldLayout.Plan;
using GameClimate = Vintagestory.API.Common.Climate;

namespace WorldLayout.Worldgen
{
    /// <summary>
    /// Picks the game's landforms by the plan instead of at random: mountains in the mountain ranges, hills around them,
    /// marshes only in wet lowlands, and flat ground under the sea. The game's island and lake landforms are left out, because
    /// they put water anywhere; the plan makes its own islands.
    /// </summary>
    public class LandformLayer : MapLayerBase
    {
        enum Kind { Flat, Hills, Mountain, Marsh, None }

        static readonly Dictionary<string, Kind> Known = new Dictionary<string, Kind>
        {
            ["realisticflatlands"] = Kind.Flat, ["needledflatlands"] = Kind.Flat, ["roughflatlands"] = Kind.Flat, ["roughlabyrinth"] = Kind.Flat,
            ["superflatrarebumps"] = Kind.Flat, ["veryflat"] = Kind.Flat, ["elevatedveryflat"] = Kind.Flat, ["flatmanybumps"] = Kind.Flat,
            ["veryflatmanybumps"] = Kind.Flat, ["above sealevel flat grasslands"] = Kind.Flat, ["smallsealevelplateus"] = Kind.Flat,

            ["steppedsinkholes"] = Kind.Hills, ["siberiansinkholes"] = Kind.Hills, ["supersmoothills"] = Kind.Hills, ["hillplateu"] = Kind.Hills,
            ["cliffy rolling hills"] = Kind.Hills, ["rollinghills"] = Kind.Hills, ["lowrollinghills"] = Kind.Hills, ["crbumplands"] = Kind.Hills,
            ["roundclifflandshilly"] = Kind.Hills, ["flathillvalley"] = Kind.Hills, ["mediumlandpillars"] = Kind.Hills,

            ["realisticmountains-ledged"] = Kind.Mountain, ["realisticmountains-quintupleledged"] = Kind.Mountain, ["Realistic mountains"] = Kind.Mountain,
            ["shallowmillionstepmountains"] = Kind.Mountain, ["mediummillionstepmountains"] = Kind.Mountain, ["tallmillionstepmountains"] = Kind.Mountain,
            ["cold mountain range"] = Kind.Mountain, ["humongous mountain, cavernless"] = Kind.Mountain, ["step mountains"] = Kind.Mountain,

            ["marsh"] = Kind.Marsh, ["bumpy marsh"] = Kind.Marsh, ["flatmarsh"] = Kind.Marsh, ["deathmarsh"] = Kind.Marsh,
            ["sparsecliffyswamplands"] = Kind.Marsh, ["densecliffyswamplands"] = Kind.Marsh,

            ["largeislands"] = Kind.None, ["islandchess"] = Kind.None, ["largelake"] = Kind.None, ["smallshallowislands"] = Kind.None,
            ["shallowislands"] = Kind.None, ["cliffislands"] = Kind.None, ["smallcliffislands"] = Kind.None, ["hillsflatsandislands"] = Kind.None,
            ["mediumseapillars"] = Kind.None, ["deep water step mountains"] = Kind.None, ["cold glaciers"] = Kind.None
        };

        readonly PlanetPlan plan;
        readonly float cell;
        readonly PlanNoise wobbleX, wobbleZ;
        readonly long seed;
        readonly LandformVariant[][] byKind = new LandformVariant[4][];
        readonly int seaBed, iceBed;

        public LandformLayer(PlanetPlan plan, ICoreServerAPI api, float landformScale) : base(plan.Seed)
        {
            this.plan = plan;
            seed = plan.Seed * 31 + 4;
            cell = TerraGenConfig.landformMapScale * landformScale * Math.Max(1, api.WorldManager.MapSizeY / 256f);
            wobbleX = new PlanNoise(plan.Seed, 40);
            wobbleZ = new PlanNoise(plan.Seed, 41);

            var lists = new List<LandformVariant>[4];
            for (int i = 0; i < 4; i++) lists[i] = new List<LandformVariant>();
            // GenMaps has just loaded these.
            foreach (var form in NoiseLandforms.landforms.Variants)
            {
                // Landforms of other mods count as hills, so they show up in most places.
                if (!Known.TryGetValue(form.Code.Path, out var kind)) kind = Kind.Hills;
                if (kind != Kind.None && form.Weight > 0) lists[(int)kind].Add(form);
                if (form.Code.Path == "veryflat") seaBed = form.index;
                if (form.Code.Path == "elevatedveryflat") iceBed = form.index;
            }
            for (int i = 0; i < 4; i++) byKind[i] = (lists[i].Count > 0 ? lists[i] : lists[0]).ToArray();
        }

        public override int[] GenLayer(int xCoord, int zCoord, int sizeX, int sizeZ)
        {
            var result = new int[sizeX * sizeZ];
            for (int z = 0; z < sizeZ; z++)
                for (int x = 0; x < sizeX; x++)
                    result[z * sizeX + x] = At(xCoord + x, zCoord + z);
            return result;
        }

        int At(int px, int pz)
        {
            int scale = TerraGenConfig.landformMapScale;
            var here = plan.At(px * (double)scale, pz * (double)scale);
            if (!here.IsLand) return seaBed;
            bool ice = here.Landmass > 0 && plan.Landmasses[here.Landmass - 1].Type == LandType.Polar;
            // Low ground right at the polar coast, so that none of it shows in front of the ice.
            if (ice && here.Shore < 120) return seaBed;

            // The game's patchwork of landforms, borders bent by noise.
            double wx = px + 15 * wobbleX.Fbm(px / 32.0, pz / 32.0, 2, 0.9f), wz = pz + 15 * wobbleZ.Fbm(px / 32.0, pz / 32.0, 2, 0.9f);
            int cx = (int)Math.Floor(wx / cell), cz = (int)Math.Floor(wz / cell);
            var mid = plan.At((cx + 0.5) * cell * scale, (cz + 0.5) * cell * scale);
            if (!mid.IsLand) mid = here;

            var kind = Pick(mid, PlanHash.Float(seed, cx, cz));
            if (ice && kind != Kind.Mountain) return iceBed;

            int rain = (int)(mid.Rain * 255);
            int temp = GameClimate.GetScaledAdjustedTemperature(Math.Clamp(GameClimate.DescaleTemperature(Math.Clamp(mid.Temperature, -20, 40)), 0, 255), 0);
            var form = Choose(byKind[(int)kind], PlanHash.Float(seed + 1, cx, cz), temp, rain);
            if (form.Mutations != null && form.Mutations.Length > 0)
            {
                float chance = PlanHash.Float(seed + 2, px / 2, pz / 2);
                foreach (var m in form.Mutations)
                {
                    if (!Fits(m, temp, rain)) continue;
                    chance -= m.Chance;
                    if (chance <= 0) return m.index;
                }
            }
            return form.index;
        }

        static Kind Pick(in PlanetSpot p, float random)
        {
            float mountain = PlanetPlan.Smooth(0.40f, 0.56f, p.Mountain);
            if (random < mountain) return Kind.Mountain;
            random = (random - mountain) / (1 - mountain);
            float marsh = 0.22f * PlanetPlan.Smooth(0.6f, 0.85f, p.Rain) * (1 - PlanetPlan.Smooth(0.1f, 0.3f, p.Mountain)) * PlanetPlan.Smooth(-6, 2, p.Temperature);
            if (random < marsh) return Kind.Marsh;
            random = (random - marsh) / (1 - marsh);
            return random < 0.38f + 0.6f * PlanetPlan.Smooth(0.12f, 0.40f, p.Mountain) ? Kind.Hills : Kind.Flat;
        }

        static bool Fits(LandformVariant form, int temp, int rain)
            => !form.UseClimateMap || (rain >= form.MinRain && rain <= form.MaxRain && temp >= form.MinTemp && temp <= form.MaxTemp);

        static LandformVariant Choose(LandformVariant[] forms, float random, int temp, int rain)
        {
            double sum = 0;
            foreach (var f in forms) if (Fits(f, temp, rain)) sum += f.Weight;
            double left = sum * random;
            foreach (var f in forms)
            {
                if (!Fits(f, temp, rain)) continue;
                left -= f.Weight;
                if (left <= 0) return f;
            }
            return forms[0];
        }
    }
}
