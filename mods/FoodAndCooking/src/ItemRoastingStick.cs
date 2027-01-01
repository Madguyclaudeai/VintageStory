using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.API.Util;
using Vintagestory.GameContent;

namespace FoodAndCooking
{
    /// <summary>
    /// A stick to hold food over a fire with. Food is clicked onto it in the inventory, up to four pieces.
    /// Holding shift and the right mouse button on a burning fire cooks it, by the same rules as the spit but
    /// faster, for as long as the player stays there. Letting go keeps the progress.
    /// </summary>
    public class ItemRoastingStick : Item
    {
        public const int MaxPieces = 4;
        /// <summary>Of the time the spit takes.</summary>
        private const float TimeShare = 0.4f;
        /// <summary>A firepit or fireplace gives 10, a forge or bloomery 7, embers next to nothing.</summary>
        private const float HotEnough = 7;
        private const float ServedTemperature = 150;
        private const string FoodKey = "food", DoneKey = "roasted", Job = "roast";

        private float lastEffect;

        private FoodSystem Food => api.ModLoader.GetModSystem<FoodSystem>();

        #region What is on it

        /// <summary>Loose slots with copies of the food; Store writes them back. Aged lets it spoil for the time it was on the stick.</summary>
        public List<ItemSlot> Load(ItemStack stick, bool aged = false)
        {
            var slots = new List<ItemSlot>();
            if (stick.Attributes[FoodKey] is not ITreeAttribute tree) return slots;
            for (int i = 0; i < MaxPieces; i++)
            {
                ItemStack piece = tree.GetItemstack(i.ToString())?.Clone();
                if (piece?.ResolveBlockOrItem(api.World) == true) slots.Add(new DummySlot(piece));
            }
            if (aged) foreach (ItemSlot slot in slots) slot.Itemstack.Collectible.UpdateAndGetTransitionStates(api.World, slot);
            return slots;
        }

        private static void Store(ItemStack stick, IEnumerable<ItemSlot> slots)
        {
            var tree = new TreeAttribute();
            int i = 0;
            foreach (ItemSlot slot in slots.Where(s => !s.Empty)) tree.SetItemstack(i++.ToString(), slot.Itemstack);
            if (i > 0) stick.Attributes[FoodKey] = tree;
            else stick.Attributes.RemoveAttribute(FoodKey);
            stick.Attributes.RemoveAttribute(DoneKey);
        }

        public bool Accepts(ItemStack stack) => stack != null
            && (FireFood.Cooked(api.World, stack) != null || Food.FireCooking.Uses(Job, stack.Collectible));

        /// <summary>Takes one piece from the slot. False if it is full or this does not belong on it.</summary>
        public bool TryAdd(ItemStack stick, ItemSlot from)
        {
            List<ItemSlot> slots = Load(stick);
            if (from.Empty || !Accepts(from.Itemstack) || slots.Sum(s => s.StackSize) >= MaxPieces) return false;

            var piece = new DummySlot(from.TakeOut(1));
            // Starts its clock, or fresh food would not spoil on the stick
            piece.Itemstack.Collectible.UpdateAndGetTransitionStates(api.World, piece);
            foreach (ItemSlot slot in slots.Where(s => s.Itemstack.Collectible == piece.Itemstack.Collectible))
            {
                // Averages the freshness of both
                var op = new ItemStackMergeOperation(api.World, EnumMouseButton.Left, 0, EnumMergePriority.DirectMerge, 1) { SourceSlot = piece, SinkSlot = slot };
                slot.Itemstack.Collectible.TryMergeStacks(op);
                if (piece.Empty) break;
            }
            if (!piece.Empty) slots.Add(piece);
            Store(stick, slots);
            from.MarkDirty();
            return true;
        }

        public override int GetMergableQuantity(ItemStack sinkStack, ItemStack sourceStack, EnumMergePriority priority)
        {
            if (priority == EnumMergePriority.DirectMerge && Accepts(sourceStack)) return Load(sinkStack).Sum(s => s.StackSize) < MaxPieces ? 1 : 0;
            return base.GetMergableQuantity(sinkStack, sourceStack, priority);
        }

