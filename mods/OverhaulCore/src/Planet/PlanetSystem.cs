using Vintagestory.API.Common;
using Vintagestory.API.Server;

namespace OverhaulCore.Planet
{
    /// <summary>
    /// The one place mods ask about the world as a whole: latitude, sea, climate and, where a mod has planned the world,
    /// continents, mountains and plates. Server side only.
    /// </summary>
    public class PlanetSystem : ModSystem
    {
        IPlanet planned;
        VanillaPlanet vanilla;

        /// <summary>The planned world, else the game's own. Null until the world generator is set up.</summary>
        public IPlanet Planet => planned ?? (vanilla != null && vanilla.Ready ? vanilla : null);

        /// <summary>
        /// Called by the mod that plans the world, from an InitWorldGenerator handler or earlier, so that it is known before
        /// the first chunk. Null takes it back.
        /// </summary>
        public void Provide(IPlanet planet) => planned = planet;

        public override bool ShouldLoad(EnumAppSide forSide) => forSide == EnumAppSide.Server;
        public override double ExecuteOrder() => 0.01;

        public override void StartServerSide(ICoreServerAPI api)
        {
            vanilla = new VanillaPlanet(api);
            PlanetCommands.Register(api, this);
        }
    }
}
