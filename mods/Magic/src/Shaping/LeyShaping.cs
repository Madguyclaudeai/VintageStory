using System;
using System.Collections.Generic;
using System.Linq;
using Magic.Creatures;
using Magic.Energy;
using Magic.Ley;
using Magic.Worldgen;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.API.Util;

namespace Magic.Shaping
{
    /// <summary>
    /// Lets players change leylines: pull them aside, make them stronger, and cross them into new nexuses. Also the repair of
    /// overloaded nexuses. Moves the crystal veins in the land to match. Server only.
    /// </summary>
    public class LeyShaping : ModSystem
    {
        const int Cs = GlobalConstants.ChunkSize;
        const string ChangesKey = "magic:leychanges", NewKey = "magic:newnexuses";
        /// <summary>A line can't be moved closer to its own nexus than this.</summary>
        const double FreeOfNexus = 160;
        internal const double BoostStep = 0.15;
        internal const int BoostCrystals = 4, NewNexusRadius = 24;
        internal const double GrowthPerDay = 1.5;
        const int GrownAtOnce = 3;
        /// <summary>Days until the landscape of a new nexus has reached its full size.</summary>
        internal static double GrowthDays => (NewNexusRadius - GrownAtOnce) / GrowthPerDay;

        ICoreServerAPI sapi;
        MagicModSystem magic;
        MagicWorldgen gen;
        List<LeyChange> changes = new List<LeyChange>();
        List<NewNexus> born = new List<NewNexus>();

        public override bool ShouldLoad(EnumAppSide side) => side == EnumAppSide.Server;

        public override void StartServerSide(ICoreServerAPI api)
        {
            sapi = api;
            magic = api.ModLoader.GetModSystem<MagicModSystem>();
            gen = api.ModLoader.GetModSystem<MagicWorldgen>();
            // After MagicWorldgen, which makes the plan in the same event and loads first.
            api.Event.SaveGameLoaded += () =>
            {
                var save = api.WorldManager.SaveGame;
                if (save.GetData(ChangesKey) is byte[] a) changes = SerializerUtil.Deserialize<List<LeyChange>>(a);
                if (save.GetData(NewKey) is byte[] b) born = SerializerUtil.Deserialize<List<NewNexus>>(b);
                Replay(gen.Planner);
                if (changes.Count > 0) Mod.Logger.Notification("Players changed leylines {0} times in this world; {1} new nexuses are growing", changes.Count, born.Count);
            };
            api.Event.GameWorldSave += () =>
            {
                api.WorldManager.SaveGame.StoreData(ChangesKey, SerializerUtil.Serialize(changes));
                api.WorldManager.SaveGame.StoreData(NewKey, SerializerUtil.Serialize(born));
            };
            api.Event.RegisterGameTickListener(_ => Spread(), 10000);
        }

        /// <summary>Does everything players did to the lines again, on a fresh plan.</summary>
        public void Replay(LeyPlanner planner)
        {
            foreach (var change in changes)
            {
                var line = planner.Own(change.AnchorX, change.AnchorZ, change.LineId);
                // Lines are other lines if somebody changed the worldgen settings.
                if (line != null) planner.Replace(change.Apply(line));
            }
        }

        // ---- Lines

        /// <summary>The strongest line within reach of a place, that isn't fixed there by its nexus.</summary>
        public LeyLine LineAt(double x, double z, double range, out double at)
        {
            at = 0;
            LeyLine best = null;
            double felt = 0.06;
            foreach (var line in gen.Planner.LinesTouching(x - range, z - range, x + range, z + range))
                if (line.Closest(x, z, range, out _, out double a) && line.Strength(a) > felt) { best = line; at = a; felt = line.Strength(a); }
            return best;
        }

        /// <summary>Refined crystals it takes to pull a line this far.</summary>
        public static int BendCost(double distance) => Math.Max(2, 2 * (int)Math.Ceiling(distance / 16));

