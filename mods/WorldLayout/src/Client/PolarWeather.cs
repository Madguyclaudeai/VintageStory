using System;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using WorldLayout.Climate;

namespace WorldLayout.Client
{
    /// <summary>
    /// The air near the end of the world: fog that thickens toward the ice wall, driven snow, and a glitter of frost close to
    /// it, so nobody walks into the wall unprepared.
    /// </summary>
    public class PolarWeather : ModSystem
    {
        /// <summary>Blocks from the pole where the fog begins, and where it is at its thickest.</summary>
        const int Begin = 900, Full = 130;

        ICoreClientAPI capi;
        Seasons seasons;
        AmbientModifier air;
        SimpleParticleProperties snow, frost;
        float strength;

        public override double ExecuteOrder() => 0.13;
        public override bool ShouldLoad(EnumAppSide forSide) => forSide == EnumAppSide.Client;

        public override void StartClientSide(ICoreClientAPI api)
        {
            capi = api;
            seasons = api.ModLoader.GetModSystem<WorldLayoutSystem>().Seasons;
            air = new AmbientModifier
            {
                FogDensity = new WeightedFloat(0.03f, 0), FogMin = new WeightedFloat(0.05f, 0),
                FogColor = WeightedFloatArray.New(new float[] { 0.86f, 0.91f, 0.95f }, 0), CloudDensity = new WeightedFloat(1, 0)
            }.EnsurePopulated();
            api.Ambient.CurrentModifiers["worldlayout-polar"] = air;

            snow = new SimpleParticleProperties(1, 1, ColorUtil.ToRgba(230, 255, 255, 255), new Vec3d(), new Vec3d(), new Vec3f(), new Vec3f(), 3, 0.05f, 0.15f, 0.4f, EnumParticleModel.Quad)
                { WithTerrainCollision = true, ShouldDieInLiquid = true };
            frost = new SimpleParticleProperties(1, 1, ColorUtil.ToRgba(200, 200, 240, 255), new Vec3d(), new Vec3d(), new Vec3f(-0.1f, -0.15f, -0.1f), new Vec3f(0.2f, 0.1f, 0.2f), 4, 0, 0.08f, 0.2f, EnumParticleModel.Quad)
                { WithTerrainCollision = false, VertexFlags = 160, OpacityEvolve = EvolvingNatFloat.create(EnumTransformFunction.LINEAR, -160) };
            api.Event.RegisterGameTickListener(Tick, 50);
        }

        void Tick(float dt)
        {
            var map = seasons.Map;
            var player = capi.World?.Player?.Entity;
            if (map == null || player == null) return;
            var pos = player.Pos;
            double fromPole = Math.Min(pos.Z, map.SizeZ - pos.Z);
            float near = pos.Dimension != 0 || fromPole > Begin ? 0 : (float)Math.Clamp((Begin - fromPole) / (Begin - Full), 0, 1);
            strength += (near - strength) * Math.Min(1, dt);
            if (near == 0 && strength < 0.002f) strength = 0;

            // The fog is lit by the sky, or it would glow at night.
            float light = Math.Clamp(capi.World.Calendar.GetDayLightStrength(pos.X, pos.Z), 0.08f, 1);
            air.FogColor.Value[0] = 0.86f * light; air.FogColor.Value[1] = 0.91f * light; air.FogColor.Value[2] = 0.95f * light;
            air.FogDensity.Weight = strength * strength * 0.8f;
            air.FogMin.Weight = air.FogColor.Weight = strength * 0.8f;
            air.CloudDensity.Weight = strength;
            if (strength == 0 || pos.Y < capi.World.SeaLevel - 5) return;

            // Snow blows away from the pole and along it.
            double away = pos.Z < map.SizeZ / 2.0 ? 1 : -1;
            float gust = 0.7f + 0.3f * (float)Math.Sin(capi.ElapsedMilliseconds / 2300.0);
            snow.MinVelocity.Set(5 * gust, -1.6f, (float)away * 3 * gust);
            snow.AddVelocity.Set(3, 0.8f, (float)away * 2);
            snow.MinPos.Set(pos.X - 22 - 6 * gust, pos.Y + 1, pos.Z - 16 - away * 6);
            snow.AddPos.Set(36, 9, 32);
            snow.MinQuantity = 14 * strength * capi.Settings.Int["particleLevel"] / 100f;
            snow.AddQuantity = snow.MinQuantity;
            if (Outside(player)) capi.World.SpawnParticles(snow);

            double fromWall = fromPole - 60;
            if (fromWall < 45)
            {
                frost.MinPos.Set(pos.X - 16, pos.Y - 1, pos.Z - away * fromWall - 2);
                frost.AddPos.Set(32, 14, 4);
                frost.MinQuantity = 2;
                frost.AddQuantity = 3;
                capi.World.SpawnParticles(frost);
            }
        }

        bool Outside(Vintagestory.API.Common.Entities.Entity player) => capi.World.BlockAccessor.GetRainMapHeightAt(player.Pos.AsBlockPos) <= player.Pos.Y + 1;
    }
}