        public override void TryMergeStacks(ItemStackMergeOperation op)
        {
            if (op.CurrentPriority == EnumMergePriority.DirectMerge && Accepts(op.SourceSlot.Itemstack))
            {
                if (!TryAdd(op.SinkSlot.Itemstack, op.SourceSlot)) return;
                op.MovedQuantity = 1;
                op.SinkSlot.MarkDirty();
                return;
            }
            base.TryMergeStacks(op);
        }

        #endregion

        #region Cooking

        /// <summary>Seconds over the fire until this food is done, 0 if there is nothing to cook.</summary>
        public float Seconds(List<ItemSlot> slots)
        {
            PrepRecipe recipe = Food.FireCooking.Find(Job, slots, out _, out int batches);
            float seconds = recipe != null && batches > 0
                ? FoodMaking.ForAmount(recipe.Seconds, batches)
                : FireFood.CookableSlots(api.World, slots).Select(s => FoodMaking.ForAmount(FireFood.Seconds(api.World, s), s.StackSize)).DefaultIfEmpty().Max();
            return seconds * TimeShare;
        }

        /// <summary>Cooks what is on the stick and returns what comes off it. What is left over stays on.</summary>
        public List<ItemStack> Cook(ItemStack stick)
        {
            var done = new List<ItemStack>();
            List<ItemSlot> slots = Load(stick, true);
            PrepRecipe recipe = Food.FireCooking.Find(Job, slots, out ItemSlot[] assigned, out int batches);
            if (recipe != null && batches > 0)
            {
                ItemStack made = FoodMaking.Make(Food.Rater, recipe, assigned, batches);
                FoodMaking.CarryOverFreshness(api, assigned, made);
                FoodMaking.Consume(recipe, assigned, batches);
                done.Add(made);
            }
            else
            {
                foreach (ItemSlot slot in FireFood.CookableSlots(api.World, slots))
                {
                    FireFood.CookInPlace(api.World, null, slot);
                    done.Add(slot.TakeOutWhole());
                }
            }
            foreach (ItemStack stack in done) stack.Collectible.SetTemperature(api.World, stack, ServedTemperature);
            Store(stick, slots);
            return done;
        }

        /// <summary>A burning firepit, fireplace, forge or the like.</summary>
        public static bool IsFire(IWorldAccessor world, BlockPos pos)
        {
            return pos != null && world.BlockAccessor.GetBlockEntity(pos) is IHeatSource source && source.GetHeatStrength(world, pos, pos) >= HotEnough;
        }

        private float SecondsLeft(ItemStack stick) => Seconds(Load(stick)) - stick.Attributes.GetFloat(DoneKey);

        /// <summary>Called when the player lets go, looks away or is done. Returns the food if it is.</summary>
        public List<ItemStack> Held(ItemSlot slot, float secondsUsed)
        {
            float needed = Seconds(Load(slot.Itemstack, true)), done = slot.Itemstack.Attributes.GetFloat(DoneKey) + secondsUsed;
            if (needed <= 0) return new List<ItemStack>();

            slot.MarkDirty();
            // The two sides never count quite the same.
            if (done >= needed - 0.2f) return Cook(slot.Itemstack);
            slot.Itemstack.Attributes.SetFloat(DoneKey, done);
            return new List<ItemStack>();
        }

        /// <summary>For other mods: who roasted what. Skills gives experience for it, see config/skills/xp/.</summary>
        public const string RoastedEvent = "foodandcooking:roasted";

        public void Announce(string playerUid, IEnumerable<ItemStack> stacks)
        {
            foreach (ItemStack stack in stacks)
            {
                var data = new TreeAttribute();
                data.SetString("playerUid", playerUid);
                data.SetString("item", stack.Collectible.Code.ToString());
                data.SetInt("quantity", stack.StackSize);
                api.Event.PushEvent(RoastedEvent, data);
            }
        }

        private void Finish(EntityAgent entity, ItemSlot slot, float secondsUsed)
        {
            if (api.Side != EnumAppSide.Server || slot.Itemstack?.Collectible != this) return;
            List<ItemStack> done = Held(slot, secondsUsed);
            if (entity is EntityPlayer player) Announce(player.PlayerUID, done);
            Give(entity, done);
        }

