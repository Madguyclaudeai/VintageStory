using System;
using System.Text;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.API.Util;

namespace IndustryMachines
{
    /// <summary>
    /// Gives an animal a fleece that shears take off and that grows back by itself. Leaving it unshorn
    /// costs nothing: a full fleece just waits. A carcass can be shorn too.
    /// </summary>
    public class EntityBehaviorShearable : EntityBehavior
    {
        public const string Code = "industrymachines.shearable";

        private const string LastShornKey = "industrymachines:lastShornTotalDays";
        private const int ShearsWear = 5;

        private AssetLocation woolCode;
        private int fullYield;
        private float regrowDays;

        public EntityBehaviorShearable(Entity entity) : base(entity) { }

        public override string PropertyName() => Code;

        public override void Initialize(EntityProperties properties, JsonObject attributes)
        {
            base.Initialize(properties, attributes);
            woolCode = AssetLocation.Create(attributes["wool"].AsString("wool"), "industrymachines");
            fullYield = attributes["yield"].AsInt(6);
            regrowDays = attributes["regrowDays"].AsFloat(18);
        }

        /// <summary>0 just after shearing, 1 when full. An animal that was never shorn has a full fleece.</summary>
        public float Fleece
        {
            get
            {
                if (!entity.WatchedAttributes.HasAttribute(LastShornKey)) return 1;
                double days = entity.World.Calendar.TotalDays - entity.WatchedAttributes.GetDouble(LastShornKey);
                return GameMath.Clamp((float)(days / regrowDays), 0, 1);
            }
        }

        /// <summary>What shearing would give now.</summary>
        public int WoolNow => (int)Math.Floor(fullYield * Fleece + 0.001f);

        /// <summary>Server side. Takes the fleece off and returns it, or null if there is nothing worth taking.</summary>
        public ItemStack Shear()
        {
            Item wool = entity.World.GetItem(woolCode);
            int quantity = WoolNow;
            if (wool == null || quantity < 1) return null;

            entity.WatchedAttributes.SetDouble(LastShornKey, entity.World.Calendar.TotalDays);
            entity.WatchedAttributes.MarkPathDirty(LastShornKey);
            return new ItemStack(wool, quantity);
        }

        public override void OnInteract(EntityAgent byEntity, ItemSlot itemslot, Vec3d hitPosition, EnumInteractMode mode, ref EnumHandling handled)
        {
            if (mode != EnumInteractMode.Interact || itemslot?.Itemstack?.Collectible.Tool != EnumTool.Shears || WoolNow < 1) return;

            handled = EnumHandling.PreventSubsequent;
            if (entity.World.Side != EnumAppSide.Server) return;

            ItemStack wool = Shear();
            if (wool == null) return;

            entity.World.PlaySoundAt(new AssetLocation("game:sounds/block/leafy-picking"), entity, null, true, 16);
            itemslot.Itemstack.Collectible.DamageItem(entity.World, byEntity, itemslot, ShearsWear);
            itemslot.MarkDirty();
            if (!byEntity.TryGiveItemStack(wool)) entity.World.SpawnItemEntity(wool, entity.Pos.XYZ.Add(0, 0.5, 0));
        }

        public override void GetInfoText(StringBuilder infotext)
        {
            float fleece = Fleece;
            infotext.AppendLine(fleece >= 1
                ? Lang.Get("industrymachines:fleece-full")
                : Lang.Get("industrymachines:fleece-growing", (int)(100 * fleece)));
        }

        public override WorldInteraction[] GetInteractionHelp(IClientWorldAccessor world, EntitySelection es, IClientPlayer player, ref EnumHandling handled)
        {
            if (WoolNow < 1) return base.GetInteractionHelp(world, es, player, ref handled);
            return new[]
            {
                new WorldInteraction
                {
                    ActionLangCode = "industrymachines:help-shear",
                    MouseButton = EnumMouseButton.Right,
                    Itemstacks = ObjectCacheUtil.GetToolStacks(world.Api, EnumTool.Shears)
                }
            };
        }
    }
}
