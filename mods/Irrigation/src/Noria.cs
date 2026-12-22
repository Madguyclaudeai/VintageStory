using System;
using System.Text;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;

namespace Irrigation
{
    public class BlockNoria : Block
    {
        /// <summary>One step along the axle.</summary>
        public Vec3i AxleDir => Variant["axle"] == "ew" ? new Vec3i(1, 0, 0) : new Vec3i(0, 0, 1);

        public override bool TryPlaceBlock(IWorldAccessor world, IPlayer byPlayer, ItemStack itemstack, BlockSelection blockSel, ref string failureCode)
        {
            if (!CanPlaceBlock(world, byPlayer, blockSel, ref failureCode)) return false;
            // The axle lies across the water below it; without flowing water, across the way the player looks.
            BlockPos under = blockSel.Position.DownCopy(2);
            string axle = null;
            if (world.BlockAccessor.GetBlock(under, BlockLayersAccess.Fluid) is IBlockFlowing water && !water.IsStill)
            {
                FastVec3f push = water.GetPushVector(under);
                if (Math.Abs(push.X) != Math.Abs(push.Z)) axle = Math.Abs(push.X) > Math.Abs(push.Z) ? "ns" : "ew";
            }
            if (axle == null)
            {
                Vec3f view = byPlayer.Entity.Pos.GetViewVector();
                axle = Math.Abs(view.X) > Math.Abs(view.Z) ? "ns" : "ew";
            }
            return world.GetBlock(CodeWithVariant("axle", axle)).DoPlaceBlock(world, byPlayer, blockSel, itemstack);
        }
    }

    /// <summary>
    /// Bucket wheel turned by the current: flowing water two blocks under the axle, moving across it, turns the wheel, and the
    /// buckets fill channels beside its top (one block up from the axle, one block along it, either side). Lifts water 3 blocks.
    /// </summary>
    public class BlockEntityNoria : BlockEntity, IWaterLift
    {
        /// <summary>-1 or 1 while turning, 0 when standing still.</summary>
        public int Turning { get; private set; }
        string problem = "noria-nowater";
        NoriaRenderer renderer;

        Vec3i Axle => ((BlockNoria)Block).AxleDir;

        public override void Initialize(ICoreAPI api)
        {
            base.Initialize(api);
            if (api.Side == EnumAppSide.Server) RegisterGameTickListener(_ => Check(), 2000, api.World.Rand.Next(2000));
            else renderer = new NoriaRenderer((ICoreClientAPI)api, this, Block);
        }

        public bool Fills(BlockPos channel)
        {
            if (Turning == 0 || channel.Y != Pos.Y + 1) return false;
            Vec3i a = Axle;
            int dx = channel.X - Pos.X, dz = channel.Z - Pos.Z;
            return Math.Abs(dx) == a.X && Math.Abs(dz) == a.Z;
        }

        public void Check()
        {
            int turning = Sample(out string why);
            if (turning == Turning && why == problem) return;
            bool changed = (turning == 0) != (Turning == 0);
            Turning = turning;
            problem = why;
            MarkDirty();
            if (changed) NotifyChannels();
        }

        int Sample(out string why)
        {
            IBlockAccessor ba = Api.World.BlockAccessor;
            Vec3i a = Axle;
            int ux = a.Z, uz = a.X;   // horizontal direction in the plane of the wheel
            BlockPos p = new BlockPos(Pos.dimension);
            for (int dy = -2; dy <= 2; dy++)
                for (int d = -2; d <= 2; d++)
                {
                    if ((d == 0 && dy == 0) || Math.Abs(d) + Math.Abs(dy) > 3) continue;
                    p.Set(Pos.X + ux * d, Pos.Y + dy, Pos.Z + uz * d);
                    if (ba.GetBlock(p, BlockLayersAccess.Solid).SideSolid.Any) { why = "noria-blocked"; return 0; }
                }

            float push = 0;
            for (int d = -1; d <= 1; d++)
            {
                p.Set(Pos.X + ux * d, Pos.Y - 2, Pos.Z + uz * d);
                Block b = ba.GetBlock(p, BlockLayersAccess.Fluid);
                if (b.LiquidCode != "water" || !(b is IBlockFlowing water) || water.IsStill) continue;
                FastVec3f v = water.GetPushVector(p);
                push += v.X * ux + v.Z * uz;
            }
            why = push == 0 ? "noria-nowater" : null;
            return Math.Sign(push);
        }

