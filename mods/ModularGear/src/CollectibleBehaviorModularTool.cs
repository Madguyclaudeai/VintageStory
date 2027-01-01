using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.GameContent;

namespace ModularGear
{
    [Flags]
    public enum EnumGearFault
    {
        None = 0,
        /// <summary>Blunt: works, slowly, and grinds the head away.</summary>
        Dull = 1,
        /// <summary>Binding worn out: works, but the head may come off.</summary>
        Loose = 2,
        HeadOff = 4,
        HandleBroken = 8,
        StringBroken = 16,
        HeadSpent = 32,
        /// <summary>Shield boards split: still blocks, but far less.</summary>
        Split = 64,

        Unusable = HeadOff | HandleBroken | StringBroken | HeadSpent
    }

    /// <summary>
    /// Makes a tool out of parts that wear separately. Attached to vanilla tools by <see cref="ModularGearSystem"/>, last in the
    /// list so that it sees durability and stats after the vanilla buffs.
    /// </summary>
    public class CollectibleBehaviorModularTool : CollectibleBehavior, IContainedMeshSource
    {
        /// <summary>A tool never reaches 0 durability: thrown spears and some vanilla code destroy it there.</summary>
        private const int EdgeFloor = 1;

        public ToolSetup Setup { get; private set; } = new ToolSetup();
        private GearTuning Tuning => Setup.Tuning;
        private ICoreAPI api;
        private ModularGearSystem system;

        public CollectibleBehaviorModularTool(CollectibleObject collObj) : base(collObj)
        {
        }

        public override void Initialize(JsonObject properties)
        {
            base.Initialize(properties);
            Setup = properties.AsObject<ToolSetup>() ?? new ToolSetup();
        }

        /// <summary>Stands in for OnLoaded, which bows, slings and hoes never pass on to their behaviors.</summary>
        internal void Attach(ICoreAPI api, ModularGearSystem system)
        {
            this.api = api;
            this.system = system;
        }

        // --- Condition ---

        public EnumGearFault GetFaults(ItemStack stack)
        {
            GearState state = new GearState(stack);
            EnumGearFault faults = EnumGearFault.None;

            bool worn = collObj.GetRemainingDurability(stack) <= EdgeFloor;
            if (worn) faults |= Setup.Sharpenable ? EnumGearFault.Dull : Setup.WorksWhenWorn ? EnumGearFault.Split : EnumGearFault.HeadSpent;
            if (state.HeadLife < Tuning.CrackedAt - 0.001f) faults |= EnumGearFault.HeadSpent;
            if (state.HeadOff) faults |= EnumGearFault.HeadOff;
            if (Setup.HasPart(PartKind.Handle) && state.IsWornOut(PartKind.Handle)) faults |= EnumGearFault.HandleBroken;
            if (Setup.HasPart(PartKind.String) && state.IsWornOut(PartKind.String)) faults |= EnumGearFault.StringBroken;
            if (Setup.HasPart(PartKind.Binding) && state.IsWornOut(PartKind.Binding)) faults |= EnumGearFault.Loose;
            return faults;
        }

        public bool IsUsable(ItemStack stack) => (GetFaults(stack) & EnumGearFault.Unusable) == 0;

        /// <summary>Share of the edge that is left, 0 to 1.</summary>
        public float GetEdge(ItemStack stack)
        {
            int max = collObj.GetMaxDurability(stack);
            return max <= 0 ? 1f : GameMath.Clamp((float)collObj.GetRemainingDurability(stack) / max, 0f, 1f);
        }

        /// <summary>Stats of the fitted part, or of the plain one a vanilla tool comes with.</summary>
        public PartStats GetPartStats(ItemStack stack, string kind)
        {
            string code = new GearState(stack).GetPart(kind);
            PartStats stats = code == null ? null : system?.GetPart(code);
            return stats ?? DefaultStats(kind);
        }

