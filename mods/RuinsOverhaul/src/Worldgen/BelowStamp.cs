using System;
using System.Collections.Generic;
using RuinsOverhaul.Building;
using RuinsOverhaul.Planning;
using Vintagestory.API.Common;
using Vintagestory.API.Config;

namespace RuinsOverhaul.Worldgen
{
    /// <summary>
    /// Cuts the part of a town's underground that lies in one chunk column. Heights are fixed by the plan and nothing looks
    /// at neighbouring chunks, so the pieces always meet. Better kept than what stands above: no weather, only the odd fall.
    /// </summary>
    public class BelowStamp
    {
        const int Cs = GlobalConstants.ChunkSize;

        readonly Stamper to;
        readonly TownPlan plan;
        readonly Palette pal;
        readonly RuinsConfig config;
        readonly int x0, z0;
        readonly Block water, grit;
        readonly Block looseStone, looseEarth;
        Hash rand;

        public BelowStamp(Stamper to, TownPlan plan, Palette pal, RuinsConfig config, int x0, int z0)
        {
            this.to = to; this.plan = plan; this.pal = pal; this.config = config; this.x0 = x0; this.z0 = z0;
            rand = new Hash(plan.Seed, x0, z0, 21);
            water = to.Find("water-still-7");
            grit = to.Find("ruinsoverhaul:grit");
            looseEarth = to.Find("ruinsoverhaul:looseceiling-earth");
            looseStone = to.Find("ruinsoverhaul:looseceiling-" + pal.Blocks.Rock) ?? looseEarth;
        }

        public void Place()
        {
            foreach (var room in plan.Rooms)
            {
                if (room.X2 + 1 < x0 || room.X1 - 1 >= x0 + Cs || room.Z2 + 1 < z0 || room.Z1 - 1 >= z0 + Cs) continue;
                for (int x = Math.Max(x0, room.X1 - 1); x <= Math.Min(x0 + Cs - 1, room.X2 + 1); x++)
                    for (int z = Math.Max(z0, room.Z1 - 1); z <= Math.Min(z0 + Cs - 1, room.Z2 + 1); z++)
                        if (to.Ground(x, z) >= room.Y2 + 4) Column(room, x, z);
            }
            foreach (var room in plan.Rooms) Furnish(room);
        }

        bool Here(int x, int z) => x >= x0 && z >= z0 && x < x0 + Cs && z < z0 + Cs;

        /// <summary>Places where the ceiling has given way or is about to: 0 to 1.</summary>
        double Weak(int x, int z) => Hash.Smooth(plan.Seed + 31, x, 0, z, 5);

        void Column(Room room, int x, int z)
        {
            bool within = x >= room.X1 && x <= room.X2 && z >= room.Z1 && z <= room.Z2;
            for (int y = room.Y1 - 1; y <= room.Y2 + 1; y++)
            {
                if (within && y >= room.Y1 && y <= room.Y2) { Open(room, x, y, z); continue; }
                if (plan.OpenBelow(x, y, z) || plan.Buried && plan.LotAt(x, z) != null) continue;
                Shell(room, x, y, z, y < room.Y1, y > room.Y2 && within);
            }
            if (!within) return;

            double weak = Weak(x, z);
            bool earth = room.Kind == RoomKind.Street;
            if (room.Kind == RoomKind.Cistern || room.Kind == RoomKind.Vault) return;
            // Falls: a heap to climb over, now and then right up to the roof.
            double fallen = (weak - (room.Kind == RoomKind.Gallery || earth ? 0.80 : 0.88)) * 22;
            if (fallen > 0)
            {
                // Always a way through along the middle: over the heap, or past it where timbers hang low.
                if (OnPath(x, z)) fallen = room.Kind == RoomKind.Gallery ? 0 : Math.Min(fallen, 0.99);
                for (int y = room.Y1; y <= room.Y2 && fallen > 0; y++, fallen--)
                    to.Put(x, y, z, earth ? pal.Blocks.Get(fallen >= 1 ? "drypackeddirt" : "cobblestone-{rock}") : Collapse.Rubble(pal, room.Kind == RoomKind.Gallery && rand.Chance(0.3), fallen, ref rand));
                return;
            }
            // Next to a fall the ceiling only just holds; grit on the floor gives it away.
            if (config.FallingCeilings && weak > 0.72 && Hash.At(plan.Seed + 32, x, 0, z) < 0.5 && grit != null && !plan.OpenBelow(x, room.Y2 + 1, z) && !plan.OpenBelow(x, room.Y1 - 1, z))
            {
                var loose = earth ? looseEarth : looseStone;
                if (loose != null) { to.Set(x, room.Y2 + 1, z, loose.Id); to.Set(x, room.Y1, z, grit.Id); }
            }
        }

