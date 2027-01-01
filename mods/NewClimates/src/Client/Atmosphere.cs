using System;
using System.Collections.Generic;
using NewClimates.Regions;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace NewClimates.Client
{
    /// <summary>Fog, light and colour of the climate the player stands in, faded in slowly.</summary>
    public class Atmosphere : ModSystem
    {
        const string Key = "newclimates";
        ICoreClientAPI capi;
        readonly Dictionary<string, AtmosphereDef> defs = new Dictionary<string, AtmosphereDef>();
        readonly AmbientModifier ambient = new AmbientModifier().EnsurePopulated();
        AtmosphereDef current;
        float target, now;

        public override bool ShouldLoad(EnumAppSide side) => side == EnumAppSide.Client;

        public override void AssetsLoaded(ICoreAPI api)
        {
            foreach (var asset in api.Assets.GetMany("config/climates/"))
            {
                try
                {
                    var def = asset.ToObject<ClimateDef>();
                    if (def.Atmosphere != null) defs[def.Code] = def.Atmosphere;
                }
                catch (Exception) { }   // the server reports broken files
            }
        }

        public override void StartClientSide(ICoreClientAPI api)
        {
            capi = api;
            if (!api.ModLoader.GetModSystem<NewClimatesModSystem>().Config.Atmosphere) return;
            api.Network.GetChannel(NewClimatesModSystem.Channel).SetMessageHandler<ClimatePacket>(OnPacket);
            api.Ambient.CurrentModifiers[Key] = ambient;
            api.Event.RegisterGameTickListener(Tick, 100);
        }

        AtmosphereDef wanted;
        float wantedStrength;

        void OnPacket(ClimatePacket p)
        {
            wanted = p.Code != null && defs.TryGetValue(p.Code, out var def) ? def : null;
            wantedStrength = p.Strength;
        }

        void Tick(float dt)
        {
            // Fade the old one out before the next comes in.
            if (current != wanted && now < 0.02f) current = wanted;
            target = current != null && current == wanted ? wantedStrength : 0;
            if (current?.DawnOnly == true)
            {
                float hour = capi.World.Calendar.HourOfDay;
                target *= RegionMap.Smooth(3, 5.5f, hour) * (1 - RegionMap.Smooth(7.5f, 10, hour));
            }
            now += GameMath.Clamp(target - now, -dt * 0.12f, dt * 0.12f);

            if (current == null || now <= 0.001f)
            {
                ambient.FogDensity.Weight = ambient.FogColor.Weight = ambient.AmbientColor.Weight = ambient.SceneBrightness.Weight = ambient.FogBrightness.Weight = 0;
                return;
            }
            ambient.FogDensity.Value = current.Fog;
            ambient.FogDensity.Weight = current.Fog > 0 ? now : 0;
            if (current.FogColor?.Length == 3) { ambient.FogColor.Value = current.FogColor; ambient.FogColor.Weight = now * current.FogColorWeight; }
            else ambient.FogColor.Weight = 0;
            if (current.LightColor?.Length == 3) { ambient.AmbientColor.Value = current.LightColor; ambient.AmbientColor.Weight = now * 0.6f; }
            else ambient.AmbientColor.Weight = 0;
            ambient.SceneBrightness.Value = current.Brightness;
            ambient.SceneBrightness.Weight = current.Brightness < 1 ? now : 0;
            // Coloured fog would glow at night otherwise.
            ambient.FogBrightness.Value = current.Brightness * capi.World.Calendar.DayLightStrength;
            ambient.FogBrightness.Weight = ambient.FogColor.Weight;
        }
    }
}
