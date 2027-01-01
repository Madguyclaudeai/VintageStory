using System;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;

namespace WorldLayout.Client
{
    /// <summary>The whole planet from above. Click a place to see what it is like, then start there.</summary>
    public class PlanetMapDialog : GuiDialog
    {
        readonly PlanetPicture planet;
        readonly Action<StartChoice> choose;
        LoadedTexture texture, dot, ring;
        ElementBounds mapBounds;
        int pickX, pickZ;
        bool picked, decided;

        public override string ToggleKeyCombinationCode => null;
        public override bool PrefersUngrabbedMouse => true;

        public PlanetMapDialog(ICoreClientAPI capi, PlanetPicture planet, Action<StartChoice> choose) : base(capi)
        {
            this.planet = planet;
            this.choose = choose;
            texture = new LoadedTexture(capi);
            using (var bitmap = capi.Render.BitmapCreateFromPng(planet.Png)) capi.Render.LoadTexture(bitmap, ref texture, true);
            dot = Mark(ColorUtil.ToRgba(255, 255, 255, 255), ColorUtil.ToRgba(255, 40, 40, 200));
            ring = Mark(ColorUtil.ToRgba(255, 20, 20, 20), ColorUtil.ToRgba(255, 60, 220, 255));
            Compose();
        }

        /// <summary>A round marker with a rim, 15 pixels across.</summary>
        LoadedTexture Mark(int rim, int fill)
        {
            const int n = 15;
            var pixels = new int[n * n];
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    double d = Math.Sqrt((x - 7) * (x - 7) + (y - 7) * (y - 7));
                    pixels[y * n + x] = d <= 4.6 ? fill : d <= 7.2 ? rim : 0;
                }
            return new LoadedTexture(capi, capi.Render.LoadTextureFromRgba(pixels, n, n, true, 0), n, n);
        }

        void Compose()
        {
            double scale = RuntimeEnv.GUIScale, aspect = planet.SizeZ / (double)planet.SizeX;
            double width = Math.Max(300, Math.Min(900, Math.Min(capi.Render.FrameWidth / scale - 80, (capi.Render.FrameHeight / scale - 240) / aspect)));
            double height = width * aspect;

            var help = ElementBounds.Fixed(0, 30, width, 45);
            mapBounds = ElementBounds.Fixed(0, 80, width, height);
            var info = ElementBounds.Fixed(0, 90 + height, width, 45);
            var keep = ElementBounds.Fixed(0, 140 + height, 0, 0).WithFixedPadding(10, 3);
            var go = ElementBounds.Fixed(EnumDialogArea.RightFixed, 0, 140 + height, 0, 0).WithFixedPadding(10, 3);
            var back = ElementBounds.Fill.WithFixedPadding(GuiStyle.ElementToDialogPadding);
            back.BothSizing = ElementSizing.FitToChildren;
            back.WithChildren(help, mapBounds, info, keep, go);

            SingleComposer = capi.Gui.CreateCompo("worldlayout-planetmap", ElementStdBounds.AutosizedMainDialog.WithAlignment(EnumDialogArea.CenterMiddle))
                .AddShadedDialogBG(back)
                .AddDialogTitleBar(Lang.Get("worldlayout:start-title"), () => TryClose())
                .BeginChildElements(back)
                    .AddStaticText(Lang.Get("worldlayout:start-help"), CairoFont.WhiteSmallText(), help)
                    .AddInset(mapBounds, 2)
                    .AddCustomRender(mapBounds.FlatCopy(), DrawMap)
                    .AddDynamicText(Lang.Get("worldlayout:start-default"), CairoFont.WhiteSmallText(), info, "info")
                    .AddSmallButton(Lang.Get("worldlayout:start-keep"), () => Decide(new StartChoice { Keep = true }), keep)
                    .AddSmallButton(Lang.Get("worldlayout:start-go"), () => Decide(new StartChoice { X = pickX, Z = pickZ }), go, EnumButtonStyle.Normal, "go")
                .EndChildElements()
                .Compose();
            SingleComposer.GetButton("go").Enabled = picked;
        }

        void DrawMap(float dt, ElementBounds b)
        {
            var render = capi.Render;
            render.Render2DTexture(texture.TextureId, (float)b.renderX, (float)b.renderY, (float)b.InnerWidth, (float)b.InnerHeight, 60);
            DrawMark(dot, planet.StartX, planet.StartZ, b);
            if (picked) DrawMark(ring, pickX, pickZ, b);
        }

        void DrawMark(LoadedTexture mark, int x, int z, ElementBounds b)
        {
            float size = (float)GuiElement.scaled(11);
            capi.Render.Render2DTexture(mark.TextureId, (float)(b.renderX + b.InnerWidth * x / planet.SizeX) - size / 2, (float)(b.renderY + b.InnerHeight * z / planet.SizeZ) - size / 2, size, size, 65);
        }

        public override void OnMouseDown(MouseEvent args)
        {
            var b = mapBounds;
            double fx = (args.X - b.absX) / b.InnerWidth, fz = (args.Y - b.absY) / b.InnerHeight;
            if (args.Button == EnumMouseButton.Left && fx >= 0 && fx < 1 && fz >= 0 && fz < 1)
            {
                Pick((int)(fx * planet.SizeX), (int)(fz * planet.SizeZ));
                args.Handled = true;
                return;
            }
            base.OnMouseDown(args);
        }

        void Pick(int x, int z)
        {
            string text;
            var place = planet.PlaceAt(x, z);
            if (place == null) { picked = false; text = Lang.Get("worldlayout:start-sea"); }
            else
            {
                picked = true;
                pickX = x; pickZ = z;
                double latitude = 90 - 180.0 * z / planet.SizeZ;
                double far = Math.Sqrt(Math.Pow(x - (double)planet.StartX, 2) + Math.Pow(z - (double)planet.StartZ, 2));
                text = Lang.Get("worldlayout:start-here", Lang.Get("worldlayout:land-" + place.Value.Kind.ToString().ToLowerInvariant()),
                    Lang.Get(latitude >= 0 ? "worldlayout:start-lat-north" : "worldlayout:start-lat-south", Math.Round(Math.Abs(latitude))),
                    place.Value.Temperature, Math.Round(place.Value.Rain * 100)) + "\n" + Lang.Get("worldlayout:start-far", (Math.Round(far / 1000) * 1000).ToString("N0"));
            }
            SingleComposer.GetDynamicText("info").SetNewText(text);
            SingleComposer.GetButton("go").Enabled = picked;
        }

        bool Decide(StartChoice choice)
        {
            decided = true;
            choose(choice);
            TryClose();
            return true;
        }

        public override void OnGuiClosed()
        {
            base.OnGuiClosed();
            if (!decided) capi.ShowChatMessage(Lang.Get("worldlayout:start-later"));
        }

        public override void Dispose()
        {
            texture?.Dispose(); dot?.Dispose(); ring?.Dispose();
            texture = dot = ring = null;
            base.Dispose();
        }
    }
}
