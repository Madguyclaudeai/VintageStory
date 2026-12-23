using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Magic.Ley;
using Magic.Spells;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.API.Util;

namespace Magic.Items
{
    /// <summary>Holds a player's spells and the charge to cast them. F picks the spell, holding the right mouse button casts it.</summary>
    public class ItemFocus : Item
    {
        public const int MaxSpells = 6;
        const float HoldSeconds = 0.5f;
        const string SpellsKey = "spells", ChosenKey = "spell", ChargeKey = "charge", HoursKey = "chargeHours", ShownKey = "chargeShown";

        SkillItem[] shown;
        string shownFor;

        public static float Capacity(ItemStack stack) => stack?.ItemAttributes?["capacity"].AsFloat(40) ?? 0;

        /// <summary>The aspect of the crystal in it.</summary>
        public static int Attuned(ItemStack stack) => Aspects.IndexOf(stack?.Collectible.Variant["aspect"]);

        public static float ChargeOf(ItemStack stack) => stack.Attributes.GetFloat(ChargeKey);

        public static List<SpellDesign> Spells(ItemStack stack)
            => ((stack?.Attributes[SpellsKey] as TreeArrayAttribute)?.value ?? Array.Empty<TreeAttribute>()).Select(SpellDesign.FromTree).Where(s => s != null).ToList();

        static void Store(ItemStack stack, List<SpellDesign> spells) => stack.Attributes[SpellsKey] = new TreeArrayAttribute(spells.Select(s => (TreeAttribute)s.ToTree()).ToArray());

        public static SpellDesign Chosen(ItemStack stack)
        {
            var spells = Spells(stack);
            return spells.Count == 0 ? null : spells[GameMath.Clamp(stack.Attributes.GetInt(ChosenKey), 0, spells.Count - 1)];
        }

        /// <summary>Adds a spell, or replaces the one of the same name. Returns the lang code of what is wrong, or null.</summary>
        public static string Write(ItemStack stack, SpellDesign spell)
        {
            if (!spell.Valid) return "magic:spell-invalid";
            if (spell.Cost(Attuned(stack)) > Capacity(stack)) return "magic:spell-toobig";
            var spells = Spells(stack);
            int at = spells.FindIndex(s => s.Name == spell.Name);
            if (at < 0 && spells.Count >= MaxSpells) return "magic:spell-full";
            if (at >= 0) spells[at] = spell; else { spells.Add(spell); at = spells.Count - 1; }
            Store(stack, spells);
            stack.Attributes.SetInt(ChosenKey, at);
            return null;
        }

        public static bool Erase(ItemStack stack, int index)
        {
            var spells = Spells(stack);
            if (index < 0 || index >= spells.Count) return false;
            spells.RemoveAt(index);
            Store(stack, spells);
            stack.Attributes.SetInt(ChosenKey, 0);
            return true;
        }

        /// <summary>
        /// Adds the charge for the time since the last call. A focus that comes out of a chest gets the slow rate for the time it lay there.
        /// Returns whether enough changed that players should see it.
        /// </summary>
        public static bool Charge(ItemStack stack, double now, double ratePerHour, double slowRatePerHour)
        {
            var attr = stack.Attributes;
            float capacity = Capacity(stack), charge = attr.GetFloat(ChargeKey), before = attr.GetFloat(ShownKey, -1);
            double hours = attr.HasAttribute(HoursKey) ? Math.Max(0, now - attr.GetDouble(HoursKey)) : 0;
            attr.SetDouble(HoursKey, now);
            const double nearby = 1;
            charge = (float)Math.Min(capacity, charge + Math.Min(hours, nearby) * ratePerHour + Math.Max(0, hours - nearby) * slowRatePerHour);
            attr.SetFloat(ChargeKey, charge);
            if (Math.Abs(charge - before) < capacity * 0.05 && (charge < capacity || before >= capacity)) return false;
            attr.SetFloat(ShownKey, charge);
            return true;
        }

        /// <summary>Takes the cost of a spell. False when there isn't enough.</summary>
        public static bool Spend(ItemStack stack, double cost)
        {
            float charge = ChargeOf(stack);
            // The display rounds, so forgive what a player can't see.
            if (charge + 0.05 < cost) return false;
            stack.Attributes.SetFloat(ChargeKey, Math.Max(0, charge - (float)cost));
            stack.Attributes.SetFloat(ShownKey, ChargeOf(stack));
            return true;
        }

        public override void OnHeldInteractStart(ItemSlot slot, EntityAgent byEntity, BlockSelection blockSel, EntitySelection entitySel, bool firstEvent, ref EnumHandHandling handling)
        {
            base.OnHeldInteractStart(slot, byEntity, blockSel, entitySel, firstEvent, ref handling);
            if (handling != EnumHandHandling.NotHandled || !firstEvent) return;
            handling = EnumHandHandling.PreventDefault;
            var spell = Chosen(slot.Itemstack);
            string problem = spell == null ? "magic:cast-nospell" : !Free(byEntity) && ChargeOf(slot.Itemstack) + 0.05 < spell.Cost(Attuned(slot.Itemstack)) ? "magic:cast-nocharge" : null;
            if (problem != null) (api as ICoreClientAPI)?.TriggerIngameError(this, problem, Lang.Get(problem));
        }

