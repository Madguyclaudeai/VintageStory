using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Config;
using Vintagestory.API.Util;
using Vintagestory.GameContent;

namespace ModularGear
{
    /// <summary>One outer piece of armour. Left and right pieces are the same item; the slot decides the side.</summary>
    public class ItemArmorPiece : Item, IWearableStatsSupplier, IWearableShapeSupplier, IAttachableToEntity
    {
        public const string StatsAttribute = "modulargearPiece";

        private PieceStats stats;
        private Item source;
        private ProtectionModifiers protection;
        private StatModifiers modifiers;
        private ArmorSystem system;

        public PieceStats Stats => stats;
        public Item Source => source;

        public override void OnLoaded(ICoreAPI api)
        {
            base.OnLoaded(api);
            system = api.ModLoader.GetModSystem<ArmorSystem>();
            stats = Attributes?[StatsAttribute].AsObject<PieceStats>();
            source = stats?.Source == null ? null : api.World.GetItem(stats.Source);
        }

        // --- Slots ---

        public bool Fits(EnumArmorSlot slot)
        {
            return stats != null && (slot.ToString() == stats.Slot || slot.ToString() == stats.Slot + ArmorZones.SideOf(slot));
        }

        public EnumBodyZone[] ZonesIn(EnumArmorSlot slot)
        {
            return stats == null ? Array.Empty<EnumBodyZone>() : ArmorZones.Resolve(stats.Zones, ArmorZones.SideOf(slot));
        }

        public override void OnHeldInteractStart(ItemSlot slot, EntityAgent byEntity, BlockSelection blockSel, EntitySelection entitySel, bool firstEvent, ref EnumHandHandling handling)
        {
            if (!byEntity.Controls.ShiftKey && byEntity is EntityPlayer player)
            {
                IInventory worn = player.Player?.InventoryManager.GetOwnInventory(GlobalConstants.characterInvClassName);
                var slots = worn?.OfType<ItemSlotArmor>().Where(s => s.CanHold(slot)).ToList();
                ItemSlotArmor target = slots?.FirstOrDefault(s => s.Empty) ?? slots?.FirstOrDefault();
                if (target?.TryFlipWith(slot) == true)
                {
                    handling = EnumHandHandling.PreventDefault;
                    return;
                }
            }
            base.OnHeldInteractStart(slot, byEntity, blockSel, entitySel, firstEvent, ref handling);
        }

        // --- Stats ---

        /// <summary>Read late, because the vanilla item may load after this one.</summary>
        private IWearableStatsSupplier SourceStats => source?.GetCollectibleInterface<IWearableStatsSupplier>();

        public bool IsArmorType(ItemSlot slot) => true;

        /// <summary>Unknown keeps it out of the vanilla slots.</summary>
        public EnumCharacterDressType GetDressType(ItemSlot slot) => EnumCharacterDressType.Unknown;

        public ProtectionModifiers GetProtectionModifiers(ItemSlot slot)
        {
            return protection ??= SourceStats?.GetProtectionModifiers(new DummySlot(new ItemStack(source)));
        }

        public StatModifiers GetStatModifiers(ItemSlot slot)
        {
            if (modifiers != null || SourceStats?.GetStatModifiers(new DummySlot(new ItemStack(source))) is not { } whole) return modifiers;

            return modifiers = new StatModifiers
            {
                walkSpeed = whole.walkSpeed * stats.Weight,
                hungerrate = whole.hungerrate * stats.Weight,
                healingeffectivness = whole.healingeffectivness * stats.Weight,
                rangedWeaponsAcc = whole.rangedWeaponsAcc * stats.Weight,
                rangedWeaponsSpeed = whole.rangedWeaponsSpeed * stats.Weight,
                canEat = whole.canEat
            };
        }

        /// <summary>The torso piece makes the noise for the whole harness.</summary>
        public AssetLocation[] GetFootStepSounds(ItemSlot slot)
        {
            return stats?.Slot == nameof(EnumArmorSlot.Breastplate) ? SourceStats?.GetFootStepSounds(slot) : null;
        }

        public float GetMaxWarmth(ItemSlot slot) => 0;

        // --- Mending ---

        public override void OnCreatedByCrafting(ItemSlot[] allInputslots, ItemSlot outputSlot, IRecipeBase byRecipe)
        {
            base.OnCreatedByCrafting(allInputslots, outputSlot, byRecipe);
            if (GearRecipes.GetOp(byRecipe) != GearOp.MendArmor) return;

            ItemStack old = allInputslots.FirstOrDefault(s => s.Itemstack?.Collectible == this)?.Itemstack;
            if (old == null) return;

            outputSlot.Itemstack.Attributes = old.Attributes.Clone();
            int max = GetMaxDurability(outputSlot.Itemstack);
            SetDurability(outputSlot.Itemstack, Math.Min(max, GetRemainingDurability(old) + (int)Math.Ceiling(max * system.Tuning.MendShare)));
        }

        // --- Tooltip ---

