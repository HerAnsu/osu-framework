// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

#nullable disable

using System;
using System.Runtime.InteropServices;
using osu.Framework.Allocation;
using osu.Framework.Graphics.Primitives;
using osu.Framework.Graphics.Rendering;
using osu.Framework.Graphics.Rendering.Vertices;
using osu.Framework.Graphics.Shaders;
using osu.Framework.Graphics.Shaders.Types;
using osu.Framework.Graphics.Sprites;
using osu.Framework.Graphics.Transforms;
using osuTK;

namespace osu.Framework.Graphics.UserInterface
{
    public partial class CircularProgress : Sprite
    {
        private double progress;

        public double Progress
        {
            get => progress;
            set
            {
                if (!double.IsFinite(value))
                    throw new ArgumentException($"{nameof(Progress)} must be finite, but is {value}.");

                if (progress == value)
                    return;

                progress = value;

                if (IsLoaded)
                    Invalidate(Invalidation.DrawNode);
            }
        }

        [BackgroundDependencyLoader]
        private void load(ShaderManager shaders, IRenderer renderer)
        {
            Texture ??= renderer.WhitePixel;
            TextureShader = shaders.Load(VertexShaderDescriptor.TEXTURE_2, "CircularProgress");
        }

        protected override DrawNode CreateDrawNode() => new CircularProgressDrawNode(this);

        public TransformSequence<CircularProgress> ProgressTo(double newValue, double duration = 0, Easing easing = Easing.None)
            => ProgressTo(newValue, duration, new DefaultEasingFunction(easing));

        public TransformSequence<CircularProgress> ProgressTo<TEasing>(double newValue, double duration, in TEasing easing)
            where TEasing : IEasingFunction
            => this.TransformTo(nameof(Progress), newValue, duration, easing);

        private float innerRadius = 1;

        /// <summary>
        /// The inner fill radius, relative to the <see cref="Drawable.DrawSize"/> of the <see cref="CircularProgress"/>.
        /// The value range is 0 to 1 where 0 is invisible and 1 is completely filled.
        /// The entire texture still fills the disk without cropping it.
        /// </summary>
        public float InnerRadius
        {
            get => innerRadius;
            set
            {
                if (!float.IsFinite(value))
                    throw new ArgumentException($"{nameof(InnerRadius)} must be finite, but is {value}.");

                innerRadius = Math.Clamp(value, 0, 1);
                Invalidate(Invalidation.DrawNode);
            }
        }

        private bool roundedCaps;

        public bool RoundedCaps
        {
            get => roundedCaps;
            set
            {
                if (roundedCaps == value)
                    return;

                roundedCaps = value;
                Invalidate(Invalidation.DrawNode);
            }
        }

        protected class CircularProgressDrawNode : SpriteDrawNode
        {
            public new CircularProgress Source => (CircularProgress)base.Source;

            public CircularProgressDrawNode(CircularProgress source)
                : base(source)
            {
            }

            protected float InnerRadius { get; private set; }
            protected float Progress { get; private set; }
            protected float TexelSize { get; private set; }
            protected bool RoundedCaps { get; private set; }

            // Even though it's possible to adjust segment count based on thickness and/or progress value
            // we are not doing so to avoid creating new vertex batches on said changes.
            // Segment count has been chosen to increase fps and decrease gpu usage as much as possible
            // by using results from TestSceneCircularProgressRingsPerformance.
            private const int segment_count = 20;
            private const int total_steps = segment_count * 2;
            private const int vertex_count = total_steps * 3;
            private static readonly float angle_delta = float.DegreesToRadians(360f / total_steps);
            private static readonly float outer_radius = 0.5f / MathF.Cos(angle_delta);
            private static readonly Vector2[] unit_ring_directions = createUnitRingDirections();

            private static Vector2[] createUnitRingDirections()
            {
                // Precompute rotated unit directions for angle = (i - 1) * angle_delta around (0.5, 0.5) starting from (0, -1).
                // Rotating (0, -r) by theta gives (r * sin(theta), -r * cos(theta)).
                var dirs = new Vector2[total_steps];

                for (int i = 0; i < total_steps; i++)
                {
                    float theta = (i - 1) * angle_delta;
                    (float sin, float cos) = MathF.SinCos(theta);
                    dirs[i] = new Vector2(sin, -cos);
                }

                return dirs;
            }

            private Vector2 drawSize;
            private RectangleF tRect;

            public override void ApplyState()
            {
                base.ApplyState();

                InnerRadius = Source.innerRadius;
                Progress = Math.Abs((float)Source.progress);
                RoundedCaps = Source.roundedCaps;
                drawSize = Source.DrawSize;

                // smoothstep looks too sharp with 1px, let's give it a bit more
                TexelSize = 1.5f / ScreenSpaceDrawQuad.Size.X;
                tRect = Texture.GetTextureRect();
            }

            private IUniformBuffer<CircularProgressParameters> parametersBuffer;
            private IVertexBatch<TexturedVertex2D> vertexBatch;

            protected override void Blit(IRenderer renderer)
            {
                if (InnerRadius == 0 || (!RoundedCaps && Progress == 0))
                    return;

                // Don't triangulate in case when circle is almost filled
                if (InnerRadius > 0.95f)
                {
                    base.Blit(renderer);
                    return;
                }

                drawTriangulatedShape(renderer);
            }

