// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

#nullable disable

using System.Collections.Generic;
using System.Runtime.InteropServices;
using osu.Framework.Graphics.Primitives;
using osu.Framework.Graphics.Shaders;
using osuTK;
using osu.Framework.Graphics.Colour;
using System;
using osu.Framework.Graphics.Effects;
using osu.Framework.Graphics.Rendering;
using osu.Framework.Graphics.Rendering.Vertices;

namespace osu.Framework.Graphics.Containers
{
    public partial class CompositeDrawable
    {
        /// <summary>
        /// A draw node responsible for rendering a <see cref="CompositeDrawable"/> and the <see cref="DrawNode"/>s of its children.
        /// </summary>
        protected class CompositeDrawableDrawNode : DrawNode, ICompositeDrawNode
        {
            private static readonly float cos_45 = MathF.Cos(MathF.PI / 4);

            protected new CompositeDrawable Source => (CompositeDrawable)base.Source;

            /// <summary>
            /// The <see cref="IShader"/> to use for rendering.
            /// </summary>
            protected IShader Shader { get; private set; }

            /// <summary>
            /// The <see cref="DrawNode"/>s of the children of our <see cref="CompositeDrawable"/>.
            /// </summary>
            public List<DrawNode> Children { get; set; }

            /// <summary>
            /// Information about how masking of children should be carried out.
            /// </summary>
            private MaskingInfo maskingInfo;
            private bool hasMaskingInfo;

            /// <summary>
            /// The screen-space version of <see cref="MaskingInfo.MaskingRect"/>.
            /// Used as cache of screen-space masking quads computed in previous frames.
            /// Assign null to reset.
            /// </summary>
            private Quad? screenSpaceMaskingQuad;

            /// <summary>
            /// Information about how the edge effect should be rendered.
            /// </summary>
            private EdgeEffectParameters edgeEffect;
            private bool hasEdgeEffect;
            private ColourInfo edgeEffectColour;
            private MaskingInfo edgeEffectMaskingInfo;

            /// <summary>
            /// Whether to use a local vertex batch for rendering. If false, a parenting vertex batch will be used.
            /// </summary>
            private bool forceLocalVertexBatch;

            /// <summary>
            /// The vertex batch used for child quads during the back-to-front pass.
            /// </summary>
            private IVertexBatch<TexturedVertex2D> quadBatch;

            private int sourceChildrenCount;

            public CompositeDrawableDrawNode(CompositeDrawable source)
                : base(source)
            {
            }

            public override void ApplyState()
            {
                base.ApplyState();

                if (Source.Masking)
                {
                    var drawInfo = DrawInfo;
                    float blendRange = 0;

                    if (Source.MaskingSmoothness != 0)
                    {
                        Vector3 scale = drawInfo.MatrixInverse.ExtractScale();
                        blendRange = Source.MaskingSmoothness * (scale.X + scale.Y) * 0.5f;
                    }

                    // Calculate a shrunk rectangle which is free from corner radius/smoothing/border effects
                    float shrinkage = Source.CornerRadius - Source.CornerRadius * cos_45 + blendRange + Source.borderThickness;

                    // Normalise to handle negative sizes, and clamp the shrinkage to prevent size from going negative.
                    RectangleF drawRect = Source.DrawRectangle.Normalize();
                    RectangleF shrunkDrawRectangle = drawRect.Shrink(new Vector2(Math.Min(drawRect.Width * 0.5f, shrinkage), Math.Min(drawRect.Height * 0.5f, shrinkage)));

                    maskingInfo = new MaskingInfo
                    {
                        ScreenSpaceAABB = Source.ScreenSpaceDrawQuad.AABB,
                        MaskingRect = drawRect,
                        ConservativeScreenSpaceQuad = Quad.FromRectangle(shrunkDrawRectangle, in drawInfo.Matrix),
                        ToMaskingSpace = drawInfo.MatrixInverse,
                        CornerRadius = Source.effectiveCornerRadius,
                        CornerExponent = Source.CornerExponent,
                        BorderThickness = Source.BorderThickness,
                        BorderColour = Source.BorderThickness > 0
                            ? ColourInfo.Multiply(Source.BorderColour, DrawColourInfo.Colour)
                            : Source.BorderColour,
                        // We are setting the linear blend range to the approximate size of a _pixel_ here.
                        // This results in the optimal trade-off between crispness and smoothness of the
                        // edges of the masked region according to sampling theory.
                        BlendRange = blendRange,
                        AlphaExponent = 1,
                    };
                    hasMaskingInfo = true;
                }
                else
                {
                    if (Source.BorderThickness != 0.0f || Source.EdgeEffect.Type != EdgeEffectType.None)
                        throw new InvalidOperationException("Can not have border effects/edge effects if masking is disabled.");

                    hasMaskingInfo = false;
                }

                edgeEffect = Source.EdgeEffect;
                hasEdgeEffect = hasMaskingInfo && edgeEffect.Type != EdgeEffectType.None && edgeEffect.Radius > 0.0f && edgeEffect.Colour.Alpha > 0;

                if (hasEdgeEffect)
                {
                    if (DrawColourInfo.Colour.HasSingleColour)
                    {
                        SRGBColour effectColour = edgeEffect.Colour;
                        effectColour.MultiplyAlpha(DrawColourInfo.Colour.TopLeft.Alpha);
                        edgeEffectColour = ColourInfo.SingleColour(effectColour);
                    }
                    else
                    {
                        ColourInfo colour = ColourInfo.SingleColour(edgeEffect.Colour);
                        colour.TopLeft.MultiplyAlpha(DrawColourInfo.Colour.TopLeft.Alpha);
                        colour.BottomLeft.MultiplyAlpha(DrawColourInfo.Colour.BottomLeft.Alpha);
                        colour.TopRight.MultiplyAlpha(DrawColourInfo.Colour.TopRight.Alpha);
                        colour.BottomRight.MultiplyAlpha(DrawColourInfo.Colour.BottomRight.Alpha);
                        edgeEffectColour = colour;
                    }
                }

                screenSpaceMaskingQuad = null;
                Shader = Source.Shader;
                forceLocalVertexBatch = Source.ForceLocalVertexBatch;
                sourceChildrenCount = Source.internalChildren.Count;
            }

