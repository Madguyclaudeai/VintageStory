using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Cairo;
using HarmonyLib;
using TechWeb;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Server;

namespace TechWebTests
{
    /// <summary>
    /// /webtabtest [folder]: lays out the web's own window and its tab in the journal on a server, with stand-ins for what only a client has, and draws both.
    /// The tab needs the Research mod beside it. Items are boxes with their name. It can't show how it looks in the game.
    /// </summary>
    public class TabTestSystem : ModSystem
    {
        ICoreServerAPI sapi;
        ICoreClientAPI capi;
        readonly Screen screen = new() { On = true };
        ElementBounds area = new WindowArea(1920, 1080);
        int passed, failed;

        static TabTestSystem()
        {
            try { NativeLibrary.SetDllImportResolver(typeof(Context).Assembly, (name, _, _) => name.Contains("cairo") && NativeLibrary.TryLoad("libcairo.so.2", out nint handle) ? handle : IntPtr.Zero); }
            catch (InvalidOperationException) { }
        }

        public override bool ShouldLoad(EnumAppSide side) => side == EnumAppSide.Server;

        public override void StartServerSide(ICoreServerAPI api)
        {
            sapi = api;
            api.ChatCommands.Create("webtabtest").RequiresPrivilege(Privilege.controlserver).WithArgs(api.ChatCommands.Parsers.OptionalWord("folder")).HandleWith(args =>
            {
                try { Run(args[0] as string ?? "/tmp"); }
                catch (Exception e) { Check("ran", false, e); }
                api.Logger.Notification("[techwebtest] done: tab {0} passed, {1} failed", passed, failed);
                return TextCommandResult.Success();
            });
        }

        void Check(string what, bool ok, object detail = null)
        {
            if (ok) passed++; else failed++;
            sapi.Logger.Notification("[techwebtest] {0} {1} ({2})", ok ? "ok" : "FAIL", what, detail);
        }

        static bool NoPicture(ref ImageSurface __result)
        {
            __result = new ImageSurface(Format.Argb32, 16, 16);
            using var ctx = new Context(__result);
            ctx.SetSourceRGB(0.27, 0.21, 0.17);
            ctx.Paint();
            return false;
        }

        object Player()
        {
            const BindingFlags any = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
            object Empty(string name) => RuntimeHelpers.GetUninitializedObject(sapi.World.GetType().Assembly.GetType("Vintagestory.Client.NoObf." + name, true));
            void Set(object on, string field, object value) => on.GetType().GetField(field, any).SetValue(on, value);
            object player = Empty("ClientPlayer"), data = Empty("ClientWorldPlayerData");
            Set(data, "entityplayer", new EntityPlayer { World = sapi.World, Api = sapi });
            Set(data, "PlayerUID", "tester");
            Set(player, "worlddata", data);
            return player;
        }

        void MakeClient()
        {
            static double Number(object value) => Convert.ToDouble(value);
            System.Func<object[], object> Do(Action<object[]> action) => args => { action(args); return null; };
            var texture = Do(args =>
            {
                if (args[1] is ElementBounds at) screen.Texture((int)args[0], at.renderX, at.renderY, at.OuterWidth, at.OuterHeight);
                else screen.Texture((int)args[0], Number(args[1]), Number(args[2]), Number(args[3]), Number(args[4]));
            });
            object render = StandIn.Make(typeof(IRenderAPI), null, new()
            {
                ["get_ScissorStack"] = new Stack<ElementBounds>(), ["get_FrameWidth"] = new System.Func<object[], object>(_ => screen.Width), ["get_FrameHeight"] = new System.Func<object[], object>(_ => screen.Height),
                ["Render2DTexture"] = texture, ["Render2DTexturePremultipliedAlpha"] = texture,
                ["Render2DLoadedTexture"] = Do(args => { var loaded = (LoadedTexture)args[0]; screen.Texture(loaded.TextureId, Number(args[1]), Number(args[2]), loaded.Width, loaded.Height); }),
                ["PushScissor"] = Do(args => screen.PushClip((ElementBounds)args[0])), ["PopScissor"] = Do(_ => screen.PopClip()),
                ["RenderItemstackToGui"] = Do(args => screen.Item((double)args[1], (double)args[2], (float)args[4] / 0.58, "", (int)args[5] != -1))
            });
            object gui = StandIn.Make(typeof(IGuiAPI), null, new()
            {
                ["get_LoadedGuis"] = new List<GuiDialog>(), ["get_OpenedGuis"] = new List<GuiDialog>(), ["get_WindowBounds"] = new System.Func<object[], object>(_ => area),
                ["TriggerDialogOpened"] = Do(_ => { }), ["TriggerDialogClosed"] = Do(_ => { }),
                ["get_TextTexture"] = new System.Func<object[], object>(_ => new TextTextureUtil(capi)), ["get_Text"] = new TextDrawUtil(), ["get_Icons"] = new System.Func<object[], object>(_ => new IconUtil(capi)),
                ["CreateCompo"] = new System.Func<object[], object>(args =>
                {
                    ((ElementBounds)args[1]).ParentBounds = area;
                    return Activator.CreateInstance(typeof(GuiComposer), BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null, new[] { capi, args[1], args[0] }, null);
                }),
                ["LoadOrUpdateCairoTexture"] = Do(args =>
                {
                    var from = (ImageSurface)args[0];
                    var into = (LoadedTexture)args[2] ?? new LoadedTexture(capi);
                    (into.TextureId, into.Width, into.Height) = (screen.Keep(from), from.Width, from.Height);
                    args[2] = into;
                }),
                ["LoadCairoTexture"] = new System.Func<object[], object>(args => screen.Keep((ImageSurface)args[0]))
            });
            var keys = new Vintagestory.API.Datastructures.OrderedDictionary<string, HotKey>();
            object input = StandIn.Make(typeof(IInputAPI), null, new()
            {
                ["get_HotKeys"] = keys,
                ["RegisterHotKey"] = Do(args => keys[(string)args[0]] = new HotKey { Code = (string)args[0], Name = (string)args[1] }),
                ["SetHotKeyHandler"] = Do(args => keys[(string)args[0]].Handler = (ActionConsumable<KeyCombination>)args[1])
            });
            capi = (ICoreClientAPI)StandIn.Make(typeof(ICoreClientAPI), sapi, new()
            {
                ["get_Logger"] = sapi.Logger, ["get_Render"] = render, ["get_Gui"] = gui, ["get_Input"] = input, ["get_Event"] = StandIn.Make(typeof(IClientEventAPI)),
                ["get_World"] = StandIn.Make(typeof(IClientWorldAccessor), sapi.World, new() { ["get_Player"] = Player() })
            });
            var harmony = new Harmony("techwebtests");
            foreach (var method in typeof(GuiElement).GetMethods(BindingFlags.Static | BindingFlags.Public).Where(method => method.Name == "getImageSurfaceFromAsset")) harmony.Patch(method, new HarmonyMethod(typeof(TabTestSystem), nameof(NoPicture)));
        }

