using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using Magic.Items;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.Server;
using Vintagestory.GameContent;

namespace MagicTest
{
    /// <summary><c>/magictest handbook</c>: crafts every guardian focus, and builds the handbook page of everything in the mod with a stand-in for the client.</summary>
    public partial class MagicTestSystem
    {
        void Handbook()
        {
            failed = passed = 0;
            try
            {
                CopyingRecipes();
                Pages();
            }
            catch (Exception e) { Mod.Logger.Error("FAIL the handbook test itself: {0}", e); failed++; }
            Mod.Logger.Notification("Handbook test done: {0} passed, {1} failed", passed, failed);
        }

        void CopyingRecipes()
        {
            var world = sapi.World;
            // The handbook turns a recipe that copies attributes around, for which the ingredient has to be one definite item.
            var copying = world.GridRecipes.Where(r => r.Output.Code?.Domain == "magic" && (r.CopyAttributesFrom != null || r.MergeAttributesFrom.Length > 0)).ToList();
            var vague = copying.Where(r => r.MergeAttributesFrom.Append(r.CopyAttributesFrom).Where(id => id != null).Any(id => (r.GetIngredientById(id) as CraftingRecipeIngredient)?.ResolvedItemStack == null)).ToList();
            Check("recipes that copy attributes know the item they copy from", copying.Count > 0 && vague.Count == 0, copying.Count + " recipes, vague: " + string.Join(", ", vague.Select(r => r.Output.Code.Path).Distinct()));

            var crafter = new FakePlayer("crafter").In(world);
            crafter.Entity.Api = sapi;
            var player = crafter.Player;
            var wrong = new List<string>();
            int made = 0;
            foreach (string core in Magic.Ley.Aspects.Codes)
                foreach (string from in Magic.Ley.Aspects.Codes)
                {
                    var focus = new ItemStack(world.GetItem(new AssetLocation("magic:focus-steel-" + from)));
                    focus.Attributes.SetFloat("magictest", 7);
                    var grid = Enumerable.Range(0, 9).Select(_ => (ItemSlot)new DummySlot()).ToArray();
                    grid[1].Itemstack = new ItemStack(world.GetItem(new AssetLocation("magic:guardiancore-" + core)));
                    grid[4].Itemstack = focus;
                    var fits = world.GridRecipes.Where(r => r.Output.Code?.Domain == "magic" && r.Matches(player, world, grid, 3)).ToList();
                    var into = new DummySlot();
                    if (fits.Count == 1) fits[0].GenerateOutputStack(grid, into);
                    if (into.Itemstack?.Collectible.Code.Path == "focus-guardian-" + core && into.Itemstack.Attributes.GetFloat("magictest") == 7) made++;
                    else wrong.Add(from + "+" + core + " " + fits.Count + " recipes " + into.Itemstack?.Collectible.Code);
                }
            Check("any steel focus and any core make the core's guardian focus, and it keeps what the focus held", wrong.Count == 0 && made == 64, made + " made, wrong: " + string.Join(", ", wrong));
        }