        public override void GetHeldItemInfo(ItemSlot inSlot, StringBuilder dsc, IWorldAccessor world, bool withDebugInfo)
        {
            base.GetHeldItemInfo(inSlot, dsc, world, withDebugInfo);
            if (stats == null || GetProtectionModifiers(inSlot) is not { } guard) return;

            if (GetRemainingDurability(inSlot.Itemstack) <= 0)
            {
                dsc.AppendLine("<font color=\"#ff8484\">" + Lang.Get("modulargear:armor-battered", (int)(100 * system.Tuning.BatteredProtection)) + "</font>");
            }
            dsc.AppendLine(Lang.Get("modulargear:armor-covers", string.Join(", ", stats.Zones.Select(z => Lang.Get("modulargear:zone-" + z.ToLowerInvariant())))));
            dsc.AppendLine(Lang.Get("Flat damage reduction: {0} hp", guard.FlatDamageReduction));
            dsc.AppendLine(Lang.Get("Percent protection: {0}%", (int)(100 * guard.RelativeProtection)));
            dsc.AppendLine(Lang.Get("Protection tier: {0}", guard.ProtectionTier));
            dsc.AppendLine(Lang.Get("modulargear:armor-gap", Math.Round(100 * ArmorHit.GapOf(this, inSlot.Itemstack, 1, system.Tuning))));

            StatModifiers effects = GetStatModifiers(inSlot);
            if (effects?.walkSpeed != 0) dsc.AppendLine(Lang.Get("modulargear:armor-walkspeed", Math.Round(100 * effects.walkSpeed, 1)));
            if (effects?.hungerrate != 0) dsc.AppendLine(Lang.Get("modulargear:armor-hunger", Math.Round(100 * effects.hungerrate, 1)));
        }

        public override WorldInteraction[] GetHeldInteractionHelp(ItemSlot inSlot)
        {
            return new[] { new WorldInteraction { ActionLangCode = "heldhelp-dress", MouseButton = EnumMouseButton.Right } }.Append(base.GetHeldInteractionHelp(inSlot));
        }

        // --- Worn look ---

        public bool IsAttachable(Entity toEntity, ItemStack itemStack) => stats != null;
        public string GetCategoryCode(ItemStack stack) => Code.Path;
        public CompositeShape GetAttachedShape(ItemStack stack, string slotCode) => Shape;
        public string GetTexturePrefixCode(ItemStack stack) => "modulargear-" + Code.Path + "-" + ArmorPatches.DrawnSide + "-";
        public int RequiresBehindSlots { get; set; }

        public string[] GetDisableElements(ItemStack stack)
        {
            if (stats == null) return null;
            string[] like = stats.HidesLikeSource && source != null ? IAttachableToEntity.FromCollectible(source)?.GetDisableElements(new ItemStack(source)) : null;
            return like == null ? stats.Hides : stats.Hides.Append(like);
        }

        public string[] GetKeepElements(ItemStack stack)
        {
            return stats?.HidesLikeSource == true && source != null ? IAttachableToEntity.FromCollectible(source)?.GetKeepElements(new ItemStack(source)) : null;
        }

        public void CollectTextures(ItemStack stack, Shape shape, string texturePrefixCode, Dictionary<string, CompositeTexture> intoDict)
        {
            IAttachableToEntity.CollectTexturesFromCollectible(stack, texturePrefixCode, shape, intoDict);
        }

        public Shape GetShape(ItemStack stack, Entity forEntity, string texturePrefixCode)
        {
            Shape shape = ArmorShapes.Build(api, this, ArmorPatches.DrawnSide);
            float damage = Math.Max(0, 1 - (float)GetRemainingDurability(stack) / GetMaxDurability(stack) * 1.1f);
            shape.SubclassForStepParenting(texturePrefixCode, damage);
            shape.ResolveReferences(api.World.Logger, Code.ToString());
            return shape;
        }

        // --- Look in the hand, the inventory and on the ground ---

        public override void OnBeforeRender(ICoreClientAPI capi, ItemStack itemstack, EnumItemRenderTarget target, ref ItemRenderInfo renderinfo)
        {
            base.OnBeforeRender(capi, itemstack, target, ref renderinfo);
            PartMeshCache cache = capi.ModLoader.GetModSystem<ModularGearSystem>().Meshes;
            MultiTextureMeshRef mesh = cache.GetOrCreate(Code.ToString(), () => ArmorShapes.BuildItemMesh(capi, this));
            if (mesh != null) renderinfo.ModelRef = mesh;
        }
    }

    /// <summary>A padded garment with mail sewn on: draws those elements with the item's "mail" texture.</summary>
    public class ItemMailedGarment : Item, IWearableShapeSupplier
    {
        public Shape GetShape(ItemStack stack, Entity forEntity, string texturePrefixCode)
        {
            string[] mailed = Attributes?["mailElements"].AsArray<string>();
            Shape shape = Vintagestory.API.Common.Shape.TryGet(api, Shape.Base.CopyWithPathPrefixAndAppendixOnce("shapes/", ".json"));
            if (shape == null || mailed == null) return null;

            foreach (ShapeElement root in shape.Elements)
            {
                root.WalkRecursive(element =>
                {
                    if (!mailed.Any(m => WildcardUtil.Match(m, element.Name))) return;
                    foreach (ShapeElementFace face in element.FacesResolved)
                    {
                        if (face != null) face.Texture = "mail";
                    }
                });
            }
            shape.SubclassForStepParenting(texturePrefixCode, 0);
            shape.ResolveReferences(api.World.Logger, Code.ToString());
            return shape;
        }
    }
}