        /// <summary>Middle line of any room, corners where two passages meet included.</summary>
        bool OnPath(int x, int z) => plan.Rooms.Exists(r => x >= r.X1 && x <= r.X2 && z >= r.Z1 && z <= r.Z2
            && (r.X2 - r.X1 >= r.Z2 - r.Z1 ? z == (r.Z1 + r.Z2) / 2 : x == (r.X1 + r.X2) / 2));

        void Open(Room room, int x, int y, int z)
        {
            if (room.Kind != RoomKind.Cistern) { to.Air(x, y, z); return; }
            // A walk of two blocks around the basin, pillars standing in the water.
            int edge = Math.Min(Math.Min(x - room.X1, room.X2 - x), Math.Min(z - room.Z1, room.Z2 - z));
            int dx = Math.Abs(x - plan.X), dz = Math.Abs(z - plan.Z);
            bool pillar = dx % 4 == 2 && dz % 4 == 2 && edge >= 1 || x == plan.X - 1 && z == plan.Z;
            if (pillar || edge < 2 && y < plan.UnderY) to.Put(x, y, z, pal.TownWall(ref rand));
            else if (y < plan.UnderY - 1 && water != null) to.Water(x, y, z, water.Id);
            else to.Air(x, y, z);
        }

        void Shell(Room room, int x, int y, int z, bool floor, bool ceiling)
        {
            switch (room.Kind)
            {
                case RoomKind.Gallery:
                    // Bare rock. Only holes and water are closed off.
                    if (to.Wet(x, y, z) || floor && to.Get(x, y, z).Id == 0) to.Put(x, y, z, floor ? pal.Blocks.Get("planks-aged-ns") : pal.Blocks.Get("cobblestone-{rock}"));
                    break;
                case RoomKind.Street:
                    if (floor) { to.Put(x, y, z, Hash.Smooth(plan.Seed + 33, x, 0, z, 4) < 0.6 ? pal.Paving(ref rand) : pal.Blocks.Get("drypackeddirt")); break; }
                    // What slid over the town: earth with boulders in it.
                    double n = Hash.Smooth(plan.Seed + 34, x, y, z, 3);
                    to.Put(x, y, z, pal.Blocks.Get(n < 0.55 ? "drypackeddirt" : n < 0.7 ? "muddygravel" : "cobblestone-{rock}"));
                    break;
                default:
                    to.Put(x, y, z, floor ? pal.Paving(ref rand) : pal.TownWall(ref rand));
                    break;
            }
        }

        /// <summary>Puts something down where there is free floor.</summary>
        void Stand(int x, int y, int z, Piece piece)
        {
            if (piece == null || !Here(x, z) || to.Get(x, y, z).Id != 0 || to.Wet(x, y, z) || !to.Get(x, y - 1, z).SideSolid[4]) return;
            to.Put(x, y, z, piece);
        }