        void Pages()
        {
            // The game asks for the Windows name of the drawing library
            var cairo = typeof(CairoFont).Assembly.GetReferencedAssemblies().First(a => a.Name == "cairo-sharp");
            try { NativeLibrary.SetDllImportResolver(Assembly.Load(cairo), (name, _, _) => name.Contains("cairo") && NativeLibrary.TryLoad("libcairo.so.2", out nint found) ? found : 0); }
            catch (InvalidOperationException) { } // set already, by an earlier run or another test mod

            ICoreClientAPI capi = null;
            var screen = new WindowArea();
            object gui = StandIn.Make(typeof(IGuiAPI), null, new()
            {
                ["get_WindowBounds"] = screen, ["get_Text"] = new TextDrawUtil(),
                ["get_TextTexture"] = new System.Func<object[], object>(_ => new TextTextureUtil(capi)), ["get_Icons"] = new System.Func<object[], object>(_ => new IconUtil(capi)),
            });
            object clientWorld = StandIn.Make(typeof(IClientWorldAccessor), sapi.World, new() { ["get_Player"] = ClientPlayer() });
            capi = (ICoreClientAPI)StandIn.Make(typeof(ICoreClientAPI), sapi, new() { ["get_Logger"] = sapi.Logger, ["get_World"] = clientWorld, ["get_Gui"] = gui });

            var all = sapi.World.Collectibles.SelectMany(c => c.GetHandBookStacks(capi) ?? new()).ToArray();
            sapi.ObjectCache["handbookallstacks"] = all;
            foreach (string few in new[] { "handbookallcookingcontainers", "handbookallfuels", "handbookallmolds", "handbookallanvils" }) sapi.ObjectCache[few] = Array.Empty<ItemStack>();
            sapi.ObjectCache["handbookpierecipes"] = Array.Empty<CookingRecipe>();
            sapi.ObjectCache["handbookmealrecipes"] = sapi.GetCookingRecipes().ToArray();

            var ours = all.Where(s => s.Collectible.Code.Domain == "magic").ToList();
            var broken = new List<string>();
            int parts = 0;
            foreach (var stack in ours)
            {
                try
                {
                    var writer = new CollectibleBehaviorHandbookTextAndExtraInfo(stack.Collectible);
                    writer.OnLoaded(capi);
                    parts += writer.GetHandbookInfo(new DummySlot(stack), capi, all, _ => true).Length;
                }
                catch (Exception e)
                {
                    if (broken.Count == 0) Mod.Logger.Notification("first broken page, {0}: {1}", stack.Collectible.Code, e);
                    broken.Add(stack.Collectible.Code.Path);
                }
            }
            Check("the handbook can build every page of the mod", ours.Count > 50 && broken.Count == 0, ours.Count + " pages, " + parts + " parts, broken: " + string.Join(", ", broken));
        }

        /// <summary>The client's player class without its constructor, which needs a whole client.</summary>
        object ClientPlayer()
        {
            const BindingFlags any = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
            var assembly = sapi.World.GetType().Assembly;
            object Empty(string name) => System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(assembly.GetType("Vintagestory.Client.NoObf." + name, true));
            void Set(object on, string field, object value) => on.GetType().GetField(field, any).SetValue(on, value);

            object player = Empty("ClientPlayer"), data = Empty("ClientWorldPlayerData");
            Set(data, "entityplayer", new EntityPlayer { World = sapi.World, Api = sapi });
            Set(data, "PlayerUID", "tester");
            Set(data, "PlayerName", "Tester");
            Set(player, "worlddata", data);
            return player;
        }
    }
    /// <summary>The screen, which the game keeps in a class of its own.</summary>
    class WindowArea : ElementBounds
    {
        public WindowArea() { IsWindowBounds = true; Initialized = true; }
        public override double relX => 0;
        public override double relY => 0;
        public override double absX => 0;
        public override double absY => 0;
        public override double renderX => 0;
        public override double renderY => 0;
        public override double drawX => 0;
        public override double drawY => 0;
        public override double OuterWidth => 1920;
        public override double OuterHeight => 1080;
        public override double InnerWidth => 1920;
        public override double InnerHeight => 1080;
        public override void CalcWorldBounds() { }
    }

    /// <summary>
    /// Answers for an interface that only exists in the client: passes calls on to a real object where that has them,
    /// else gives what was set here, else another stand-in or an empty value.
    /// </summary>
    public class StandIn : DispatchProxy
    {
        object behind;
        readonly Dictionary<string, object> answers = new();
        public static readonly HashSet<string> Asked = new();

        public static object Make(Type type, object behind = null, Dictionary<string, object> answers = null)
        {
            object made = typeof(DispatchProxy).GetMethods().First(m => m.Name == "Create" && m.GetGenericArguments().Length == 2).MakeGenericMethod(type, typeof(StandIn)).Invoke(null, null);
            var standIn = (StandIn)made;
            standIn.behind = behind;
            foreach (var (name, value) in answers ?? new()) standIn.answers[name] = value;
            return made;
        }

        protected override object Invoke(MethodInfo method, object[] args)
        {
            if (answers.TryGetValue(method.Name, out object value)) return value is System.Func<object[], object> run ? run(args) : value;
            if (behind != null && method.DeclaringType.IsInstanceOfType(behind)) return method.Invoke(behind, args);
            Asked.Add(method.DeclaringType.Name + "." + method.Name);

            Type type = method.ReturnType;
            if (type == typeof(void)) return null;
            if (type.IsValueType) return Activator.CreateInstance(type);
            if (type.IsInterface) return answers[method.Name] = Make(type);
            if (!type.IsAbstract && type.GetConstructor(Type.EmptyTypes) != null && method.Name.StartsWith("get_")) return answers[method.Name] = Activator.CreateInstance(type);
            return null;
        }
    }
}
