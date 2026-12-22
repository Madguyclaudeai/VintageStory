using System;
using System.Collections.Generic;
using Newtonsoft.Json;
using Vintagestory.API.Common;

namespace ModularGear
{
    /// <summary>How the head is held on, which decides how hard the binding has to work.</summary>
    public enum EnumHafting
    {
        /// <summary>Tied on: the binding does all the work.</summary>
        Lashed,
        /// <summary>The handle sits in a socket: the binding only stops it slipping.</summary>
        Socketed,
        /// <summary>The handle goes through the head: no binding at all.</summary>
        Eyed
    }

    /// <summary>One file of assets/&lt;any mod&gt;/config/modulargear/tools*.json.</summary>
    public class GearProfileFile
    {
        /// <summary>Head material (the metal or rock part of the item code) to hafting.</summary>
        public Dictionary<string, EnumHafting> Hafting = new Dictionary<string, EnumHafting>();
        public GearProfile[] Profiles = Array.Empty<GearProfile>();
        /// <summary>Arrow item to the head it leaves when it breaks, by wildcard; the first match wins.</summary>
        public Dictionary<string, string> Arrows = new Dictionary<string, string>();
    }

    /// <summary>Makes every item matching <see cref="Match"/> a modular tool. The first matching profile wins.</summary>
    [JsonObject(MemberSerialization.OptOut)]
    public class GearProfile
    {
        public string[] Match = Array.Empty<string>();
        /// <summary>Items a <see cref="Match"/> wildcard should leave alone.</summary>
        public string[] Skip = Array.Empty<string>();
        /// <summary>Item to get back when taking the tool apart, with {material}. Items without an existing head can't be taken apart.</summary>
        public string Head;
        /// <summary>Cut from the start of the material, for "knife-generic-bonechert" whose blade is plain chert.</summary>
        public string MaterialPrefix;
        /// <summary>False if another tool is already assembled from the same head.</summary>
        public bool Assemble = true;
        /// <summary>What replaces a worn-out head that can't be sharpened (a bow's stave), by wildcard on the tool code.</summary>
        public Dictionary<string, NewHeadItem> NewHead = new Dictionary<string, NewHeadItem>();
        /// <summary>Part kinds besides the head: handle, binding, string.</summary>
        public string[] Parts = Array.Empty<string>();
        public bool Sharpenable = true;
        /// <summary>True for shields: worn out, they block less instead of not at all.</summary>
        public bool WorksWhenWorn;
        /// <summary>Share of the attack damage left when dull. Hammers and clubs don't care much.</summary>
        public float DullAttack = 0.6f;
        /// <summary>Texture codes of the vanilla shape each part is drawn with.</summary>
        public Dictionary<string, string[]> Textures = new Dictionary<string, string[]>();
        /// <summary>The part a tool without recorded parts has, by wildcard on the tool code.</summary>
        public Dictionary<string, Dictionary<string, string>> DefaultParts = new Dictionary<string, Dictionary<string, string>>();
    }

    public class NewHeadItem
    {
        public string Code;
        public int Quantity = 1;
    }

    /// <summary>One entry of config/modulargear/parts*.json: makes an existing item usable as a part.</summary>
    public class PartEntry
    {
        public string Match;
        public PartStats Stats;
    }

    /// <summary>What reaches the client with each tool: the resolved profile and the server's balance numbers.</summary>
    public class ToolSetup
    {
        public string Material;
        public EnumHafting Hafting;
        public string HeadItem;
        public string[] Parts = Array.Empty<string>();
        public bool Sharpenable;
        public bool WorksWhenWorn;
        public float DullAttack;
        public Dictionary<string, string[]> Textures;
        public Dictionary<string, string> DefaultParts = new Dictionary<string, string>();
        public GearTuning Tuning = new GearTuning();

        public bool HasPart(string kind) => Array.IndexOf(Parts, kind) >= 0;
    }

    /// <summary>ModConfig/modulargear.json. The server's copy counts.</summary>
    public class GearTuning
    {
        /// <summary>Mining and harvesting speed of a dull tool.</summary>
        public float DullSpeed = 0.4f;
        /// <summary>Share of its normal protection a split shield still gives.</summary>
        public float SplitShieldProtection = 0.35f;
        /// <summary>Speed of a tool with a worn-out binding.</summary>
        public float LooseSpeed = 0.7f;
        /// <summary>Chance per use that a head with a worn-out binding comes off.</summary>
        public float HeadOffChance = 0.05f;
        /// <summary>Below this share of its metal a head is cracked for good.</summary>
        public float CrackedAt = 0.25f;
        /// <summary>Share of the head each use grinds away while dull, relative to a normal use of the edge.</summary>
        public float DullWear = 0.5f;
        /// <summary>Share of the head lost by sharpening a completely dull tool on the grinding wheel.</summary>
        public float GrindingWheelLoss = 0.15f;
        /// <summary>Share of the edge the grinding wheel restores per second at speed 1.</summary>
        public float GrindingWheelPerSecond = 0.2f;
        /// <summary>How many times longer a binding lasts when the head is socketed.</summary>
        public float SocketedBindingLife = 2f;
        /// <summary>Life of the stick, lashing or string a plain vanilla tool comes with.</summary>
        public float DefaultHandleLife = 1.25f;
        public float DefaultBindingLife = 1.5f;
        public float DefaultStringLife = 1.25f;
    }

    /// <summary>
    /// Part data, read from the part item's attributes ("modulargear"). Any mod can turn an item into a part by adding them.
    /// </summary>
    public class PartStats
    {
        /// <summary>Any of handle, binding, string and whetstone. Twine is both a binding and a bowstring.</summary>
        public string[] Kinds = Array.Empty<string>();
        /// <summary>How long the part lasts, in lives of the tool's own edge. 1 = as long as the vanilla tool, 0 = never wears.</summary>
        public float Life = 1f;
        /// <summary>Mining speed multiplier. Never below 1: better parts are a bonus, plain ones no penalty.</summary>
        public float Speed = 1f;
        /// <summary>Attack damage multiplier.</summary>
        public float Attack = 1f;
        /// <summary>Whetstones only: share of the head lost by sharpening a completely dull tool.</summary>
        public float SharpenLoss = 0.25f;
        public AssetLocation Texture;
        /// <summary>True if the part can be taken out and used again.</summary>
        public bool Recoverable;

        public bool Is(string kind) => Array.IndexOf(Kinds, kind) >= 0;
    }
}