        /// <summary>Pulls a line from one place to another. Returns the lang code of what is wrong, or null. <paramref name="made"/> is a nexus that came of it; <paramref name="crowded"/> when lines crossed too close to another one.</summary>
        public string Bend(IServerPlayer player, LeyLine line, double at, double toX, double toZ, out Nexus made, out bool crowded, bool pay = true)
        {
            made = null;
            crowded = false;
            line.PointAt(at, out double x, out double z);
            double dx = toX - x, dz = toZ - z, distance = Math.Sqrt(dx * dx + dz * dz);
            if (!magic.Config.LineShaping) return "magic:shape-off";
            if (distance > magic.Config.BendReach) return "magic:shape-toofar";
            if (distance < 3) return "magic:shape-tooclose";
            if (Math.Abs(at - line.Anchor) * LeyLine.Step < FreeOfNexus) return "magic:shape-fixed";
            var change = LeyChange.On(line, at);
            change.Dx = dx; change.Dz = dz;
            var bent = change.Apply(line);
            if (!gen.Planner.Allows(bent)) return "magic:shape-toofar";
            int from = Math.Max(0, (int)Math.Floor(at - change.Reach)), to = Math.Min(line.Segments, (int)Math.Ceiling(at + change.Reach));
            if (!Free(player, line, from, to) || !Free(player, bent, from, to)) return "magic:shape-claimed";
            if (pay && !Crystals.Take(player, line.Aspect, BendCost(distance))) return "magic:shape-toofew";
            made = Change(change, line, bent, from, to, out crowded);
            return null;
        }

        /// <summary>Feeds a stretch of a line, so it gives more from now on. Returns the lang code of what is wrong, or null.</summary>
        public string Strengthen(IServerPlayer player, LeyLine line, double at, bool pay = true)
        {
            if (!magic.Config.LineShaping) return "magic:shape-off";
            if (line.Strength(at) > 0.98) return "magic:shape-strongest";
            var change = LeyChange.On(line, at);
            change.Boost = BoostStep;
            var stronger = change.Apply(line);
            int from = Math.Max(0, (int)at - 16), to = Math.Min(line.Segments, (int)at + 17);
            if (!Free(player, line, from, to)) return "magic:shape-claimed";
            if (pay && !Crystals.Take(player, line.Aspect, BoostCrystals)) return "magic:shape-toofew";
            Change(change, line, stronger, from, to, out _);
            return null;
        }

        /// <summary>
        /// Whether a place belongs to a player or group who doesn't let this player build. Traders and story places have claims
        /// too, but no owner: they don't stop a line, it only leaves no trace in them.
        /// </summary>
        bool IsOthers(IServerPlayer player, BlockPos pos)
            => sapi.World.Claims.Get(pos)?.Any(c => HasOwner(c) && c.TestPlayerAccess(player, EnumBlockAccessFlags.BuildOrBreak) == EnumPlayerAccessResult.Denied) == true;

        static bool HasOwner(LandClaim claim) => !string.IsNullOrEmpty(claim.OwnedByPlayerUid) || claim.OwnedByPlayerGroupUid > 0;

        /// <summary>Nobody else's land lies on this stretch.</summary>
        bool Free(IServerPlayer player, LeyLine line, int from, int to)
        {
            if (player == null) return true;
            for (double at = from; at <= to; at += 0.25)
            {
                line.PointAt(at, out double x, out double z);
                var pos = new BlockPos((int)x, 0, (int)z, 0);
                pos.Y = Math.Max(2, (sapi.World.BlockAccessor.GetMapChunkAtBlockPos(pos) == null ? sapi.World.SeaLevel : sapi.World.BlockAccessor.GetTerrainMapheightAt(pos)) - (int)line.Depth(at));
                if (IsOthers(player, pos)) return false;
            }
            return true;
        }

