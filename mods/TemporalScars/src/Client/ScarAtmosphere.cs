using System;
using System.Collections.Generic;
using HarmonyLib;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace TemporalScars.ClientSide
{
    /// <summary>What a scar looks and sounds like: rusty haze, faded colours, hanging motes, and echoes of people long gone.</summary>
    public class ScarAtmosphere : ModSystem
    {
        private const double EchoSeconds = 26;

        /// <summary>Read by the rain from the particle thread.</summary>
        public static volatile bool RainIsReversed;

        private static readonly string[] EchoSounds =
        {
            "sounds/block/door", "sounds/effect/anvilhit", "sounds/block/chestopen", "sounds/block/chestclose", "sounds/block/quern",
            "sounds/block/woodcreak", "sounds/player/build", "sounds/effect/deepbell", "sounds/block/ceramicplace", "sounds/effect/toolbreak"
        };

        private ICoreClientAPI capi;
        private ScarSystem scars;
        private AmbientModifier haze;
        private float strength;
        private SimpleParticleProperties mote, figure;
        private float soundIn = 5;

        public override bool ShouldLoad(EnumAppSide side) => side == EnumAppSide.Client;

        public override void StartClientSide(ICoreClientAPI api)
        {
            capi = api;
            scars = api.ModLoader.GetModSystem<ScarSystem>();
            mote = Particle(ColorUtil.ToRgba(130, 150, 82, 40), 0.1f, 0.3f, 3f);
            figure = Particle(ColorUtil.ToRgba(70, 205, 190, 160), 0.12f, 0.22f, 0.25f);
            api.Event.LevelFinalize += () =>
            {
                capi.Ambient.CurrentModifiers["temporalscars"] = haze = new AmbientModifier
                {
                    FogColor = WeightedFloatArray.New(new[] { 0.52f, 0.36f, 0.24f }, 0),
                    AmbientColor = WeightedFloatArray.New(new[] { 0.85f, 0.7f, 0.56f }, 0),
                    FogDensity = WeightedFloat.New(0.006f, 0)
                }.EnsurePopulated();
                capi.Event.RegisterGameTickListener(OnTick, 50);
            };
        }

        private static SimpleParticleProperties Particle(int color, float minSize, float maxSize, float life) => new SimpleParticleProperties(1, 0, color, new Vec3d(), new Vec3d(), new Vec3f(), new Vec3f(), life, 0, minSize, maxSize, EnumParticleModel.Quad)
        {
            WithTerrainCollision = false,
            OpacityEvolve = EvolvingNatFloat.create(EnumTransformFunction.LINEAR, -60)
        };

        private void OnTick(float dt)
        {
            var pos = capi.World.Player?.Entity?.Pos;
            if (pos == null) return;
            var scar = scars.ScarAt(pos.X, pos.Z);
            double depth = scar?.Depth(pos.X, pos.Z) ?? 0;
            RainIsReversed = scar != null && !scar.Contained && depth > 0.08 && scars.Config.ReversedRain;

            float wanted = scar == null ? 0 : (float)Math.Min(1, depth * 2.2) * (scar.Contained ? 0.25f : 1);
            strength += (wanted - strength) * Math.Min(1, dt * 0.7f);
            if (strength < 0.002f) strength = 0;
            haze.FogColor.Weight = strength * 0.75f;
            haze.AmbientColor.Weight = strength * 0.6f;
            haze.FogDensity.Weight = strength * 0.6f;
            if (scar == null || scar.Contained) return;

            var rand = capi.World.Rand;
            for (int i = 0; i < 1 + strength * 4; i++)
            {
                // Dust that drifts up, or in still time doesn't move at all.
                double x = pos.X + rand.NextDouble() * 32 - 16, y = pos.Y + rand.NextDouble() * 9 - 2, z = pos.Z + rand.NextDouble() * 32 - 16;
                mote.MinPos.Set(x, y, z);
                bool still = scar.AnomalyAt(x, z)?.Kind == AnomalyKind.Still;
                mote.MinVelocity.Set(0, still ? 0 : 0.15f + (float)rand.NextDouble() * 0.3f, 0);
                capi.World.SpawnParticles(mote);
            }
            foreach (var anomaly in scar.Anomalies)
            {
                double dx = anomaly.X - pos.X, dz = anomaly.Z - pos.Z, distSq = dx * dx + dz * dz;
                if (anomaly.Kind == AnomalyKind.Echo && distSq < 60 * 60) Echo(anomaly, distSq, dt);
            }
        }

        /// <summary>Faint figures that walk the same rounds over and over, and the sounds of what they were doing.</summary>
        private void Echo(Anomaly anomaly, double distSq, float dt)
        {
            double time = capi.InWorldEllapsedMilliseconds / 1000.0;
            var path = new Random((int)anomaly.X * 31 + (int)anomaly.Z);
            for (int person = 0; person < 3; person++)
            {
                double x1 = Offset(path, anomaly), z1 = Offset(path, anomaly), x2 = Offset(path, anomaly), z2 = Offset(path, anomaly), phase = path.NextDouble();
                double t = (time / EchoSeconds + phase) % 1;
                // Walk there, and then the walk begins again. Nobody ever comes back.
                if (t > 0.85) continue;
                t /= 0.85;
                double x = anomaly.X + x1 + (x2 - x1) * t, z = anomaly.Z + z1 + (z2 - z1) * t;
                Figure(x, z, Math.Atan2(z2 - z1, x2 - x1), time * 5 + phase * 9);
            }

            soundIn -= dt;
            if (soundIn > 0 || distSq > anomaly.Radius * anomaly.Radius * 2) return;
            var rand = capi.World.Rand;
            soundIn = 3 + (float)rand.NextDouble() * 7;
            // Each place replays its own few sounds.
            string sound = EchoSounds[(path.Next(EchoSounds.Length) + rand.Next(3)) % EchoSounds.Length];
            double sx = anomaly.X + (rand.NextDouble() - 0.5) * anomaly.Radius, sz = anomaly.Z + (rand.NextDouble() - 0.5) * anomaly.Radius;
            capi.World.PlaySoundAt(new AssetLocation(sound), sx, Ground(sx, sz) + 1, sz, null, 0.65f, 32, 0.5f);
        }

        private static double Offset(Random rand, Anomaly anomaly) => (rand.NextDouble() - 0.5) * 1.3 * anomaly.Radius;

        private int Ground(double x, double z) => capi.World.BlockAccessor.GetRainMapHeightAt((int)x, (int)z);

        private void Figure(double x, double z, double heading, double stride)
        {
            double y = Ground(x, z) + 1, fx = Math.Cos(heading), fz = Math.Sin(heading), swing = Math.Sin(stride) * 0.35;
            for (int i = 0; i < 16; i++)
            {
                double side, up, ahead = 0, roll = capi.World.Rand.NextDouble(), along = capi.World.Rand.NextDouble();
                if (roll < 0.2) { side = (along - 0.5) * 0.35; up = 1.5 + capi.World.Rand.NextDouble() * 0.35; }                       // head
                else if (roll < 0.55) { side = (along - 0.5) * 0.5; up = 0.8 + capi.World.Rand.NextDouble() * 0.7; }                   // body
                else
                {
                    int left = roll < 0.78 ? -1 : 1;
                    bool arm = capi.World.Rand.NextDouble() < 0.35;
                    side = left * (arm ? 0.34 : 0.14);
                    up = arm ? 1.45 - along * 0.65 : 0.8 * (1 - along);
                    ahead = swing * along * left * (arm ? -1 : 1);
                }
                figure.MinPos.Set(x + fx * ahead - fz * side, y + up, z + fz * ahead + fx * side);
                capi.World.SpawnParticles(figure);
            }
        }
    }

    /// <summary>In a scar, rain rises from the ground instead of falling.</summary>
    [HarmonyPatch(typeof(WeatherSimulationParticles), "SpawnRainParticles")]
    public static class RainPatch
    {
        [ThreadStatic] private static SimpleParticleProperties drop;
        [ThreadStatic] private static Random rand;

        public static bool Prefix(IAsyncParticleManager manager, EntityPos plrPos, ClimateCondition conds, float plevel, ICoreClientAPI ___capi, int ___rainParticleColor)
        {
            if (!ScarAtmosphere.RainIsReversed) return true;
            rand ??= new Random();
            drop ??= new SimpleParticleProperties(1, 0, 0, new Vec3d(), new Vec3d(), new Vec3f(), new Vec3f(0.1f, 2f, 0.1f), 1.6f, 0, 0.2f, 0.3f, EnumParticleModel.Quad) { WithTerrainCollision = false };
            drop.Color = ___rainParticleColor;
            drop.MinSize = 0.15f * (0.5f + conds.Rainfall * 0.7f);
            drop.MaxSize = 0.25f * (0.5f + conds.Rainfall * 0.7f);
            drop.MinVelocity.Set(0, 7, 0);
            for (int i = 0; i < 500 * plevel; i++)
            {
                double x = plrPos.X + rand.NextDouble() * 50 - 25, z = plrPos.Z + rand.NextDouble() * 50 - 25;
                // Only under the open sky: it starts from where rain would have landed.
                int ground = ___capi.World.BlockAccessor.GetRainMapHeightAt((int)x, (int)z);
                if (ground > plrPos.Y + 25 || ground < plrPos.Y - 25) continue;
                drop.MinPos.Set(x, ground + 1 + rand.NextDouble() * 8, z);
                manager.Spawn(drop);
            }
            return false;
        }
    }
}
