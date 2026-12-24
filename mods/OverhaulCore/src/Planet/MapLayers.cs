using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using Vintagestory.ServerMods;

namespace OverhaulCore.Planet
{
    /// <summary>
    /// Asks the game's map layers (climate, ocean, landforms, upheaval) for spots anywhere in the world. A layer keeps its
    /// random state in fields, so two threads that ask at once both get wrong answers. This works on private copies of the
    /// layers, one caller at a time, so neither our threads nor the game's own can get in each other's way.
    /// </summary>
    public static class MapLayers
    {
        static readonly object sync = new object();
        static readonly ConditionalWeakTable<MapLayerBase, MapLayerBase> copies = new ConditionalWeakTable<MapLayerBase, MapLayerBase>();
        static readonly MethodInfo clone = typeof(object).GetMethod("MemberwiseClone", BindingFlags.Instance | BindingFlags.NonPublic);

        /// <summary>Same as <see cref="MapLayerBase.GenLayer"/>, but safe from any thread.</summary>
        public static int[] Read(MapLayerBase layer, int x, int z, int sizeX, int sizeZ)
        {
            lock (sync)
            {
                if (!copies.TryGetValue(layer, out var own))
                {
                    own = (MapLayerBase)Copy(layer, new Dictionary<object, object>(ReferenceEqualityComparer.Instance));
                    copies.Add(layer, own);
                }
                return own.GenLayer(x, z, sizeX, sizeZ);
            }
        }

        /// <summary>Copies a layer with every layer and noise it builds on. Whatever else it holds is only read, and is shared.</summary>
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
