using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Sawmill;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.GameContent;
using Vintagestory.GameContent.Mechanics;

public class SawTest : ModSystem
{
    ICoreServerAPI api; IWorldAccessor world; int bad;
    BlockPos origin;
    class Rig { public string Name; public BlockPos Pos; public BlockEntitySawmill Mill; public float Done = -1; public Func<bool> When; }
    readonly List<Rig> rigs = new();

    public override void StartServerSide(ICoreServerAPI sapi)
    {
        api = sapi; world = api.World;
        api.ChatCommands.Create("sawtest").RequiresPrivilege("controlserver").HandleWith(_ =>
        {
            origin = api.World.DefaultSpawnPosition.AsBlockPos; origin.X = origin.X / 32 * 32 + 2; origin.Z = origin.Z / 32 * 32 + 6; origin.Y = 200;
            int cx = origin.X / 32, cz = origin.Z / 32;
            api.WorldManager.LoadChunkColumnPriority(cx - 1, cz - 1, cx + 4, cz + 2, new ChunkLoadOptions { KeepLoaded = true, OnLoaded = () => { try { Run(); } catch (Exception e) { Log("FAIL exception " + e); } } });
            return TextCommandResult.Success("started");
        });
    }

    void Log(string s) => api.Logger.Notification("[sawtest] " + s);
    void Check(string what, bool ok, object got = null) { if (!ok) bad++; Log((ok ? "PASS " : "FAIL ") + what + (got == null ? "" : "  (" + got + ")")); }
    Block B(string c) => world.GetBlock(new AssetLocation(c)) ?? throw new Exception("no block " + c);
    Item I(string c) => world.GetItem(new AssetLocation(c)) ?? throw new Exception("no item " + c);
    static string Code(ItemStack s) => s == null ? "nothing" : s.StackSize + "x " + s.Collectible.Code;
    static int Count(IInventory inv, string part) => inv.Where(s => !s.Empty && s.Itemstack.Collectible.Code.Path.Contains(part)).Sum(s => s.StackSize);

    ItemStack Craft(params ItemStack[] stacks)
    {
        var grid = Enumerable.Range(0, 9).Select(i => (ItemSlot)new DummySlot(i < stacks.Length ? stacks[i] : null)).ToArray();
        var recipe = world.GridRecipes.FirstOrDefault(r => r.Matches(player, world, grid, 3));
        if (recipe == null) return null;
        var outSlot = new DummySlot(); recipe.GenerateOutputStack(grid, outSlot);
        return outSlot.Itemstack;
    }

    BlockPos At(int i) => origin.AddCopy(i % 8 * 11, (i / 8) * 8, 4);

    // Rotor two to the west, an axle, then the mill with its front to the north.
    Rig Build(string name, int speed = 10, bool axle = true, string side = "north")
    {
        BlockPos p = At(rigs.Count);
        if (speed > 0)
        {
            BlockPos r = p.AddCopy(-2, 0, 0);
            Block rotor = new[] { "north", "east", "south", "west" }.Select(s => B("game:creativerotor-" + s)).First(b => { world.BlockAccessor.SetBlock(b.Id, r); return ((IMechanicalPowerBlock)b).HasMechPowerConnectorAt(world, r, BlockFacing.EAST, null); });
            var rb = world.BlockAccessor.GetBlockEntity(r).GetBehavior<BEBehaviorMPCreativeRotor>();
            AccessTools.Field(rb.GetType(), "speedSetting").SetValue(rb, speed); AccessTools.Field(rb.GetType(), "powerSetting").SetValue(rb, 9);
        }
        if (axle) Axle(p.AddCopy(-1, 0, 0), BlockFacing.WEST);
        var rig = new Rig { Name = name, Pos = p, Mill = PutMill(p, side) };
        rigs.Add(rig); return rig;
    }
    void Axle(BlockPos a, BlockFacing to)
    {
        world.BlockAccessor.SetBlock(B("game:woodenaxle-we").Id, a);
        ((BlockMPBase)B("game:woodenaxle-we")).tryConnect(world, null, a, to);
    }
    BlockEntitySawmill PutMill(BlockPos p, string side = "north")
    {
        var mb = (BlockSawmill)B("sawmill:sawmill-" + side);
        world.BlockAccessor.SetBlock(mb.Id, p);
        foreach (var f in new[]{mb.OutputFace.GetCW(),mb.OutputFace.GetCCW()}) mb.tryConnect(world, null, p, f);
        return (BlockEntitySawmill)world.BlockAccessor.GetBlockEntity(p);
    }
    InventoryBase Chest(BlockPos p)
    {
        var st = new ItemStack(B("game:chest-north")); st.Attributes.SetString("type", "normal-generic");
        world.BlockAccessor.SetBlock(st.Id, p, st);
        return ((BlockEntityContainer)world.BlockAccessor.GetBlockEntity(p)).Inventory;
    }
    void Put(ItemSlot slot, ItemStack s) { slot.Itemstack = s; slot.MarkDirty(); }
    ItemStack Log_(int n, string wood = "oak") => new(B("game:log-placed-" + wood + "-ud"), n);

