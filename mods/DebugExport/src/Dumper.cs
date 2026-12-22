using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;

namespace DebugExport
{
    /// <summary>
    /// Turns any game object into JSON by reflection: public fields and properties, depth-limited,
    /// cycle-safe, and with game references (blocks, items, entities, APIs) written as short labels
    /// instead of being followed. Every member is read inside a try/catch so one bad getter never
    /// breaks an export.
    /// </summary>
    public class Dumper
    {
        public int MaxDepth = 4;
        public int MaxItems = 500;

        private readonly HashSet<object> visiting = new HashSet<object>(ReferenceEqualityComparer.Instance);
        private static readonly Dictionary<Type, MemberInfo[]> memberCache = new Dictionary<Type, MemberInfo[]>();

        private static readonly HashSet<string> skippedTypeNames = new HashSet<string>
        {
            "MeshData", "Shape", "ShapeElement", "BakedCompositeTexture", "TextureAtlasPosition", "MultiTextureMeshRef",
            "MeshRef", "LoadedTexture", "BitmapExternal", "BitmapRef", "IAnimationManager", "AnimatorBase",
            "EntityRenderer", "SmallBoolArray", "ColorMap", "FrameProfilerUtil", "ILogger", "Random",
            "NormalizedSimplexNoise", "SimpleParticleProperties", "AdvancedParticleProperties", "VertexFlags",
            "ModelTransform", "IAsyncParticleManager"
        };

        public JToken Dump(object value, int depth = 0)
        {
            if (value == null) return JValue.CreateNull();
            Type type = value.GetType();

            switch (value)
            {
                case string s: return new JValue(s);
                case bool b: return new JValue(b);
                case char c: return new JValue(c.ToString());
                case Enum e: return new JValue(e.ToString());
                case float f: return float.IsFinite(f) ? new JValue(f) : new JValue(f.ToString());
                case double d: return double.IsFinite(d) ? new JValue(d) : new JValue(d.ToString());
                case IConvertible conv when type.IsPrimitive || value is decimal: return new JValue(conv);
                case JToken token: return token.DeepClone();
                case JsonObject json: return json.Token?.DeepClone() ?? JValue.CreateNull();
                case AssetLocation loc: return new JValue(loc.ToString());
                case IAttribute attr: return AttributeToJson(attr);
                case CollectibleObject coll when depth > 0: return new JValue((coll.ItemClass == EnumItemClass.Block ? "block:" : "item:") + coll.Code);
                case ItemStack stack: return new JValue(stack.StackSize + "x " + stack.Collectible?.Code);
                case EntityProperties props when depth > 0: return new JValue("entitytype:" + props.Code);
                case Entity ent when depth > 0: return new JValue("entity:" + ent.Code + "#" + ent.EntityId);
                case BlockPos pos: return new JValue($"{pos.X},{pos.Y},{pos.Z}" + (pos.dimension != 0 ? "@" + pos.dimension : ""));
                case Vec3d v: return new JArray(v.X, v.Y, v.Z);
                case Vec3f v: return new JArray(v.X, v.Y, v.Z);
                case Vec3i v: return new JArray(v.X, v.Y, v.Z);
                case Vec2f v: return new JArray(v.X, v.Y);
                case Vec2i v: return new JArray(v.X, v.Y);
                case Cuboidf c: return new JArray(c.X1, c.Y1, c.Z1, c.X2, c.Y2, c.Z2);
                case BlockFacing face: return new JValue(face.Code);
                case Type t: return new JValue(t.FullName);
                case Delegate del: return new JValue("delegate:" + del.Method.Name);
                case ICoreAPI _:
                case IWorldAccessor _:
                case IBlockAccessor _:
                case ModSystem _:
                    return new JValue("<" + type.Name + ">");
            }

            if (skippedTypeNames.Contains(type.Name) || (type.Namespace?.StartsWith("Vintagestory.API.Client") ?? false))
                return new JValue("<" + type.Name + ">");
            if (depth >= MaxDepth) return new JValue("<" + type.Name + ": depth limit>");
            if (!type.IsValueType && !visiting.Add(value)) return new JValue("<" + type.Name + ": cycle>");

            try
            {
                if (value is IDictionary dict) return DumpDictionary(dict, depth);
                if (value is IEnumerable list) return DumpList(list, depth);
                return DumpObject(value, type, depth);
            }
            finally
            {
                if (!type.IsValueType) visiting.Remove(value);
            }
        }

        public static JToken AttributeToJson(IAttribute attr)
        {
            try
            {
                string json = attr.ToJsonToken();
                return json == null ? JValue.CreateNull() : JToken.Parse(json);
            }
            catch
            {
                try { return new JValue(attr.GetValue()?.ToString()); } catch { return new JValue("<unreadable attribute>"); }
            }
        }

        private JToken DumpDictionary(IDictionary dict, int depth)
        {
            var obj = new JObject();
            int n = 0;
            foreach (DictionaryEntry entry in dict)
            {
                if (n++ >= MaxItems) { obj["<truncated>"] = dict.Count; break; }
                obj[entry.Key?.ToString() ?? "null"] = Dump(entry.Value, depth + 1);
            }
            return obj;
        }

        private JToken DumpList(IEnumerable list, int depth)
        {
            var arr = new JArray();
            int n = 0;
            foreach (object item in list)
            {
                if (n++ >= MaxItems) { arr.Add("<truncated>"); break; }
                arr.Add(Dump(item, depth + 1));
            }
            return arr;
        }

        private JToken DumpObject(object value, Type type, int depth)
        {
            var obj = new JObject { ["$type"] = type.Name };
            foreach (MemberInfo member in GetMembers(type))
            {
                try
                {
                    object v = member is FieldInfo f ? f.GetValue(value) : ((PropertyInfo)member).GetValue(value);
                    obj[member.Name] = Dump(v, depth + 1);
                }
                catch (Exception e)
                {
                    obj[member.Name] = "<error: " + (e.InnerException ?? e).GetType().Name + ">";
                }
            }
            return obj;
        }

        private static MemberInfo[] GetMembers(Type type)
        {
            lock (memberCache)
            {
                if (memberCache.TryGetValue(type, out var cached)) return cached;
                var members = new List<MemberInfo>();
                var names = new HashSet<string>();
                foreach (FieldInfo f in type.GetFields(BindingFlags.Public | BindingFlags.Instance))
                {
                    if (f.IsDefined(typeof(CompilerGeneratedAttribute)) || !names.Add(f.Name)) continue;
                    members.Add(f);
                }
                foreach (PropertyInfo p in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
                {
                    if (!p.CanRead || p.GetIndexParameters().Length > 0 || !names.Add(p.Name)) continue;
                    members.Add(p);
                }
                var result = members.ToArray();
                memberCache[type] = result;
                return result;
            }
        }
    }
}
