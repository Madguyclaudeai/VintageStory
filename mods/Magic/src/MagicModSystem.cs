using System;
using Magic.Alchemy;
using Magic.Creatures;
using Magic.Energy;
using Magic.Items;
using Magic.Ley;
using Magic.Shaping;
using Magic.Spells;
using Magic.Worldgen;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.GameContent;

namespace Magic
{
    /// <summary>Settings, class registration, and the questions other code asks about magic.</summary>
    public class MagicModSystem : ModSystem
    {
        const string ConfigFile = "magic.json";
        ICoreAPI api;

        public MagicConfig Config { get; private set; } = new MagicConfig();

        public override double ExecuteOrder() => 0.01;

        public override void StartPre(ICoreAPI api)
        {
            this.api = api;
            if (api.Side != EnumAppSide.Server) return;
            try
            {
                Config = api.LoadModConfig<MagicConfig>(ConfigFile) ?? new MagicConfig();
                api.StoreModConfig(Config, ConfigFile);
            }
            catch (Exception e)
            {
                // Leave the broken file for its owner to fix.
                Mod.Logger.Error("ModConfig/{0} could not be read, using defaults: {1}", ConfigFile, e.Message);
                Config = new MagicConfig();
            }
        }

        public override void StartServerSide(ICoreServerAPI api) =>
            api.Event.SaveGameLoaded += () => WikiNumbers.Publish(api, Config, api.ModLoader.GetModSystem<MagicWorldgen>().Themes ?? new NexusThemes(api, Mod.Logger));

        public override void Start(ICoreAPI api)
        {
            api.RegisterItemClass("MagicPendulum", typeof(ItemPendulum));
            api.RegisterEntity("MagicCreature", typeof(EntityLeyCreature));
            AiTaskRegistry.Register<AiTaskLeyMelee>("magic-melee");
            AiTaskRegistry.Register<AiTaskLeySeek>("magic-seek");
            api.RegisterItemClass("MagicFocus", typeof(ItemFocus));
            api.RegisterItemClass("MagicShaper", typeof(ItemLeyShaper));
            api.RegisterItemClass("MagicPotion", typeof(ItemPotion));
            api.RegisterBlockEntityClass("MagicCauldron", typeof(BlockEntityCauldron));
            api.RegisterBlockClass("MagicGrowth", typeof(BlockMagicGrowth));
            api.RegisterBlockClass("MagicNexusHeart", typeof(BlockNexusHeart));
            api.RegisterBlockClass("MagicConduit", typeof(BlockLeyConduit));
            api.RegisterBlockClass("MagicTap", typeof(BlockLeyTap));
            api.RegisterBlockClass("MagicDevice", typeof(BlockLeyDevice));
            api.RegisterBlockEntityClass("MagicTap", typeof(BlockEntityLeyTap));
            api.RegisterBlockEntityClass("MagicRefiner", typeof(BlockEntityRefiner));
            api.RegisterBlockEntityClass("MagicWard", typeof(BlockEntityLeyWard));
            api.RegisterBlockEntityClass("MagicSpellTable", typeof(BlockEntitySpellTable));
            api.RegisterBlockEntityClass("MagicMote", typeof(BlockEntityLeyMote));
        }

        /// <summary>Leylines and nexuses. Only the server knows them; null on a client.</summary>
        public LeyPlanner Leylines => api.Side == EnumAppSide.Server ? api.ModLoader.GetModSystem<MagicWorldgen>().Planner : null;

        /// <summary>What the leylines give at a place. Server only.</summary>
        public LeyReading Read(BlockPos pos) => Leylines?.Read(pos.X + 0.5, pos.Z + 0.5) ?? default;

        /// <summary>Tells Research and Tech Web that a player found something out, and gives Skills the experience for it. Nothing happens if none listens.</summary>
        public void Learn(IPlayer player, string subject, string property, float xp)
        {
            if (player == null || api.Side != EnumAppSide.Server) return;
            var data = new TreeAttribute();
            data.SetString("playerUid", player.PlayerUID);
            data.SetString("subject", subject);
            data.SetString("property", property);
            api.Event.PushEvent("research:learn", data);

            var gain = new TreeAttribute();
            gain.SetString("playerUid", player.PlayerUID);
            gain.SetString("category", "magic");
            gain.SetFloat("amount", xp);
            gain.SetString("source", subject);
            api.Event.PushEvent("skills:xp", gain);
        }
    }
}
