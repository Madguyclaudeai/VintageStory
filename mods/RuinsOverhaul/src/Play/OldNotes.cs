using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using ProtoBuf;
using RuinsOverhaul.Planning;
using RuinsOverhaul.Worldgen;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.API.Util;
using Vintagestory.GameContent;

namespace RuinsOverhaul.Play
{
    /// <summary>
    /// Writing found in ruins: a chronicle, a craftsman's note or a map. It gets its text when someone first reads it, from
    /// what is true in this world, so a note is never wrong.
    /// </summary>
    public class ItemOldNote : Item
    {
        public override void OnHeldInteractStart(ItemSlot slot, EntityAgent byEntity, BlockSelection blockSel, EntitySelection entitySel, bool firstEvent, ref EnumHandHandling handling)
        {
            // Sneaking puts it down (GroundStorable).
            if (byEntity.Controls.ShiftKey) { base.OnHeldInteractStart(slot, byEntity, blockSel, entitySel, firstEvent, ref handling); return; }
            handling = EnumHandHandling.PreventDefault;
            if (firstEvent && api is ICoreServerAPI && byEntity is EntityPlayer player && player.Player is IServerPlayer reader)
                api.ModLoader.GetModSystem<OldNotes>().Read(slot, reader);
        }

        public override string GetHeldItemName(ItemStack stack)
        {
            string title = stack.Attributes.GetString("title");
            return string.IsNullOrEmpty(title) ? base.GetHeldItemName(stack) : title;
        }

        public override void GetHeldItemInfo(ItemSlot slot, StringBuilder text, IWorldAccessor world, bool withDebugInfo)
        {
            base.GetHeldItemInfo(slot, text, world, withDebugInfo);
            if (!slot.Itemstack.Attributes.HasAttribute("title")) text.AppendLine(Lang.Get("ruinsoverhaul:note-unread"));
        }

        public override WorldInteraction[] GetHeldInteractionHelp(ItemSlot slot)
            => new[] { new WorldInteraction { ActionLangCode = "ruinsoverhaul:heldhelp-read", MouseButton = EnumMouseButton.Right } }.Append(base.GetHeldInteractionHelp(slot));
    }

    [ProtoContract(ImplicitFields = ImplicitFields.AllPublic)]
    public class NotePacket { public string Title, Text; }

    public class OldNotes : ModSystem
    {
        ICoreServerAPI sapi;
        IServerNetworkChannel toClients;
        List<Craft> crafts;

        public override void Start(ICoreAPI api)
        {
            var channel = api.Network.RegisterChannel("ruinsoverhaul").RegisterMessageType<NotePacket>();
            toClients = channel as IServerNetworkChannel;
        }

        public override void StartServerSide(ICoreServerAPI api) => sapi = api;

        public override void StartClientSide(ICoreClientAPI api)
            => api.Network.GetChannel("ruinsoverhaul").SetMessageHandler<NotePacket>(note =>
            {
                var paper = new ItemStack(api.World.GetItem(new AssetLocation("ruinsoverhaul:oldnote-chronicle")));
                paper.Attributes.SetString("title", note.Title);
                paper.Attributes.SetString("text", note.Text);
                new GuiDialogReadonlyBook(paper, api).TryOpen();
            });

        // ---------------------------------------------------------------- reading

        public void Read(ItemSlot slot, IServerPlayer reader)
        {
            var stack = slot.Itemstack;
            string kind = stack.Collectible.Variant["kind"];
            var pos = reader.Entity.Pos.AsBlockPos;
            if (!stack.Attributes.HasAttribute("title"))
            {
                if (kind == "map")
                {
                    FindOtherTown(pos, other =>
                    {
                        // Reading a map takes a moment; it may have been put away meanwhile.
                        if (slot.Itemstack != stack || stack.Attributes.HasAttribute("title")) return;
                        if (other == null) WriteCraft(stack); else WriteMap(stack, other, pos);
                        Show(slot, reader);
                    });
                    return;
                }
                if (kind != "chronicle" || !WriteChronicle(stack, pos)) WriteCraft(stack);
            }
            Show(slot, reader);
        }

        void Show(ItemSlot slot, IServerPlayer reader)
        {
            slot.MarkDirty();
            var a = slot.Itemstack.Attributes;
            toClients.SendPacket(new NotePacket { Title = a.GetString("title"), Text = a.GetString("text") }, reader);
            if (a.HasAttribute("townX")) MarkOnMap(reader, new Vec3d(a.GetInt("townX") + 0.5, a.GetInt("townY"), a.GetInt("townZ") + 0.5), a.GetString("town"));
            var craft = Crafts().Find(c => c.Key == a.GetString("craft"));
            if (craft != null) foreach (var (subject, property, value) in craft.Facts) Teach(reader, subject, property, value);
        }

