using System;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace Sawmill
{
    /// <summary>
    /// Draws the moving parts the mechanical power renderer can't: the sash that slides up and down
    /// as the shaft turns, and the log being pushed through it.
    /// </summary>
    public class SawmillRenderer : IRenderer
    {
        /// <summary>Half the sash's travel. At its lowest it still clears the shaft.</summary>
        private const float Stroke = 1f / 16f;
        private const float LogWidth = 3.5f / 16f;
        private const float LogLength = 0.5f;
        private const float LogCentreY = 10.4f / 16f + LogWidth / 2; // lies on the bed

        private readonly ICoreClientAPI capi;
        private readonly BlockEntitySawmill be;
        private readonly BEBehaviorMPSawmill mech;
        private readonly float yaw;
        private readonly Matrixf matrix = new Matrixf();
        private readonly MultiTextureMeshRef sashMesh;

        private MultiTextureMeshRef logMesh;
        private int logId = -1;

        public double RenderOrder => 0.5;
        public int RenderRange => 32;

        public SawmillRenderer(ICoreClientAPI capi, BlockEntitySawmill be, BEBehaviorMPSawmill mech)
        {
            this.capi = capi;
            this.be = be;
            this.mech = mech;
            // The shape is modelled with timber leaving to the north.
            yaw = be.Block.Shape.rotateY * GameMath.DEG2RAD;

            Shape shape = Shape.TryGet(capi, "sawmill:shapes/block/sawmill-sash.json");
            if (shape != null)
            {
                capi.Tesselator.TesselateShape(be.Block, shape, out MeshData mesh);
                sashMesh = capi.Render.UploadMultiTextureMesh(mesh);
            }
            SetLog(be.InputSlot.Itemstack);
            capi.Event.RegisterRenderer(this, EnumRenderStage.Opaque, "sawmill");
        }

        public void SetLog(ItemStack stack)
        {
            int id = stack?.Block?.Id ?? -1;
            if (id == logId) return;
            logId = id;
            logMesh?.Dispose();
            logMesh = null;
            // The block's own mesh, so every wood looks right, modded ones too.
            if (id > 0) logMesh = capi.Render.UploadMultiTextureMesh(capi.TesselatorManager.GetDefaultBlockMesh(stack.Block).Clone());
        }

        public void OnRenderFrame(float deltaTime, EnumRenderStage stage)
        {
            if (sashMesh == null && logMesh == null) return;

            IRenderAPI render = capi.Render;
            Vec3d camera = capi.World.Player.Entity.CameraPos;
            BlockPos pos = be.Pos;

            render.GlDisableCullFace();
            render.GlToggleBlend(true);
            IStandardShaderProgram prog = render.PreparedStandardShader(pos.X, pos.Y, pos.Z);
            prog.ViewMatrix = render.CameraMatrixOriginf;
            prog.ProjectionMatrix = render.CurrentProjectionMatrix;

            if (sashMesh != null)
            {
                // The shaft is a cross, so two of its ridges lift the sash in each turn.
                float lift = Stroke * (float)Math.Sin(2 * (mech?.AngleRad ?? 0));
                prog.ModelMatrix = Base(pos, camera).Translate(-0.5f, lift, -0.5f).Values;
                render.RenderMultiTextureMesh(sashMesh, "tex");
            }

            if (logMesh != null)
            {
                // Starts behind the blade (south) and is in front of it when the cut is done. Never leaves the block.
                float z = LogLength / 2 - LogLength * be.Progress;
                prog.ModelMatrix = Base(pos, camera)
                    .Translate(0, LogCentreY, z)
                    .Scale(LogWidth, LogWidth, LogLength)
                    .RotateX(GameMath.PIHALF) // the log block stands upright
                    .Translate(-0.5f, -0.5f, -0.5f)
                    .Values;
                render.RenderMultiTextureMesh(logMesh, "tex");
            }

            prog.Stop();
        }

        private Matrixf Base(BlockPos pos, Vec3d camera)
        {
            return matrix.Identity()
                .Translate(pos.X - camera.X, pos.Y - camera.Y, pos.Z - camera.Z)
                .Translate(0.5f, 0, 0.5f)
                .RotateY(yaw);
        }

        public void Dispose()
        {
            capi.Event.UnregisterRenderer(this, EnumRenderStage.Opaque);
            sashMesh?.Dispose();
            logMesh?.Dispose();
            logMesh = null;
        }
    }
}