        private PartStats DefaultStats(string kind)
        {
            if (kind == PartKind.Guard) return new PartStats { Kinds = new[] { kind }, Life = 0f };

            float life = kind == PartKind.Handle ? Tuning.DefaultHandleLife : kind == PartKind.Binding ? Tuning.DefaultBindingLife : Tuning.DefaultStringLife;
            return new PartStats { Kinds = new[] { kind }, Life = life };
        }

        // --- Wear ---

        public override int GetMaxDurability(ItemStack itemstack, int durability, ref EnumHandling bhHandling)
        {
            float headLife = new GearState(itemstack).HeadLife;
            if (headLife >= 1f || durability <= 0) return durability;

            bhHandling = EnumHandling.Handled;
            return Math.Max(EdgeFloor + 1, (int)Math.Round(durability * headLife));
        }

        public override void OnDamageItem(IWorldAccessor world, Entity byEntity, ItemSlot itemslot, ref int amount, ref EnumHandling bhHandling)
        {
            // Nothing is ever destroyed, so vanilla's own durability loss is replaced
            bhHandling = EnumHandling.PreventDefault;

            ItemStack stack = itemslot.Itemstack;
            if (stack == null || amount <= 0) return;
            EnumGearFault before = GetFaults(stack);
            if ((before & EnumGearFault.Unusable) != 0) return;

            GearState state = new GearState(stack);
            // Parts are measured in full lives of the edge of a new tool, quenching bonus included
            float use = amount / Math.Max(1f, collObj.GetMaxDurability(stack) / state.HeadLife);

            if ((before & EnumGearFault.Dull) != 0) state.HeadLife -= use * Tuning.DullWear;
            else collObj.SetDurability(stack, Math.Max(EdgeFloor, collObj.GetRemainingDurability(stack) - amount));

            foreach (string kind in Setup.Parts)
            {
                float life = GetPartStats(stack, kind).Life;
                if (life <= 0f) continue;
                if (kind == PartKind.Binding && Setup.Hafting == EnumHafting.Socketed) life *= Tuning.SocketedBindingLife;
                state.SetWear(kind, state.GetWear(kind) + use / life);
            }

            if (world.Side != EnumAppSide.Server) return;

            if ((before & EnumGearFault.Loose) != 0 && world.Rand.NextDouble() < Tuning.HeadOffChance) state.HeadOff = true;

            EnumGearFault news = GetFaults(stack) & ~before;
            if (news != EnumGearFault.None && byEntity != null) Announce(world, byEntity, news);
        }

        private static void Announce(IWorldAccessor world, Entity byEntity, EnumGearFault news)
        {
            if ((news & EnumGearFault.Unusable) != 0) world.PlaySoundAt(new AssetLocation("sounds/effect/toolbreak"), byEntity, null);

            if ((byEntity as EntityPlayer)?.Player is IServerPlayer player)
            {
                string key = FaultKey(news);
                player.SendIngameError("modulargear-" + key, Lang.GetL(player.LanguageCode, "modulargear:became-" + key));
            }
        }

        /// <summary>The fault that matters most, as used in the language keys.</summary>
        public static string FaultKey(EnumGearFault faults)
        {
            if ((faults & EnumGearFault.HeadOff) != 0) return "headoff";
            if ((faults & EnumGearFault.HandleBroken) != 0) return "handlebroken";
            if ((faults & EnumGearFault.StringBroken) != 0) return "stringbroken";
            if ((faults & EnumGearFault.HeadSpent) != 0) return "headspent";
            if ((faults & EnumGearFault.Loose) != 0) return "loose";
            if ((faults & EnumGearFault.Split) != 0) return "split";
            return "dull";
        }

        // --- Sharpening ---

        public bool CanSharpen(ItemStack stack)
        {
            return Setup.Sharpenable
                && (GetFaults(stack) & (EnumGearFault.HeadSpent | EnumGearFault.HeadOff)) == 0
                && GetEdge(stack) < 0.995f
                && new GearState(stack).HeadLife > Tuning.CrackedAt + 0.005f;
        }