    void Run()
    {
        Player(); body.LocalEyePos = new Vec3d(0, 1.7, 0);
        Recipes();
        try { Placement(); } catch (Exception ex) { Check("placement threw " + ex, false); }

        var a = Build("plain"); Put(a.Mill.InputSlot, Log_(3)); a.When = () => a.Mill.InputSlot.Empty;
        var b = Build("chest"); var bc = Chest(b.Pos.AddCopy(0, 0, -1)); Put(b.Mill.InputSlot, Log_(2)); b.When = () => b.Mill.InputSlot.Empty;
        var c = Build("nowhere"); var cc = Chest(c.Pos.AddCopy(0, 0, -1)); foreach (var s in cc) Put(s, new ItemStack(I("game:flint"), 64)); Put(c.Mill.OutputSlot, new ItemStack(I("game:plank-birch"), 60)); Put(c.Mill.InputSlot, Log_(2));
        var d = Build("drops"); Put(d.Mill.OutputSlot, new ItemStack(I("game:plank-oak"), 60)); Put(d.Mill.InputSlot, Log_(1)); world.BlockAccessor.SetBlock(B("game:planks-oak-ud").Id, d.Pos.AddCopy(0, -1, -1)); d.When = () => d.Mill.InputSlot.Empty;
        var e = Build("chute in front"); world.BlockAccessor.SetBlock(B("game:chute-straight-ns").Id, e.Pos.AddCopy(0, 0, -1)); var ec = Chest(e.Pos.AddCopy(0, 0, -2)); Put(e.Mill.InputSlot, Log_(1)); e.When = () => Count(ec, "plank") == 12;
        var f = Build("chute below"); world.BlockAccessor.SetBlock(B("game:chute-straight-ud").Id, f.Pos.DownCopy()); var fc = Chest(f.Pos.DownCopy(2)); Put(f.Mill.InputSlot, Log_(1)); f.When = () => Count(fc, "plank") == 12;
        var g = Build("hopper on top"); world.BlockAccessor.SetBlock(B("game:hopper").Id, g.Pos.UpCopy()); var gh = ((BlockEntityContainer)world.BlockAccessor.GetBlockEntity(g.Pos.UpCopy())).Inventory; Put(gh[0], Log_(4)); g.When = () => g.Mill.OutputSlot.StackSize == 48;
        var h = Build("half speed", 5); Put(h.Mill.InputSlot, Log_(1)); h.When = () => h.Mill.InputSlot.Empty;
        var i = Build("no axle", 0, false); Put(i.Mill.InputSlot, Log_(1));
        var j = Build("still axle", 0); Put(j.Mill.InputSlot, Log_(1));
        var k = Build("two in a row"); Axle(k.Pos.AddCopy(1, 0, 0), BlockFacing.WEST); var k2 = PutMill(k.Pos.AddCopy(2, 0, 0)); Put(k2.InputSlot, new ItemStack(B("game:debarkedlog-pine-ud"), 2)); k.When = () => k2.InputSlot.Empty;
        var l = Build("other mod"); Put(l.Mill.InputSlot, new ItemStack(I("game:bone"), 1)); l.When = () => l.Mill.InputSlot.Empty;
        var m = Build("empty"); // stays empty
        var n = Build("chest nearly full"); var nc = Chest(n.Pos.AddCopy(0, 0, -1)); foreach (var s in nc) Put(s, new ItemStack(I("game:flint"), 64)); Put(nc[0], new ItemStack(I("game:plank-oak"), 60)); Put(n.Mill.OutputSlot, new ItemStack(I("game:plank-oak"), 50)); Put(n.Mill.InputSlot, Log_(2)); // room 4 + 14: one log fits, the second does not
        var o = Build("hopper below"); world.BlockAccessor.SetBlock(B("game:hopper").Id, o.Pos.DownCopy()); var oc = Chest(o.Pos.DownCopy(2)); Put(o.Mill.InputSlot, Log_(1)); o.When = () => Count(oc, "plank") == 12;

        var late = Build("chest placed later"); Put(late.Mill.OutputSlot, new ItemStack(I("game:plank-oak"), 12)); var lc = Chest(late.Pos.AddCopy(0, 0, -1));
        var hopperStone = new DummySlot(new ItemStack(I("game:flint")));
        Check("hopper can't push something it doesn't saw", a.Mill.Inventory.GetAutoPushIntoSlot(BlockFacing.UP, hopperStone) == null);
        var oak = new DummySlot(Log_(1));
        Check("logs go in at the back, top and sides, not the front or below", new[] { BlockFacing.UP, BlockFacing.SOUTH, BlockFacing.EAST, BlockFacing.WEST }.All(x => a.Mill.Inventory.GetAutoPushIntoSlot(x, oak) == a.Mill.InputSlot) && a.Mill.Inventory.GetAutoPushIntoSlot(BlockFacing.NORTH, oak) == null && a.Mill.Inventory.GetAutoPushIntoSlot(BlockFacing.DOWN, oak) == null);
        Check("nothing can be put in the output", !a.Mill.OutputSlot.CanTakeFrom(oak) && !a.Mill.OutputSlot.CanHold(oak));
        Check("input refuses flint, takes a log", !a.Mill.InputSlot.CanTakeFrom(hopperStone) && a.Mill.InputSlot.CanTakeFrom(oak));

        float t = 0; bool mid = false;
        long id = 0; id = api.Event.RegisterGameTickListener(dt =>
        {
            t += dt;
            foreach (var r in rigs) if (r.Done < 0 && r.When?.Invoke() == true) r.Done = t;
            if (t > 4 && !mid)
            {
                mid = true;
                var pow = a.Mill.GetBehavior<BEBehaviorMPSawmill>(); var idle = m.Mill.GetBehavior<BEBehaviorMPSawmill>();
                Check("sawing is heavier than empty", pow.GetResistance() > idle.GetResistance(), pow.GetResistance() + " / " + idle.GetResistance() + ", speeds " + pow.TrueSpeed + " / " + idle.TrueSpeed);
                var tree = new TreeAttribute(); a.Mill.ToTreeAttributes(tree); Check("progress is saved", tree.GetFloat("sawTime") > 0.2, tree.GetFloat("progress"));
                foreach (var r in rigs) { var sb = new System.Text.StringBuilder(); r.Mill.GetBlockInfo(null, sb); Log("info " + r.Name + ": " + sb.ToString().Trim().Replace("\n", " | ")); }
            }
            if (t < 28) return;
            // Placed by hand next to an axle that already turns
            Axle(m.Pos.AddCopy(1, 0, 0), BlockFacing.WEST);
            BlockPos hp = m.Pos.AddCopy(2, 0, 0); body.Pos.SetPos(hp.X + 3.5, hp.Y, hp.Z + 0.7); string no = "";
            var hb = B("sawmill:sawmill-north");
            hb.TryPlaceBlock(world, player, new ItemStack(hb), new BlockSelection { Position = hp, Face = BlockFacing.UP, HitPosition = new Vec3d(0.5, 0, 0.5) }, ref no);
            var hand = world.BlockAccessor.GetBlockEntity(hp) as BlockEntitySawmill;
            Check("placed by hand next to a turning axle, it turns at once", hand?.Speed > 0.5f, hand?.Speed + no);
            api.Event.UnregisterGameTickListener(id);
            foreach (var r in rigs) Log("time " + r.Name + ": " + r.Done);
            Check("3 logs give 36 planks in the mill", a.Mill.OutputSlot.StackSize == 36, Code(a.Mill.OutputSlot.Itemstack));
            Check("3 logs at normal speed take 18 to 21 s", a.Done is > 17.5f and < 21, a.Done);
            Check("half speed takes twice as long", h.Done is > 11.5f and < 15, h.Done);
            Check("chest gets everything", Count(bc, "plank-oak") == 24 && b.Mill.OutputSlot.Empty, Count(bc, "plank-oak"));
            Check("no room: log kept, mill stopped", c.Mill.InputSlot.StackSize == 2 && c.Mill.OutputSlot.StackSize == 60, c.Mill.InputSlot.StackSize);
            int ground = world.GetEntitiesAround(d.Pos.ToVec3d(), 5, 6, x => x is EntityItem).Sum(x => ((EntityItem)x).Itemstack.StackSize);
            Check("mill full: the planks drop in front", d.Mill.OutputSlot.StackSize == 60 && ground == 12, d.Mill.OutputSlot.StackSize + " in the mill, " + ground + " on the ground");
            Check("chute in front takes the planks", Count(ec, "plank") == 12, Count(ec, "plank"));
            Check("chute below takes the planks", Count(fc, "plank") == 12, Count(fc, "plank"));
            Check("hopper below takes the planks", Count(oc, "plank") == 12, Count(oc, "plank"));
            Check("hopper on top feeds the mill", g.Mill.OutputSlot.StackSize == 48 && gh.Empty, Code(g.Mill.OutputSlot.Itemstack));
            Check("no axle", i.Mill.InputSlot.StackSize == 1, 0);
            Check("still axle", j.Mill.InputSlot.StackSize == 1, 0);
            Check("second mill in a row makes beams", k2.OutputSlot.StackSize == 6 && k2.OutputSlot.Itemstack.Collectible.Code.Path == "supportbeam-pine", Code(k2.OutputSlot.Itemstack));
            Check("another mod's own entry", l.Mill.OutputSlot.StackSize == 2 && l.Done < 5, Code(l.Mill.OutputSlot.Itemstack) + " at " + l.Done);
            Check("nearly full chest: one log, then stop", n.Mill.InputSlot.StackSize == 1 && Count(nc, "plank") + n.Mill.OutputSlot.StackSize == 122, Count(nc, "plank") + " + " + n.Mill.OutputSlot.StackSize);
            Check("planks waiting move to a chest placed later", Count(lc, "plank") == 12);
            int before = world.GetEntitiesAround(a.Pos.ToVec3d(), 4, 60, x => x is EntityItem).Length;
            world.BlockAccessor.BreakBlock(a.Pos, null);
            var drops = world.GetEntitiesAround(a.Pos.ToVec3d(), 4, 60, x => x is EntityItem).Select(x => Code(((EntityItem)x).Itemstack)).ToList();
            Check("breaking gives the mill and what is in it", drops.Contains("1x sawmill:sawmill-north") && drops.Contains("36x game:plank-oak"), string.Join(", ", drops));
            Log("DONE bad=" + bad);
        }, 50);
    }

