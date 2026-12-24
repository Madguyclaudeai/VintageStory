using System;
using System.Linq;
using System.Text;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace CraftingBench
{
    public class BlockEntityCraftingBench : BlockEntityOpenableContainer, ITexPositionSource
    {
        public const int ChoosePacket = 1010;

        readonly InventoryCraftingBench inventory = new(null, null);
        readonly MeshData[] toolMeshes = new MeshData[InventoryCraftingBench.ToolSlots];
        readonly string[] shownTools = new string[InventoryCraftingBench.ToolSlots];
        bool meshesDirty = true;
        Item tesselating;

        public override InventoryCraftingBench Inventory => inventory;
        public override string InventoryClassName => "craftingbench";
        BlockCraftingBench Bench => Block as BlockCraftingBench;

        public override void Initialize(ICoreAPI api)
        {
            base.Initialize(api);
            for (int i = 0; i < shownTools.Length; i++) shownTools[i] = ToolKey(i);
            inventory.SlotModified += OnSlotModified;
            if (api.Side == EnumAppSide.Client) api.Event.RegisterEventBusListener(OnTransformEdit);
        }

        /// <summary>Crafting reaches the storage through the player's grid, so the chunk has to be told that it needs saving.</summary>
        public void MarkUsed()
        {
            if (Api.Side == EnumAppSide.Server) Api.World.BlockAccessor.GetChunkAtBlockPos(Pos)?.MarkModified();
        }

        string ToolKey(int index) => inventory.Tool(index).Itemstack?.Collectible.Code.ToString();

        void OnSlotModified(int slotId)
        {
            if (!InventoryCraftingBench.IsToolSlot(slotId)) return;
            int index = slotId - InventoryCraftingBench.StorageSlots;
            // Wear doesn't change the look, so only another tool redraws the bench
            string key = ToolKey(index);
            if (key != shownTools[index] || Api.Side == EnumAppSide.Client)
            {
                shownTools[index] = key;
                meshesDirty = true;
                MarkDirty(true);
            }
            foreach (BenchSession session in BenchSession.At(this)) session.ToolsChanged();
        }

        // ---- Tools on the wall ----

        /// <summary>Works like the game's tool rack: a full spot gives its tool, an empty one takes the tool in hand.</summary>
        public bool UseSpot(IPlayer byPlayer, int spot)
        {
            ItemSlot slot = inventory.Tool(spot), hand = byPlayer.InventoryManager.ActiveHotbarSlot;
            string action;
            AssetLocation code;
            if (!slot.Empty)
            {
                ItemStack stack = slot.TakeOutWhole();
                code = stack.Collectible.Code;
                action = "Took 1x{1} from";
                if (!byPlayer.InventoryManager.TryGiveItemstack(stack)) Api.World.SpawnItemEntity(stack, Pos.ToVec3d().Add(0.5, 1.2, 0.5));
                slot.MarkDirty();
            }
            else
            {
                if (hand == null || hand.Empty) return false;
                code = hand.Itemstack.Collectible.Code;
                action = "Put 1x{1} into";
                if (!ItemSlotHangingTool.CanHang(hand) || hand.TryPutInto(Api.World, slot) == 0) return false;
                hand.MarkDirty();
            }
            Api.World.Logger.Audit("{0} " + action + " Crafting bench at {2}.", byPlayer.PlayerName, code, Pos);
            Api.World.PlaySoundAt(new AssetLocation("sounds/player/buildhigh"), Pos, 0, byPlayer, false);
            MarkUsed();
            return true;
        }

        // ---- Work surface ----

        public override bool OnPlayerRightClick(IPlayer byPlayer, BlockSelection blockSel)
        {
            if (Api is not ICoreClientAPI capi) return true;
            if (invDialog == null) BenchSession.Start(byPlayer, this);
            toggleInventoryDialogClient(byPlayer, () =>
            {
                var dialog = new GuiDialogCraftingBench(Lang.Get("craftingbench:block-bench-north"), inventory, Pos, capi, BenchSession.Of(EnumAppSide.Client, byPlayer.PlayerUID));
                dialog.OnClosed += () => EndSession(byPlayer);
                return dialog;
            });
            return true;
        }

        public override void OnReceivedClientPacket(IPlayer player, int packetid, byte[] data)
        {
            if (packetid == (int)EnumBlockEntityPacketId.Close) EndSession(player);
            base.OnReceivedClientPacket(player, packetid, data);
            // Opening is refused without access, and then there is nothing to work at
            if (packetid == (int)EnumBlockEntityPacketId.Open && inventory.HasOpened(player)) BenchSession.Start(player, this);
            if (packetid == ChoosePacket)
            {
                BenchSession session = BenchSession.Of(EnumAppSide.Server, player.PlayerUID);
                if (session?.Bench == this) session.Choose(Encoding.UTF8.GetString(data ?? []));
            }
        }

        void EndSession(IPlayer player)
        {
            BenchSession session = BenchSession.Of(Api.Side, player.PlayerUID);
            if (session?.Bench == this) session.End();
        }

        public override void OnBlockBroken(IPlayer byPlayer = null)
        {
            // Before the contents drop, so that whatever lay on a grid drops with them
            foreach (BenchSession session in BenchSession.At(this)) session.End();
            base.OnBlockBroken(byPlayer);
        }

        protected override void Dispose()
        {
            if (Api != null) foreach (BenchSession session in BenchSession.At(this)) session.End(true);
            base.Dispose();
        }

        // ---- Saving and info ----

        public override void FromTreeAttributes(ITreeAttribute tree, IWorldAccessor worldForResolving)
        {
            base.FromTreeAttributes(tree, worldForResolving);
            if (Api is not ICoreClientAPI) return;
            meshesDirty = true;
            Api.World.BlockAccessor.MarkBlockDirty(Pos);
            foreach (BenchSession session in BenchSession.At(this)) session.ToolsChanged();
        }

        public override void GetBlockInfo(IPlayer forPlayer, StringBuilder dsc)
        {
            int spot = Bench?.SpotAt(Pos, forPlayer?.CurrentBlockSelection) ?? -1;
            if (spot >= 0)
            {
                ItemSlot slot = inventory.Tool(spot);
                dsc.AppendLine(slot.Empty ? Lang.Get("craftingbench:info-emptyspot") : slot.Itemstack.GetName());
                return;
            }
            var tools = inventory.Tools.Where(slot => !slot.Empty).Select(slot => slot.Itemstack.GetName()).ToList();
            dsc.AppendLine(tools.Count == 0 ? Lang.Get("craftingbench:info-notools") : Lang.Get("craftingbench:info-tools", string.Join(", ", tools)));
        }

        // ---- Drawing the tools ----

        void OnTransformEdit(string eventname, ref EnumHandling handling, IAttribute data)
        {
            if (eventname is not ("genjsontransform" or "oncloseedittransforms" or "onapplytransforms")) return;
            meshesDirty = true;
            MarkDirty(true);
        }

        public Size2i AtlasSize => ((ICoreClientAPI)Api).BlockTextureAtlas.Size;

        /// <summary>The game's tool rack already puts every hangable item's textures into the block atlas.</summary>
        public TextureAtlasPosition this[string textureCode]
        {
            get
            {
                var atlas = ((ICoreClientAPI)Api).BlockTextureAtlas;
                if (!BlockToolRack.ToolTextureSubIds(Api).TryGetValue(tesselating, out ToolTextures textures) || textures.TextureSubIdsByCode.Count == 0) return atlas.UnknownTexturePosition;
                return atlas.Positions[textures.TextureSubIdsByCode.TryGetValue(textureCode, out int id) ? id : textures.TextureSubIdsByCode.First().Value];
            }
        }

        MeshData ToolMesh(ItemSlot slot, int spot)
        {
            var capi = (ICoreClientAPI)Api;
            ItemStack stack = slot.Itemstack;
            MeshData mesh;
            if (stack.Collectible.GetCollectibleInterface<IContainedMeshSource>() is IContainedMeshSource source) mesh = source.GenMesh(slot, capi.BlockTextureAtlas, Pos);
            else if (stack.Class == EnumItemClass.Block) capi.Tesselator.TesselateBlock(stack.Block, out mesh);
            else
            {
                tesselating = stack.Item;
                capi.Tesselator.TesselateItem(stack.Item, out mesh, this);
            }
            if (mesh == null) return null;

            ModelTransform transform = null;
            if (stack.Collectible.Attributes?["toolrackTransform"].Exists == true) transform = stack.Collectible.Attributes["toolrackTransform"].AsObject<ModelTransform>();
            return ToolPlacement.Place(mesh, spot, Bench.Facing, Bench.ToTheRight, transform, stack.Class == EnumItemClass.Item && stack.Item.Shape?.VoxelizeTexture == true);
        }

        public override bool OnTesselation(ITerrainMeshPool mesher, ITesselatorAPI tesselator)
        {
            if (meshesDirty && Bench != null)
            {
                meshesDirty = false;
                for (int i = 0; i < toolMeshes.Length; i++)
                {
                    ItemSlot slot = inventory.Tool(i);
                    try { toolMeshes[i] = slot.Empty ? null : ToolMesh(slot, i); }
                    catch (Exception e)
                    {
                        toolMeshes[i] = null;
                        Api.Logger.Warning("[craftingbench] Could not draw {0} on the bench: {1}", slot.Itemstack?.Collectible.Code, e.Message);
                    }
                }
            }
            foreach (MeshData mesh in toolMeshes)
            {
                if (mesh != null) mesher.AddMeshData(mesh);
            }
            return base.OnTesselation(mesher, tesselator);
        }
    }
}
