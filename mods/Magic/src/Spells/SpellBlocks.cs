using System.Text;
using Magic.Energy;
using Magic.Items;
using Magic.Ley;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.API.Util;

namespace Magic.Spells
{
    /// <summary>A light left by a spell. Goes out by itself.</summary>
    public class BlockEntityLeyMote : BlockEntity
    {
        double endsHours = -1;

        public override void Initialize(ICoreAPI api)
        {
            base.Initialize(api);
            if (api.Side == EnumAppSide.Server) RegisterGameTickListener(_ => { if (Api.World.Calendar.TotalHours > endsHours) Api.World.BlockAccessor.SetBlock(0, Pos); }, 3000);
        }

        public void LastFor(double hours)
        {
            endsHours = Api.World.Calendar.TotalHours + hours;
            MarkDirty();
        }

        public override void ToTreeAttributes(ITreeAttribute tree)
        {
            base.ToTreeAttributes(tree);
            tree.SetDouble("ends", endsHours);
        }

        public override void FromTreeAttributes(ITreeAttribute tree, IWorldAccessor world)
        {
            base.FromTreeAttributes(tree, world);
            endsHours = tree.GetDouble("ends", -1);
        }
    }

    /// <summary>
    /// Where players put spells together and study refined crystals. Works without energy; with energy it also fills foci carried near it.
    /// </summary>
    public class BlockEntitySpellTable : BlockEntityLeyDevice
    {
        public const int Radius = 24, WritePacket = 4210;

        FocusCharger charger;
        GuiDialogSpellTable dialog;
        long askedMs = -100000;

        /// <summary>It only draws energy while somebody near it carries a focus.</summary>
        public override double Demand => Api != null && Api.World.ElapsedMilliseconds - askedMs < 6000 ? config.SpellTablePowerPerHour : 0;

        internal void Ask() => askedMs = Api.World.ElapsedMilliseconds;

        public override void Initialize(ICoreAPI api)
        {
            base.Initialize(api);
            if (api.Side != EnumAppSide.Server) return;
            charger = api.ModLoader.GetModSystem<FocusCharger>();
            charger.Tables.Add(this);
        }

        protected override void Work(double hours, LeyNetwork net) { }

        public bool OnInteract(IPlayer player)
        {
            var slot = player.InventoryManager.ActiveHotbarSlot;
            var stack = slot?.Itemstack;
            if (stack?.Collectible.Code.Domain == "magic" && stack.Collectible.Code.PathStartsWith("refinedcrystal-"))
            {
                if (player is IServerPlayer splr && Study(player, Ley.Aspects.IndexOf(stack.Collectible.Variant["aspect"]), splr) && player.WorldData.CurrentGameMode != EnumGameMode.Creative)
                {
                    slot.TakeOut(1);
                    slot.MarkDirty();
                }
                return true;
            }
            if (Api is ICoreClientAPI capi && dialog?.IsOpened() != true)
            {
                dialog?.Dispose();
                dialog = new GuiDialogSpellTable(Pos, capi);
                dialog.TryOpen();
            }
            return true;
        }

        bool Study(IPlayer player, int effect, IServerPlayer splr)
        {
            string aspect = LeyText.Aspect(splr.LanguageCode, effect);
            if (!SpellKnowledge.Learn(player.Entity, effect))
            {
                splr.SendIngameError("spell-known", Lang.GetL(splr.LanguageCode, "magic:study-known", aspect));
                return false;
            }
            splr.SendMessage(GlobalConstants.InfoLogChatGroup, Lang.GetL(splr.LanguageCode, "magic:study-learned", aspect), EnumChatType.Notification);
            foreach (var form in new[] { SpellForm.Cone, SpellForm.Burst })
                if (SpellKnowledge.Count(player.Entity) == SpellDesign.EffectsNeeded(form))
                    splr.SendMessage(GlobalConstants.InfoLogChatGroup, Lang.GetL(splr.LanguageCode, "magic:study-form-" + form.ToString().ToLowerInvariant()), EnumChatType.Notification);
            Api.ModLoader.GetModSystem<MagicModSystem>().Learn(player, "spell:" + Ley.Aspects.Codes[effect], "studied", 10);
            return true;
        }

        public override void OnReceivedClientPacket(IPlayer fromPlayer, int packetid, byte[] data)
        {
            base.OnReceivedClientPacket(fromPlayer, packetid, data);
            if (packetid != WritePacket || !(fromPlayer is IServerPlayer player)) return;
            if (player.Entity.Pos.DistanceTo(Pos.ToVec3d().Add(0.5, 0.5, 0.5)) > 12 || !Api.World.Claims.TryAccess(player, Pos, EnumBlockAccessFlags.Use)) return;
            var packet = SerializerUtil.Deserialize<SpellTablePacket>(data);
            string problem = Handle(player.Entity, player.InventoryManager.ActiveHotbarSlot, packet, player.LanguageCode);
            if (problem != null) player.SendIngameError(problem, Lang.GetL(player.LanguageCode, problem));
        }

        /// <summary>Writes or erases a spell on the focus in a slot. Returns the lang code of what is wrong, or null.</summary>
        public static string Handle(Vintagestory.API.Common.Entities.Entity who, ItemSlot slot, SpellTablePacket packet, string lang)
        {
            if (!(slot?.Itemstack?.Collectible is ItemFocus)) return "magic:spell-nofocus";
            if (packet?.Design == null)
            {
                if (packet != null && ItemFocus.Erase(slot.Itemstack, packet.Erase)) slot.MarkDirty();
                return null;
            }
            var spell = packet.Design;
            if (!spell.Valid || !SpellKnowledge.Knows(who, spell.Effect) || !SpellKnowledge.KnowsForm(who, spell.Form)) return "magic:spell-invalid";
            spell.Name = SpellDesign.CleanName(spell.Name, Lang.GetL(lang, "magic:effect-" + Ley.Aspects.Codes[spell.Effect]) + " " + Lang.GetL(lang, "magic:form-" + spell.Form.ToString().ToLowerInvariant()));
            string problem = ItemFocus.Write(slot.Itemstack, spell);
            if (problem == null) slot.MarkDirty();
            return problem;
        }

        void Gone()
        {
            charger?.Tables.Remove(this);
            dialog?.TryClose();
            dialog?.Dispose();
            dialog = null;
        }

        public override void OnBlockRemoved() { Gone(); base.OnBlockRemoved(); }
        public override void OnBlockUnloaded() { Gone(); base.OnBlockUnloaded(); }

        public override void GetBlockInfo(IPlayer forPlayer, StringBuilder dsc)
        {
            base.GetBlockInfo(forPlayer, dsc);
            dsc.AppendLine(Lang.Get(Fed > 0 ? "magic:table-fed" : "magic:table-unfed", Radius));
        }
    }
}
