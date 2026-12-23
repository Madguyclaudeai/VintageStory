using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.API.Util;

namespace ModularGear
{
    /// <summary>
    /// Armour in pieces. Vanilla gambesons, mail and leather stay in the vanilla slots as the layer underneath; plate, scale, brigandine
    /// and lamellar suits come apart into pieces when they are put on.
    /// </summary>
    public class ArmorSystem : ModSystem
    {
        private const string ConfigFile = "modulargear-armor.json";
        private const string GarmentAttribute = "modulargearGarment";
        private const string SuitAttribute = "modulargearSuit";
        private const string TuningKey = "modulargearArmorTuning";

        private ICoreAPI api;
        private ICoreServerAPI sapi;
        private readonly Dictionary<int, GarmentStats> garments = new Dictionary<int, GarmentStats>();

        public ArmorTuning Tuning { get; private set; } = new ArmorTuning();
        public int PieceCount, SuitCount, GarmentCount;

        /// <summary>Between the vanilla recipes (1) and the tools (1.05).</summary>
        public override double ExecuteOrder() => 1.04;

        public override void Start(ICoreAPI api)
        {
            this.api = api;
            api.RegisterItemClass("ModularGearPiece", typeof(ItemArmorPiece));
            api.RegisterItemClass("ModularGearGarment", typeof(ItemMailedGarment));
            api.RegisterCollectibleBehaviorClass("ModularGearSuit", typeof(CollectibleBehaviorSuit));
        }

        public override void StartClientSide(ICoreClientAPI api)
        {
            // Tooltips show the server's numbers
            api.Event.LevelFinalize += () =>
            {
                string tuning = api.World.Config.GetString(TuningKey);
                if (tuning != null) Tuning = JsonConvert.DeserializeObject<ArmorTuning>(tuning);
            };
            new ArmorScreen(api, this).Register();
        }

        public override void StartServerSide(ICoreServerAPI api)
        {
            sapi = api;
            api.Event.PlayerJoin += OnPlayerJoin;
        }

        // --- Setup ---

        public override void AssetsLoaded(ICoreAPI api)
        {
            if (api is not ICoreServerAPI server) return;
            sapi = server;

            try
            {
                Tuning = api.LoadModConfig<ArmorTuning>(ConfigFile) ?? new ArmorTuning();
                api.StoreModConfig(Tuning, ConfigFile);
            }
            catch (Exception e)
            {
                Mod.Logger.Error("Could not read ModConfig/{0}, using the defaults: {1}", ConfigFile, e.Message);
                Tuning = new ArmorTuning();
            }

            List<ArmorFile> files = server.Assets.GetMany<ArmorFile>(Mod.Logger, "config/modulargear/armor").Values.ToList();
            foreach (Item item in server.World.Items.Where(i => i?.Code != null).OrderBy(i => i.Code.ToString(), StringComparer.Ordinal))
            {
                if (item is ItemArmorPiece) SetUpPiece(item, files);
                else SetUpVanilla(item, files);
            }
            Mod.Logger.Notification("Armour: {0} pieces, {1} suits that come apart, {2} garments", PieceCount, SuitCount, GarmentCount);
        }

        public override void AssetsFinalize(ICoreAPI api)
        {
            if (api.Side == EnumAppSide.Server) api.World.Config.SetString(TuningKey, JsonConvert.SerializeObject(Tuning));
        }

        private void SetUpPiece(Item item, List<ArmorFile> files)
        {
            string material = item.Variant["material"];
            PieceStats stats = files.Select(f => f.Pieces.Get(item.Variant["piece"])).LastOrDefault(p => p != null)?.Clone();
            if (stats == null) return;

            stats.Source = new AssetLocation(stats.Source.ToString().Replace("{construction}", item.Variant["construction"]).Replace("{material}", material));
            Item source = sapi.World.GetItem(stats.Source);
            if (source == null)
            {
                Mod.Logger.Warning("{0} stands for {1}, which does not exist", item.Code, stats.Source);
                return;
            }

            GearItems.EditAttributes(item)[ItemArmorPiece.StatsAttribute] = GearItems.ToJson(stats);
            item.Durability = Math.Max(1, (int)(source.Durability * stats.Life));
            PieceCount++;
        }