            private void drawTriangulatedShape(IRenderer renderer)
            {
                if (!renderer.BindTexture(Texture))
                    return;

                vertexBatch ??= renderer.CreateLinearBatch<TexturedVertex2D>(vertex_count, 1, PrimitiveTopology.Triangles);

                // Inner offset from (0.5, 0.5): original inner was (0.5, clamped), so dy = clamped - 0.5 = -(0.5 - clamped).
                // Rotating (0, dy) by angle gives (-dy * sin(angle), dy * cos(angle)) = -dy * (sin(angle), -cos(angle)) = innerScale * dir.
                float innerY = Math.Min(Math.Max(InnerRadius * 0.5f + TexelSize, TexelSize * 2), 0.5f);
                float innerScale = 0.5f - innerY;

                var matrix = DrawInfo.Matrix;
                var texRectVec = new Vector4(tRect.Left, tRect.Top, tRect.Right, tRect.Bottom);
                bool hasSingleColour = DrawColourInfo.Colour.HasSingleColour;
                var singleColour = hasSingleColour ? DrawColourInfo.Colour.TopLeft.SRGB : default;

                var template = new TexturedVertex2D(renderer)
                {
                    TextureRect = texRectVec,
                    Colour = singleColour
                };

                // We are saving last 2 vertices to ensure same vertex position between neighboring triangles
                // dirs[0] = angle -angle_delta (outer), dirs[1] = angle 0 (inner), dirs[k+2] = angle (k+1)*angle_delta
                TexturedVertex2D v1 = createVertex(new Vector2(0.5f + unit_ring_directions[0].X * outer_radius, 0.5f + unit_ring_directions[0].Y * outer_radius));
                TexturedVertex2D v2 = createVertex(new Vector2(0.5f + unit_ring_directions[1].X * innerScale, 0.5f + unit_ring_directions[1].Y * innerScale));
                TexturedVertex2D first = v1;
                TexturedVertex2D second = v2;
                bool isInnerVertex = false;

                for (int i = 0; i < total_steps; i++)
                {
                    TexturedVertex2D newVertex;

                    if (i == total_steps - 1)
                        newVertex = second;
                    else if (i == total_steps - 2)
                        newVertex = first;
                    else
                    {
                        Vector2 dir = unit_ring_directions[i + 2];
                        float scale = isInnerVertex ? innerScale : outer_radius;
                        newVertex = createVertex(new Vector2(0.5f + dir.X * scale, 0.5f + dir.Y * scale));
                    }

                    vertexBatch.Add(v1);
                    vertexBatch.Add(v2);
                    vertexBatch.Add(newVertex);

                    v1 = v2;
                    v2 = newVertex;

                    isInnerVertex = !isInnerVertex;
                }

                return;

                TexturedVertex2D createVertex(Vector2 pos)
                {
                    float px = pos.X * drawSize.X;
                    float py = pos.Y * drawSize.Y;

                    template.Position = new Vector2(
                        matrix.Row0.X * px + matrix.Row1.X * py + matrix.Row2.X,
                        matrix.Row0.Y * px + matrix.Row1.Y * py + matrix.Row2.Y);
                    if (!hasSingleColour)
                        template.Colour = DrawColourInfo.Colour.Interpolate(pos).SRGB;
                    template.TexturePosition = new Vector2(tRect.Left + tRect.Width * pos.X, tRect.Top + tRect.Height * pos.Y);
                    return template;
                }
            }

            protected override void BindUniformResources(IShader shader, IRenderer renderer)
            {
                base.BindUniformResources(shader, renderer);

                parametersBuffer ??= renderer.CreateUniformBuffer<CircularProgressParameters>();
                parametersBuffer.Data = new CircularProgressParameters
                {
                    InnerRadius = InnerRadius,
                    Progress = Progress,
                    TexelSize = TexelSize,
                    RoundedCaps = RoundedCaps,
                };

                shader.BindUniformBlock("m_CircularProgressParameters", parametersBuffer);
            }

            protected internal override bool CanDrawOpaqueInterior => false;

            protected override void Dispose(bool isDisposing)
            {
                base.Dispose(isDisposing);
                parametersBuffer?.Dispose();
                vertexBatch?.Dispose();
            }

            [StructLayout(LayoutKind.Sequential, Pack = 1)]
            private record struct CircularProgressParameters
            {
                public UniformFloat InnerRadius;
                public UniformFloat Progress;
                public UniformFloat TexelSize;
                public UniformBool RoundedCaps;
            }
        }
    }

    public static class CircularProgressTransformSequenceExtensions
    {
        public static TransformSequence<CircularProgress> ProgressTo(this TransformSequence<CircularProgress> t, double newValue, double duration = 0, Easing easing = Easing.None)
            => t.ProgressTo(newValue, duration, new DefaultEasingFunction(easing));

        public static TransformSequence<CircularProgress> ProgressTo<TEasing>(this TransformSequence<CircularProgress> t, double newValue, double duration, TEasing easing)
            where TEasing : IEasingFunction
            => t.Append(cp => cp.ProgressTo(newValue, duration, easing));
    }
}
