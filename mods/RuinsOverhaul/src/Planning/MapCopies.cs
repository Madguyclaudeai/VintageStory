using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using Vintagestory.ServerMods;

namespace RuinsOverhaul.Planning
{
    /// <summary>
    /// Private copies of the game's map layers. A layer keeps its random state in fields while it works, so asking the game's own
    /// one from here would spoil the answers for the thread that makes the land. The copies are of whatever layers the game uses
    /// at that moment, so mods that put in their own (World Layout and its planet) are followed.
    /// </summary>
    public class MapCopies
    {
        static readonly MethodInfo clone = typeof(object).GetMethod("MemberwiseClone", BindingFlags.Instance | BindingFlags.NonPublic);
        readonly ConditionalWeakTable<MapLayerBase, MapLayerBase> copies = new ConditionalWeakTable<MapLayerBase, MapLayerBase>();

        /// <summary>Same as GenLayer of the layer itself, from any thread.</summary>
        public int[] Read(MapLayerBase layer, int x, int z, int sizeX, int sizeZ)
        {
            lock (copies)
            {
                if (!copies.TryGetValue(layer, out var own))
                    copies.Add(layer, own = (MapLayerBase)Copy(layer, new Dictionary<object, object>(ReferenceEqualityComparer.Instance)));
                return own.GenLayer(x, z, sizeX, sizeZ);
            }
        }

        /// <summary>Copies a layer and every layer and noise it builds on. Anything else it holds is only read, and is shared.</summary>
        static object Copy(object from, Dictionary<object, object> done)
        {
            if (done.TryGetValue(from, out var to)) return to;
            done[from] = to = clone.Invoke(from, null);
            for (var type = from.GetType(); type != null; type = type.BaseType)
                foreach (var field in type.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                {
                    object value = field.GetValue(from);
                    if (value is NoiseBase) field.SetValue(to, Copy(value, done));
                    else if (value is NoiseBase[] many)
                    {
                        var list = (NoiseBase[])many.Clone();
                        for (int i = 0; i < list.Length; i++) if (list[i] != null) list[i] = (NoiseBase)Copy(list[i], done);
                        field.SetValue(to, list);
                    }
                }
            return to;
        }
    }
}