        private void SetUpVanilla(Item item, List<ArmorFile> files)
        {
            SuitStats suit = files.SelectMany(f => f.Suits).FirstOrDefault(s => WildcardUtil.Match(new AssetLocation(s.Match), item.Code));
            if (suit != null)
            {
                string[] parts = item.Code.Path.Split('-');
                string Fill(string code) => code?.Replace("{construction}", parts[2]).Replace("{material}", parts[^1]);
                suit = new SuitStats { Match = suit.Match, Pieces = suit.Pieces.Select(Fill).ToArray(), Garment = Fill(suit.Garment) };
                GearItems.EditAttributes(item)[SuitAttribute] = GearItems.ToJson(suit);
                GearItems.AddBehavior(item, new CollectibleBehaviorSuit(item), null);
                SuitCount++;
                return;
            }

            GarmentStats garment = files.SelectMany(f => f.Garments).FirstOrDefault(g => WildcardUtil.Match(new AssetLocation(g.Match), item.Code));
            if (garment == null) return;

            garment = new GarmentStats
            {
                Match = garment.Match,
                Zones = garment.Zones,
                MailZones = garment.MailZones,
                Mail = garment.Mail == null ? null : new AssetLocation(garment.Mail.ToString().Replace("{material}", item.LastCodePart()))
            };
            GearItems.EditAttributes(item)[GarmentAttribute] = GearItems.ToJson(garment);
            GarmentCount++;
        }

        // --- Lookups ---

        /// <summary>Null for armour this mod knows nothing about.</summary>
        public GarmentStats GetGarment(CollectibleObject item)
        {
            lock (garments)
            {
                if (!garments.TryGetValue(item.Id, out GarmentStats stats))
                {
                    JsonObject json = item.Attributes?[GarmentAttribute];
                    garments[item.Id] = stats = json?.Exists == true ? json.AsObject<GarmentStats>() : null;
                }
                return stats;
            }
        }

        public static SuitStats GetSuit(CollectibleObject item)
        {
            JsonObject json = item?.Attributes?[SuitAttribute];
            return json?.Exists == true ? json.AsObject<SuitStats>() : null;
        }

        public ProtectionModifiers ProtectionOf(AssetLocation code)
        {
            Item item = api.World.GetItem(code);
            return item?.GetCollectibleInterface<IWearableStatsSupplier>()?.GetProtectionModifiers(new DummySlot(new ItemStack(item)));
        }

        // --- Hits ---

        public float OnHit(IPlayer player, float damage, DamageSource source)
        {
            double? angle = null;
            if (source.GetAttackAngle(player.Entity.Pos.XYZ, out double yaw, out _)) angle = GameMath.AngleRadDistance(player.Entity.Pos.Yaw, (float)yaw);

            Random random = api.World.Rand;
            EnumBodyZone zone = ArmorZones.Pick(random.NextDouble(), angle);
            IInventory worn = player.InventoryManager.GetOwnInventory(GlobalConstants.characterInvClassName);

            float through = new ArmorHit(this, worn, player.Entity, random).Apply(zone, damage, source.DamageTier, out bool covered);
            if (!covered) TearClothes(player, worn, zone, damage, source.Type);
            return through;
        }

        private static readonly EnumCharacterDressType[][] clothes =
        {
            new[] { EnumCharacterDressType.Head, EnumCharacterDressType.Face, EnumCharacterDressType.Neck },
            new[] { EnumCharacterDressType.UpperBody, EnumCharacterDressType.UpperBodyOver, EnumCharacterDressType.Shoulder, EnumCharacterDressType.Arm, EnumCharacterDressType.Hand },
            new[] { EnumCharacterDressType.LowerBody, EnumCharacterDressType.Foot }
        };

        /// <summary>As in vanilla: a hit on a bare zone wears the clothes there.</summary>
        private void TearClothes(IPlayer player, IInventory worn, EnumBodyZone zone, float damage, EnumDamageType type)
        {
            EnumCharacterDressType[] options = clothes[ArmorZones.GroupOf(zone)];
            ItemSlot slot = worn[(int)options[api.World.Rand.Next(options.Length)]];
            if (slot.Empty) return;

            float loss = damage / 100 * (type == EnumDamageType.SlashingAttack ? 1f : type == EnumDamageType.PiercingAttack ? 0.5f : 0.25f);
            if (loss > 0.05f) api.World.PlaySoundAt(new AssetLocation("sounds/effect/clothrip"), player.Entity);
            slot.Itemstack.Collectible.GetCollectibleInterface<IWearable>()?.ChangeCondition(slot, -loss);
        }