    void Recipes()
    {
        var saw = new ItemStack(I("game:saw-iron"));
        Check("hand saw: 6 planks", Craft(saw, Log_(1))?.StackSize == 6, Code(Craft(saw, Log_(1))));
        Check("hand saw: 6 planks from redwood piece", Craft(saw, new ItemStack(B("game:logsection-placed-redwood-ne-ud")))?.StackSize == 6);
        Check("hand saw: 3 beams", Craft(saw, new ItemStack(B("game:debarkedlog-oak-ud")))?.StackSize == 3);
        Check("hand saw: a block of planks still gives 4", Craft(saw, new ItemStack(B("game:planks-oak-ud")))?.StackSize == 4);
        Check("hand saw: another mod's log halved too", Craft(saw, new ItemStack(B("othermod:tropical-log-teak")))?.StackSize == 6, Code(Craft(saw, new ItemStack(B("othermod:tropical-log-teak")))));
        foreach (var r in world.GridRecipes.Where(r => r.Output.Code.Path.StartsWith("plank-")).Take(4)) Log("recipe " + r.Output.Code + " x" + r.Output.Quantity);

        ItemStack Mill(string blade)
        {
            ItemStack beam = new(B("game:supportbeam-oak")), axle = new(B("game:woodenaxle-ud")), nails = new(I("game:metalnailsandstrips-copper"), 2);
            axle.Attributes.SetString("wood", "pine");
            return Craft(beam, new ItemStack(I("game:sawblade-" + blade)), beam.Clone(), axle, beam.Clone(), axle.Clone(), beam.Clone(), nails, beam.Clone());
        }
        Check("mill from bronze, iron and steel blades", new[] { "tinbronze", "bismuthbronze", "blackbronze", "iron", "meteoriciron", "steel" }.All(m => Mill(m)?.Collectible.Code.Path == "sawmill-north"));
        Check("not from copper, gold or silver", new[] { "copper", "gold", "silver" }.All(m => Mill(m) == null));

        var rec = api.ModLoader.GetModSystem<SawmillModSystem>().Cuts;
        var logs = world.Blocks.Where(x => x?.Code != null && x.Code.Domain == "game" && x.Code.Path.StartsWith("log-placed-") && x.Code.Path.EndsWith("-ud")).ToList();
        var miss = logs.Where(x => { var y = rec.Find(new ItemStack(x)); return y?.Output.StackSize != 12 || y.Output.Collectible.Code.Path != "plank-" + x.Variant["wood"]; }).Select(x => x.Code.Path).ToList();
        Check(logs.Count + " kinds of log give 12 planks", miss.Count == 0 && logs.Count > 10, string.Join(",", miss));
        Check("redwood piece gives 12", rec.Find(new ItemStack(B("game:logsection-placed-redwood-ne-ud")))?.Output.StackSize == 12);
        var deb = world.Blocks.Where(x => x?.Code != null && x.Code.Path.StartsWith("debarkedlog-") && x.Code.Path.EndsWith("-ud")).ToList();
        Check("debarked logs the same as by hand", deb.All(x => (rec.Find(new ItemStack(x))?.Output.StackSize ?? 0) == (Craft(saw, new ItemStack(x))?.StackSize ?? 0)), deb.Count);
        Check("other mod, usual names", Code(rec.Find(new ItemStack(B("othermod:log-placed-elm-ud")))?.Output) == "12x othermod:plank-elm", Code(rec.Find(new ItemStack(B("othermod:log-placed-elm-ud")))?.Output));
        Check("other mod, own names", Code(rec.Find(new ItemStack(B("othermod:tropical-log-teak")))?.Output) == "12x othermod:plank-teak", Code(rec.Find(new ItemStack(B("othermod:tropical-log-teak")))?.Output));
        Check("planks can't be sawn", rec.Find(new ItemStack(B("game:planks-oak-ud"))) == null);
    }

