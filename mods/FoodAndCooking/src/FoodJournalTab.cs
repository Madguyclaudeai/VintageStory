using System;
using System.Collections.Generic;
using Vintagestory.API.Client;
using Vintagestory.API.Config;
using Vintagestory.API.Util;

namespace FoodAndCooking
{
    /// <summary>
    /// The perks and dishes as a tab in the Research mod's journal: perks on the left page, dishes on the
    /// right. The tab is only offered through the game's object cache, so nothing here needs that mod.
    /// Without it nobody reads the offer, and the key keeps opening GuiDialogFood.
    /// </summary>
    public class FoodJournalTab
    {
        private const string CacheKey = "journaltabs";
        private const double TitleGap = 12;
        private const int RefreshMs = 1000;

        private readonly ICoreClientAPI capi;
        private readonly FoodSystem food;
        private long listener;

        public FoodJournalTab(ICoreClientAPI capi, FoodSystem food)
        {
            this.capi = capi;
            this.food = food;
        }

        /// <summary>Has to run before the world is there. The hotkey must be registered already.</summary>
        public void Offer(string hotkey)
        {
            var tabs = ObjectCacheUtil.GetOrCreate(capi, CacheKey, () => new Dictionary<string, Dictionary<string, object>>());
            tabs["foodandcooking"] = new Dictionary<string, object>
            {
                ["name"] = Lang.Get("foodandcooking:dialog-perks"),
                ["hotkey"] = hotkey,
                ["compose"] = (Action<GuiComposer, ElementBounds, ElementBounds>)Compose,
                ["composed"] = (Action<GuiComposer>)Composed,
                ["closed"] = (Action)StopRefreshing
            };
        }

        private PlayerFoodState State => new PlayerFoodState(capi.World.Player.Entity, food.Config);

        private void Compose(GuiComposer gui, ElementBounds left, ElementBounds right)
        {
            PlayerFoodState state = State;
            AddPage(gui, left, "perks", FoodText.PerksTitle(state));
            AddPage(gui, right, "dishes", FoodText.DishesTitle(state));
        }

        private void AddPage(GuiComposer gui, ElementBounds page, string key, string title)
        {
            // On a small screen the left page is narrow and the title takes two lines.
            CairoFont font = CairoFont.WhiteMediumText();
            double titleHeight = capi.Gui.Text.GetMultilineTextHeight(font, title, page.fixedWidth * RuntimeEnv.GUIScale) / RuntimeEnv.GUIScale;
            double top = titleHeight + TitleGap;

            gui.AddDynamicText(title, font, ElementBounds.Fixed(page.fixedX, page.fixedY, page.fixedWidth, titleHeight + 1), key + "-title")
                .AddDynamicText("", CairoFont.WhiteSmallText(), ElementBounds.Fixed(page.fixedX, page.fixedY + top, page.fixedWidth, page.fixedHeight - top), key);
        }

        private void Composed(GuiComposer gui)
        {
            // The journal can lay the tab out again without closing it first.
            StopRefreshing();
            Refresh(gui);
            listener = capi.Event.RegisterGameTickListener(_ => Refresh(gui), RefreshMs);
        }

        private void Refresh(GuiComposer gui)
        {
            PlayerFoodState state = State;
            gui.GetDynamicText("perks-title").SetNewText(FoodText.PerksTitle(state));
            gui.GetDynamicText("perks").SetNewText(FoodText.Perks(state, food.Config, capi.World.Calendar.TotalHours));
            gui.GetDynamicText("dishes-title").SetNewText(FoodText.DishesTitle(state));
            gui.GetDynamicText("dishes").SetNewText(FoodText.Dishes(state) + "\n\n" + FoodText.SaucesTitle + "\n" + FoodText.Sauces(state, food.Pairings));
        }

        private void StopRefreshing()
        {
            if (listener != 0) capi.Event.UnregisterGameTickListener(listener);
            listener = 0;
        }
    }
}