        // --- Suits ---

        private void OnPlayerJoin(IServerPlayer player)
        {
            IInventory worn = player.InventoryManager.GetOwnInventory(GlobalConstants.characterInvClassName);
            if (worn == null) return;

            // Later, because the slot is still in the middle of being swapped
            worn.SlotModified += id =>
            {
                if (IsWornSuit(worn, id)) sapi.Event.EnqueueMainThreadTask(() => TakeApart(player, worn), "modulargear-suit");
            };
            TakeApart(player, worn);
        }

        private static bool IsWornSuit(IInventory worn, int id)
        {
            return id >= ArmorHit.FirstGarmentSlot && id < ItemSlotArmor.FirstId && GetSuit(worn[id].Itemstack?.Collectible) != null;
        }

        private void TakeApart(IServerPlayer player, IInventory worn)
        {
            for (int id = ArmorHit.FirstGarmentSlot; id < ItemSlotArmor.FirstId; id++)
            {
                if (!IsWornSuit(worn, id)) continue;

                foreach (ItemStack rest in TakeApart(api.World, worn, id))
                {
                    if (!player.InventoryManager.TryGiveItemstack(rest, true)) api.World.SpawnItemEntity(rest, player.Entity.Pos.XYZ);
                }
            }
        }

        /// <summary>Puts the pieces of a worn suit into their slots and returns the ones that found no room.</summary>
        public static List<ItemStack> TakeApart(IWorldAccessor world, IInventory worn, int id)
        {
            ItemStack suit = worn[id].Itemstack;
            List<ItemStack> rest = new List<ItemStack>();
            SuitStats stats = GetSuit(suit.Collectible);
            List<ItemStack> pieces = PiecesOf(world, suit, stats, out ItemStack garment);
            if (pieces.Count == 0) return rest;

            worn[id].Itemstack = garment;
            worn[id].MarkDirty();

            foreach (ItemStack piece in pieces)
            {
                DummySlot from = new DummySlot(piece);
                ItemSlotArmor slot = worn.OfType<ItemSlotArmor>().FirstOrDefault(s => s.Empty && s.CanHold(from));
                if (slot == null)
                {
                    rest.Add(piece);
                    continue;
                }
                slot.Itemstack = piece;
                slot.MarkDirty();
            }
            return rest;
        }

        /// <summary>Every piece is as worn as the suit was.</summary>
        private static List<ItemStack> PiecesOf(IWorldAccessor world, ItemStack suit, SuitStats stats, out ItemStack garment)
        {
            float condition = (float)suit.Collectible.GetRemainingDurability(suit) / Math.Max(1, suit.Collectible.GetMaxDurability(suit));

            ItemStack Make(string code)
            {
                Item item = code == null ? null : world.GetItem(new AssetLocation(code));
                if (item == null) return null;
                ItemStack stack = new ItemStack(item);
                int quality = suit.Attributes.GetInt("smithingquality");
                if (quality > 0) stack.Attributes.SetInt("smithingquality", quality);
                if (condition < 1) item.SetDurability(stack, (int)Math.Ceiling(condition * item.GetMaxDurability(stack)));
                return stack;
            }

            garment = Make(stats.Garment);
            return stats.Pieces.Select(Make).Where(s => s != null).ToList();
        }
    }

    /// <summary>Tells the player that a suit comes apart.</summary>
    public class CollectibleBehaviorSuit : CollectibleBehavior
    {
        public CollectibleBehaviorSuit(CollectibleObject collObj) : base(collObj) { }

        public override void GetHeldItemInfo(ItemSlot inSlot, System.Text.StringBuilder dsc, IWorldAccessor world, bool withDebugInfo)
        {
            dsc.AppendLine(Lang.Get("modulargear:armor-suit"));
        }
    }
}
