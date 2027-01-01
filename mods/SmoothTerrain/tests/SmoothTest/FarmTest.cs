using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using HarmonyLib;
using SmoothTerrain.Blocks;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.GameContent;

/// <summary>Digs, tills and plants with the game's own tools, held by a player who isn't there.</summary>
public static class FarmTest
{
    static IPlayer player;
    static readonly ItemSlot hand = new DummySlot();
    static bool TheHand(ref ItemSlot __result) { __result = hand; return false; }
    static bool ThePlayer(ref IPlayer __result) { __result = player; return false; }

    public static void Run(ICoreServerAPI api, int x, int z, Action<string, bool, object> check)
    {
        var w = api.World;
        var ba = w.BlockAccessor;
        void Say(string text) => api.Logger.Notification("[smoothtest] FARM " + text);
        Block B(string code) => w.GetBlock(new AssetLocation(code));
        ItemSlot Held(string code) => new DummySlot(new ItemStack(w.GetItem(new AssetLocation(code)), 8));

        // A real player object without a connection. Its class is not public, so it is filled in by name.
        var entity = new EntityPlayer { World = w, Api = api };
        entity.WatchedAttributes.SetString("playerUID", "nobody");
        object Blank(string type) => RuntimeHelpers.GetUninitializedObject(AccessTools.TypeByName(type));
        void Fill(object it, string field, object value) => AccessTools.Field(it.GetType(), field).SetValue(it, value);
        object data = Blank("Vintagestory.Server.ServerWorldPlayerData"), made = Blank("Vintagestory.Server.ServerPlayer");
        Fill(data, "GameMode", EnumGameMode.Survival);
        Fill(data, "PlayerUID", "nobody");
        Fill(data, "Entityplayer", entity);
        Fill(made, "worlddata", data);
        var bags = AccessTools.TypeByName("Vintagestory.Common.PlayerInventoryManager");
        Fill(made, "inventoryMgr", RuntimeHelpers.GetUninitializedObject(bags.Assembly.GetTypes().First(t => t.IsSubclassOf(bags) && t.Name.StartsWith("Server"))));
        player = (IPlayer)made;
        var harmony = new Harmony("smoothtest.farm");
        var prefix = new HarmonyMethod(typeof(FarmTest), nameof(ThePlayer));
        harmony.Patch(AccessTools.PropertyGetter(typeof(EntityPlayer), "Player"), prefix);
        harmony.Patch(AccessTools.Method(w.GetType(), "PlayerByUid"), prefix);
        harmony.Patch(AccessTools.PropertyGetter(bags, "ActiveHotbarSlot"), new HarmonyMethod(typeof(FarmTest), nameof(TheHand)));
        try
        {
            int y = ba.MapSizeY - 20;
            for (int dx = -2; dx < 60; dx++) for (int dz = -2; dz < 3; dz++) ba.SetBlock(B("soil-low-none").Id, new BlockPos(x + dx, y - 1, z + dz, 0));
            int n = 0;
            BlockPos Next() => new BlockPos(x + n++ * 2, y, z, 0);
            BlockSelection Sel(BlockPos p) => new BlockSelection { Position = p, Face = BlockFacing.UP, Block = ba.GetBlock(p), HitPosition = new Vec3d(0.5, 0.5, 0.5) };
            string At(BlockPos p) => ba.GetBlock(p, BlockLayersAccess.Solid).Code.ToString();

            var kinds = new List<string>();
            for (int i = 1; i < 8; i++) kinds.Add("smoothterrain:soillayer-" + i + "-medium-normal");
            foreach (int i in new[] { 1, 6 }) { kinds.Add("smoothterrain:forestfloorlayer-" + i + "-3"); kinds.Add("game:sand-granite-" + i); }
            kinds.Add("game:soil-medium-normal"); kinds.Add("game:forestfloor-3");

            foreach (string kind in kinds)
            {
                var spot = Next();
                ba.SetBlock(B(kind).Id, spot);
                hand.Itemstack = Held("shovel-flint").Itemstack; hand.Itemstack.StackSize = 1;
                int before = hand.Itemstack.Collectible.GetRemainingDurability(hand.Itemstack), digs = 0;
                var seen = new HashSet<long>(w.LoadedEntities.Keys);
                var drops = new Dictionary<string, int>();
                float work = 0;
                for (; digs < 9 && ba.GetBlock(spot).Id != 0; digs++)
                {
                    work += ba.GetBlock(spot).Resistance;
                    hand.Itemstack.Collectible.OnBlockBrokenWith(w, entity, hand, Sel(spot));
                }
                foreach (var item in w.LoadedEntities.Values.Where(e => !seen.Contains(e.EntityId)).OfType<EntityItem>().ToList())
                {
                    string code = item.Itemstack.Collectible.Code.Path;
                    drops[code] = drops.GetValueOrDefault(code) + item.Itemstack.StackSize;
                    item.Die(EnumDespawnReason.Removed);
                }
                int worn = before - (hand.Itemstack == null ? 0 : hand.Itemstack.Collectible.GetRemainingDurability(hand.Itemstack));
                string dug = "digs " + digs + ", resistance in all " + work.ToString("0.00") + ", shovel wear " + worn + ", drops " + string.Join(" ", drops.Select(d => d.Value + " " + d.Key));

                spot = Next();
                ba.SetBlock(B(kind).Id, spot);
                hand.Itemstack = Held("hoe-flint").Itemstack; hand.Itemstack.StackSize = 1;
                ((ItemHoe)hand.Itemstack.Collectible).DoTill(1, hand, entity, Sel(spot), null);
                string tilled = At(spot);
                bool below = tilled == "game:air";
                if (below) { spot.Down(); tilled = "air over " + At(spot); }
                int clumps = w.LoadedEntities.Values.Where(e => !seen.Contains(e.EntityId)).OfType<EntityItem>().Where(e => e.Alive).Sum(e => e.Itemstack.StackSize);
                foreach (var e in w.LoadedEntities.Values.Where(e => !seen.Contains(e.EntityId)).OfType<EntityItem>().ToList()) e.Die(EnumDespawnReason.Removed);
                tilled += ", clumps " + clumps;
                int high = LayerTable.Height(B(kind).Id);
                bool soil = kind.Contains(":soil"), thin = soil && high > 0 && high <= 4;
                check(kind + " tills right", At(spot).StartsWith("game:farmland") == soil && below == thin && clumps == (thin ? high : 0), tilled);
                var farmland = ba.GetBlockEntity(spot) as BlockEntityFarmland;
                if (farmland != null)
                {
                    tilled += " top " + ba.GetBlock(spot).GetSelectionBoxes(ba, spot)[0].Y2;
                    bool planted = farmland.TryPlant(B("crop-flax-1"), Held("seeds-flax"), entity, Sel(spot));
                    farmland.WaterFarmland(1f);
                    var up = spot.UpCopy();
                    tilled += ", planted " + planted + " " + At(up) + " box from " + ba.GetBlock(up).GetSelectionBoxes(ba, up)?[0].Y1 + ", moisture " + farmland.MoistureLevel.ToString("0.00")
                        + ", nutrients " + string.Join("/", farmland.Nutrients) + ", farmland drops " + (ba.GetBlock(spot).GetDrops(w, spot, player)?.Length ?? 0);
                }
                Say(kind + ": " + dug + " | hoe: " + tilled);
            }

            // what is left after a forest floor layer is dug, and grass in the way of the hoe
            var forest = Next();
            ba.SetBlock(B("smoothterrain:forestfloorlayer-3-3").Id, forest);
            hand.Itemstack = Held("shovel-flint").Itemstack;
            hand.Itemstack.Collectible.OnBlockBrokenWith(w, entity, hand, Sel(forest));
            Say("forest floor 3 after one dig: " + At(forest));

            // a layer on stone can't be tilled
            var stone = Next();
            ba.SetBlock(B("rock-granite").Id, stone.DownCopy()); ba.SetBlock(B("smoothterrain:soillayer-2-medium-none").Id, stone);
            hand.Itemstack = Held("hoe-flint").Itemstack;
            ((ItemHoe)hand.Itemstack.Collectible).DoTill(1, hand, entity, Sel(stone), null);
            check("a thin layer on stone stays", At(stone) == "smoothterrain:soillayer-2-medium-none" && At(stone.DownCopy()) == "game:rock-granite", At(stone));

            // wear over many digs
            int Wear(string kind, int count)
            {
                var at = Next();
                hand.Itemstack = new ItemStack(w.GetItem(new AssetLocation("shovel-steel")));
                int start = hand.Itemstack.Collectible.GetRemainingDurability(hand.Itemstack);
                var old = new HashSet<long>(w.LoadedEntities.Keys);
                for (int i = 0; i < count; i++) { ba.SetBlock(B(kind).Id, at); hand.Itemstack.Collectible.OnBlockBrokenWith(w, entity, hand, Sel(at)); }
                foreach (var e in w.LoadedEntities.Values.Where(e => !old.Contains(e.EntityId)).OfType<EntityItem>().ToList()) e.Die(EnumDespawnReason.Removed);
                return start - hand.Itemstack.Collectible.GetRemainingDurability(hand.Itemstack);
            }
            int a = Wear("smoothterrain:soillayer-5-low-none", 800), b = Wear("smoothterrain:soillayer-1-low-none", 800), c = Wear("game:sand-granite-4", 800), d = Wear("game:soil-low-none", 200);
            check("800 soil layers wear about 100", Math.Abs(a - 100) < 40 && Math.Abs(b - 100) < 40, a + " " + b);
            check("800 half blocks of sand wear about 400", Math.Abs(c - 400) < 60, c);
            check("full blocks wear as before", d == 200, d);
            Say("wear " + a + " " + b + " " + c + " " + d);
            Say("done");
        }
        finally { harmony.UnpatchAll("smoothtest.farm"); }
    }
}
