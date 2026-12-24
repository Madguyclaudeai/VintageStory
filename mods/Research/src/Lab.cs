using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Config;
using Vintagestory.API.Server;
using Vintagestory.API.Util;
using Vintagestory.GameContent;

namespace Research
{
    /// <summary>The test bench. The server uses up the samples and decides every result; the client shows the test.</summary>
    public class BlockEntityLab : BlockEntityOpenableContainer
    {
        public const int FuelSlot = 0;
        public static readonly int[] MaterialSlots = { 1, 2 };

        // Client to server, then server to client
        public const int LightFire = 6000, CallMelted = 6001, Pour = 6002, Mark = 6003, Reply = 6010;

        readonly InventoryGeneric inventory;
        readonly Dictionary<string, HeatRun> runs = new();

        public override InventoryBase Inventory => inventory;
        public override string InventoryClassName => "researchlab";

        public BlockEntityLab() => inventory = new InventoryGeneric(3, null, null);

        ResearchSystem System => ResearchSystem.Of(Api);
        LabTestDef HeatTest => System.Content.HeatTest;

        public override bool OnPlayerRightClick(IPlayer byPlayer, BlockSelection blockSel)
        {
            if (Api.Side == EnumAppSide.Client) toggleInventoryDialogClient(byPlayer, () => new LabDialog(Lang.Get("research:lab-title"), Inventory, Pos, (ICoreClientAPI)Api));
            return true;
        }

        public override void OnReceivedClientPacket(IPlayer player, int packetid, byte[] data)
        {
            if (packetid < LightFire || packetid >= Reply)
            {
                base.OnReceivedClientPacket(player, packetid, data);
                return;
            }
            // Only someone allowed to open the bench can have it open
            if (!Inventory.HasOpened(player)) return;

            string uid = player.PlayerUID;
            LabReply reply = packetid switch
            {
                LightFire => StartHeat(uid),
                CallMelted => EndHeat(uid, SerializerUtil.Deserialize<double>(data)),
                Pour => PourBar(uid, SerializerUtil.Deserialize<int>(data)),
                Mark => MarkAnswer(uid, SerializerUtil.Deserialize<int>(data)),
                _ => null
            };
            if (reply != null) ((ICoreServerAPI)Api).Network.SendBlockEntityPacket((IServerPlayer)player, Pos, Reply, SerializerUtil.Serialize(reply));
        }

        public override void OnReceivedServerPacket(int packetid, byte[] data)
        {
            if (packetid == Reply) (invDialog as LabDialog)?.OnReply(SerializerUtil.Deserialize<LabReply>(data));
            else base.OnReceivedServerPacket(packetid, data);
        }

        // ---- Rules, on the server ----

        ItemStack Material(int index) => inventory[MaterialSlots[index]].Itemstack;

        /// <summary>The slot holding what a heat test would use.</summary>
        public ItemSlot SampleSlot => MaterialSlots.Select(slot => inventory[slot]).FirstOrDefault(slot => LabRules.Melts(HeatTest, slot.Itemstack));

        /// <summary>The mixing test for what is on the bench now.</summary>
        public LabTestDef MixTest => LabRules.MixFor(Api, System.Content.Tests, Material(0), Material(1));

        CombustibleProperties Fuel => inventory[FuelSlot].Itemstack?.Collectible.CombustibleProps is { BurnTemperature: > 0 } props ? props : null;

        void Use(ItemSlot slot, int amount)
        {
            slot.TakeOut(amount);
            slot.MarkDirty();
            MarkDirty();
        }

        /// <summary>Everyone close enough to watch learns along.</summary>
        IEnumerable<string> Watchers(string uid) => System.Server.Observers.Near(Pos).Append(uid).Distinct();

        public LabReply StartHeat(string uid)
        {
            runs.Remove(uid);
            if (Fuel == null) return new LabReply("need-fuel");
            ItemSlot slot = SampleSlot;
            if (slot == null) return new LabReply("need-sample");

            double meltsAt = slot.Itemstack.Collectible.CombustibleProps.MeltingPoint;
            var run = new HeatRun
            {
                Sample = Subjects.Of(slot.Itemstack),
                MaxTemperature = Fuel.BurnTemperature,
                MeltsAt = meltsAt,
                SoftensAt = meltsAt - HeatTest.SoftenFrom - Api.World.Rand.NextDouble() * (HeatTest.SoftenTo - HeatTest.SoftenFrom),
                StartedMs = Api.World.ElapsedMilliseconds
            };
            Use(inventory[FuelSlot], 1);
            Use(slot, 1);
            runs[uid] = run;
            return new LabReply("running", "") { Run = run };
        }