        void Furnish(Room room)
        {
            if (room.X2 < x0 || room.X1 >= x0 + Cs || room.Z2 < z0 || room.Z1 >= z0 + Cs) return;
            int y = room.Y1;
            for (int x = Math.Max(x0, room.X1); x <= Math.Min(x0 + Cs - 1, room.X2); x++)
                for (int z = Math.Max(z0, room.Z1); z <= Math.Min(z0 + Cs - 1, room.Z2); z++)
                {
                    if (to.Ground(x, z) < room.Y2 + 4) continue;
                    int west = x - room.X1, east = room.X2 - x, north = z - room.Z1, south = room.Z2 - z;
                    double roll = Hash.At(plan.Seed + 41, x, y, z);
                    // Side of the nearest wall: 0 north, 1 west, 2 south, 3 east.
                    int near = Math.Min(Math.Min(west, east), Math.Min(north, south)), back = near == north ? 0 : near == west ? 1 : near == south ? 2 : 3;
                    switch (room.Kind)
                    {
                        case RoomKind.Crypt:
                        {
                            bool alongX = room.X2 - room.X1 > room.Z2 - room.Z1;
                            int along = alongX ? west : north, side = alongX ? Math.Min(north, south) : Math.Min(west, east);
                            if (side == 0 && along % 3 == 1) Stand(x, y, z, pal.Clutter(roll < 0.5 ? "coffin-rot-closed" : roll < 0.75 ? "coffin-rot-ajar" : "coffin-rot-open", back));
                            else if (side == 0 && roll < 0.16) Stand(x, y, z, pal.Cache("tomb"));
                            else if (side == 2 && along % 6 == 3) { for (int h = 0; h <= room.Y2 - room.Y1; h++) if (to.Get(x, y + h, z).Id == 0) to.Put(x, y + h, z, pal.TownWall(ref rand)); }
                            else if (roll < 0.05) Stand(x, y, z, pal.Clutter(roll < 0.02 ? "pile-bones1" : roll < 0.035 ? "candlestubs-bunch1" : "skeleton-compact2", back));
                            else if (roll > 0.95) Web(x, room.Y2, z);
                            break;
                        }
                        case RoomKind.Vault:
                            if (near == 0 && roll < 0.14) Stand(x, y, z, pal.Cache("treasury"));
                            else if (near == 0 && roll < 0.4) Stand(x, y, z, pal.Clutter(rand.Pick(new[] { "crate/crate-large-empty", "chestrubble", "bookshelves/scrollrack-ruined3", "pile-weapon3", "toolrack-ruined1", "barrel-metal2" }), back));
                            else if (roll > 0.96) Web(x, room.Y2, z);
                            break;
                        case RoomKind.Cistern:
                            if (near == 0 && roll < 0.04) Stand(x, plan.UnderY, z, pal.Clutter("bucket2", back));
                            break;
                        case RoomKind.Tunnel:
                            if (near == 0 && roll < 0.015) Stand(x, y, z, pal.Clutter(rand.Pick(new[] { "skeleton-compact3", "lantern/ground1", "crate/crate-small-ruined2", "pile-pottery4" }), back));
                            else if (roll > 0.985) Web(x, room.Y2, z);
                            break;
                        case RoomKind.Street:
                            if (roll < 0.012) Stand(x, y, z, pal.Clutter(rand.Pick(new[] { "barrel-metal1", "crate/crate-large-ruined2", "wheel-spoked", "skeleton-long", "table-ruined2", "lantern/ground3" }), back));
                            else if (roll > 0.992) Web(x, room.Y2, z);
                            break;
                        case RoomKind.Gallery:
                            Mineshaft(room, x, z, roll);
                            break;
                    }
                }
        }

        void Web(int x, int y, int z)
        {
            var web = pal.Blocks.Get("spiderweb");
            if (web != null && to.Get(x, y, z).Id == 0 && to.Get(x, y + 1, z).SideSolid[5]) to.Put(x, y, z, web);
        }

        /// <summary>Timber sets every four blocks, a cart track down the middle, and what the miners left.</summary>
        void Mineshaft(Room room, int x, int z, double roll)
        {
            bool alongX = room.X2 - room.X1 > room.Z2 - room.Z1;
            int along = alongX ? x - room.X1 : z - room.Z1, across = alongX ? z - room.Z1 : x - room.X1, y = room.Y1;
            int length = alongX ? room.X2 - room.X1 : room.Z2 - room.Z1;
            bool standing = Weak(x, z) < 0.76;
            if (along % 4 == 2 && along < length - 2 && standing)
            {
                if (across != 1)
                    for (int h = 0; h < 2; h++) { if (to.Get(x, y + h, z).Replaceable >= 6000 || h == 0 && to.Get(x, y, z) == grit) to.Put(x, y + h, z, pal.Blocks.Get("debarkedlog-aged-ud")); }
                if (to.Get(x, y + 2, z).Id == 0) to.Put(x, y + 2, z, pal.Blocks.Axis("debarkedlog-aged-{axis}", !alongX));
            }
            else if (across == 1 && along > 0 && along < length && Hash.Smooth(plan.Seed + 42, x, 0, z, 6) < 0.6) Stand(x, y, z, pal.Blocks.Axis("woodenrails-flat_{axis}", alongX));
            else if (across != 1 && roll < 0.02) Stand(x, y, z, pal.Cache("mine"));
            else if (across != 1 && roll < 0.05) Stand(x, y, z, pal.Clutter(rand.Pick(new[] { "crate/crate-large-ore1", "crate/crate-large-ore3", "tool-pickaxe", "lantern/ground4", "bucket1", "pile-trash-oldore" }), across == 0 ? (alongX ? 0 : 1) : (alongX ? 2 : 3)));
        }

        // ---------------------------------------------------------------- following the ore

