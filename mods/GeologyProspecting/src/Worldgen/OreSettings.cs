using System.Collections.Generic;
using Newtonsoft.Json;
using Newtonsoft.Json.Converters;

namespace GeologyProspecting.Worldgen
{
    /// <summary>How one ore lies in the ground: an entry of config/orebodies.json, keyed by the game's deposit code.</summary>
    public class OreSettings
    {
        [JsonConverter(typeof(StringEnumConverter))]
        public BodyShape Shape = BodyShape.Vein;

        /// <summary>
        /// Corrects the number of deposits so that the ore that ends up in the ground matches the game's own amount.
        /// Measured with /geology tally; needed because shapes meet their host rock differently than the game's flat discs.
        /// </summary>
        public float Calibration = 1f;

        /// <summary>The same for ores that grow inside this one (gold and silver in quartz), by deposit code.</summary>
        public Dictionary<string, float> ChildCalibration = new Dictionary<string, float>();

        /// <summary>0 to 1: how strongly the ore keeps to the hidden faults.</summary>
        public float FaultBound = 0f;

        /// <summary>Block to grow or show on the ground above a deposit; empty for none.</summary>
        public string Sign;

        /// <summary>True if the sign replaces the ground itself (stained rock) instead of standing on it (plants).</summary>
        public bool SignInGround;
    }
}
