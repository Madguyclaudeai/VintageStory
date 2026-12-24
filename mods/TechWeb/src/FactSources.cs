using System.Collections;
using System.Linq;
using HarmonyLib;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.Server;
using Vintagestory.GameContent;

namespace TechWeb
{
    /// <summary>
    /// Where facts come from: what players carry, place and use, the temporal side of the world, and the journal of
    /// Research and Discovery when it is installed.
    /// </summary>
    public class FactSources
    {
        const double RiftRange = 12;
        const double LowStability = 0.4;

        readonly ICoreServerAPI sapi;
        readonly WebServer server;
        readonly SystemTemporalStability stability;
        readonly ModSystemRifts rifts;
        readonly System.Collections.Generic.Dictionary<string, int> journalSize = new();

        public FactSources(ICoreServerAPI sapi, WebServer server)
        {
            this.sapi = sapi;
            this.server = server;
            stability = sapi.ModLoader.GetModSystem<SystemTemporalStability>();
            rifts = sapi.ModLoader.GetModSystem<ModSystemRifts>();

            sapi.Event.DidPlaceBlock += (player, oldId, selection, stack) => OnBlock(player, selection, "placed");
            sapi.Event.DidUseBlock += (player, selection) => OnBlock(player, selection, "used");
            sapi.Event.RegisterGameTickListener(_ => LookAround(), 3000);
            sapi.Event.PlayerDisconnect += player => journalSize.Remove(player.PlayerUID);
        }

        public static string SubjectOf(CollectibleObject thing) => (thing is Block ? "block:" : "item:") + thing.Code;

        // ---- What players handle ----

        public void Watch(IServerPlayer player)
        {
            foreach (string name in new[] { GlobalConstants.hotBarInvClassName, GlobalConstants.backpackInvClassName })
            {
                if (player.InventoryManager.GetOwnInventory(name) is not InventoryBase inventory) continue;
                inventory.SlotModified += slotId =>
                {
                    if (slotId >= 0 && slotId < inventory.Count) OnHandled(player, inventory[slotId].Itemstack);
                };
                foreach (ItemSlot slot in inventory) OnHandled(player, slot.Itemstack);
            }
        }

        void OnHandled(IServerPlayer player, ItemStack stack)
        {
            if (stack?.Collectible?.Code == null || !Counts(player)) return;
            server.Learn(player.PlayerUID, SubjectOf(stack.Collectible) + "|handled");
        }

        void OnBlock(IServerPlayer player, BlockSelection selection, string property)
        {
            if (selection == null || !Counts(player)) return;
            Block block = sapi.World.BlockAccessor.GetBlock(selection.Position);
            if (block?.Code != null && block.Id != 0) server.Learn(player.PlayerUID, SubjectOf(block) + "|" + property);
        }

        static bool Counts(IServerPlayer player) => player.WorldData.CurrentGameMode == EnumGameMode.Survival;

        // ---- The world around them ----

        void LookAround()
        {
            foreach (IPlayer other in sapi.World.AllOnlinePlayers)
            {
                if (other is not IServerPlayer { ConnectionState: EnumClientState.Playing } player || player.Entity?.Alive != true || !Counts(player)) continue;
                if (server.HasResearch) ReadJournal(player.PlayerUID);

                if (player.Entity.WatchedAttributes.GetDouble("temporalStability", 1) < LowStability) Observe(player, "process:temporalstability", "low");
                if (stability.StormData.nowStormActive) Observe(player, "process:temporalstorm", "seen");
                if (rifts.ServerRifts.Any(rift => player.Entity.Pos.DistanceTo(rift.Position) < RiftRange)) Observe(player, "process:rift", "seen");
            }
        }

        /// <summary>Tells everyone who listens, so that a journal can write it down too.</summary>
        public void Observe(IPlayer player, string subject, string property)
        {
            var fact = new TreeAttribute();
            fact.SetString("playerUid", player.PlayerUID);
            fact.SetString("subject", subject);
            fact.SetString("property", property);
            sapi.Event.PushEvent(WebServer.LearnEvent, fact);
        }

        /// <summary>Reads what Research and Discovery knows by reflection, so that neither mod needs the other.</summary>
        public void ReadJournal(string uid)
        {
            if (!sapi.ObjectCache.TryGetValue("research-system", out object research)) return;
            object book = AccessTools.Method(research.GetType(), "BookOf")?.Invoke(research, new object[] { uid });
            if (book == null || AccessTools.Field(book.GetType(), "Facts")?.GetValue(book) is not IDictionary facts) return;

            // Facts are only ever added, short of forgetting, and progress is not taken back for that
            if (journalSize.TryGetValue(uid, out int size) && size == facts.Count) return;
            journalSize[uid] = facts.Count;
            foreach (string fact in facts.Keys.Cast<string>().ToList()) server.Learn(uid, fact);
        }
    }
}