        Nexus Change(LeyChange change, LeyLine old, LeyLine now, int from, int to, out bool crowded)
        {
            const double around = 300;
            double x1 = double.MaxValue, z1 = double.MaxValue, x2 = double.MinValue, z2 = double.MinValue;
            var columns = new HashSet<(int, int)>();
            foreach (var line in new[] { old, now })
                for (double at = from; at <= to; at += 0.25)
                {
                    line.PointAt(at, out double x, out double z);
                    x1 = Math.Min(x1, x); x2 = Math.Max(x2, x); z1 = Math.Min(z1, z); z2 = Math.Max(z2, z);
                    for (int i = -1; i <= 1; i++) for (int j = -1; j <= 1; j++) columns.Add(((int)Math.Floor((x + i * 4) / Cs), (int)Math.Floor((z + j * 4) / Cs)));
                }
            List<Nexus> Here() => gen.Planner.NexusesBetween(x1 - around, z1 - around, x2 + around, z2 + around).ToList();
            List<Nexus> Crossed() => gen.Planner.MadeCrossings(x1, z1, x2, z2).ToList();
            var before = Here();
            var crossedBefore = Crossed();

            changes.Add(change);
            gen.Planner.Replace(now);
            // A worldgen thread may have been working out crossings with the old line just now.
            sapi.Event.RegisterCallback(_ => { gen.Planner.Forget(); MeasureTaps(); }, 3000);

            Nexus made = null;
            var fresh = new List<Nexus>();
            // The one the player was after first.
            now.PointAt(change.At, out double px, out double pz);
            foreach (var n in Here().Where(n => !before.Any(b => b.Id == n.Id)).OrderBy(n => Sq(n.X - px) + Sq(n.Z - pz)))
            {
                // A crossing that only moved a little keeps its landscape where that is.
                if (before.Any(b => b.Tier == NexusTier.Minor && Sq(b.X - n.X) + Sq(b.Z - n.Z) < 100)) continue;
                made ??= n;
                fresh.Add(n);
            }
            crowded = made == null && Crossed().Any(c => !crossedBefore.Any(b => b.Id == c.Id));
            MeasureTaps();

            // In land nobody has seen yet, the generator builds the whole nexus. Elsewhere it has to grow.
            int waiting = fresh.Count;
            if (waiting == 0) MoveVeins();
            foreach (var n in fresh)
            {
                int cx = (int)Math.Floor(n.X / Cs), cz = (int)Math.Floor(n.Z / Cs);
                // The game only looks in the savegame, where new land arrives later.
                bool loaded = sapi.World.BlockAccessor.GetMapChunk(cx, cz) != null;
                sapi.WorldManager.TestMapChunkExists(cx, cz, exists => sapi.Event.EnqueueMainThreadTask(() =>
                {
                    if (loaded || exists)
                    {
                        gen.NoLandmark(n);
                        born.Add(new NewNexus { Id = n.Id, X = n.X, Z = n.Z, Day = sapi.World.Calendar.TotalDays });
                    }
                    if (--waiting == 0) MoveVeins();
                }, "magic-newnexus"));
            }
            return made;

            void MoveVeins()
            {
                foreach (var (cx, cz) in columns)
                    sapi.WorldManager.LoadChunkColumnPriority(cx, cz, new ChunkLoadOptions { OnLoaded = () => MoveVein(cx, cz, old, now, from, to) });
            }
        }

        static double Sq(double v) => v * v;

        void MeasureTaps()
        {
            foreach (var tap in sapi.ModLoader.GetModSystem<LeyNetworks>().Loaded.ToList()) tap.MeasureAgain();
        }

        /// <summary>Makes one chunk column's crystal follow the line's new path. The old vein stays behind as spent crystal, which any pickaxe breaks.</summary>
        void MoveVein(int cx, int cz, LeyLine old, LeyLine now, int from, int to)
        {
            var acc = sapi.World.BlockAccessor;
            var mapChunk = acc.GetMapChunk(cx, cz);
            var blocks = gen.Blocks;
            if (mapChunk == null || blocks == null) return;
            ushort[] terrain = mapChunk.WorldGenTerrainHeightMap;
            int spent = sapi.World.GetBlock(new AssetLocation("magic:spentcrystal")).Id, height = sapi.WorldManager.MapSizeY;
            var near = gen.Planner.NexusesBetween(cx * Cs - 80, cz * Cs - 80, (cx + 1) * Cs + 80, (cz + 1) * Cs + 80).ToList();
            var pos = new BlockPos(0);
            for (int lz = 0; lz < Cs; lz++)
                for (int lx = 0; lx < Cs; lx++)
                {
                    int x = cx * Cs + lx, z = cz * Cs + lz;
                    // Landmarks are not part of the vein.
                    if (near.Any(n => Sq(n.X - x) + Sq(n.Z - z) < Sq(n.Radius) && gen.FindSite(n)?.Blocked == false)) continue;
                    bool was = Span(old, out int a1, out int a2, out _), here = Span(now, out int b1, out int b2, out double at);
                    if (!was && !here) continue;
                    pos.Set(x, was ? a2 : b2, z);
                    if (sapi.World.Claims.Get(pos)?.Any(c => !HasOwner(c)) == true) continue;
                    if (was)
                        // A little more, because the ground may have changed since the vein was made.
                        for (int y = Math.Max(2, a1 - 3); y <= Math.Min(height - 2, a2 + 3); y++)
                        {
                            if (here && y >= b1 && y <= b2) continue;
                            pos.Set(x, y, z);
                            if (IsVein(acc.GetBlock(pos).Id)) acc.SetBlock(spent, pos);
                        }
                    if (!here) continue;
                    for (int y = b1; y <= Math.Min(b2, terrain[lz * Cs + lx]); y++)
                    {
                        pos.Set(x, y, z);
                        if (!blocks.IsNatural[acc.GetBlock(pos).Id]) continue;
                        bool open = acc.GetBlock(pos.UpCopy()).Id == 0;
                        acc.SetBlock(blocks.Crystal(now.Aspect, open && Hash.At(now.Id, x, y, z) < 0.09), pos);
                    }

                    bool Span(LeyLine line, out int y1, out int y2, out double place)
                    {
                        y1 = y2 = 0;
                        if (!line.Closest(x + 0.5, z + 0.5, 4, out double d, out place) || place < from || place > to) return false;
                        double strength = line.Strength(place), radius = MagicWorldgen.VeinRadius(strength);
                        if (strength < 0.06 || d > radius) return false;
                        var rand = new Hash(line.Id, x, z);
                        MagicWorldgen.VeinSpan(terrain, lx, lz, line.Depth(place), Math.Sqrt(radius * radius - d * d), ref rand, height, out y1, out y2);
                        return true;
                    }
                }

            bool IsVein(int id) => id == blocks.Crystal(old.Aspect, false) || id == blocks.Crystal(old.Aspect, true);
        }