        /// <summary>Goes into the journal of the Research mod. Nothing listens when that isn't installed.</summary>
        void Teach(IServerPlayer reader, string subject, string property, string value)
        {
            var fact = new TreeAttribute();
            fact.SetString("playerUid", reader.PlayerUID);
            fact.SetString("subject", subject);
            fact.SetString("property", property);
            fact.SetString("value", value);
            sapi.Event.PushEvent("research:learn", fact);
        }

        void MarkOnMap(IServerPlayer reader, Vec3d pos, string town)
        {
            var layer = sapi.ModLoader.GetModSystem<WorldMapManager>()?.MapLayers.OfType<WaypointMapLayer>().FirstOrDefault();
            if (layer == null || !sapi.World.Config.GetBool("allowMap", true)) return;
            if (layer.Waypoints.Any(w => w.OwningPlayerUid == reader.PlayerUID && w.Position.HorizontalSquareDistanceTo(pos.X, pos.Z) < 100)) return;
            layer.AddWaypoint(new Waypoint { Color = ColorUtil.ToRgba(255, 60, 120, 170), Icon = "ruins", Position = pos, OwningPlayerUid = reader.PlayerUID, Title = town }, reader);
        }

        static void Write(ItemStack stack, string title, string text)
        {
            stack.Attributes.SetString("title", title);
            stack.Attributes.SetString("text", text);
        }

        // ---------------------------------------------------------------- maps

        /// <summary>The nearest town that isn't here and really stands. It is loaded first, or made if nobody has been there.</summary>
        void FindOtherTown(BlockPos pos, Action<TownPlan> found)
        {
            var gen = sapi.ModLoader.GetModSystem<RuinsWorldgen>();
            if (gen.Towns == null) { found(null); return; }
            var towns = gen.Towns.Near(pos.X, pos.Z, 2600).Where(t => Far(t, pos) > t.Radius + 60).OrderBy(t => Far(t, pos)).Take(4).ToList();
            void Next(int i)
            {
                if (i >= towns.Count) { found(null); return; }
                int cs = GlobalConstants.ChunkSize, r = towns[i].Radius;
                sapi.WorldManager.LoadChunkColumnPriority((towns[i].X - r) / cs, (towns[i].Z - r) / cs, (towns[i].X + r) / cs, (towns[i].Z + r) / cs, new ChunkLoadOptions
                {
                    OnLoaded = () => { if (gen.Stands(towns[i])) found(towns[i]); else Next(i + 1); }
                });
            }
            Next(0);
        }

        static double Far(TownPlan t, BlockPos pos) => Math.Sqrt((double)(t.X - pos.X) * (t.X - pos.X) + (double)(t.Z - pos.Z) * (t.Z - pos.Z));

        void WriteMap(ItemStack stack, TownPlan town, BlockPos from)
        {
            string[] winds = { "east", "southeast", "south", "southwest", "west", "northwest", "north", "northeast" };
            int wind = ((int)Math.Round(Math.Atan2(town.Z - from.Z, town.X - from.X) / (Math.PI / 4)) + 8) % 8;
            string text = Lang.Get(town.Buried ? "ruinsoverhaul:map-buried" : "ruinsoverhaul:map-town", town.Name, (int)Math.Round(Far(town, from) / 50) * 50, Lang.Get("ruinsoverhaul:wind-" + winds[wind]));
            string below = Below(town);
            Write(stack, Lang.Get("ruinsoverhaul:map-title", town.Name), below == null ? text : text + "\n\n" + below);
            stack.Attributes.SetString("town", town.Name);
            stack.Attributes.SetInt("townX", town.X);
            stack.Attributes.SetInt("townY", town.Buried ? town.UnderY : sapi.World.BlockAccessor.GetTerrainMapheightAt(new BlockPos(town.X, 0, town.Z, 0)));
            stack.Attributes.SetInt("townZ", town.Z);
        }

        /// <summary>What lies under the town, as far as it was dug: rooms that would have come out of a hillside were left out.</summary>
        string Below(TownPlan town)
        {
            var ba = sapi.World.BlockAccessor;
            bool Dug(Planning.Room r) => new[] { (r.X1, r.Z1), (r.X2, r.Z1), (r.X1, r.Z2), (r.X2, r.Z2), ((r.X1 + r.X2) / 2, (r.Z1 + r.Z2) / 2) }.All(p =>
                ba.GetChunkAtBlockPos(new BlockPos(p.Item1, r.Y1, p.Item2, 0)) != null && ba.GetTerrainMapheightAt(new BlockPos(p.Item1, 0, p.Item2, 0)) >= r.Y2 + 4);
            var parts = new List<string>();
            void Add(RoomKind kind, string code) { if (town.Rooms.Exists(r => r.Kind == kind && Dug(r))) parts.Add(Lang.Get("ruinsoverhaul:below-" + code)); }
            Add(RoomKind.Vault, "vault"); Add(RoomKind.Crypt, "crypt"); Add(RoomKind.Cistern, "cistern"); Add(RoomKind.Gallery, "mine");
            return parts.Count == 0 ? null : string.Join(" ", parts);
        }

