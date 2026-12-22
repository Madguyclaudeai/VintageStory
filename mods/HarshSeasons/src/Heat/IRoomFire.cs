using Vintagestory.API.MathTools;

namespace HarshSeasons
{
    /// <summary>A fire the room heating knows about.</summary>
    public interface IRoomFire
    {
        BlockPos Pos { get; }

        /// <summary>A position in the room this fire warms.</summary>
        BlockPos RoomPos { get; }

        bool Burning { get; }

        /// <summary>Heat at full burn, in the units of config/insulation.json (degrees times conductance).</summary>
        float HeatPower { get; }

        /// <summary>How quickly it fills one block of room with smoke, per hour.</summary>
        float SmokePower { get; }

        /// <summary>True if this fire keeps burning at the same pace while its chunk is unloaded.</summary>
        bool BurnsWhileAway { get; }

        /// <summary>Burns fuel for this long; intensity below 1 uses it more slowly.</summary>
        void Burn(double hours, float intensity);

        void PutOut();
    }
}