        // ---- New nexuses

        /// <summary>The heart of a new nexus appears once its land is loaded; its soil and plants spread a little every day.</summary>
        public void Spread()
        {
            var blocks = gen.Blocks;
            if (blocks == null || gen.Planner == null) return;
            var acc = sapi.World.BlockAccessor;
            foreach (var spot in born.ToList())
            {
                int cx = (int)Math.Floor(spot.X), cz = (int)Math.Floor(spot.Z);
                if (acc.GetMapChunk(cx / Cs, cz / Cs) == null) continue;
                var nexus = gen.Planner.NexusesBetween(spot.X - 1, spot.Z - 1, spot.X + 1, spot.Z + 1).FirstOrDefault(n => n.Id == spot.Id);
                // Somebody bent the lines apart again.
                if (nexus == null) { born.Remove(spot); continue; }
                int reach = Math.Min(NewNexusRadius, (int)(GrownAtOnce + GrowthPerDay * (sapi.World.Calendar.TotalDays - spot.Day)));
                if (reach <= spot.Grown) continue;
                if (!spot.HasHeart) spot.HasHeart = Heart(nexus);
                if (spot.Palette == null)
                {
                    var middle = new BlockPos(cx, 0, cz, 0);
                    middle.Y = acc.GetTerrainMapheightAt(middle);
                    var climate = acc.GetClimateAt(middle, EnumGetClimateMode.WorldGenValues);
                    spot.Palette = Palettes.For(climate?.Temperature ?? 10, climate?.Rainfall ?? 0.5f, false);
                }
                bool all = true;
                for (int dx = -reach; dx <= reach; dx++)
                    for (int dz = -reach; dz <= reach; dz++)
                    {
                        double d = Math.Sqrt(dx * dx + dz * dz);
                        if (d > reach || d <= spot.Grown) continue;
                        var pos = new BlockPos(cx + dx, 0, cz + dz, 0);
                        if (acc.GetMapChunkAtBlockPos(pos) == null) { all = false; continue; }
                        pos.Y = acc.GetTerrainMapheightAt(pos);
                        if (sapi.World.Claims.Get(pos)?.Length > 0) continue;
                        Sprout(nexus, spot, pos, d);
                    }
                if (all) spot.Grown = reach;
                if (spot.Grown >= NewNexusRadius) born.Remove(spot);
            }
        }