        void NotifyChannels()
        {
            var net = Api.ModLoader.GetModSystem<ChannelNetwork>();
            Vec3i a = Axle;
            net.Changed(Pos.AddCopy(a.X, 1, a.Z));
            net.Changed(Pos.AddCopy(-a.X, 1, -a.Z));
        }

        public override void OnBlockRemoved()
        {
            renderer?.Dispose();
            renderer = null;
            Turning = 0;
            if (Api.Side == EnumAppSide.Server) NotifyChannels();
            base.OnBlockRemoved();
        }

        public override void OnBlockUnloaded()
        {
            renderer?.Dispose();
            renderer = null;
            base.OnBlockUnloaded();
        }

        public override void ToTreeAttributes(ITreeAttribute tree)
        {
            base.ToTreeAttributes(tree);
            tree.SetInt("turning", Turning);
            tree.SetString("problem", problem ?? "");
        }

        public override void FromTreeAttributes(ITreeAttribute tree, IWorldAccessor worldAccessForResolve)
        {
            base.FromTreeAttributes(tree, worldAccessForResolve);
            Turning = tree.GetInt("turning");
            problem = tree.GetString("problem");
            if (problem == "") problem = null;
        }

        public override void GetBlockInfo(IPlayer forPlayer, StringBuilder dsc)
        {
            base.GetBlockInfo(forPlayer, dsc);
            dsc.AppendLine(Lang.Get("irrigation:" + (Turning != 0 ? "noria-running" : problem ?? "noria-nowater")));
        }
    }

    class NoriaRenderer : IRenderer
    {
        readonly ICoreClientAPI capi;
        readonly BlockEntityNoria be;
        readonly bool alongX;
        MeshRef mesh;
        readonly Matrixf model = new Matrixf();
        float angle;

        public double RenderOrder => 0.5;
        public int RenderRange => 64;

        public NoriaRenderer(ICoreClientAPI capi, BlockEntityNoria be, Block block)
        {
            this.capi = capi;
            this.be = be;
            alongX = block.Variant["axle"] == "ew";
            Shape shape = Shape.TryGet(capi, new AssetLocation("irrigation:shapes/block/noria-wheel.json"));
            if (shape == null) return;
            capi.Tesselator.TesselateShape(block, shape, out MeshData data, new Vec3f(0, alongX ? 0 : 90, 0));
            mesh = capi.Render.UploadMesh(data);
            capi.Event.RegisterRenderer(this, EnumRenderStage.Opaque, "irrigation-noria");
        }

        public void OnRenderFrame(float dt, EnumRenderStage stage)
        {
            if (mesh == null) return;
            // Water pushing toward +z turns a wheel on the x axle one way, toward +x a wheel on the z axle the other way.
            angle = (angle + be.Turning * dt * 0.5f) % GameMath.TWOPI;
            BlockPos pos = be.Pos;
            Vec3d cam = capi.World.Player.Entity.CameraPos;
            IRenderAPI render = capi.Render;
            render.GlDisableCullFace();
            render.GlToggleBlend(true);
            IStandardShaderProgram prog = render.PreparedStandardShader(pos.X, pos.Y, pos.Z);
            prog.Tex2D = capi.BlockTextureAtlas.AtlasTextures[0].TextureId;
            model.Identity().Translate(pos.X - cam.X, pos.Y - cam.Y, pos.Z - cam.Z).Translate(0.5f, 0.5f, 0.5f);
            if (alongX) model.RotateX(-angle); else model.RotateZ(angle);
            prog.ModelMatrix = model.Translate(-0.5f, -0.5f, -0.5f).Values;
            prog.ViewMatrix = render.CameraMatrixOriginf;
            prog.ProjectionMatrix = render.CurrentProjectionMatrix;
            render.RenderMesh(mesh);
            prog.Stop();
            render.GlEnableCullFace();
        }

        public void Dispose()
        {
            capi.Event.UnregisterRenderer(this, EnumRenderStage.Opaque);
            mesh?.Dispose();
            mesh = null;
        }
    }
}