        private static void Give(EntityAgent entity, List<ItemStack> stacks)
        {
            foreach (ItemStack stack in stacks)
            {
                if (!entity.TryGiveItemStack(stack)) entity.World.SpawnItemEntity(stack, entity.Pos.XYZ);
            }
        }

        public override void OnHeldInteractStart(ItemSlot slot, EntityAgent byEntity, BlockSelection blockSel, EntitySelection entitySel, bool firstEvent, ref EnumHandHandling handling)
        {
            List<ItemSlot> food = Load(slot.Itemstack);
            if (food.Count > 0 && byEntity.Controls.ShiftKey && IsFire(api.World, blockSel?.Position))
            {
                handling = EnumHandHandling.PreventDefault;
                lastEffect = 0;
                if (Seconds(food) <= 0) (api as ICoreClientAPI)?.TriggerIngameError(this, "nothingtoroast", Lang.Get("foodandcooking:stick-nothing"));
                return;
            }
            if (food.Count > 0 && byEntity.Controls.CtrlKey)
            {
                handling = EnumHandHandling.PreventDefault;
                if (!firstEvent || api.Side != EnumAppSide.Server) return;
                Store(slot.Itemstack, Array.Empty<ItemSlot>());
                slot.MarkDirty();
                Give(byEntity, food.Select(s => s.Itemstack).ToList());
                return;
            }
            base.OnHeldInteractStart(slot, byEntity, blockSel, entitySel, firstEvent, ref handling);
        }

        public override bool OnHeldInteractStep(float secondsUsed, ItemSlot slot, EntityAgent byEntity, BlockSelection blockSel, EntitySelection entitySel)
        {
            float left = SecondsLeft(slot.Itemstack);
            // The player's own game decides when it ends, the server checks the time then.
            if (api.Side == EnumAppSide.Server) return true;
            if (left <= 0 || !IsFire(api.World, blockSel?.Position)) return false;
            if (secondsUsed - lastEffect > 0.4f)
            {
                lastEffect = secondsUsed;
                Smoke(byEntity, blockSel.Position);
            }
            return secondsUsed < left;
        }

        public override void OnHeldInteractStop(float secondsUsed, ItemSlot slot, EntityAgent byEntity, BlockSelection blockSel, EntitySelection entitySel)
        {
            Finish(byEntity, slot, secondsUsed);
        }

        public override bool OnHeldInteractCancel(float secondsUsed, ItemSlot slot, EntityAgent byEntity, BlockSelection blockSel, EntitySelection entitySel, EnumItemUseCancelReason cancelReason)
        {
            Finish(byEntity, slot, secondsUsed);
            return true;
        }

        private void Smoke(EntityAgent byEntity, BlockPos fire)
        {
            Vec3d middle = fire.ToVec3d().Add(0.35, 0.6, 0.35);
            var smoke = new SimpleParticleProperties(1, 2, ColorUtil.ToRgba(90, 180, 180, 180), middle, middle.AddCopy(0.3, 0.1, 0.3), new Vec3f(-0.05f, 0.15f, -0.05f), new Vec3f(0.05f, 0.35f, 0.05f), 1.2f, -0.02f, 0.1f, 0.25f);
            byEntity.World.SpawnParticles(smoke);
            if (byEntity.World.Rand.NextDouble() < 0.25) byEntity.World.PlaySoundAt(new AssetLocation("game:sounds/sizzle"), fire.X + 0.5, fire.Y + 0.5, fire.Z + 0.5, null, true, 8, 0.25f);
        }

        #endregion

        #region Text

        public override void GetHeldItemInfo(ItemSlot inSlot, StringBuilder dsc, IWorldAccessor world, bool withDebugInfo)
        {
            base.GetHeldItemInfo(inSlot, dsc, world, withDebugInfo);
            string text = Describe(inSlot.Itemstack);
            if (text.Length > 0) dsc.AppendLine(text);
        }