        /// <summary>Puts the heart in the middle, or as close to it as there is room.</summary>
        bool Heart(Nexus nexus)
        {
            var acc = sapi.World.BlockAccessor;
            const int search = 5;
            var spots = Enumerable.Range(-search, 2 * search + 1).SelectMany(dx => Enumerable.Range(-search, 2 * search + 1).Select(dz => (dx, dz))).OrderBy(o => o.dx * o.dx + o.dz * o.dz);
            foreach (var (dx, dz) in spots)
            {
                var ground = new BlockPos((int)Math.Floor(nexus.X) + dx, 0, (int)Math.Floor(nexus.Z) + dz, 0);
                if (acc.GetMapChunkAtBlockPos(ground) == null) continue;
                ground.Y = acc.GetTerrainMapheightAt(ground);
                var above = ground.UpCopy();
                int under = acc.GetBlock(ground).Id;
                if (!gen.Blocks.IsNatural[under] && !gen.Blocks.IsCrystal[under] || !Clear(above) || sapi.World.Claims.Get(ground)?.Length > 0) continue;
                acc.SetBlock(gen.Blocks.Crystal(nexus.Aspects[0], false), ground);
                acc.SetBlock(gen.Blocks.Heart(nexus.Tier), above);
                return true;
            }
            return false;
        }

        /// <summary>Only air, grass and the like, and no water.</summary>
        bool Clear(BlockPos pos) => sapi.World.BlockAccessor.GetBlock(pos).Replaceable >= 6000 && sapi.World.BlockAccessor.GetBlock(pos, BlockLayersAccess.Fluid).Id == 0;

        void Sprout(Nexus nexus, NewNexus spot, BlockPos ground, double d)
        {
            var acc = sapi.World.BlockAccessor;
            if (!gen.Blocks.IsSoil[acc.GetBlock(ground).Id] || acc.GetBlock(ground).EntityClass != null) return;
            var rand = new Hash(nexus.Id + 3, ground.X, ground.Z);
            double left = 1.15 - d / NewNexusRadius;
            if (rand.Next() > left) return;
            acc.SetBlock(gen.Blocks.Soil(spot.Palette), ground);
            var above = ground.UpCopy();
            if (!Clear(above) || rand.Next() > 0.22 * left) return;
            acc.SetBlock(rand.Next() < 0.1 ? gen.Blocks.Cluster(nexus.Aspects[rand.Int(nexus.Aspects.Length)], rand.Int(3)).Id : gen.Blocks.Plant(spot.Palette, rand.Int(MagicBlocks.PlantKinds)).Id, above);
        }

        // ---- Overloaded nexuses

        /// <summary>The overloaded nexus whose overgrowth reaches a place, or null.</summary>
        public Nexus OvergrownAt(BlockPos pos)
        {
            const double widest = 100;
            return gen.Planner.NexusesBetween(pos.X - widest, pos.Z - widest, pos.X + widest, pos.Z + widest)
                .FirstOrDefault(n => n.Tier == NexusTier.Overloaded && Sq(n.X - pos.X) + Sq(n.Z - pos.Z) < Sq(n.Radius * 1.2));
        }

        NexusState StateOf(Nexus n) => sapi.ModLoader.GetModSystem<GuardianKeeper>().StateOf(n);

        /// <summary>Cuts overgrown crystal around a place. Returns how much broke; 0 where crystal is alive and whole.</summary>
        public int Cut(IServerPlayer player, BlockPos at)
        {
            var nexus = OvergrownAt(at);
            if (nexus == null) return 0;
            var acc = sapi.World.BlockAccessor;
            var state = StateOf(nexus);
            int cut = 0;
            for (int dx = -1; dx <= 1; dx++)
                for (int dy = -1; dy <= 1; dy++)
                    for (int dz = -1; dz <= 1; dz++)
                    {
                        var pos = at.AddCopy(dx, dy, dz);
                        var block = acc.GetBlock(pos);
                        if (!gen.Blocks.IsCrystal[block.Id] || HoldsHeart(pos) || UnderTap(pos)) continue;
                        if (player != null && IsOthers(player, pos)) continue;
                        acc.SetBlock(0, pos);
                        cut++;
                        if (sapi.World.Rand.NextDouble() < 0.2)
                            sapi.World.SpawnItemEntity(new ItemStack(sapi.World.GetItem(new AssetLocation("magic:leyshard-" + block.Variant["aspect"]))), pos.ToVec3d().Add(0.5, 0.5, 0.5));
                    }
            if (cut == 0) return 0;
            sapi.World.PlaySoundAt(new AssetLocation("game:sounds/block/glass"), at.X + 0.5, at.Y + 0.5, at.Z + 0.5);
            int needed = magic.Config.OvergrowthToClear;
            bool before = state.Cleared >= needed;
            state.Cleared += cut;
            if (!before && state.Cleared >= needed) Tell(player, "magic:restore-cleared");
            return cut;

            bool UnderTap(BlockPos pos) => acc.GetBlock(pos.UpCopy()) is BlockLeyTap;
            bool HoldsHeart(BlockPos pos)
            {
                for (int up = 1; up <= 7; up++)
                    for (int x = -2; x <= 2; x++)
                        for (int z = -2; z <= 2; z++)
                            if (acc.GetBlock(pos.AddCopy(x, up, z)).Code.PathStartsWith("nexusheart")) return true;
                return false;
            }
        }

