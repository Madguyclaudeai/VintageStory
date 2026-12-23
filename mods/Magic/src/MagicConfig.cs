namespace Magic
{
    /// <summary>ModConfig/magic.json. The worldgen settings should stay the same for the life of a world, or lines won't meet at the edge of explored land.</summary>
    public class MagicConfig
    {
        /// <summary>Blocks between planned nexuses, on average. Lines crossing in between add minor ones.</summary>
        public int NexusSpacing = 2400;
        /// <summary>Of the planned nexuses, how many are major (3 lines), great (4 lines) or overloaded (all lines). The rest are minor.</summary>
        public double MajorPercent = 38, GreatPercent = 16, OverloadedPercent = 4;
        /// <summary>Energy per hour on the strongest stretch of a single line.</summary>
        public double LinePowerPerHour = 100;
        /// <summary>Whether a nexus reshapes the ground (volcano cones, basins).</summary>
        public bool ShapeTerrain = true;
        /// <summary>Glowing plants per surface block next to a strong line. 0 turns them off.</summary>
        public double PlantsAlongLines = 0.05;
        /// <summary>Share of the energy lost for each conduit between a tap and the nearest device.</summary>
        public double LossPerConduit = 0.004;
        /// <summary>Energy to turn shards into one refined crystal on a line of the same aspect. Other aspects cost OtherAspectCost times as much.</summary>
        public double RefineEnergy = 200;
        public double OtherAspectCost = 2.5;
        /// <summary>Energy per hour a ley ward uses, and how many blocks around it stay free of rust creatures.</summary>
        public double WardPowerPerHour = 40;
        public int WardRadius = 24;
        /// <summary>Charge per hour a focus gets anywhere. The energy of a leyline underfoot comes on top.</summary>
        public double FocusChargePerHour = 60;
        /// <summary>Energy per hour a spell table draws, and gives to foci near it, while somebody there carries one.</summary>
        public double SpellTablePowerPerHour = 200;
        /// <summary>How many creatures live at a nexus, compared to normal. 0 turns them off.</summary>
        public double CreatureAmount = 1;
        /// <summary>Whether major, great and overloaded nexuses have a guardian, and how tough it is compared to normal.</summary>
        public bool Guardians = true;
        public double GuardianHealth = 1;
        /// <summary>Share of a nexus's energy that can be drawn before a neutral guardian minds, and what each offering adds for good.</summary>
        public double ToleranceMajor = 0.55, ToleranceGreat = 0.45, TolerancePerOffering = 0.05;
        /// <summary>Offerings before a neutral guardian can be bonded.</summary>
        public int OfferingsToBond = 5;
        /// <summary>Days without a tap until a new guardian comes to a nexus whose guardian was slain.</summary>
        public double GuardianRespawnDays = 60;
        /// <summary>Hours a brew takes, and the energy per hour a cauldron without a fire needs meanwhile.</summary>
        public double BrewHours = 2, CauldronPowerPerHour = 60;
        /// <summary>Real minutes an ordinary potion lasts.</summary>
        public double PotionMinutes = 15;
        /// <summary>Whether players can bend and strengthen leylines, and how many blocks a line can be pulled at once.</summary>
        public bool LineShaping = true;
        public int BendReach = 96;
        /// <summary>To repair an overloaded nexus: overgrown crystals to cut away, and refined crystals of every aspect.</summary>
        public int OvergrowthToClear = 400, CrystalsToMend = 4;
    }
}