        // ---------------------------------------------------------------- chronicles

        bool WriteChronicle(ItemStack stack, BlockPos pos)
        {
            var gen = sapi.ModLoader.GetModSystem<RuinsWorldgen>();
            var town = gen.Towns?.Near(pos.X, pos.Z, 1200).OrderBy(t => Far(t, pos)).FirstOrDefault(gen.Stands);
            if (town == null) return false;
            string text = Lang.Get("ruinsoverhaul:chronicle-" + town.Cause.ToString().ToLowerInvariant(), town.Name);
            string below = Below(town);
            Write(stack, Lang.Get("ruinsoverhaul:chronicle-title", town.Name), below == null ? text : text + "\n\n" + below);
            return true;
        }

        // ---------------------------------------------------------------- craft notes

        sealed class Craft
        {
            public string Key, Title, Text;
            public List<(string subject, string property, string value)> Facts = new List<(string, string, string)>();
        }

        void WriteCraft(ItemStack stack)
        {
            var craft = Crafts()[sapi.World.Rand.Next(Crafts().Count)];
            Write(stack, craft.Title, craft.Text);
            stack.Attributes.SetString("craft", craft.Key);
        }

        static string Subject(CollectibleObject c) => (c.ItemClass == EnumItemClass.Item ? "item:" : "block:") + c.Code;

        /// <summary>Read from the loaded game, other mods and changed recipes included.</summary>
        List<Craft> Crafts()
        {
            if (crafts != null) return crafts;
            var list = new List<Craft>();
            int hottest = sapi.World.Collectibles.Max(c => c?.CombustibleProps?.BurnTemperature ?? 0);
            foreach (var item in sapi.World.Items)
            {
                if (item?.Code == null || !item.Code.Path.StartsWith("nugget-", StringComparison.Ordinal)) continue;
                var smelt = item.CombustibleProps;
                var metal = smelt?.SmeltedStack?.ResolvedItemstack;
                if (metal == null || smelt.SmeltingType != EnumSmeltType.Smelt || !smelt.RequiresContainer) continue;
                // Iron comes out of a bloomery; and some metals melt at a heat that no fuel gives.
                bool bloom = metal.Collectible.Code.Path == "ironbloom" && smelt.MeltingPoint < BlockEntityBloomery.MaxTemp;
                if (!bloom && (!metal.Collectible.Code.Path.StartsWith("ingot-", StringComparison.Ordinal) || smelt.MeltingPoint > hottest)) continue;
                var craft = new Craft { Key = item.Code.ToString(), Title = Lang.Get("ruinsoverhaul:craft-title"), Text = Lang.Get(bloom ? "ruinsoverhaul:craft-bloomery" : "ruinsoverhaul:craft-smelt", new ItemStack(item).GetName(), metal.GetName(), smelt.MeltingPoint, smelt.SmeltedRatio) };
                if (!bloom) craft.Facts.Add((Subject(item), "becomes/crucible", Subject(metal.Collectible)));
                list.Add(craft);
            }
            foreach (var alloy in sapi.GetMetalAlloys())
            {
                var made = alloy.Output?.ResolvedItemstack;
                if (!alloy.Enabled || made == null || alloy.Ingredients.Any(i => i.ResolvedItemstack == null)) continue;
                var parts = alloy.Ingredients.Select(i => Lang.Get("ruinsoverhaul:craft-part", i.ResolvedItemstack.GetName(), Math.Round(i.MinRatio * 100), Math.Round(i.MaxRatio * 100)));
                var craft = new Craft { Key = "alloy:" + made.Collectible.Code, Title = Lang.Get("ruinsoverhaul:craft-title"), Text = Lang.Get("ruinsoverhaul:craft-alloy", made.GetName(), string.Join("\n", parts)) };
                // One mix that works, in whole percent.
                double sum = alloy.Ingredients.Sum(i => (i.MinRatio + i.MaxRatio) / 2);
                var mix = alloy.Ingredients.Select(i => Math.Round((i.MinRatio + i.MaxRatio) / 2 / sum * 100)).ToArray();
                if (mix.Sum() == 100 && !alloy.Ingredients.Where((i, n) => mix[n] < i.MinRatio * 100 || mix[n] > i.MaxRatio * 100).Any())
                    craft.Facts.Add((Subject(made.Collectible), "alloyed", string.Join(",", alloy.Ingredients.Select((i, n) => Subject(i.ResolvedItemstack.Collectible) + "=" + mix[n].ToString(CultureInfo.InvariantCulture)))));
                list.Add(craft);
            }
            if (list.Count == 0) list.Add(new Craft { Key = "none", Title = Lang.Get("ruinsoverhaul:craft-title"), Text = Lang.Get("ruinsoverhaul:craft-faded") });
            return crafts = list;
        }

        /// <summary>For tests: every craft note there is.</summary>
        public IEnumerable<string> AllCraftNotes() => Crafts().Select(c => c.Text + " | " + string.Join("; ", c.Facts));
    }
}
