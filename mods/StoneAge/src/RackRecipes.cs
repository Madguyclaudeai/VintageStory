using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;
using Vintagestory.API.Common;
using Vintagestory.API.Util;

namespace StoneAge
{
    public enum RackMode { Dry, Smoke }

    public class RackRecipe
    {
        public CollectibleObject Output;
        public double Hours;
        public string FromDomain;
    }

    /// <summary>
    /// What hanging racks do to what, read from every mod's config/hangingrack/*.json. The format is shared with the Food and
    /// cooking mod, whose entries win where both mods treat the same item.
    /// </summary>
    public class RackRecipes
    {
        const string PreferredDomain = "foodandcooking";

        [JsonObject(MemberSerialization.OptIn)]
        class Entry
        {
            [JsonProperty("mode")] public string Mode;
            [JsonProperty("input")] public string Input;
            [JsonProperty("output")] public string Output;
            [JsonProperty("hours")] public double Hours = 24;
        }

        readonly ICoreAPI api;
        readonly object loading = new object();
        Dictionary<AssetLocation, RackRecipe>[] byMode;

        public RackRecipes(ICoreAPI api) { this.api = api; }

        public RackRecipe Find(RackMode mode, CollectibleObject input)
        {
            if (byMode == null) Load();
            return input?.Code != null && byMode[(int)mode].TryGetValue(input.Code, out RackRecipe recipe) ? recipe : null;
        }

        public int Count(RackMode mode)
        {
            if (byMode == null) Load();
            return byMode[(int)mode].Count;
        }

        public void Load()
        {
            lock (loading)
            {
                if (byMode != null) return;
                var found = new[] { new Dictionary<AssetLocation, RackRecipe>(), new Dictionary<AssetLocation, RackRecipe>() };
                foreach (IAsset asset in api.Assets.GetMany("config/hangingrack/"))
                {
                    try
                    {
                        foreach (Entry entry in asset.ToObject<Entry[]>()) Add(found, entry, asset.Location);
                    }
                    catch (Exception e)
                    {
                        api.Logger.Error("[stoneage] Could not read {0}: {1}", asset.Location, e.Message);
                    }
                }
                byMode = found;
            }
        }

        void Add(Dictionary<AssetLocation, RackRecipe>[] found, Entry entry, AssetLocation source)
        {
            if (!Enum.TryParse(entry.Mode, true, out RackMode mode) || entry.Input == null || entry.Output == null || entry.Hours <= 0)
            {
                api.Logger.Warning("[stoneage] {0}: entry for {1} needs mode dry or smoke, input, output and hours", source, entry.Input);
                return;
            }
            AssetLocation input = AssetLocation.Create(entry.Input, source.Domain);
            foreach (CollectibleObject from in Matching(input))
            {
                string code = entry.Output;
                if (input.IsWildCard) code = code.Replace("{x}", WildcardUtil.GetWildcardValue(input, from.Code));
                AssetLocation output = AssetLocation.Create(code, source.Domain);
                CollectibleObject to = (CollectibleObject)api.World.GetItem(output) ?? api.World.GetBlock(output);
                if (to == null)
                {
                    api.Logger.Warning("[stoneage] {0}: {1} would become {2}, which doesn't exist", source, from.Code, output);
                    continue;
                }
                Dictionary<AssetLocation, RackRecipe> recipes = found[(int)mode];
                if (recipes.TryGetValue(from.Code, out RackRecipe old) && old.FromDomain == PreferredDomain && source.Domain != PreferredDomain) continue;
                recipes[from.Code] = new RackRecipe { Output = to, Hours = entry.Hours, FromDomain = source.Domain };
            }
        }

        IEnumerable<CollectibleObject> Matching(AssetLocation code)
        {
            if (code.IsWildCard) return api.World.Collectibles.Where(c => c.Code != null && WildcardUtil.Match(code, c.Code)).ToArray();
            CollectibleObject one = (CollectibleObject)api.World.GetItem(code) ?? api.World.GetBlock(code);
            // Entries for items of mods that aren't installed are fine
            return one == null || one.Id == 0 ? Array.Empty<CollectibleObject>() : new[] { one };
        }
    }
}
