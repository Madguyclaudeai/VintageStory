using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;

namespace SmithingExpansion
{
    /// <summary>
    /// Draws the rolls or the reel. The mechanical power renderer can't: it only turns things around the middle
    /// of the block, and not at all while the machine is cranked by hand.
    /// </summary>
    public class FormingMachineRenderer : IRenderer
    {
        /// <summary>One entry of the block's "spinning" attribute. The shape is modelled around the block's centre, its axis along X.</summary>
        private class SpinningPart
        {
            public string Shape = null;
            /// <summary>Height of its axis, in blocks.</summary>
            public float Y = 0.5f;
            /// <summary>Against the axle, like the upper of two rolls.</summary>
            public bool Reverse = false;
            public MultiTextureMeshRef Mesh;
        }

        /// <summary>Radians per second at speed 1, about what the network's own renderer does.</summary>
        private const float HandTurnRate = 5f;

        private readonly ICoreClientAPI capi;
        private readonly BlockEntityFormingMachine be;
        private readonly SpinningPart[] parts;
        private readonly float yaw;
        private readonly Matrixf matrix = new Matrixf();
        private float handAngle;

        public double RenderOrder => 0.5;
        public int RenderRange => 32;

        public FormingMachineRenderer(ICoreClientAPI capi, BlockEntityFormingMachine be)
        {
            this.capi = capi;
            this.be = be;
            // The shapes are modelled with the work leaving to the north.
            yaw = be.Block.Shape.rotateY * GameMath.DEG2RAD;

            JsonObject spinning = be.Block.Attributes["spinning"];
            parts = spinning.Exists ? spinning.AsObject<SpinningPart[]>() : new SpinningPart[0];
            foreach (SpinningPart part in parts)
            {
                Shape shape = Shape.TryGet(capi, AssetLocation.Create(part.Shape, be.Block.Code.Domain).WithPathPrefixOnce("shapes/").WithPathAppendixOnce(".json"));
                if (shape == null) continue;
                capi.Tesselator.TesselateShape(be.Block, shape, out MeshData mesh);
                part.Mesh = capi.Render.UploadMultiTextureMesh(mesh);
            }
            capi.Event.RegisterRenderer(this, EnumRenderStage.Opaque, "smithingexpansion-forming");
        }

        /// <summary>
        /// Turning around the model's X axis. The network turns north and south machines backwards around the
        /// world's X, and east and west ones backwards around its Z, so half of them come out mirrored.
        /// </summary>
        private float Angle(float deltaTime)
        {
            if (be.Mech?.Network != null)
            {
                bool mirrored = be.OutputFace == BlockFacing.SOUTH || be.OutputFace == BlockFacing.WEST;
                return mirrored ? be.Mech.AngleRad : -be.Mech.AngleRad;
            }
            if (be.IsCranked) handAngle = (handAngle - deltaTime * be.Speed * HandTurnRate) % GameMath.TWOPI;
            return handAngle;
        }

        public void OnRenderFrame(float deltaTime, EnumRenderStage stage)
        {
            if (parts.Length == 0) return;

            IRenderAPI render = capi.Render;
            Vec3d camera = capi.World.Player.Entity.CameraPos;
            BlockPos pos = be.Pos;
            float angle = Angle(deltaTime);

            render.GlDisableCullFace();
            render.GlToggleBlend(true);
            IStandardShaderProgram prog = render.PreparedStandardShader(pos.X, pos.Y, pos.Z);
            prog.ViewMatrix = render.CameraMatrixOriginf;
            prog.ProjectionMatrix = render.CurrentProjectionMatrix;

            foreach (SpinningPart part in parts)
            {
                if (part.Mesh == null) continue;
                prog.ModelMatrix = matrix.Identity()
                    .Translate(pos.X - camera.X, pos.Y - camera.Y, pos.Z - camera.Z)
                    .Translate(0.5f, part.Y, 0.5f)
                    .RotateY(yaw)
                    .RotateX(part.Reverse ? -angle : angle)
                    .Translate(-0.5f, -0.5f, -0.5f)
                    .Values;
                render.RenderMultiTextureMesh(part.Mesh, "tex");
            }
            prog.Stop();
        }

        public void Dispose()
        {
            capi.Event.UnregisterRenderer(this, EnumRenderStage.Opaque);
            foreach (SpinningPart part in parts) part.Mesh?.Dispose();
        }
    }
}
