using System;
using System.Linq;
using System.Text;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;

namespace ModularGear
{
    /// <summary>The armour tab of the character window: one slot per piece, laid out like a body seen from the front.</summary>
    public class ArmorScreen
    {
        private const double Cell = 51;
        private const double Top = 25;
        private const string TextKey = "modulargear-armorinfo";

        /// <summary>Row and column of each slot. The wearer's right is on the left of the screen.</summary>
        private static readonly (int Slot, int Row, int Column)[] layout =
        {
            ((int)EnumCharacterDressType.ArmorHead, 0, 1), Place(EnumArmorSlot.Helmet, 0, 2), Place(EnumArmorSlot.Gorget, 0, 3),
            Place(EnumArmorSlot.PauldronRight, 1, 0), ((int)EnumCharacterDressType.ArmorBody, 1, 1), Place(EnumArmorSlot.Breastplate, 1, 2),
            Place(EnumArmorSlot.Backplate, 1, 3), Place(EnumArmorSlot.PauldronLeft, 1, 4),
            Place(EnumArmorSlot.RerebraceRight, 2, 0), Place(EnumArmorSlot.Tassets, 2, 2), Place(EnumArmorSlot.RerebraceLeft, 2, 4),
            Place(EnumArmorSlot.VambraceRight, 3, 0), Place(EnumArmorSlot.CuisseRight, 3, 1), ((int)EnumCharacterDressType.ArmorLegs, 3, 2),
            Place(EnumArmorSlot.CuisseLeft, 3, 3), Place(EnumArmorSlot.VambraceLeft, 3, 4),
            Place(EnumArmorSlot.GauntletRight, 4, 0), Place(EnumArmorSlot.GreaveRight, 4, 1), Place(EnumArmorSlot.GreaveLeft, 4, 3), Place(EnumArmorSlot.GauntletLeft, 4, 4),
            Place(EnumArmorSlot.SabatonRight, 5, 1), Place(EnumArmorSlot.SabatonLeft, 5, 3)
        };

        private readonly ICoreClientAPI capi;
        private GuiDialogCharacterBase dialog;
        private GuiComposer composer;
        private IInventory worn;
        private int tab;

        public ArmorScreen(ICoreClientAPI capi, ArmorSystem system)
        {
            this.capi = capi;
        }

        private static (int, int, int) Place(EnumArmorSlot slot, int row, int column) => (ItemSlotArmor.FirstId + (int)slot, row, column);

        public void Register()
        {
            foreach (string icon in Enum.GetNames<EnumArmorSlot>().Select(n => n.Replace("Right", "").Replace("Left", "").ToLowerInvariant()).Distinct())
            {
                capi.Gui.Icons.CustomIcons["modulargear-" + icon] = capi.Gui.Icons.SvgIconSource(new AssetLocation("modulargear", "textures/icons/armor/" + icon + ".svg"));
            }

            // Vanilla adds its traits tab at the same moment; ours goes behind whatever is there
            capi.Event.LevelFinalize += () =>
            {
                dialog = capi.Gui.LoadedGuis.OfType<GuiDialogCharacterBase>().FirstOrDefault();
                worn = capi.World.Player.InventoryManager.GetOwnInventory(GlobalConstants.characterInvClassName);
                if (dialog == null || worn == null) return;

                tab = dialog.RenderTabHandlers.Count;
                dialog.Tabs.Add(new GuiTab { Name = Lang.Get("modulargear:tab-armor"), DataInt = tab });
                dialog.RenderTabHandlers.Add(Compose);
                worn.SlotModified += _ => composer?.GetDynamicText(TextKey)?.SetNewText(Describe());
                dialog.OnClosed += () => composer = null;
                dialog.TabClicked += clicked => { if (clicked != tab) composer = null; };
            };
        }

        private void Compose(GuiComposer compo)
        {
            foreach (var (slot, row, column) in layout)
            {
                ElementBounds bounds = ElementStdBounds.SlotGrid(EnumDialogArea.None, column * Cell, Top + row * Cell, 1, 1);
                compo.AddItemSlotGrid(worn, packet => capi.Network.SendPacketClient(packet), 1, new[] { slot }, bounds, "modulargear-slot-" + slot);
            }

            composer = compo;
            compo.AddDynamicText(Describe(), CairoFont.WhiteDetailText(), ElementBounds.Fixed(5 * Cell + 12, Top, 115, 6 * Cell), TextKey);
        }

        private string Describe()
        {
            StringBuilder text = new StringBuilder();
            text.AppendLine(Lang.Get("modulargear:harness-" + ArmorHit.HarnessOf(worn).ToString().ToLowerInvariant()));

            StatModifiers total = new StatModifiers();
            foreach (ItemSlot slot in worn)
            {
                if (slot.Itemstack?.Collectible.GetCollectibleInterface<IWearableStatsSupplier>()?.GetStatModifiers(slot) is not { } stats) continue;
                total.walkSpeed += stats.walkSpeed;
                total.hungerrate += stats.hungerrate;
                total.healingeffectivness += stats.healingeffectivness;
            }
            text.AppendLine().AppendLine(Lang.Get("modulargear:armor-walkspeed", Math.Round(100 * total.walkSpeed)));
            text.AppendLine(Lang.Get("modulargear:armor-hunger", Math.Round(100 * total.hungerrate)));
            text.AppendLine(Lang.Get("modulargear:armor-healing", Math.Round(100 * total.healingeffectivness)));

            string[] battered = worn.OfType<ItemSlotArmor>().Where(s => s.Piece?.GetRemainingDurability(s.Itemstack) <= 0).Select(s => s.Itemstack.GetName()).ToArray();
            if (battered.Length > 0) text.AppendLine().AppendLine(Lang.Get("modulargear:armor-tomend", string.Join(", ", battered)));
            return text.ToString();
        }
    }
}