        void Paint(GuiDialog dialog, string file) => screen.Paint(file, () =>
        {
            dialog.SingleComposer.Render(0.1f);
            dialog.SingleComposer.PostRender(0.1f);
        });

        /// <summary>Clicks a topic's tab and then a node on its page, as the mouse would.</summary>
        static bool Click(ICoreClientAPI capi, WebPage page, GuiComposer gui, string node)
        {
            static void At(ICoreClientAPI capi, GuiElement element, double x, double y)
            {
                var at = new MouseEvent((int)(element.Bounds.absX + x * RuntimeEnv.GUIScale), (int)(element.Bounds.absY + y * RuntimeEnv.GUIScale), EnumMouseButton.Left, 0);
                element.OnMouseDown(capi, at);
                element.OnMouseUp(capi, at);
            }
            int topic = page.Pages.FindIndex(one => one.Places.ContainsKey(node));
            GuiElement topics = gui.GetElement("topics"), web = gui.GetElement("web");
            var tab = WebPainter.TabAt(topic, page.Pages.Count, topics.Bounds.InnerWidth / RuntimeEnv.GUIScale);
            At(capi, topics, tab.X + tab.Width / 2, tab.Y + 15);
            if (page.Current != page.Pages[topic]) return false;
            PageView view = ((GuiElementWeb)web).View;
            var (column, row) = view.Page.Places[node];
            view.ScrollTo((column + 0.5) * view.Column - view.Width / 2, row * view.Row - view.Height / 2);
            var (x, y) = view.PlaceOf(node);
            At(capi, web, x, y);
            return page.Selected == node;
        }

        static float Longest(WebPage page, WebContent web, GuiComposer gui)
        {
            float most = 0;
            foreach (string node in web.Nodes.Keys)
            {
                page.Select(node);
                most = Math.Max(most, (float)gui.GetRichtext("text").Bounds.fixedHeight);
            }
            return most;
        }

