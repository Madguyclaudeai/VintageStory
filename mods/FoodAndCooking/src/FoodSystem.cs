using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.Server;

namespace FoodAndCooking
{
    public class FoodSystem : ModSystem
    {
        private const string HarmonyId = "foodandcooking";
        private const int TickMs = 250;

        private class Applied
        {
            public long EntityId;
            public Dictionary<string, float> Stats = new Dictionary<string, float>();
        }

        private ICoreAPI api;
        private Harmony harmony;
        private PrepRecipes prep;
        private PrepRecipes fireCooking;
        private RackFoods rack;
        private readonly Dictionary<string, Applied> appliedByPlayer = new Dictionary<string, Applied>();
        private double lastTickHours;

        public FoodPerkConfig Config { get; private set; } = new FoodPerkConfig();
        public MealRater Rater { get; private set; }
        public SaucePairings Pairings { get; private set; }

        /// <summary>What this client's player ate. Null on a server and before the player is there.</summary>
        public PlayerFoodState OwnState => (api as ICoreClientAPI)?.World.Player?.Entity is EntityPlayer own ? new PlayerFoodState(own, Config) : null;

        // Read on first use: a client only knows its blocks and items once the server has sent them.
        public PrepRecipes Prep => prep ??= new PrepRecipes(api, Mod.Logger, "config/prep/", PrepRecipes.Jobs);
        public PrepRecipes FireCooking => fireCooking ??= new PrepRecipes(api, Mod.Logger, "config/firecooking/", PrepRecipes.FireJobs);
        /// <summary>Null unless the Harsh Seasons mod is there.</summary>
        public HarshSmoke HarshSmoke { get; internal set; }

        private HashSet<int> cookedFoods;
        /// <summary>True for what raw food becomes on a spit or in a pan.</summary>
        public bool IsCookedFood(CollectibleObject collectible)
        {
            cookedFoods ??= api.World.Collectibles.Where(c => c.Code != null)
                .Select(c => FireFood.Cooked(api.World, new ItemStack(c))?.Collectible).Where(c => c is Item).Select(c => c.Id).ToHashSet();
            return collectible is Item && cookedFoods.Contains(collectible.Id);
        }

        public RackFoods Rack => rack ??= new RackFoods(api, Mod.Logger);

        public override void Start(ICoreAPI api)
        {
            this.api = api;
            api.RegisterBlockClass("FoodAndCooking.BlockPrepTable", typeof(BlockPrepTable));
            api.RegisterBlockEntityClass("FoodAndCooking.PrepTable", typeof(BlockEntityPrepTable));
            api.RegisterBlockClass("FoodAndCooking.BlockFireCooker", typeof(BlockFireCooker));
            api.RegisterItemClass("FoodAndCooking.ItemRoastingStick", typeof(ItemRoastingStick));
            api.RegisterItemClass("FoodAndCooking.ItemSauce", typeof(ItemSauce));
            api.RegisterBlockClass("FoodAndCooking.BlockHangingRack", typeof(BlockHangingRack));
            api.RegisterBlockEntityClass("FoodAndCooking.HangingRack", typeof(BlockEntityHangingRack));

            // Single player runs both sides in one process; patch once.
            if (!Harmony.HasAnyPatches(HarmonyId))
            {
                harmony = new Harmony(HarmonyId);
                harmony.PatchAll(typeof(FoodSystem).Assembly);
            }
        }

        public override void AssetsLoaded(ICoreAPI api)
        {
            Config = api.Assets.Get("foodandcooking:config/foodperks/perks.json").ToObject<FoodPerkConfig>();
            Pairings = new SaucePairings(api, Mod.Logger);
            Rater = new MealRater(Config, Pairings);
            Patches.Food = this;
        }

        public override void AssetsFinalize(ICoreAPI api)
        {
            // Single player shares the texts between both sides, so one of them is enough.
            bool ownsTexts = api.Side == EnumAppSide.Client || ((ICoreServerAPI)api).Server.IsDedicated;
            if (ownsTexts && !api.World.Config.GetAsBool(FireFood.DirectCookingSetting)) GuideTexts.Apply();

            if (api.Side != EnumAppSide.Server) return;
            AddIntestines();
            // Read now, so mistakes in recipe files show up in the start-up log.
            _ = Prep;
            _ = FireCooking;
            _ = Rack;
        }

        /// <summary>Every animal that gives red meat also gives intestines, whichever mod it comes from.</summary>
        private void AddIntestines()
        {
            int animals = 0;
            foreach (EntityProperties type in api.World.EntityTypes)
            {
                foreach (JsonObject behavior in type.Server?.BehaviorsAsJsonObj ?? Array.Empty<JsonObject>())
                {
                    if (behavior["code"].AsString() != "harvestable" || behavior["drops"].Token is not JArray drops) continue;
                    if (!drops.Any(d => ((string)d["code"])?.EndsWith("redmeat-raw") == true)) continue;
                    if (drops.Any(d => ((string)d["code"])?.EndsWith("intestines") == true)) continue;

                    drops.Add(JObject.Parse("{ type: 'item', code: 'foodandcooking:intestines', quantity: { avg: 1.5, var: 0.5 } }"));
                    animals++;
                }
            }
            Mod.Logger.Notification("{0} animals give intestines", animals);
        }