        public LabReply EndHeat(string uid, double calledAt)
        {
            if (!runs.Remove(uid, out HeatRun run)) return new LabReply("notrunning");

            // The player's screen says how hot it was, but it can't be hotter than the fire could have made it by now
            double possible = HeatRun.RoomTemperature + ((Api.World.ElapsedMilliseconds - run.StartedMs) / 1000.0 + 1) * HeatTest.HeatSpeeds.Max();
            if (double.IsNaN(calledAt)) return new LabReply("notrunning");
            calledAt = Math.Clamp(calledAt, HeatRun.RoomTemperature, Math.Max(HeatRun.RoomTemperature, Math.Min(run.MaxTemperature, possible)));

            var (low, high) = LabRules.Judge(HeatTest, calledAt, run.MeltsAt, System.Server.Observers.PrecisionOf(uid), Api.World.Rand.NextDouble());
            if (low == null && high == null) return new LabReply("heat-cold");

            string product = Subjects.Resolve(Api.World, run.Sample)?.CombustibleProps?.SmeltedStack?.ResolvedItemstack is ItemStack made ? Subjects.Of(made) : null;
            foreach (string watcher in Watchers(uid))
            {
                System.Server.Learn(watcher, new Fact(run.Sample, "heat", null, low, high));
                if (high == null || product == null || product == run.Sample) continue;
                System.Server.Learn(watcher, new Fact(run.Sample, "becomes/crucible", product));
                System.Server.Learn(watcher, new Fact(product, "madefrom/crucible", run.Sample));
            }

            if (high == null) return new LabReply(calledAt >= run.MaxTemperature ? "heat-spent" : "heat-early", Number(low.Value));
            return new LabReply(calledAt - run.MeltsAt <= HeatTest.Sharpest ? "heat-sharp" : "heat-late", Number(low.Value), Number(high.Value));
        }

        public LabReply PourBar(string uid, int share)
        {
            LabTestDef test = MixTest;
            if (test == null) return new LabReply("need-metals");
            if (Fuel == null) return new LabReply("need-fuel");
            AlloyRecipe recipe = LabRules.RecipeOf(Api, test);
            if (Fuel.BurnTemperature < recipe.Ingredients.Max(part => part.ResolvedItemstack.Collectible.CombustibleProps?.MeltingPoint ?? 0)) return new LabReply("fire-weak");
            if (MaterialSlots.Any(slot => inventory[slot].StackSize < test.Cost)) return new LabReply("need-metals");

            share = Math.Clamp(share, 1, test.MaxShare);
            var (strike, bend) = LabRules.Clues(test, share, LabRules.Shares(recipe, test));
            Use(inventory[FuelSlot], 1);
            foreach (int slot in MaterialSlots) Use(inventory[slot], test.Cost);

            string strikeText = "research:lab-strike-" + strike, bendText = "research:lab-bend-" + bend;
            foreach (string watcher in Watchers(uid))
            {
                System.Server.Record(watcher, new ExperimentEntry { Process = test.Process, Outcome = "research:log-bar", Args = new[] { share.ToString(CultureInfo.InvariantCulture), test.PartName, strikeText, bendText } });
            }
            return new LabReply("poured", strikeText, bendText) { Strike = strike + 1, Bend = bend + 1 };
        }

        public LabReply MarkAnswer(string uid, int share)
        {
            LabTestDef test = MixTest;
            if (test == null) return new LabReply("need-metals");
            string poured = share.ToString(CultureInfo.InvariantCulture);
            if (!System.BookOf(uid).Experiments.Any(entry => entry.Process == test.Process && entry.Args[0] == poured)) return new LabReply("mark-unpoured");

            AlloyRecipe recipe = LabRules.RecipeOf(Api, test);
            var (low, high) = LabRules.Shares(recipe, test);
            if (share < low || share > high) return new LabReply("mark-wrong");

            foreach (string watcher in Watchers(uid))
            {
                foreach (MetalAlloyIngredient part in recipe.Ingredients)
                {
                    var right = LabRules.Shares(part);
                    System.Server.Learn(watcher, new Fact(test.Alloy, "share/" + Subjects.Of(part.ResolvedItemstack), null, right.low, right.high));
                }
            }
            return new LabReply("mark-right", Number(low), Number(high), test.PartName);
        }

        static string Number(double value) => value.ToString("0.#", CultureInfo.InvariantCulture);
    }
}