        /// <summary>
        /// Restores up to <paramref name="share"/> of the edge, for <paramref name="loss"/> of the head per full edge.
        /// Stops before the head would crack, so sharpening never ruins a tool.
        /// </summary>
        public void Sharpen(ItemStack stack, float loss, float share = 1f)
        {
            GearState state = new GearState(stack);
            float edge = GetEdge(stack);
            float gain = Math.Min(share, 1f - edge);

            float spare = Math.Max(0f, state.HeadLife - Tuning.CrackedAt);
            if (loss > 0f) gain = Math.Min(gain, spare / loss);

            state.HeadLife -= gain * loss;
            SetEdge(stack, edge + gain);
        }

        private void SetEdge(ItemStack stack, float edge)
        {
            int max = collObj.GetMaxDurability(stack);
            collObj.SetDurability(stack, GameMath.Clamp((int)Math.Round(max * edge), EdgeFloor, max));
        }

        // --- Stats ---

        public override Dictionary<EnumBlockMaterial, float> GetMiningSpeeds(ItemSlot slot, ref EnumHandling bhHandling)
        {
            ItemStack stack = slot?.Itemstack;
            if (stack == null || collObj.MiningSpeed == null) return null;

            EnumGearFault faults = GetFaults(stack);
            bool unusable = (faults & EnumGearFault.Unusable) != 0;
            float factor = 1f;
            foreach (string kind in Setup.Parts) factor *= GetPartStats(stack, kind).Speed;
            if ((faults & EnumGearFault.Dull) != 0) factor *= Tuning.DullSpeed;
            if ((faults & EnumGearFault.Loose) != 0) factor *= Tuning.LooseSpeed;
            if (!unusable && factor == 1f) return null;

            // Keep every material: vanilla looks some of them up without checking. 1 is the speed of a bare hand.
            var speeds = new Dictionary<EnumBlockMaterial, float>(collObj.MiningSpeed.Count);
            foreach (var (material, speed) in collObj.MiningSpeed)
            {
                speeds[material] = unusable ? Math.Min(1f, speed) : Math.Max(Math.Min(1f, speed), speed * factor);
            }

            bhHandling = EnumHandling.Handled;
            return speeds;
        }

        public override float GetAttackPower(ItemStack itemstack, float attackPower, ref EnumHandling bhHandling)
        {
            EnumGearFault faults = GetFaults(itemstack);
            bhHandling = EnumHandling.Handled;

            if ((faults & EnumGearFault.Unusable) != 0) return Math.Min(0.5f, attackPower);
            foreach (string kind in Setup.Parts) attackPower *= GetPartStats(itemstack, kind).Attack;
            if ((faults & EnumGearFault.Dull) != 0) attackPower *= Setup.DullAttack;
            return attackPower;
        }

        // --- Crafting ---

        public override void OnCreatedByCrafting(ItemSlot[] allInputSlots, ItemSlot outputSlot, IRecipeBase byRecipe, ref EnumHandling bhHandling)
        {
            ItemStack output = outputSlot.Itemstack;
            GearOp? op = GearRecipes.GetOp(byRecipe);

            if (op == null || op == GearOp.Assemble)
            {
                Assemble(allInputSlots, output);
                return;
            }

            ItemStack tool = FindTool(allInputSlots)?.Itemstack;
            if (tool == null) return;
            output.Attributes = tool.Attributes.Clone();
            GearState state = new GearState(output);

            switch (op)
            {
                case GearOp.Handle:
                case GearOp.Binding:
                case GearOp.String:
                case GearOp.Guard:
                    FitParts(allInputSlots, output);
                    // Whether a new handle or a new binding, the head has just been put back on
                    if (op != GearOp.Guard) state.HeadOff = false;
                    break;

                case GearOp.NewHead:
                    state.HeadLife = 1f;
                    output.Attributes.RemoveAttribute("durability");
                    break;

                case GearOp.Sharpen:
                    PartStats stone = allInputSlots.Select(s => system.GetPart(s.Itemstack)).FirstOrDefault(p => p?.Is(PartKind.Whetstone) == true);
                    Sharpen(output, stone?.SharpenLoss ?? 0.25f);
                    break;
            }
        }