        void Run(string folder)
        {
            MakeClient();
            var system = TechWebSystem.Of(sapi);
            var client = new WebClient(capi, system);
            // Someone in the middle of the stone and copper age
            var open = system.Web.Nodes.Values.Where(node => node.Branch == "mundane" && system.Web.AgeOf(node) == 0 || node.Code is "mundane-copper" or "mundane-smithing" or "mundane-carpentry" or "mundane-barrels" or "temporal-rust").Select(node => node.Code);
            foreach (string node in open) client.Progress.Open.Add(node);
            var page = (WebPage)AccessTools.Property(typeof(WebClient), "Page").GetValue(client);
            var shown = (IDictionary)AccessTools.Field(typeof(WebPage), "shown").GetValue(page);
            var handler = capi.Input.HotKeys["techweb"].Handler;
            var tab = ((Dictionary<string, Dictionary<string, object>>)sapi.ObjectCache["journaltabs"])["techweb"];
            var window = ((System.Func<GuiDialog>)tab["window"])();

            handler(null);
            Check("the key opens the web's own window", window.IsOpened() && shown.Count == 1);
            Check("a click chooses a node", Click(capi, page, window.SingleComposer, system.Web.Nodes.Keys.Skip(9).First()), page.Selected);
            Paint(window, System.IO.Path.Combine(folder, "techweb-window.png"));
            Check("every node can be reached by its tab in the window", system.Web.Nodes.Keys.All(node => Click(capi, page, window.SingleComposer, node)));
            foreach (var (width, height) in new[] { (1280, 720), (1024, 768), (1920, 1080) })
            {
                window.TryClose();
                (screen.Width, screen.Height, area) = (width, height, new WindowArea(width, height));
                window.TryOpen();
                ElementBounds all = window.SingleComposer.Bounds;
                Check("the window fits a screen of " + width + " by " + height, all.OuterWidth <= width && all.OuterHeight <= height, all.OuterWidth + " by " + all.OuterHeight);
            }
            sapi.Logger.Notification("[techwebtest] the longest text is {0} high in the window", Longest(page, system.Web, window.SingleComposer));
            handler(null);
            Check("and closes it", !window.IsOpened() && shown.Count == 0);

            Type type = AccessTools.TypeByName("Research.ModTabDialog"), tabType = AccessTools.TypeByName("Research.ModTab");
            if (type == null) { sapi.Logger.Notification("[techwebtest] no Research mod, so no tab"); return; }
            var read = (IList)AccessTools.Method(tabType, "Read").Invoke(null, new object[] { capi, Activator.CreateInstance(typeof(List<>).MakeGenericType(tabType)) });
            object mine = read.Cast<object>().First(one => (string)AccessTools.Property(tabType, "Code").GetValue(one) == "techweb");
            Check("the journal finds the tab and its key", (string)AccessTools.Property(tabType, "Hotkey").GetValue(mine) == "techweb" && (bool)AccessTools.Property(tabType, "IsVisible").GetValue(mine), AccessTools.Property(tabType, "Name").GetValue(mine));

            foreach (var (width, height, scale) in new[] { (1920, 1080, 1f), (1280, 720, 1f), (2560, 1440, 1.5f), (1024, 768, 1f), (1280, 560, 1f) })
            {
                (screen.Width, screen.Height, RuntimeEnv.GUIScale) = (width, height, scale);
                area = new WindowArea(width, height);
                var book = (GuiDialog)Activator.CreateInstance(type, capi);
                bool opened = (bool)AccessTools.Method(type, "Show").Invoke(book, new[] { mine });
                string name = width + " by " + height;
                Check("the tab opens at " + name, opened && shown.Count == 1);
                if (!opened) continue;
                GuiComposer gui = book.SingleComposer;
                Check("a click chooses a node there", Click(capi, page, gui, system.Web.Nodes.Keys.Last()), page.Selected);
                ElementBounds web = gui.GetElement("web").Bounds, text = gui.GetRichtext("text").Bounds, clip = text.ParentBounds;
                Check("the text stands beside the web, on the page", web.absX + web.OuterWidth < clip.absX && clip.absX + clip.OuterWidth < gui.Bounds.absX + gui.Bounds.OuterWidth, web.OuterWidth / scale + " and " + clip.OuterWidth / scale + " wide, " + web.OuterHeight / scale + " high");
                float longest = Longest(page, system.Web, gui);
                if (width == 1920 || width == 1024)
                {
                    foreach (TopicPage one in page.Pages)
                    {
                        page.TurnTo(one);
                        Paint(book, System.IO.Path.Combine(folder, "topic-" + width + "-" + one.Topic + ".png"));
                    }
                }
                Check("every topic can be opened by its tab, and every node on it clicked", system.Web.Nodes.Keys.All(node => Click(capi, page, gui, node)));
                Check("a node is scrolled into view", system.Web.Nodes.Keys.Reverse().All(node => { page.Select(node); var at = ((GuiElementWeb)gui.GetElement("web")).View is var v ? v.PlaceOf(node) : default; return at.X > 0 && at.X < web.InnerWidth / scale && at.Y > 0 && at.Y < web.InnerHeight / scale; }));
                Click(capi, page, gui, "mundane-iron");
                Paint(book, System.IO.Path.Combine(folder, "techweb-tab-" + width + "x" + height + ".png"));
                // Down to the end of the longest text
                string far = system.Web.Nodes.Keys.OrderBy(node => { page.Select(node); return gui.GetRichtext("text").Bounds.fixedHeight; }).Last();
                page.Select(far);
                gui.GetScrollbar("scrollbar").ScrollToBottom();
                Check("the longest text can be read to its end", text.fixedY + text.fixedHeight <= clip.fixedHeight + 1, longest + " in " + clip.fixedHeight);
                Check("the scrollbar shows only when it is needed", ((QuietScrollbar)gui.GetScrollbar("scrollbar")).IsNeeded == longest > clip.fixedHeight);
                if (longest > clip.fixedHeight) Paint(book, System.IO.Path.Combine(folder, "techweb-tab-scrolled.png"));
                book.TryClose();
                Check("closing it lets go of the page", shown.Count == 0);
            }
            handler(null);
            Check("the window still opens after the tab", window.IsOpened() && shown.Count == 1);
            window.TryClose();
        }
    }
}