        static void Tell(IServerPlayer player, string code, params object[] args)
            => player?.SendMessage(GlobalConstants.InfoLogChatGroup, Lang.GetL(player.LanguageCode, code, args), EnumChatType.Notification);

        /// <summary>A player touches the heart of a nexus. Returns whether it was about repairing it.</summary>
        public bool TouchHeart(IServerPlayer player, Nexus nexus, BlockPos heart)
        {
            if (nexus.Tier != NexusTier.Overloaded) return false;
            var state = StateOf(nexus);
            if (state.Restored) return false;
            var slot = player.InventoryManager.ActiveHotbarSlot;
            int aspect = Crystals.AspectOf(slot?.Itemstack), each = magic.Config.CrystalsToMend;
            state.Mended ??= new int[Aspects.Count];
            if (aspect < 0)
            {
                string left = string.Join(", ", Enumerable.Range(0, Aspects.Count).Where(a => state.Mended[a] < each).Select(a => each - state.Mended[a] + " " + LeyText.Aspect(player.LanguageCode, a)));
                Tell(player, "magic:restore-state", Math.Min(100, 100 * state.Cleared / Math.Max(1, magic.Config.OvergrowthToClear)), left);
                return true;
            }
            string problem = magic.Config.Guardians && !state.Slain && state.Bond == Bond.None ? "magic:restore-guarded"
                : state.Cleared < magic.Config.OvergrowthToClear ? "magic:restore-overgrown"
                : state.Mended[aspect] >= each ? "magic:restore-enough" : null;
            if (problem != null) { Tell(player, problem); return true; }
            int give = Math.Min(slot.StackSize, each - state.Mended[aspect]);
            state.Mended[aspect] += give;
            if (player.WorldData.CurrentGameMode != EnumGameMode.Creative) { slot.TakeOut(give); slot.MarkDirty(); }
            if (state.Mended.Any(m => m < each))
            {
                Tell(player, "magic:restore-mending", LeyText.Aspect(player.LanguageCode, aspect), state.Mended.Count(m => m >= each), Aspects.Count);
                return true;
            }
            state.Restored = true;
            var block = sapi.World.GetBlock(new AssetLocation("magic:nexusheart-restored"));
            if (block != null) sapi.World.BlockAccessor.SetBlock(block.Id, heart);
            MeasureTaps();
            Tell(player, "magic:restore-done", (int)gen.Planner.NexusPower(nexus));
            magic.Learn(player, "nexus:overloaded", "restored", 150);
            return true;
        }
    }

    /// <summary>Refined crystals in a player's hands and bags.</summary>
    static class Crystals
    {
        public static int AspectOf(ItemStack stack)
            => stack?.Collectible.Code.Domain == "magic" && stack.Collectible.Code.PathStartsWith("refinedcrystal-") ? Aspects.IndexOf(stack.Collectible.Variant["aspect"]) : -1;

        /// <summary>Takes this many, or none if there are fewer.</summary>
        public static bool Take(IServerPlayer player, int aspect, int amount)
        {
            if (player == null || player.WorldData.CurrentGameMode == EnumGameMode.Creative) return true;
            var slots = new List<ItemSlot>();
            player.Entity.WalkInventory(slot =>
            {
                if (AspectOf(slot.Itemstack) == aspect) slots.Add(slot);
                return true;
            });
            if (slots.Sum(s => s.StackSize) < amount) return false;
            foreach (var slot in slots)
            {
                int take = Math.Min(amount, slot.StackSize);
                if (take <= 0) break;
                slot.TakeOut(take);
                slot.MarkDirty();
                amount -= take;
            }
            return true;
        }
    }
}
