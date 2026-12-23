using System;
using System.Collections.Generic;
using Vintagestory.API.Common;

namespace ModularGear
{
    public enum EnumBodyZone
    {
        Head, Face, Neck, TorsoFront, TorsoBack,
        ShoulderRight, ShoulderLeft, UpperArmRight, UpperArmLeft, ForearmRight, ForearmLeft, HandRight, HandLeft,
        Hips, ThighRight, ThighLeft, ShinRight, ShinLeft, FootRight, FootLeft
    }

    public enum EnumBodySide { None, Right, Left }

    /// <summary>The slots added behind the 15 vanilla ones of the character inventory. Saved by index: only ever add at the end.</summary>
    public enum EnumArmorSlot
    {
        Helmet, Gorget, Breastplate, Backplate, PauldronRight, PauldronLeft, RerebraceRight, RerebraceLeft,
        VambraceRight, VambraceLeft, GauntletRight, GauntletLeft, Tassets, CuisseRight, CuisseLeft,
        GreaveRight, GreaveLeft, SabatonRight, SabatonLeft
    }

    /// <summary>config/modulargear/armor.json, of this mod or any other.</summary>
    public class ArmorFile
    {
        public Dictionary<string, PieceStats> Pieces = new Dictionary<string, PieceStats>();
        public GarmentStats[] Garments = Array.Empty<GarmentStats>();
        public SuitStats[] Suits = Array.Empty<SuitStats>();
        /// <summary>Per construction-material pattern, what mends half of a piece.</summary>
        public Dictionary<string, string> Mending = new Dictionary<string, string>();
    }

    /// <summary>What a worn piece covers and which part of the vanilla suit it stands for. Sided names go without Left or Right.</summary>
    public class PieceStats
    {
        public string Slot;
        public string[] Zones = Array.Empty<string>();
        /// <summary>The vanilla armour this piece was part of. Gives protection, looks and the weight to share out.</summary>
        public AssetLocation Source;
        /// <summary>Durability relative to the vanilla suit.</summary>
        public float Life = 0.3f;
        /// <summary>Share of the suit's walk speed, hunger and other effects.</summary>
        public float Weight = 0.1f;
        /// <summary>Chance that a hit on a covered zone finds the joint instead.</summary>
        public float Gap = 0.1f;

        // Looks: which elements of the vanilla shape belong to the piece. {side} is R or L.
        public string[] Elements = Array.Empty<string>();
        public string[] SkipElements = Array.Empty<string>();
        /// <summary>"x" or "y": keep only the From..To share of each element along this axis.</summary>
        public string ClipAxis;
        public float ClipFrom;
        public float ClipTo = 1f;
        /// <summary>Elements of the player that would stick through.</summary>
        public string[] Hides = Array.Empty<string>();
        /// <summary>Hide what the vanilla suit hides.</summary>
        public bool HidesLikeSource;

        public PieceStats Clone() => (PieceStats)MemberwiseClone();
    }

    /// <summary>What an armour item in one of the three vanilla armour slots covers: the layer under the pieces.</summary>
    public class GarmentStats
    {
        public string Match;
        public string[] Zones = Array.Empty<string>();
        /// <summary>Armour item whose protection counts in MailZones and in the joints of the pieces above.</summary>
        public AssetLocation Mail;
        public string[] MailZones = Array.Empty<string>();
    }

    /// <summary>A vanilla suit that comes apart into pieces when it is put on.</summary>
    public class SuitStats
    {
        public string Match;
        public string[] Pieces = Array.Empty<string>();
        /// <summary>Garment that comes with it, for suits that had their own padding.</summary>
        public string Garment;
    }
}
