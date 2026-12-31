using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.Util;

namespace Research
{
    /// <summary>
    /// Numbers in written pages that come from what is loaded: {mymod:reach} is what the mod has set in the world's settings, and
    /// {mymod:gadget-* speed} is an attribute of each of those things, with % behind it for a share.
    /// </summary>
    public static class WikiNumbers
    {
        /// <summary>The part of the world's settings that holds the numbers. The server sends those to every player.</summary>
        public const string Tree = "wikinumbers";
        /// <summary>Stands where a number is missing.</summary>
        public const string Unknown = "?";
        static readonly Regex Braces = new(@"\{([^{}]*)\}");

        public static string Fill(ICoreClientAPI capi, string text, List<string> missing = null) => Braces.Replace(text, match =>
        {
            string name = match.Groups[1].Value;
            string value = Value(capi, name);
            if (value == null) missing?.Add(name);
            return value ?? Unknown;
        });

        static string Value(ICoreClientAPI capi, string name)
        {
            int space = name.IndexOf(' ');
            if (space > 0) return Attributes(capi, new AssetLocation(name.Substring(0, space)), name.Substring(space + 1).Trim());
            IAttribute number = (capi.World.Config[Tree] as ITreeAttribute)?[name];
            return number switch
            {
                null => null,
                StringAttribute words => words.value,
                _ => double.TryParse(number.ToString(), System.Globalization.NumberStyles.Any, GlobalConstants.DefaultCultureInfo, out double value) ? Text(value) : number.ToString()
            };
        }

        static string Text(double value) => Math.Round(value, 2).ToString(GlobalConstants.DefaultCultureInfo);

        static string Attributes(ICoreClientAPI capi, AssetLocation things, string attribute)
        {
            bool share = attribute.EndsWith('%');
            attribute = attribute.TrimEnd('%');
            var values = MaterialOrder.Sort((ObjectCacheUtil.TryGet<ItemStack[]>(capi, "handbookallstacks") ?? Array.Empty<ItemStack>())
                    .Where(stack => WildcardUtil.Match(things, stack.Collectible.Code) && stack.ItemAttributes?[attribute].Exists == true).DistinctBy(stack => stack.Collectible))
                .Select(stack => (Name: NameOf(stack), Value: Text(stack.ItemAttributes[attribute].AsDouble() * (share ? 100 : 1)) + (share ? "%" : ""))).ToList();
            if (values.Count == 0) return null;
            if (values.Select(one => one.Value).Distinct().Count() == 1) return values[0].Value;
            return string.Join(", ", values.GroupBy(one => one.Value).Select(same => Lang.Get("research:wiki-valueof", string.Join(", ", same.Select(one => one.Name).Distinct()), same.Key)));
        }

        /// <summary>The metal or other material that tells it from the rest, or its whole name.</summary>
        static string NameOf(ItemStack stack)
        {
            string material = stack.Collectible.Variant?["metal"] ?? stack.Collectible.Variant?["material"];
            return material != null && Lang.GetIfExists("material-" + material) is string name ? name.ToLowerInvariant() : stack.GetName();
        }
    }
}