        public string Describe(ItemStack stick)
        {
            List<ItemSlot> slots = Load(stick);
            if (slots.Count == 0) return Lang.Get("foodandcooking:stick-empty");

            string Names(IEnumerable<ItemStack> stacks) => string.Join(", ", stacks.Select(s => Lang.Get("foodandcooking:cook-plain-part", s.StackSize, s.GetName())));
            var text = new StringBuilder(Lang.Get("foodandcooking:stick-holds", Names(slots.Select(s => s.Itemstack))));
            float seconds = Seconds(slots);
            if (seconds <= 0) return text.Append('\n').Append(Lang.Get("foodandcooking:stick-nothing")).ToString();

            text.Append('\n').Append(Lang.Get("foodandcooking:stick-makes", Names(Cook(stick.Clone())), Math.Ceiling(seconds)));
            float done = stick.Attributes.GetFloat(DoneKey);
            if (done > 0) text.Append('\n').Append(Lang.Get("foodandcooking:stick-progress", (int)(100 * done / seconds)));
            return text.ToString();
        }

        public override WorldInteraction[] GetHeldInteractionHelp(ItemSlot inSlot)
        {
            if (inSlot.Itemstack?.Attributes.HasAttribute(FoodKey) != true) return base.GetHeldInteractionHelp(inSlot);
            return new[]
            {
                new WorldInteraction { ActionLangCode = "foodandcooking:heldhelp-roast", HotKeyCode = "shift", MouseButton = EnumMouseButton.Right },
                new WorldInteraction { ActionLangCode = "foodandcooking:heldhelp-takeoff", HotKeyCode = "ctrl", MouseButton = EnumMouseButton.Right }
            }.Append(base.GetHeldInteractionHelp(inSlot));
        }

        #endregion

        #region Looks

        /// <summary>One texture code per piece, chosen by the list in the item's file.</summary>
        public string[] Pieces(ItemStack stick)
        {
            var looks = Attributes["pieceTextures"].AsObject<string[][]>();
            return Load(stick).SelectMany(s => Enumerable.Repeat(looks.First(l => WildcardUtil.Match(l[0], s.Itemstack.Collectible.Code.Path))[1], s.StackSize)).Take(MaxPieces).ToArray();
        }

        private class PieceTextures : ITexPositionSource
        {
            public ITexPositionSource Stick;
            public string[] Pieces;

            public Size2i AtlasSize => Stick.AtlasSize;
            public TextureAtlasPosition this[string code] => Stick[code.StartsWith("piece") ? Pieces[code[5] - '0'] : code];
        }

        private MeshData Mesh(ICoreClientAPI capi, string[] pieces)
        {
            var shape = Vintagestory.API.Common.Shape.TryGet(capi, new AssetLocation(Code.Domain, "shapes/item/roastingstick-" + pieces.Length + ".json"));
            capi.Tesselator.TesselateShape("roastingstick", shape, out MeshData mesh, new PieceTextures { Stick = capi.Tesselator.GetTextureSource(this), Pieces = pieces });
            return mesh;
        }

        private const string MeshCache = "foodandcooking-stickmeshes";

        public override void OnBeforeRender(ICoreClientAPI capi, ItemStack itemstack, EnumItemRenderTarget target, ref ItemRenderInfo renderinfo)
        {
            if (itemstack.Attributes.HasAttribute(FoodKey))
            {
                string[] pieces = Pieces(itemstack);
                var meshes = ObjectCacheUtil.GetOrCreate(capi, MeshCache, () => new Dictionary<string, MultiTextureMeshRef>());
                string key = string.Join(",", pieces);
                if (!meshes.TryGetValue(key, out MultiTextureMeshRef mesh)) meshes[key] = mesh = capi.Render.UploadMultiTextureMesh(Mesh(capi, pieces));
                renderinfo.ModelRef = mesh;
            }
            base.OnBeforeRender(capi, itemstack, target, ref renderinfo);
        }

        public override void OnUnloaded(ICoreAPI api)
        {
            var meshes = ObjectCacheUtil.TryGet<Dictionary<string, MultiTextureMeshRef>>(api, MeshCache);
            if (meshes != null) foreach (MultiTextureMeshRef mesh in meshes.Values) mesh.Dispose();
            ObjectCacheUtil.Delete(api, MeshCache);
            base.OnUnloaded(api);
        }

        #endregion
    }
}