        static bool Free(EntityAgent caster) => (caster as EntityPlayer)?.Player?.WorldData.CurrentGameMode == EnumGameMode.Creative;

        public override bool OnHeldInteractStep(float secondsUsed, ItemSlot slot, EntityAgent byEntity, BlockSelection blockSel, EntitySelection entitySel) => secondsUsed < HoldSeconds;

        public override void OnHeldInteractStop(float secondsUsed, ItemSlot slot, EntityAgent byEntity, BlockSelection blockSel, EntitySelection entitySel)
        {
            if (secondsUsed < HoldSeconds - 0.1f || api.Side != EnumAppSide.Server) return;
            var stack = slot.Itemstack;
            var spell = Chosen(stack);
            var player = (byEntity as EntityPlayer)?.Player;
            if (spell == null || !Free(byEntity) && !Spend(stack, spell.Cost(Attuned(stack)))) return;
            slot.MarkDirty();

            int touched = api.ModLoader.GetModSystem<SpellCasting>().Cast(byEntity, player, spell, byEntity.Pos.XYZ.Add(0, byEntity.LocalEyePos.Y, 0), byEntity.Pos.GetViewVector().ToVec3d());
            if (touched > 0) api.ModLoader.GetModSystem<MagicModSystem>().Learn(player, "spell:" + Aspects.Codes[spell.Effect], "cast", 1);
        }

        public override SkillItem[] GetToolModes(ItemSlot slot, IClientPlayer forPlayer, BlockSelection blockSel)
        {
            var spells = Spells(slot.Itemstack);
            if (spells.Count == 0 || !(api is ICoreClientAPI capi)) return null;
            int attuned = Attuned(slot.Itemstack);
            string key = attuned + "|" + string.Join("|", spells.Select(s => s.Name + s.Effect + s.Form + s.Cost()));
            if (key == shownFor) return shown;
            Drop();
            shownFor = key;
            return shown = spells.Select((s, i) => new SkillItem
            {
                Code = new AssetLocation("magic:spell" + i),
                Name = s.Name + "\n" + SpellText.Describe(s) + "\n" + Lang.Get("magic:spell-cost", s.Cost(attuned))
            }.WithLetterIcon(capi, s.Name.Substring(0, 1).ToUpperInvariant())).ToArray();
        }

        public override int GetToolMode(ItemSlot slot, IPlayer byPlayer, BlockSelection blockSelection)
            => GameMath.Clamp(slot.Itemstack.Attributes.GetInt(ChosenKey), 0, Math.Max(0, Spells(slot.Itemstack).Count - 1));

        public override void SetToolMode(ItemSlot slot, IPlayer byPlayer, BlockSelection blockSelection, int toolMode)
        {
            slot.Itemstack.Attributes.SetInt(ChosenKey, toolMode);
            slot.MarkDirty();
        }

        void Drop()
        {
            if (shown != null) foreach (var item in shown) item.Dispose();
            shown = null;
            shownFor = null;
        }

        public override void OnUnloaded(ICoreAPI api)
        {
            base.OnUnloaded(api);
            Drop();
        }

        public override void GetHeldItemInfo(ItemSlot inSlot, StringBuilder dsc, IWorldAccessor world, bool withDebugInfo)
        {
            base.GetHeldItemInfo(inSlot, dsc, world, withDebugInfo);
            var stack = inSlot.Itemstack;
            dsc.AppendLine(Lang.Get("magic:focus-charge", (int)ChargeOf(stack), (int)Capacity(stack)));
            int attuned = Attuned(stack);
            if (attuned >= 0) dsc.AppendLine(Lang.Get("magic:focus-attuned", LeyText.Aspect(Lang.CurrentLocale, attuned)));
            var chosen = Chosen(stack);
            if (chosen == null) dsc.AppendLine(Lang.Get("magic:focus-empty"));
            foreach (var spell in Spells(stack)) dsc.AppendLine((spell.Name == chosen.Name ? "> " : "- ") + spell.Name + ": " + SpellText.Describe(spell) + " (" + spell.Cost(attuned) + ")");
        }

        public override WorldInteraction[] GetHeldInteractionHelp(ItemSlot inSlot)
            => new[]
            {
                new WorldInteraction { ActionLangCode = "magic:heldhelp-cast", MouseButton = EnumMouseButton.Right },
                new WorldInteraction { ActionLangCode = "magic:heldhelp-choose", HotKeyCode = "toolmodeselect", MouseButton = EnumMouseButton.None }
            }.Append(base.GetHeldInteractionHelp(inSlot));
    }
}