        private void Assemble(ItemSlot[] inputs, ItemStack output)
        {
            FitParts(inputs, output);

            ItemStack head = inputs.FirstOrDefault(s => s.Itemstack?.Collectible.HasBehavior<CollectibleBehaviorModularHead>() == true)?.Itemstack;
            if (head == null) return;

            new GearState(output).HeadFromLoose(head);
            float edge = new GearState(head).LooseEdge;
            if (edge < 1f) SetEdge(output, edge);
        }

        private void FitParts(ItemSlot[] inputs, ItemStack output)
        {
            GearState state = new GearState(output);
            foreach (ItemSlot slot in inputs)
            {
                PartStats part = system.GetPart(slot.Itemstack);
                string kind = part?.Kinds.FirstOrDefault(Setup.HasPart);
                if (kind == null) continue;

                state.Fit(kind, slot.Itemstack.Collectible.Code, new GearState(slot.Itemstack).LooseWear);
            }
        }

        private ItemSlot FindTool(ItemSlot[] inputs) => inputs.FirstOrDefault(s => s.Itemstack?.Collectible == collObj);

        /// <summary>Leaves the replaced part in the grid if it can be used again.</summary>
        public override bool ConsumeCraftingIngredients(ItemSlot[] slots, ItemSlot outputSlot, IRecipeBase matchingRecipe, ref EnumHandling handling)
        {
            string kind = GearRecipes.GetOp(matchingRecipe) switch
            {
                GearOp.Handle => PartKind.Handle,
                GearOp.Binding => PartKind.Binding,
                GearOp.String => PartKind.String,
                GearOp.Guard => PartKind.Guard,
                _ => null
            };
            if (kind == null) return false;

            ItemSlot toolSlot = FindTool(slots);
            ItemSlot partSlot = slots.FirstOrDefault(s => system.GetPart(s.Itemstack)?.Is(kind) == true);
            ItemStack oldPart = toolSlot == null || partSlot == null ? null : TakeOut(toolSlot.Itemstack, kind);
            if (oldPart == null) return false;

            handling = EnumHandling.PreventSubsequent;
            toolSlot.Itemstack = oldPart;
            toolSlot.MarkDirty();
            partSlot.TakeOut(1);
            partSlot.MarkDirty();
            return true;
        }

        /// <summary>The part as a loose item, null if it is broken, not worth keeping or can't be told from a plain one.</summary>
        public ItemStack TakeOut(ItemStack tool, string kind)
        {
            GearState state = new GearState(tool);
            float wear = state.GetWear(kind);
            string code = state.GetPart(kind);
            bool known = code != null;
            if (!known && !Setup.DefaultParts.TryGetValue(kind, out code)) return null;

            // Plain sticks only come back unused, or the inventory fills up with half-worn ones
            PartStats stats = system.GetPart(code);
            if (wear >= 1f || stats == null || (wear > 0f && !(known && stats.Recoverable))) return null;
            if (kind != PartKind.Handle && !stats.Recoverable) return null;

            Item item = api.World.GetItem(new AssetLocation(code));
            if (item == null) return null;
            ItemStack part = new ItemStack(item);
            new GearState(part).LooseWear = wear;
            return part;
        }

        // --- Text ---

        public override void GetHeldItemName(StringBuilder sb, ItemStack itemStack)
        {
            EnumGearFault faults = GetFaults(itemStack);
            if (faults != EnumGearFault.None) sb.Append(Lang.Get("modulargear:namesuffix-" + FaultKey(faults)));
        }

