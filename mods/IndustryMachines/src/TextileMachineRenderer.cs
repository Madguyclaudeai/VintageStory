using System;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;

namespace IndustryMachines
{
    /// <summary>
    /// Draws a machine's moving part (the wheel, or the loom's beater) and the threads on it. The
    /// block's "moving" attribute says which shape moves, around which point and how.
    /// </summary>
    public class TextileMachineRenderer : IRenderer
    {
        private readonly ICoreClientAPI capi;
        private readonly BlockEntityTextileMachine be;
        private readonly Matrixf matrix = new Matrixf();
        private readonly MultiTextureMeshRef movingMesh;
        private readonly MultiTextureMeshRef threadMesh;
        private readonly Vec3f pivot;
        private readonly bool swings;
        private readonly float swing;
        private readonly float speed;
        private readonly float yaw;

        private float phase;

        public double RenderOrder => 0.5;
        public int RenderRange => 32;

        public TextileMachineRenderer(ICoreClientAPI capi, BlockEntityTextileMachine be)
        {
            this.capi = capi;
            this.be = be;
            yaw = be.Block.Shape.rotateY * GameMath.DEG2RAD;

            JsonObject props = be.Block.Attributes["moving"];
            float[] at = props["pivot"].AsArray(new float[] { 8, 8, 8 });
            pivot = new Vec3f(at[0] / 16f, at[1] / 16f, at[2] / 16f);
            swing = props["swingDegrees"].AsFloat(0) * GameMath.DEG2RAD;
            swings = swing != 0;
            speed = props["turnsPerSecond"].AsFloat(1) * GameMath.TWOPI;

            movingMesh = Load(props["shape"].AsString());
            threadMesh = Load(be.Block.Attributes["threadShape"].AsString());
            capi.Event.RegisterRenderer(this, EnumRenderStage.Opaque, "industrymachines-textile");
        }

        private MultiTextureMeshRef Load(string path)
        {
            if (path == null) return null;
            Shape shape = Shape.TryGet(capi, AssetLocation.Create(path, be.Block.Code.Domain).WithPathPrefixOnce("shapes/").WithPathAppendixOnce(".json"));
            if (shape == null) return null;
            capi.Tesselator.TesselateShape(be.Block, shape, out MeshData mesh);
            return capi.Render.UploadMultiTextureMesh(mesh);
        }

        public void OnRenderFrame(float deltaTime, EnumRenderStage stage)
        {
            if (be.Speed > 0) phase = (phase + deltaTime * speed * be.Speed) % GameMath.TWOPI;

            IRenderAPI render = capi.Render;
            Vec3d camera = capi.World.Player.Entity.CameraPos;
            BlockPos pos = be.Pos;

            render.GlDisableCullFace();
            render.GlToggleBlend(true);
            IStandardShaderProgram prog = render.PreparedStandardShader(pos.X, pos.Y, pos.Z);
            prog.ViewMatrix = render.CameraMatrixOriginf;
            prog.ProjectionMatrix = render.CurrentProjectionMatrix;

            if (movingMesh != null)
            {
                float angle = swings ? swing * (float)Math.Sin(phase) : phase;
                prog.ModelMatrix = Base(pos, camera)
                    .Translate(pivot.X, pivot.Y, pivot.Z)
                    .RotateX(angle)
                    .Translate(-pivot.X, -pivot.Y, -pivot.Z)
                    .Values;
                render.RenderMultiTextureMesh(movingMesh, "tex");
            }

            if (threadMesh != null && !be.InputSlot.Empty)
            {
                prog.ModelMatrix = Base(pos, camera).Values;
                render.RenderMultiTextureMesh(threadMesh, "tex");
            }

            prog.Stop();
        }

        private Matrixf Base(BlockPos pos, Vec3d camera)
        {
            return matrix.Identity()
                .Translate(pos.X - camera.X + 0.5, pos.Y - camera.Y, pos.Z - camera.Z + 0.5)
                .RotateY(yaw)
                .Translate(-0.5f, 0, -0.5f);
        }

        public void Dispose()
        {
            capi.Event.UnregisterRenderer(this, EnumRenderStage.Opaque);
            movingMesh?.Dispose();
            threadMesh?.Dispose();
        }
    }
}