            public virtual bool AddChildDrawNodes => true;

            private void drawEdgeEffect(IRenderer renderer)
            {
                if (screenSpaceMaskingQuad == null)
                {
                    RectangleF effectRect = maskingInfo.MaskingRect.Inflate(edgeEffect.Radius).Offset(edgeEffect.Offset);
                    var drawInfo = DrawInfo;
                    screenSpaceMaskingQuad = Quad.FromRectangle(effectRect, in drawInfo.Matrix);

                    MaskingInfo info = maskingInfo;
                    info.MaskingRect = effectRect;
                    info.ScreenSpaceAABB = screenSpaceMaskingQuad.Value.AABB;
                    info.CornerRadius = maskingInfo.CornerRadius + edgeEffect.Radius + edgeEffect.Roundness;
                    info.BorderThickness = 0;
                    // HACK HACK HACK. We abuse blend range to give us the linear alpha gradient of
                    // the edge effect along its radius using the same rounded-corners shader.
                    info.BlendRange = edgeEffect.Radius;
                    info.AlphaExponent = 2;
                    info.EdgeOffset = edgeEffect.Offset;
                    info.Hollow = edgeEffect.Hollow;
                    info.HollowCornerRadius = maskingInfo.CornerRadius + edgeEffect.Radius;
                    edgeEffectMaskingInfo = info;
                }

                renderer.PushMaskingInfo(in edgeEffectMaskingInfo);

                renderer.SetBlend(edgeEffect.Type == EdgeEffectType.Glow ? BlendingParameters.Additive : BlendingParameters.Mixture);

                Shader.Bind();

                renderer.DrawQuad(
                    renderer.WhitePixel,
                    screenSpaceMaskingQuad.Value,
                    edgeEffectColour, null, null, null,
                    // HACK HACK HACK. We re-use the unused vertex blend range to store the original
                    // masking blend range when rendering edge effects. This is needed for smooth inner edges
                    // with a hollow edge effect.
                    new Vector2(maskingInfo.BlendRange));

                Shader.Unbind();

                renderer.PopMaskingInfo();
            }

            private const int min_amount_children_to_warrant_batch = 8;

            private bool mayHaveOwnVertexBatch(int amountChildren) => forceLocalVertexBatch || amountChildren >= min_amount_children_to_warrant_batch;

            private void updateQuadBatch(IRenderer renderer)
            {
                if (Children == null)
                    return;

                if (quadBatch == null && mayHaveOwnVertexBatch(sourceChildrenCount))
                    quadBatch = renderer.CreateQuadBatch<TexturedVertex2D>(100, 1000);
            }

            // Children will set their own blending parameters.
            internal override bool SetBlending => false;

            protected override void Draw(IRenderer renderer)
            {
                updateQuadBatch(renderer);

                // Prefer to use own vertex batch instead of the parent-owned one.
                if (quadBatch != null)
                    renderer.PushQuadBatch(quadBatch);

                base.Draw(renderer);

                if (hasEdgeEffect)
                    drawEdgeEffect(renderer);

                if (Children != null && Children.Count > 0)
                {
                    if (hasMaskingInfo)
                        renderer.PushMaskingInfo(in maskingInfo);

                    ReadOnlySpan<DrawNode> children = CollectionsMarshal.AsSpan(Children);
                    for (int i = 0; i < children.Length; i++)
                        DrawOther(children[i], renderer);

                    if (hasMaskingInfo)
                        renderer.PopMaskingInfo();
                }

                if (quadBatch != null)
                    renderer.PopQuadBatch();
            }

            protected override void DrawOpaqueInterior(IRenderer renderer)
            {
                base.DrawOpaqueInterior(renderer);

                if (Children == null || Children.Count == 0)
                    return;

                bool canIncrement = renderer.BackbufferDepth.CanIncrement;

                // Assume that if we can't increment the depth value, no child can, thus nothing will be drawn.
                if (canIncrement)
                {
                    updateQuadBatch(renderer);

                    // Prefer to use own vertex batch instead of the parent-owned one.
                    if (quadBatch != null)
                        renderer.PushQuadBatch(quadBatch);

                    if (hasMaskingInfo)
                        renderer.PushMaskingInfo(in maskingInfo);
                }

                // We still need to invoke this method recursively for all children so their depth value is updated
                ReadOnlySpan<DrawNode> children = CollectionsMarshal.AsSpan(Children);
                for (int i = children.Length - 1; i >= 0; i--)
                    DrawOtherOpaqueInterior(children[i], renderer);

                // Assume that if we can't increment the depth value, no child can, thus nothing will be drawn.
                if (canIncrement)
                {
                    if (hasMaskingInfo)
                        renderer.PopMaskingInfo();

                    if (quadBatch != null)
                        renderer.PopQuadBatch();
                }
            }

            protected internal override bool CanDrawOpaqueInterior => true;
            protected override bool HasOwnOpaqueInterior => false;

            protected override void Dispose(bool isDisposing)
            {
                base.Dispose(isDisposing);

                // Children disposed via their source drawables
                Children = null;

                quadBatch?.Dispose();
            }
        }
    }
}