        /// <summary>
        /// Miners dug where the ore was. Looks for the ore that is really in this chunk near the main gallery, drives a side
        /// passage to it and works part of it out, so what is left in the walls shows where the vein goes on.
        /// </summary>
        public void FollowOre(IServerChunkSource source)
        {
            if (plan.Mine == null) return;
            foreach (var room in plan.Rooms)
            {
                if (room.Kind != RoomKind.Gallery || room.X2 < x0 || room.X1 >= x0 + Cs || room.Z2 < z0 || room.Z1 >= z0 + Cs) continue;
                bool alongX = room.X2 - room.X1 > room.Z2 - room.Z1;
                int midX = (room.X1 + room.X2) / 2, midZ = (room.Z1 + room.Z2) / 2;
                var ore = new List<(int x, int y, int z, int far)>();
                for (int y = Math.Max(3, room.Y1 - 9); y <= room.Y1 + 11; y++)
                    for (int x = x0 + 1; x < x0 + Cs - 1; x++)
                        for (int z = z0 + 1; z < z0 + Cs - 1; z++)
                        {
                            if (!source.IsOre(x, y, z)) continue;
                            int gx = alongX ? Math.Clamp(x, room.X1 + 1, room.X2 - 1) : midX, gz = alongX ? midZ : Math.Clamp(z, room.Z1 + 1, room.Z2 - 1);
                            if (!Here(gx, gz)) continue;
                            int far = Math.Abs(x - gx) + Math.Abs(z - gz) + 2 * Math.Abs(y - room.Y1);
                            if (far < 26) ore.Add((x, y, z, far));
                        }
                if (ore.Count < 4) continue;
                ore.Sort((a, b) => a.far != b.far ? a.far - b.far : a.x != b.x ? a.x - b.x : a.z != b.z ? a.z - b.z : a.y - b.y);
                var goal = ore[Math.Min(3, ore.Count - 1)];
                int sx = alongX ? Math.Clamp(goal.x, room.X1 + 1, room.X2 - 1) : midX, sz = alongX ? midZ : Math.Clamp(goal.z, room.Z1 + 1, room.Z2 - 1);
                Drift(sx, room.Y1, sz, goal.x, goal.y, goal.z);
                // Worked out around the end of the passage: about two thirds of the ore within reach.
                foreach (var (x, y, z, _) in ore)
                    if (Math.Abs(x - goal.x) <= 4 && Math.Abs(y - goal.y) <= 2 && Math.Abs(z - goal.z) <= 4 && Hash.At(plan.Seed + 51, x, y, z) < 0.65) Dig(x, y, z);
            }
        }

        /// <summary>A narrow passage that climbs or drops one block per step where it has to.</summary>
        void Drift(int x, int y, int z, int gx, int gy, int gz)
        {
            for (int guard = 0; guard < 60 && (x != gx || z != gz || y != gy); guard++)
            {
                if (x != gx && (z == gz || guard % 2 == 0 || Math.Abs(x - gx) > Math.Abs(z - gz))) x += Math.Sign(gx - x);
                else if (z != gz) z += Math.Sign(gz - z);
                else
                {
                    // Straight above or below the end: a raise with a ladder.
                    int step = Math.Sign(gy - y);
                    for (; y != gy; y += step) { Dig(x, y, z, true); if (to.Get(x, y, z - 1).SideSolid[2]) Ladder(x, y, z); }
                    Dig(x, y, z); Dig(x, y + 1, z);
                    return;
                }
                if (guard > 1 && y != gy) y += Math.Sign(gy - y);
                for (int h = 0; h < 3; h++) Dig(x, y + h, z);
                if (guard % 5 == 4 && Here(x, z) && to.Get(x, y - 1, z).SideSolid[4]) Stand(x, y, z, pal.Blocks.Get("loosestones-{rock}-free"));
            }
        }

        void Ladder(int x, int y, int z) => to.Put(x, y, z, pal.Blocks.Dir("ladder-wood-aged-{dir}", 0));

        void Dig(int x, int y, int z, bool ladder = false)
        {
            // Only a ladder goes through the floor of a passage, or people would drop into the workings with no way back.
            if (!ladder && plan.OpenBelow(x, y + 1, z) && !plan.OpenBelow(x, y, z)) return;
            if (!Here(x, z) || y < 3 || y > to.Ground(x, z) - 5) return;
            var block = to.Get(x, y, z);
            if (block.Id == 0 || !Stamper.Natural(block)) return;
            // Never into water or lava.
            for (int d = -1; d <= 1; d += 2) if (to.Wet(x + d, y, z) || to.Wet(x, y + d, z) || to.Wet(x, y, z + d)) return;
            to.Air(x, y, z);
        }
    }

    public interface IServerChunkSource { bool IsOre(int x, int y, int z); }
}
