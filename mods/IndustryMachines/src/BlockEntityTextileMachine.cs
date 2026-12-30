using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace IndustryMachines
{
    /// <summary>
    /// The spinning wheel and the loom: fibre goes in, somebody works the machine, thread or cloth
    /// comes out. Which recipes it knows follows from the block's "machine" attribute.
    /// </summary>
    public class BlockEntityTextileMachine : BlockEntityContainer
    {
        /// <summary>A worker who hasn't been heard from for this long has let go.</summary>
        private const long WorkerTimeoutMs = 1000;

        private readonly InventoryGeneric inventory;
        private readonly Dictionary<string, long> workers = new Dictionary<string, long>();

        private IndustryMachinesModSystem mod;
        private TextileMachineRenderer renderer;
        private ILoadedSound sound;
        private bool working;
        private string chosenOutput;

        public override InventoryBase Inventory => inventory;
        public override string InventoryClassName => "textilemachine";

        /// <summary>The fibre to spin, or the loom's warp.</summary>
        public ItemSlot InputSlot => inventory[0];
        /// <summary>The loom's second thread. Always empty on a spinning wheel.</summary>
        public ItemSlot WeftSlot => inventory[1];
        public ItemSlot OutputSlot => inventory[2];

        public string Machine => Block?.Attributes?["machine"].AsString() ?? "";

        /// <summary>Seconds of work done on the current piece.</summary>
        public float WorkTime { get; private set; }

        /// <summary>1 while somebody works it. A powered version would return its axle's speed here.</summary>
        public virtual float Speed => working ? 1 : 0;

        public BlockEntityTextileMachine()
        {
            inventory = new InventoryGeneric(3, null, null)
            {
                OnGetAutoPushIntoSlot = (face, from) => face == BlockFacing.DOWN ? null : SlotFor(from.Itemstack),
                OnGetAutoPullFromSlot = face => face == BlockFacing.DOWN ? OutputSlot : null
            };
            inventory.SlotModified += OnSlotModified;
        }

        public override void Initialize(ICoreAPI api)
        {
            mod = api.ModLoader.GetModSystem<IndustryMachinesModSystem>();
            base.Initialize(api);

            if (api is ICoreClientAPI capi)
            {
                renderer = new TextileMachineRenderer(capi, this);
                RegisterGameTickListener(ClientTick, 100);
            }
            else
            {
                RegisterGameTickListener(ServerTick, 100);
            }
        }

        #region Recipes

        /// <summary>Everything the loaded threads can become, in recipe file order.</summary>
        public List<TextileRecipe> Choices
        {
            get
            {
                return mod == null || InputSlot.Empty
                    ? new List<TextileRecipe>()
                    : mod.Recipes.For(Machine).Where(r => r.TakesInput(InputSlot.Itemstack) && r.TakesWeft(WeftSlot.Itemstack)).ToList();
            }
        }

        public TextileRecipe Current
        {
            get
            {
                List<TextileRecipe> choices = Choices;
                return choices.Find(r => r.Output.Collectible.Code.ToString() == chosenOutput) ?? choices.FirstOrDefault();
            }
        }

        private bool HasEnough(TextileRecipe recipe)
        {
            return InputSlot.StackSize >= recipe.InputQuantity && WeftSlot.StackSize >= recipe.WeftQuantity;
        }

        private bool HasRoom(TextileRecipe recipe)
        {
            if (OutputSlot.Empty) return true;
            return OutputSlot.Itemstack.Collectible.GetMergableQuantity(OutputSlot.Itemstack, recipe.Output, EnumMergePriority.AutoMerge) >= recipe.Output.StackSize;
        }

        public bool CanWork => Current is TextileRecipe recipe && HasEnough(recipe) && HasRoom(recipe);

        /// <summary>Switches to the next thing the loaded threads can become. False if there is no choice.</summary>
        public bool NextChoice()
        {
            List<TextileRecipe> choices = Choices;
            if (choices.Count < 2) return false;

            TextileRecipe next = choices[(choices.IndexOf(Current) + 1) % choices.Count];
            chosenOutput = next.Output.Collectible.Code.ToString();
            WorkTime = 0;
            MarkDirty();
            return true;
        }

        #endregion

        #region Loading and unloading

        /// <summary>The slot this stack belongs in now, or null if the machine has no use for it or no room.</summary>
        private ItemSlot SlotFor(ItemStack stack)
        {
            if (stack == null || mod == null) return null;

            var recipes = mod.Recipes.For(Machine);
            if (InputSlot.Empty)
            {
                return recipes.Any(r => r.TakesInput(stack) && (WeftSlot.Empty || r.TakesWeft(WeftSlot.Itemstack))) ? InputSlot : null;
            }
            if (Fits(InputSlot, stack)) return InputSlot;
            if (WeftSlot.Empty)
            {
                return recipes.Any(r => r.TakesInput(InputSlot.Itemstack) && r.TakesWeft(stack)) ? WeftSlot : null;
            }
            return Fits(WeftSlot, stack) ? WeftSlot : null;
        }

        private static bool Fits(ItemSlot slot, ItemStack stack)
        {
            return slot.Itemstack.Collectible.GetMergableQuantity(slot.Itemstack, stack, EnumMergePriority.AutoMerge) > 0;
        }

        /// <summary>
        /// Threads can go in in either order: if what is loaded only makes sense as the weft of the
        /// new one, it moves over.
        /// </summary>
        private bool ShouldSwap(ItemStack stack)
        {
            return stack != null && mod != null && !InputSlot.Empty && WeftSlot.Empty && SlotFor(stack) == null
                && mod.Recipes.For(Machine).Any(r => r.TakesInput(stack) && r.TakesWeft(InputSlot.Itemstack));
        }

        public bool Accepts(ItemStack stack) => SlotFor(stack) != null || ShouldSwap(stack);

        /// <summary>Server side. Puts in as much of the stack as fits and returns how much that was.</summary>
        public int TryAdd(ItemSlot source)
        {
            if (ShouldSwap(source.Itemstack))
            {
                WeftSlot.Itemstack = InputSlot.Itemstack;
                InputSlot.Itemstack = null;
                WeftSlot.MarkDirty();
            }

            ItemSlot target = SlotFor(source.Itemstack);
            if (target == null) return 0;

            int moved = source.TryPutInto(Api.World, target, source.StackSize);
            if (moved > 0)
            {
                source.MarkDirty();
                target.MarkDirty();
            }
            return moved;
        }

        /// <summary>Server side. Takes out what is finished, else the weft, else the input.</summary>
        public ItemStack TakeOut()
        {
            ItemSlot slot = !OutputSlot.Empty ? OutputSlot : !WeftSlot.Empty ? WeftSlot : InputSlot;
            ItemStack stack = slot.TakeOutWhole();
            slot.MarkDirty();
            return stack;
        }

        private void OnSlotModified(int slotId)
        {
            if (Api == null) return;
            if (slotId != 2 && Current == null) WorkTime = 0;
            if (Api.Side == EnumAppSide.Server) MarkDirty();
        }

        #endregion

        #region Working

        public void SetWorker(string playerUid, bool on)
        {
            if (on) workers[playerUid] = Api.World.ElapsedMilliseconds;
            else workers.Remove(playerUid);
            UpdateWorking();
        }

        private void UpdateWorking()
        {
            // The server decides; clients get it with the next update.
            if (Api.Side != EnumAppSide.Server) return;

            bool now = workers.Count > 0 && CanWork;
            if (now == working) return;
            working = now;
            MarkDirty();
        }

        private void ServerTick(float dt)
        {
            if (workers.Count > 0)
            {
                long now = Api.World.ElapsedMilliseconds;
                foreach (string uid in workers.Where(w => now - w.Value > WorkerTimeoutMs).Select(w => w.Key).ToList()) workers.Remove(uid);
            }
            UpdateWorking();
            if (Speed <= 0) return;

            TextileRecipe recipe = Current;
            if (recipe == null) return;

            WorkTime += dt * Speed;
            if (WorkTime >= recipe.Seconds)
            {
                WorkTime = 0;
                Finish(recipe);
            }
        }

        private void Finish(TextileRecipe recipe)
        {
            InputSlot.TakeOut(recipe.InputQuantity);
            if (recipe.WeftQuantity > 0) WeftSlot.TakeOut(recipe.WeftQuantity);

            if (OutputSlot.Empty) OutputSlot.Itemstack = recipe.Output.Clone();
            else OutputSlot.Itemstack.StackSize += recipe.Output.StackSize;

            InputSlot.MarkDirty();
            WeftSlot.MarkDirty();
            OutputSlot.MarkDirty();
            UpdateWorking();
        }

        #endregion

        #region Client

        private void ClientTick(float dt)
        {
            if (working && Current is TextileRecipe recipe) WorkTime = Math.Min(recipe.Seconds, WorkTime + dt);

            if (!working)
            {
                StopSound();
                return;
            }
            if (sound != null) return;

            JsonObject props = Block.Attributes["workSound"];
            sound = ((ICoreClientAPI)Api).World.LoadSound(new SoundParams
            {
                Location = AssetLocation.Create(props["path"].AsString("game:sounds/block/quern"), Block.Code.Domain).WithPathAppendixOnce(".ogg"),
                ShouldLoop = true,
                Position = Pos.ToVec3f().Add(0.5f, 0.5f, 0.5f),
                DisposeOnFinish = false,
                Volume = props["volume"].AsFloat(0.5f),
                Pitch = props["pitch"].AsFloat(1f)
            });
            sound?.Start();
        }

        private void StopSound()
        {
            sound?.Stop();
            sound?.Dispose();
            sound = null;
        }

        /// <summary>Not calling the base: it adds a food spoilage line.</summary>
        public override void GetBlockInfo(IPlayer forPlayer, StringBuilder dsc)
        {
            if (InputSlot.Empty) dsc.AppendLine(Lang.Get("industrymachines:info-empty-" + Machine));
            else dsc.AppendLine(Lang.Get("industrymachines:info-loaded", InputSlot.StackSize, InputSlot.GetStackName()));
            if (!WeftSlot.Empty) dsc.AppendLine(Lang.Get("industrymachines:info-weft", WeftSlot.StackSize, WeftSlot.GetStackName()));

            if (Current is TextileRecipe recipe)
            {
                dsc.AppendLine(Lang.Get("industrymachines:info-making", recipe.Output.GetName(), Needs(recipe)));
                int choices = Choices.Count;
                if (choices > 1) dsc.AppendLine(Lang.Get("industrymachines:info-choices", choices));

                if (!HasRoom(recipe)) dsc.AppendLine(Lang.Get("industrymachines:info-full"));
                else if (!HasEnough(recipe)) dsc.AppendLine(Lang.Get("industrymachines:info-more"));
                else if (WorkTime > 0) dsc.AppendLine(Lang.Get("industrymachines:info-progress", (int)(100 * WorkTime / recipe.Seconds)));
            }
            else if (!InputSlot.Empty) dsc.AppendLine(Lang.Get("industrymachines:info-needsweft"));

            if (!OutputSlot.Empty) dsc.AppendLine(Lang.Get("industrymachines:info-output", OutputSlot.StackSize, OutputSlot.GetStackName()));
        }

        private string Needs(TextileRecipe recipe)
        {
            string needs = recipe.InputQuantity + "x " + InputSlot.GetStackName();
            return recipe.Weft == null ? needs : needs + ", " + recipe.WeftQuantity + "x " + WeftSlot.GetStackName();
        }

        #endregion

        public override void FromTreeAttributes(ITreeAttribute tree, IWorldAccessor worldForResolving)
        {
            base.FromTreeAttributes(tree, worldForResolving);
            WorkTime = tree.GetFloat("workTime");
            chosenOutput = tree.GetString("chosenOutput");
            // Saved worlds load with nobody at the wheel; only clients are told that somebody is.
            working = worldForResolving.Side == EnumAppSide.Client && tree.GetBool("working");
        }

        public override void ToTreeAttributes(ITreeAttribute tree)
        {
            base.ToTreeAttributes(tree);
            tree.SetFloat("workTime", WorkTime);
            if (chosenOutput != null) tree.SetString("chosenOutput", chosenOutput);
            tree.SetBool("working", working);
        }

        public override void OnBlockRemoved()
        {
            base.OnBlockRemoved();
            DisposeClient();
        }

        public override void OnBlockUnloaded()
        {
            base.OnBlockUnloaded();
            DisposeClient();
        }

        private void DisposeClient()
        {
            StopSound();
            renderer?.Dispose();
            renderer = null;
        }
    }
}