    static void Set(object o, string name, object v)
    {
        var f = AccessTools.Field(o.GetType(), name); if (f != null) { f.SetValue(o, v); return; }
        AccessTools.Property(o.GetType(), name).SetValue(o, v);
    }

    EntityPlayer body; IPlayer player;
    void Player()
    {
        Assembly game = world.GetType().Assembly;
        object data = RuntimeHelpers.GetUninitializedObject(game.GetType("Vintagestory.Server.ServerWorldPlayerData", true)), stub = RuntimeHelpers.GetUninitializedObject(game.GetType("Vintagestory.Server.ServerPlayer", true));
        body = new EntityPlayer { Api = api };
        Set(data, "PlayerUID", "sawtester"); Set(data, "Entityplayer", body); Set(data, "GameMode", EnumGameMode.Creative); Set(stub, "worlddata", data);
        player = (IPlayer)stub;
    }

    static bool Allow(IPlayer player, ref bool __result) { if (player?.Entity?.EntityId != 0) return true; __result = true; return false; }
    Assembly game_ => world.GetType().Assembly.GetType("Vintagestory.Common.WorldMap") != null ? world.GetType().Assembly : throw new Exception("no WorldMap");

    void Placement()
    {
        // The stand-in player has no role, so land claims can't judge it. Let it through, for this test only.
        new Harmony("sawtest").Patch(AccessTools.Method(game_.GetType("Vintagestory.Common.WorldMap", true), "TryAccess", new[] { typeof(IPlayer), typeof(BlockPos), typeof(EnumBlockAccessFlags) }), new HarmonyMethod(typeof(SawTest), nameof(Allow)));
        BlockPos p = origin.AddCopy(20, 40, 4);
        foreach (string axis in new[] { "we", "ns" })
            foreach (var (dx, dz) in new[] { (0, -3), (3, 0), (0, 3), (-3, 0) })
            {
                BlockPos ap = axis == "we" ? p.AddCopy(-1, 0, 0) : p.AddCopy(0, 0, -1);
                world.BlockAccessor.SetBlock(B("game:woodenaxle-" + axis).Id, ap);
                body.Pos.SetPos(p.X + 0.5 + dx, p.Y, p.Z + 0.5 + dz);
                string fail = "";
                var block = B("sawmill:sawmill-north");
                bool ok = block.TryPlaceBlock(world, player, new ItemStack(block), new BlockSelection { Position = p, Face = BlockFacing.UP, HitPosition = new Vec3d(0.5, 0, 0.5) }, ref fail);
                var placed = world.BlockAccessor.GetBlock(p) as BlockSawmill;
                bool towards = placed != null && (axis == "we") == (placed.OutputFace.Axis == EnumAxis.Z) && (dx * placed.OutputFace.Normali.X + dz * placed.OutputFace.Normali.Z >= 0);
                Check($"placed by an axle {axis}, player at {dx},{dz}", ok && towards, placed?.OutputFace.Code ?? fail);
                world.BlockAccessor.SetBlock(0, p); world.BlockAccessor.SetBlock(0, ap);
            }
    }
}