        public override void GetHeldItemInfo(ItemSlot inSlot, StringBuilder dsc, IWorldAccessor world, bool withDebugInfo)
        {
            ItemStack stack = inSlot.Itemstack;
            GearState state = new GearState(stack);
            EnumGearFault faults = GetFaults(stack);

            dsc.AppendLine();
            if (Setup.Sharpenable)
            {
                float usable = (state.HeadLife - Tuning.CrackedAt) / (1f - Tuning.CrackedAt);
                dsc.AppendLine(Lang.Get("modulargear:info-head", Percent(usable)));
            }

            foreach (string kind in Setup.Parts)
            {
                string code = state.GetPart(kind);
                if (code == null && kind == PartKind.Guard) continue;
                if (code == null) Setup.DefaultParts.TryGetValue(kind, out code);
                Item item = code == null ? null : world.GetItem(new AssetLocation(code));
                string name = item == null ? Lang.Get("modulargear:plain-" + kind) : item.GetHeldItemName(new ItemStack(item));
                dsc.AppendLine(Lang.Get("modulargear:info-" + kind, name, Percent(1f - state.GetWear(kind))));
            }

            foreach (EnumGearFault fault in Enum.GetValues<EnumGearFault>())
            {
                if (fault == EnumGearFault.None || fault == EnumGearFault.Unusable || (faults & fault) == 0) continue;
                string color = (fault & EnumGearFault.Unusable) != 0 ? "#ff7070" : "#e0b060";
                dsc.AppendLine("<font color=\"" + color + "\">" + Lang.Get("modulargear:fix-" + FaultKey(fault)) + "</font>");
            }
        }

        private static int Percent(float share) => (int)Math.Ceiling(100f * GameMath.Clamp(share, 0f, 1f));

        // --- Looks ---

        public override void OnBeforeRender(ICoreClientAPI capi, ItemStack itemstack, EnumItemRenderTarget target, ref ItemRenderInfo renderinfo)
        {
            string key = MeshKey(itemstack);
            if (key == null) return;

            MultiTextureMeshRef mesh = system?.Meshes.GetOrCreate(key, () => BuildMesh(capi, itemstack, capi.ItemTextureAtlas));
            if (mesh != null) renderinfo.ModelRef = mesh;
        }

        /// <summary>Null when the tool looks like the vanilla one.</summary>
        private string MeshKey(ItemStack stack)
        {
            if (collObj is not Item || Setup.Textures == null) return null;

            GearState state = new GearState(stack);
            string key = null;
            foreach (string kind in Setup.Parts)
            {
                string code = state.GetPart(kind);
                if (code != null && Setup.Textures.ContainsKey(kind) && system?.GetPart(code)?.Texture != null) key += "|" + kind + "=" + code;
            }
            return key == null ? null : collObj.Code + key;
        }

        private MeshData BuildMesh(ICoreClientAPI capi, ItemStack stack, ITextureAtlasAPI atlas)
        {
            GearState state = new GearState(stack);
            var replaced = new Dictionary<string, AssetLocation>();
            foreach (string kind in Setup.Parts)
            {
                string code = state.GetPart(kind);
                AssetLocation texture = code == null ? null : system.GetPart(code)?.Texture;
                if (texture == null || Setup.Textures?.TryGetValue(kind, out string[] codes) != true) continue;
                foreach (string textureCode in Setup.Textures[kind]) replaced[textureCode] = texture;
            }

            Item item = (Item)collObj;
            capi.Tesselator.TesselateItem(item, out MeshData mesh, new PartTextureSource(capi, atlas, item, replaced));
            return mesh;
        }

        public MeshData GenMesh(ItemSlot slot, ITextureAtlasAPI targetAtlas, BlockPos atBlockPos)
        {
            return BuildMesh(api as ICoreClientAPI, slot.Itemstack, targetAtlas);
        }

        public string GetMeshCacheKey(ItemSlot slot) => MeshKey(slot.Itemstack) ?? collObj.Code.ToString();
    }
}
