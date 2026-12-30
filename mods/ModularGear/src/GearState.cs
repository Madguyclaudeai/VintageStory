using System;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;

namespace ModularGear
{
    public static class PartKind
    {
        public const string Handle = "handle";
        public const string Binding = "binding";
        public const string String = "string";
        /// <summary>A sword's cross-guard and pommel. Optional, and never wears out.</summary>
        public const string Guard = "guard";
        public const string Whetstone = "whetstone";
    }

    /// <summary>
    /// The parts of one tool, kept in the "modulargear" tree of its stack. A tool without the tree is a vanilla one:
    /// full parts of the default kind, so tools from old saves, loot and traders need no conversion.
    /// The sharpness of the edge stays in the vanilla "durability" attribute.
    /// </summary>
    public readonly struct GearState
    {
        public const string TreeKey = "modulargear";
        private const string HeadLifeKey = "headLife";
        private const string HeadOffKey = "headOff";

        private const string HeadAttributesKey = "head";
        private const string PartWearKey = "wear";
        private const string EdgeKey = "edge";
        /// <summary>What quenching leaves on a head. A tool only keeps the resulting buffs, so the originals are set aside.</summary>
        private static readonly string[] quenchKeys = { "powervalue", "durationbonus", "shatterchance", "quenchIteration", "temperIteration" };

        /// <summary>Workmanship from the Smithing Expansion mod. It belongs to the head but sits on the finished tool.</summary>
        private const string QualityKey = "smithingquality";

        private readonly ItemStack stack;
        private ITreeAttribute Tree => stack.Attributes.GetTreeAttribute(TreeKey);

        public GearState(ItemStack stack)
        {
            this.stack = stack;
        }

        /// <summary>Share of the head's metal or stone that is left, 1 when new. Sharpening uses it up.</summary>
        public float HeadLife
        {
            get => Tree?.GetFloat(HeadLifeKey, 1f) ?? 1f;
            set => stack.Attributes.GetOrAddTreeAttribute(TreeKey).SetFloat(HeadLifeKey, GameMath.Clamp(value, 0f, 1f));
        }

        public bool HeadOff
        {
            get => Tree?.GetBool(HeadOffKey) ?? false;
            set
            {
                if (value) stack.Attributes.GetOrAddTreeAttribute(TreeKey).SetBool(HeadOffKey, true);
                else Tree?.RemoveAttribute(HeadOffKey);
            }
        }

        /// <summary>Item code of the fitted part, null for the default one.</summary>
        public string GetPart(string kind) => Tree?.GetString(kind);

        /// <summary>0 = new, 1 = worn out.</summary>
        public float GetWear(string kind) => Tree?.GetFloat(kind + "Wear") ?? 0f;

        public void SetWear(string kind, float wear)
        {
            stack.Attributes.GetOrAddTreeAttribute(TreeKey).SetFloat(kind + "Wear", GameMath.Clamp(wear, 0f, 1f));
        }

        public void Fit(string kind, AssetLocation code, float wear)
        {
            ITreeAttribute tree = stack.Attributes.GetOrAddTreeAttribute(TreeKey);
            tree.SetString(kind, code.ToString());
            tree.SetFloat(kind + "Wear", wear);
        }

        public bool IsWornOut(string kind) => GetWear(kind) >= 1f;

        // --- Loose parts ---

        /// <summary>Wear of a handle or binding that isn't fitted to anything.</summary>
        public float LooseWear
        {
            get => Tree?.GetFloat(PartWearKey) ?? 0f;
            set { if (value > 0) stack.Attributes.GetOrAddTreeAttribute(TreeKey).SetFloat(PartWearKey, value); }
        }

        /// <summary>Sharpness of a loose head, 0 to 1.</summary>
        public float LooseEdge => Tree?.GetFloat(EdgeKey, 1f) ?? 1f;

        /// <summary>Puts the wear and quenching of this tool's head on a loose head. A head in new condition stays stackable.</summary>
        public void HeadToLoose(ItemStack head, float edge)
        {
            if (HeadLife < 1f || edge < 1f)
            {
                ITreeAttribute tree = head.Attributes.GetOrAddTreeAttribute(TreeKey);
                tree.SetFloat(HeadLifeKey, HeadLife);
                tree.SetFloat(EdgeKey, edge);
            }

            ITreeAttribute quenched = Tree?.GetTreeAttribute(HeadAttributesKey);
            if (quenched != null) head.Attributes.MergeTree(quenched.Clone());
            if (stack.Attributes.HasAttribute(QualityKey)) head.Attributes.SetInt(QualityKey, stack.Attributes.GetInt(QualityKey));
        }

        /// <summary>Takes over a loose head. Sharpness is left to the caller, which knows the tool's durability.</summary>
        public void HeadFromLoose(ItemStack head)
        {
            GearState loose = new GearState(head);
            if (loose.HeadLife < 1f) HeadLife = loose.HeadLife;

            if (head.Attributes.HasAttribute(QualityKey)) stack.Attributes.SetInt(QualityKey, head.Attributes.GetInt(QualityKey));

            foreach (string key in quenchKeys)
            {
                IAttribute value = head.Attributes[key];
                if (value == null) continue;
                stack.Attributes.GetOrAddTreeAttribute(TreeKey).GetOrAddTreeAttribute(HeadAttributesKey)[key] = value.Clone();
            }
        }

        public bool KnowsQuenching => Tree?.HasAttribute(HeadAttributesKey) == true;
    }
}
