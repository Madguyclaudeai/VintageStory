using System;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace SawmillRebuild
{
    /// <summary>Draws the blade, which goes up and down with the shaft, and the log on its way from the back to the front.</summary>
    public class SawmillRenderer : IRenderer
    {
        const float stroke = 1 / 16f;        // The blade goes this far up and down from the middle
        const float logSize = 3.5f / 16f;    // Thickness of the log on the bed
        const float logLength = 0.5f;        // Half a block, so a whole log fits on either side of the blade
        const float bedHeight = 10.4f / 16f;

        readonly ICoreClientAPI capi;
        readonly BlockEntitySawmill mill;
        readonly Matrixf mat = new();
        readonly float yaw;
        MultiTextureMeshRef blade, log;
        AssetLocation logCode;

        public double RenderOrder => 0.5;
        public int RenderRange => 48;

        public SawmillRenderer(ICoreClientAPI capi, BlockEntitySawmill mill)
        {
            this.capi = capi;
            this.mill = mill;
            yaw = mill.Block.Shape.rotateY * GameMath.DEG2RAD;

            Shape shape = Shape.TryGet(capi, "sawmillrebuild:shapes/block/blade.json");
            if (shape != null)
            {
                capi.Tesselator.TesselateShape(mill.Block, shape, out MeshData mesh);
                blade = capi.Render.UploadMultiTextureMesh(mesh);
            }
            InputChanged();
            capi.Event.RegisterRenderer(this, EnumRenderStage.Opaque, "sawmillrebuild");
        }

        public void InputChanged()
        {
            ItemStack stack = mill.InputSlot.Itemstack;
            AssetLocation now = stack?.Collectible?.Code;
            if (now == logCode) return;
            logCode = now;
            log?.Dispose();
            log = null;
            if (stack?.Collectible == null) return;

            MeshData mesh;
            if (stack.Class == EnumItemClass.Block) mesh = capi.TesselatorManager.GetDefaultBlockMesh(stack.Block)?.Clone();
            else capi.Tesselator.TesselateItem(stack.Item, out mesh);
            if (mesh == null || mesh.VerticesCount == 0) return;
            log = capi.Render.UploadMultiTextureMesh(mesh);
        }

        public void OnRenderFrame(float deltaTime, EnumRenderStage stage)
        {
            if (blade == null && log == null) return;
            BlockPos pos = mill.Pos;
            Vec3d cam = capi.World.Player.Entity.CameraPos;
            IRenderAPI render = capi.Render;

            render.GlDisableCullFace();
            render.GlToggleBlend(true);
            IStandardShaderProgram prog = render.PreparedStandardShader(pos.X, pos.InternalY, pos.Z);
            prog.ViewMatrix = render.CameraMatrixOriginf;
            prog.ProjectionMatrix = render.CurrentProjectionMatrix;

            // Two teeth of the shaft lift the blade, so it makes two strokes for each turn.
            if (blade != null)
            {
                prog.ModelMatrix = start(pos, cam).Translate(0, stroke * MathF.Sin(2 * mill.ShaftAngle), 0).Translate(-0.5f, 0, -0.5f).Values;
                render.RenderMultiTextureMesh(blade, "tex");
            }

            if (log != null)
            {
                // North is the front: the log starts behind the blade and ends in front of it.
                float z = logLength / 2 - mill.Progress * logLength;
                prog.ModelMatrix = start(pos, cam)
                    .Translate(0, bedHeight + logSize / 2, z)
                    .RotateX(GameMath.PIHALF)
                    .Scale(logSize, logLength, logSize)
                    .Translate(-0.5f, -0.5f, -0.5f).Values;
                render.RenderMultiTextureMesh(log, "tex");
            }
            prog.Stop();
        }

        Matrixf start(BlockPos pos, Vec3d cam)
        {
            return mat.Identity().Translate(pos.X - cam.X + 0.5, pos.InternalY - cam.Y, pos.Z - cam.Z + 0.5).RotateY(yaw);
        }

        public void Dispose()
        {
            capi.Event.UnregisterRenderer(this, EnumRenderStage.Opaque);
            blade?.Dispose();
            log?.Dispose();
            blade = log = null;
        }
    }

    public static class SawmillEffects
    {
        static readonly SimpleParticleProperties dust = new(1, 2, 0, new Vec3d(), new Vec3d(), new Vec3f(-0.3f, 0.1f, -0.3f), new Vec3f(0.3f, 0.5f, 0.3f), 0.9f, 0.9f, 0.08f, 0.2f, EnumParticleModel.Cube);

        public static void SpawnDust(ICoreClientAPI capi, BlockPos pos, BlockFacing front, ItemStack log, float speed)
        {
            int color = log?.Collectible?.GetRandomColor(capi, log) ?? ColorUtil.ToRgba(255, 150, 190, 220);
            dust.Color = (color & 0xffffff) | (220 << 24);
            dust.MinQuantity = 2 * speed;
            dust.AddQuantity = 5 * speed;
            dust.MinPos.Set(pos.X + 0.4, pos.Y + 0.65, pos.Z + 0.4);
            dust.AddPos.Set(0.2, 0.15, 0.2);
            capi.World.SpawnParticles(dust);
        }
    }
}