        #region Server

        public override void StartServerSide(ICoreServerAPI sapi)
        {
            HarshSmoke = HarshSmoke.Find(sapi, Mod.Logger);
            sapi.Event.RegisterGameTickListener(ServerTick, TickMs);
            sapi.Event.PlayerDisconnect += player => appliedByPlayer.Remove(player.PlayerUID);

            sapi.ChatCommands.Create("food")
                .WithDescription(Lang.Get("foodandcooking:command-food"))
                .RequiresPrivilege(Privilege.chat)
                .RequiresPlayer()
                .HandleWith(args => TextCommandResult.Success(Summary((EntityAgent)args.Caller.Entity)));

            new FoodTestCommand(sapi, this).Register();
        }

        public string Summary(EntityAgent entity) => FoodText.Summary(new PlayerFoodState(entity, Config), Config, Pairings, api.World.Calendar.TotalHours);

        /// <summary>What a meal teaches about its sauce: with several kinds of food in it, only those that fit, if any do.</summary>
        public List<(string Kind, bool Fits)> Learn(PlayerFoodState state, MealRating rating)
        {
            if (rating.Sauce == null) return new List<(string, bool)>();
            IEnumerable<string> kinds = rating.Kinds.Where(k => !rating.Paired || Pairings.Fits(rating.Sauce, k));
            return state.Try(rating.Sauce, kinds).Select(k => (k, rating.Paired)).ToList();
        }

        private void ServerTick(float dt)
        {
            double now = api.World.Calendar.TotalHours;
            double hours = lastTickHours == 0 ? 0 : now - lastTickHours;
            lastTickHours = now;

            foreach (IPlayer player in api.World.AllOnlinePlayers)
            {
                if (player.Entity == null || (player as IServerPlayer)?.ConnectionState != EnumClientState.Playing) continue;

                if (!appliedByPlayer.TryGetValue(player.PlayerUID, out Applied applied) || applied.EntityId != player.Entity.EntityId)
                {
                    appliedByPlayer[player.PlayerUID] = applied = new Applied { EntityId = player.Entity.EntityId };
                }

                var state = new PlayerFoodState(player.Entity, Config);
                var effects = state.Effects();
                state.ApplyStats(effects, applied.Stats);
                state.ApplyBreath(effects.GetValueOrDefault("breath"), dt);
                state.ApplyWarmth(effects.GetValueOrDefault("warmth"), hours);
            }
        }

        public void OnEaten(IPlayer player, MealRating rating)
        {
            if (rating == null || player is not IServerPlayer splayer) return;

            var state = new PlayerFoodState(player.Entity, Config);
            int milestonesBefore = state.Reached.Count();
            bool isNew = state.Eat(rating);

            if (isNew) Tell(splayer, Lang.GetL(splayer.LanguageCode, "foodandcooking:msg-newdish", state.Dishes.Length));
            foreach ((string kind, bool fits) in Learn(state, rating))
            {
                Tell(splayer, Lang.GetL(splayer.LanguageCode, "foodandcooking:msg-" + (fits ? "goodpair" : "plainpair"),
                    Lang.GetL(splayer.LanguageCode, FoodText.SauceKey(rating.Sauce)), Lang.GetL(splayer.LanguageCode, FoodText.KindKey(kind))));
            }
            foreach (MilestoneDef milestone in state.Reached.Skip(milestonesBefore))
            {
                Tell(splayer, Lang.GetL(splayer.LanguageCode, "foodandcooking:msg-milestone", milestone.Dishes, FoodText.Effect(milestone.Effect, milestone.Value)));
            }
        }

        private static void Tell(IServerPlayer player, string text)
        {
            player.SendMessage(GlobalConstants.InfoLogChatGroup, text, EnumChatType.Notification);
        }

        #endregion

        public override void StartClientSide(ICoreClientAPI capi)
        {
            GuiDialogFood dialog = null;
            capi.Input.RegisterHotKey("foodandcooking-perks", Lang.Get("foodandcooking:hotkey"), GlKeys.P, HotkeyType.GUIOrOtherControls);
            capi.Input.SetHotKeyHandler("foodandcooking-perks", _ =>
            {
                dialog ??= new GuiDialogFood(capi, this);
                return dialog.IsOpened() ? dialog.TryClose() : dialog.TryOpen();
            });
            new FoodJournalTab(capi, this).Offer("foodandcooking-perks");
        }

        public override void Dispose()
        {
            if (Patches.Food == this) Patches.Food = null;
            harmony?.UnpatchAll(HarmonyId);
            harmony = null;
        }
    }
}
