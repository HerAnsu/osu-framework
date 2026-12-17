// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Runtime.CompilerServices;
using osu.Framework.Graphics.Colour;
using osu.Framework.Graphics.OpenGL.Buffers;
using osu.Framework.Graphics.Primitives;
using osu.Framework.Graphics.Rendering.Vertices;
using osu.Framework.Graphics.Textures;
using osu.Framework.Statistics;
using osu.Framework.Utils;
using osuTK;

namespace osu.Framework.Graphics.Rendering
{
    public static class RendererExtensions
    {
        /// <summary>
        /// Draws a textured triangle to the screen.
        /// </summary>
        /// <param name="renderer">The renderer to draw the texture with.</param>
        /// <param name="texture">The texture to fill the triangle with.</param>
        /// <param name="vertexTriangle">The triangle to draw.</param>
        /// <param name="textureRect">The texture rectangle.</param>
        /// <param name="drawColour">The vertex colour.</param>
        /// <param name="vertexAction">An action that adds vertices to a <see cref="IVertexBatch{T}"/>.</param>
        /// <param name="inflationPercentage">The percentage amount that <paramref name="textureRect"/> should be inflated.</param>
        /// <param name="textureCoords">The texture coordinates of the triangle's vertices (translated from the corresponding quad's rectangle).</param>
        public static void DrawTriangle(this IRenderer renderer, Texture texture, Triangle vertexTriangle, ColourInfo drawColour, RectangleF? textureRect = null,
                                        Action<TexturedVertex2D>? vertexAction = null, Vector2? inflationPercentage = null, RectangleF? textureCoords = null)
        {
            if (!renderer.BindTexture(texture))
                return;

            prepareTextureRects(renderer, texture, textureRect, inflationPercentage, textureCoords, out RectangleF texRect, out RectangleF inflatedCoordRect, out Vector2 inflationAmount);

            var vertex = new TexturedVertex2D(
                renderer.BackbufferDepth,
                new Vector4(texRect.Left, texRect.Top, texRect.Right, texRect.Bottom),
                inflationAmount);

            float midTexX = (inflatedCoordRect.Left + inflatedCoordRect.Right) * 0.5f;
            Vector2 midBottomPos = (vertexTriangle.P1 + vertexTriangle.P2) * 0.5f;
            IVertexBatch<TexturedVertex2D>? targetBatch = resolveTargetBatch(renderer, null, vertexAction);

            if (drawColour.HasSingleColour)
            {
                vertex.Colour = drawColour.TopLeft.SRGB;

                if (targetBatch != null)
                {
                    var v0 = vertex;
                    v0.Position = vertexTriangle.P0;
                    v0.TexturePosition = new Vector2(midTexX, inflatedCoordRect.Top);

                    var v1 = vertex;
                    v1.Position = vertexTriangle.P1;
                    v1.TexturePosition = new Vector2(inflatedCoordRect.Left, inflatedCoordRect.Bottom);

                    var v2 = vertex;
                    v2.Position = midBottomPos;
                    v2.TexturePosition = new Vector2(midTexX, inflatedCoordRect.Bottom);

                    var v3 = vertex;
                    v3.Position = vertexTriangle.P2;
                    v3.TexturePosition = new Vector2(inflatedCoordRect.Right, inflatedCoordRect.Bottom);

                    addQuadToBatch(targetBatch, in v0, in v1, in v2, in v3);
                }
                else
                {
                    vertex.Position = vertexTriangle.P0;
                    vertex.TexturePosition = new Vector2(midTexX, inflatedCoordRect.Top);
                    vertexAction!(vertex);

                    vertex.Position = vertexTriangle.P1;
                    vertex.TexturePosition = new Vector2(inflatedCoordRect.Left, inflatedCoordRect.Bottom);
                    vertexAction(vertex);

                    vertex.Position = midBottomPos;
                    vertex.TexturePosition = new Vector2(midTexX, inflatedCoordRect.Bottom);
                    vertexAction(vertex);

                    vertex.Position = vertexTriangle.P2;
                    vertex.TexturePosition = new Vector2(inflatedCoordRect.Right, inflatedCoordRect.Bottom);
                    vertexAction(vertex);
                }
            }
            else
            {
                // We split the triangle into two, such that we can obtain smooth edges with our
                // texture coordinate trick. We might want to revert this to drawing a single
                // triangle in case we ever need proper texturing, or if the additional vertices
                // end up becoming an overhead (unlikely).
                SRGBColour topColour = (drawColour.TopLeft + drawColour.TopRight) / 2;
                SRGBColour bottomColour = (drawColour.BottomLeft + drawColour.BottomRight) / 2;

                if (targetBatch != null)
                {
                    var v0 = vertex;
                    v0.Position = vertexTriangle.P0;
                    v0.TexturePosition = new Vector2(midTexX, inflatedCoordRect.Top);
                    v0.Colour = topColour.SRGB;

                    var v1 = vertex;
                    v1.Position = vertexTriangle.P1;
                    v1.TexturePosition = new Vector2(inflatedCoordRect.Left, inflatedCoordRect.Bottom);
                    v1.Colour = drawColour.BottomLeft.SRGB;

                    var v2 = vertex;
                    v2.Position = midBottomPos;
                    v2.TexturePosition = new Vector2(midTexX, inflatedCoordRect.Bottom);
                    v2.Colour = bottomColour.SRGB;

                    var v3 = vertex;
                    v3.Position = vertexTriangle.P2;
                    v3.TexturePosition = new Vector2(inflatedCoordRect.Right, inflatedCoordRect.Bottom);
                    v3.Colour = drawColour.BottomRight.SRGB;

                    addQuadToBatch(targetBatch, in v0, in v1, in v2, in v3);
                }
                else
                {
                    vertex.Position = vertexTriangle.P0;
                    vertex.TexturePosition = new Vector2(midTexX, inflatedCoordRect.Top);
                    vertex.Colour = topColour.SRGB;
                    vertexAction!(vertex);

                    vertex.Position = vertexTriangle.P1;
                    vertex.TexturePosition = new Vector2(inflatedCoordRect.Left, inflatedCoordRect.Bottom);
                    vertex.Colour = drawColour.BottomLeft.SRGB;
                    vertexAction(vertex);

                    vertex.Position = midBottomPos;
                    vertex.TexturePosition = new Vector2(midTexX, inflatedCoordRect.Bottom);
                    vertex.Colour = bottomColour.SRGB;
                    vertexAction(vertex);

                    vertex.Position = vertexTriangle.P2;
                    vertex.TexturePosition = new Vector2(inflatedCoordRect.Right, inflatedCoordRect.Bottom);
                    vertex.Colour = drawColour.BottomRight.SRGB;
                    vertexAction(vertex);
                }
            }

            long area = (long)vertexTriangle.Area;

            // Area may incorrect return a negative value, so guard against that case for now.
            // See https://sentry.ppy.sh/organizations/ppy/issues/5739.
            if (area > 0)
                FrameStatistics.Add(StatisticsCounterType.Pixels, area);
        }

        /// <summary>
        /// Draws a textured quad to the screen.
        /// </summary>
        /// <param name="renderer">The renderer to draw the texture with.</param>
        /// <param name="texture">The texture to fill the triangle with.</param>
        /// <param name="vertexQuad">The quad to draw.</param>
        /// <param name="textureRect">The texture rectangle.</param>
        /// <param name="drawColour">The vertex colour.</param>
        /// <param name="vertexAction">An action that adds vertices to a <see cref="IVertexBatch{T}"/>.</param>
        /// <param name="inflationPercentage">The percentage amount that <paramref name="textureRect"/> should be inflated.</param>
        /// <param name="blendRangeOverride">The range over which the edges of the <paramref name="textureRect"/> should be blended.</param>
        /// <param name="textureCoords">The texture coordinates of the quad's vertices.</param>
        public static void DrawQuad(this IRenderer renderer, Texture texture, Quad vertexQuad, ColourInfo drawColour, RectangleF? textureRect = null, Action<TexturedVertex2D>? vertexAction = null,
                                    Vector2? inflationPercentage = null, Vector2? blendRangeOverride = null, RectangleF? textureCoords = null)
            => drawQuad(renderer, texture, in vertexQuad, in drawColour, textureRect, null, vertexAction, inflationPercentage, blendRangeOverride, textureCoords, true);

        /// <summary>
        /// Draws a textured quad directly into an explicit <see cref="IVertexBatch{T}"/>.
        /// </summary>
        public static void DrawQuadBatched(this IRenderer renderer, Texture texture, Quad vertexQuad, ColourInfo drawColour, IVertexBatch<TexturedVertex2D> vertexBatch,
                                           RectangleF? textureRect = null, Vector2? inflationPercentage = null, Vector2? blendRangeOverride = null,
                                           RectangleF? textureCoords = null, bool bindTexture = true)
            => drawQuad(renderer, texture, in vertexQuad, in drawColour, textureRect, vertexBatch, null, inflationPercentage, blendRangeOverride, textureCoords, bindTexture);

        private static void drawQuad(IRenderer renderer, Texture texture, in Quad vertexQuad, in ColourInfo drawColour, RectangleF? textureRect,
                                     IVertexBatch<TexturedVertex2D>? vertexBatch, Action<TexturedVertex2D>? vertexAction,
                                     Vector2? inflationPercentage, Vector2? blendRangeOverride, RectangleF? textureCoords, bool bindTexture)
        {
            if (bindTexture && !renderer.BindTexture(texture))
                return;

            prepareTextureRects(renderer, texture, textureRect, inflationPercentage, textureCoords, out RectangleF texRect, out RectangleF inflatedCoordRect, out Vector2 inflationAmount);
            Vector2 blendRange = blendRangeOverride ?? inflationAmount;

            var vertex = new TexturedVertex2D(
                renderer.BackbufferDepth,
                new Vector4(texRect.Left, texRect.Top, texRect.Right, texRect.Bottom),
                blendRange);

            IVertexBatch<TexturedVertex2D>? targetBatch = resolveTargetBatch(renderer, vertexBatch, vertexAction);

            if (drawColour.HasSingleColour)
            {
                vertex.Colour = drawColour.TopLeft.SRGB;

                if (targetBatch != null)
                {
                    var v0 = vertex;
                    v0.Position = vertexQuad.BottomLeft;
                    v0.TexturePosition = new Vector2(inflatedCoordRect.Left, inflatedCoordRect.Bottom);

                    var v1 = vertex;
                    v1.Position = vertexQuad.BottomRight;
                    v1.TexturePosition = new Vector2(inflatedCoordRect.Right, inflatedCoordRect.Bottom);

                    var v2 = vertex;
                    v2.Position = vertexQuad.TopRight;
                    v2.TexturePosition = new Vector2(inflatedCoordRect.Right, inflatedCoordRect.Top);

                    var v3 = vertex;
                    v3.Position = vertexQuad.TopLeft;
                    v3.TexturePosition = new Vector2(inflatedCoordRect.Left, inflatedCoordRect.Top);

                    addQuadToBatch(targetBatch, in v0, in v1, in v2, in v3);
                }
                else
                {
                    vertex.Position = vertexQuad.BottomLeft;
                    vertex.TexturePosition = new Vector2(inflatedCoordRect.Left, inflatedCoordRect.Bottom);
                    vertexAction!(vertex);

                    vertex.Position = vertexQuad.BottomRight;
                    vertex.TexturePosition = new Vector2(inflatedCoordRect.Right, inflatedCoordRect.Bottom);
                    vertexAction(vertex);

                    vertex.Position = vertexQuad.TopRight;
                    vertex.TexturePosition = new Vector2(inflatedCoordRect.Right, inflatedCoordRect.Top);
                    vertexAction(vertex);

                    vertex.Position = vertexQuad.TopLeft;
                    vertex.TexturePosition = new Vector2(inflatedCoordRect.Left, inflatedCoordRect.Top);
                    vertexAction(vertex);
                }
            }
            else if (targetBatch != null)
            {
                var v0 = vertex;
                v0.Position = vertexQuad.BottomLeft;
                v0.TexturePosition = new Vector2(inflatedCoordRect.Left, inflatedCoordRect.Bottom);
                v0.Colour = drawColour.BottomLeft.SRGB;

                var v1 = vertex;
                v1.Position = vertexQuad.BottomRight;
                v1.TexturePosition = new Vector2(inflatedCoordRect.Right, inflatedCoordRect.Bottom);
                v1.Colour = drawColour.BottomRight.SRGB;

                var v2 = vertex;
                v2.Position = vertexQuad.TopRight;
                v2.TexturePosition = new Vector2(inflatedCoordRect.Right, inflatedCoordRect.Top);
                v2.Colour = drawColour.TopRight.SRGB;

                var v3 = vertex;
                v3.Position = vertexQuad.TopLeft;
                v3.TexturePosition = new Vector2(inflatedCoordRect.Left, inflatedCoordRect.Top);
                v3.Colour = drawColour.TopLeft.SRGB;

                addQuadToBatch(targetBatch, in v0, in v1, in v2, in v3);
            }
            else
            {
                vertex.Position = vertexQuad.BottomLeft;
                vertex.TexturePosition = new Vector2(inflatedCoordRect.Left, inflatedCoordRect.Bottom);
                vertex.Colour = drawColour.BottomLeft.SRGB;
                vertexAction!(vertex);

                vertex.Position = vertexQuad.BottomRight;
                vertex.TexturePosition = new Vector2(inflatedCoordRect.Right, inflatedCoordRect.Bottom);
                vertex.Colour = drawColour.BottomRight.SRGB;
                vertexAction(vertex);

                vertex.Position = vertexQuad.TopRight;
                vertex.TexturePosition = new Vector2(inflatedCoordRect.Right, inflatedCoordRect.Top);
                vertex.Colour = drawColour.TopRight.SRGB;
                vertexAction(vertex);

                vertex.Position = vertexQuad.TopLeft;
                vertex.TexturePosition = new Vector2(inflatedCoordRect.Left, inflatedCoordRect.Top);
                vertex.Colour = drawColour.TopLeft.SRGB;
                vertexAction(vertex);
            }

            long area = (long)vertexQuad.Area;

            // Area may incorrect return a negative value, so guard against that case for now.
            // See https://sentry.ppy.sh/organizations/ppy/issues/5739.
            if (area > 0)
                FrameStatistics.Add(StatisticsCounterType.Pixels, area);
        }

        /// <summary>
        /// Draws a textured quad along with an offset shadow quad using a single texture bind and UV calculation.
        /// </summary>
        internal static void DrawQuadWithShadow(this IRenderer renderer, Texture texture, Quad vertexQuad, Vector2 shadowOffset, ColourInfo shadowColour, ColourInfo drawColour,
                                                Vector2 inflationPercentage, IVertexBatch<TexturedVertex2D>? vertexBatch = null)
        {
            if (!renderer.BindTexture(texture))
                return;

            prepareTextureRects(renderer, texture, null, inflationPercentage, null, out RectangleF texRect, out RectangleF inflatedCoordRect, out Vector2 inflationAmount);

            var vertex = new TexturedVertex2D(
                renderer.BackbufferDepth,
                new Vector4(texRect.Left, texRect.Top, texRect.Right, texRect.Bottom),
                inflationAmount);

            var batch = vertexBatch ?? renderer.DefaultQuadBatch;

            Vector2 uvBL = new Vector2(inflatedCoordRect.Left, inflatedCoordRect.Bottom);
            Vector2 uvBR = new Vector2(inflatedCoordRect.Right, inflatedCoordRect.Bottom);
            Vector2 uvTR = new Vector2(inflatedCoordRect.Right, inflatedCoordRect.Top);
            Vector2 uvTL = new Vector2(inflatedCoordRect.Left, inflatedCoordRect.Top);

            // Shadow quad
            var v0 = vertex;
            var v1 = vertex;
            var v2 = vertex;
            var v3 = vertex;

            v0.TexturePosition = uvBL;
            v1.TexturePosition = uvBR;
            v2.TexturePosition = uvTR;
            v3.TexturePosition = uvTL;

            v0.Position = vertexQuad.BottomLeft + shadowOffset;
            v1.Position = vertexQuad.BottomRight + shadowOffset;
            v2.Position = vertexQuad.TopRight + shadowOffset;
            v3.Position = vertexQuad.TopLeft + shadowOffset;

            if (shadowColour.HasSingleColour)
            {
                var c = shadowColour.TopLeft.SRGB;
                v0.Colour = c;
                v1.Colour = c;
                v2.Colour = c;
                v3.Colour = c;
            }
            else
            {
                v0.Colour = shadowColour.BottomLeft.SRGB;
                v1.Colour = shadowColour.BottomRight.SRGB;
                v2.Colour = shadowColour.TopRight.SRGB;
                v3.Colour = shadowColour.TopLeft.SRGB;
            }

            addQuadToBatch(batch, in v0, in v1, in v2, in v3);

            // Foreground quad
            v0.Position = vertexQuad.BottomLeft;
            v1.Position = vertexQuad.BottomRight;
            v2.Position = vertexQuad.TopRight;
            v3.Position = vertexQuad.TopLeft;

            if (drawColour.HasSingleColour)
            {
                var c = drawColour.TopLeft.SRGB;
                v0.Colour = c;
                v1.Colour = c;
                v2.Colour = c;
                v3.Colour = c;
            }
            else
            {
                v0.Colour = drawColour.BottomLeft.SRGB;
                v1.Colour = drawColour.BottomRight.SRGB;
                v2.Colour = drawColour.TopRight.SRGB;
                v3.Colour = drawColour.TopLeft.SRGB;
            }

            addQuadToBatch(batch, in v0, in v1, in v2, in v3);

            long area = (long)vertexQuad.Area;

            if (area > 0)
                FrameStatistics.Add(StatisticsCounterType.Pixels, area * 2);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static IVertexBatch<TexturedVertex2D>? resolveTargetBatch(IRenderer renderer, IVertexBatch<TexturedVertex2D>? explicitBatch, Action<TexturedVertex2D>? vertexAction)
        {
            if (explicitBatch != null)
                return explicitBatch;

            if (vertexAction == null)
                return renderer.DefaultQuadBatch;

            if (vertexAction.Target is IVertexBatch<TexturedVertex2D> actionBatch && ReferenceEquals(vertexAction, actionBatch.AddAction))
                return actionBatch;

            return null;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void addQuadToBatch(IVertexBatch<TexturedVertex2D> batch, in TexturedVertex2D v0, in TexturedVertex2D v1, in TexturedVertex2D v2, in TexturedVertex2D v3)
        {
            if (batch is IQuadVertexBatch<TexturedVertex2D> quadBatch)
            {
                quadBatch.AddQuad(in v0, in v1, in v2, in v3);
                return;
            }

            batch.Add(v0);
            batch.Add(v1);
            batch.Add(v2);
            batch.Add(v3);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void prepareTextureRects(IRenderer renderer, Texture texture, RectangleF? textureRect, Vector2? inflationPercentage, RectangleF? textureCoords,
                                                out RectangleF texRect, out RectangleF inflatedCoordRect, out Vector2 inflationAmount)
        {
            RectangleF baseTexRect = texture.GetTextureRect(textureRect);
            texRect = baseTexRect;

            bool hasInflation = inflationPercentage.HasValue && (inflationPercentage.Value.X != 0 || inflationPercentage.Value.Y != 0);
            inflationAmount = hasInflation
                ? new Vector2(inflationPercentage!.Value.X * texRect.Width, inflationPercentage.Value.Y * texRect.Height)
                : Vector2.Zero;

            // If clamp to edge is active, allow the texture coordinates to penetrate by half the repeated atlas margin width
            if (renderer.CurrentWrapModeS == WrapMode.ClampToEdge || renderer.CurrentWrapModeT == WrapMode.ClampToEdge)
            {
                Vector2 inflationVector = Vector2.Zero;

                const int mipmap_padding_requirement = (1 << IRenderer.MAX_MIPMAP_LEVELS) / 2;

                if (renderer.CurrentWrapModeS == WrapMode.ClampToEdge)
                    inflationVector.X = mipmap_padding_requirement / (float)texture.Width;
                if (renderer.CurrentWrapModeT == WrapMode.ClampToEdge)
                    inflationVector.Y = mipmap_padding_requirement / (float)texture.Height;

                texRect = texRect.Inflate(inflationVector);
            }

            RectangleF coordRect = textureCoords.HasValue ? texture.GetTextureRect(textureCoords) : baseTexRect;
            inflatedCoordRect = hasInflation ? coordRect.Inflate(inflationAmount) : coordRect;
        }

        /// <summary>
        /// Clips a <see cref="IConvexPolygon"/> to the current masking area and draws the resulting triangles to the screen using the specified texture.
        /// </summary>
        /// <param name="renderer">The renderer to draw the texture with.</param>
        /// <param name="polygon">The polygon to draw.</param>
        /// <param name="texture">The texture to fill the triangle with.</param>
        /// <param name="textureRect">The texture rectangle.</param>
        /// <param name="drawColour">The vertex colour.</param>
        /// <param name="vertexAction">An action that adds vertices to a <see cref="IVertexBatch{T}"/>.</param>
        /// <param name="inflationPercentage">The percentage amount that <paramref name="textureRect"/> should be inflated.</param>
        /// <param name="textureCoords">The texture coordinates of the polygon's vertices (translated from the corresponding quad's rectangle).</param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void DrawClipped<T>(this IRenderer renderer, ref T polygon, Texture texture, ColourInfo drawColour, RectangleF? textureRect = null, Action<TexturedVertex2D>? vertexAction = null,
                                          Vector2? inflationPercentage = null, RectangleF? textureCoords = null)
            where T : IConvexPolygon
        {
            var maskingQuad = renderer.CurrentMaskingInfo.ConservativeScreenSpaceQuad;

            var clipper = new ConvexPolygonClipper<Quad, T>(ref maskingQuad, ref polygon);
            Span<Vector2> buffer = stackalloc Vector2[clipper.GetClipBufferSize()];
            Span<Vector2> clippedRegion = clipper.Clip(buffer);

            for (int i = 2; i < clippedRegion.Length; i++)
                renderer.DrawTriangle(texture, new Triangle(clippedRegion[0], clippedRegion[i - 1], clippedRegion[i]), drawColour, textureRect, vertexAction, inflationPercentage, textureCoords);
        }

        /// <summary>
        /// Draws a <see cref="GLFrameBuffer"/> to the screen.
        /// </summary>
        /// <param name="renderer">The renderer to draw the framebuffer with.</param>
        /// <param name="frameBuffer">The <see cref="GLFrameBuffer"/> to draw.</param>
        /// <param name="vertexQuad">The destination vertices.</param>
        /// <param name="drawColour">The colour to draw the <paramref name="frameBuffer"/> with.</param>
        /// <param name="vertexAction">An action that adds vertices to a <see cref="IVertexBatch{T}"/>.</param>
        /// <param name="inflationPercentage">The percentage amount that the frame buffer area  should be inflated.</param>
        /// <param name="blendRangeOverride">The range over which the edges of the frame buffer should be blended.</param>
        public static void DrawFrameBuffer(this IRenderer renderer, IFrameBuffer frameBuffer, Quad vertexQuad, ColourInfo drawColour, Action<TexturedVertex2D>? vertexAction = null,
                                           Vector2? inflationPercentage = null, Vector2? blendRangeOverride = null)
        {
            renderer.DrawQuad(frameBuffer.Texture, vertexQuad, drawColour, null, vertexAction, inflationPercentage, blendRangeOverride);
        }

        /// <summary>
        /// Applies a new orthographic projection rectangle.
        /// </summary>
        /// <remarks>
        /// After usage, restore the last state with <see cref="PopOrtho"/> or <see cref="IRenderer.PopProjectionMatrix"/>.
        /// </remarks>
        /// <param name="renderer">The renderer.</param>
        /// <param name="ortho">The rectangle to create the orthographic projection from.</param>
        public static void PushOrtho(this IRenderer renderer, RectangleF ortho)
        {
            renderer.PushProjectionMatrix(Matrix4.CreateOrthographicOffCenter(ortho.Left, ortho.Right, ortho.Bottom, ortho.Top, -1, 1));
        }

        /// <summary>
        /// Restores the last projection rectangle.
        /// </summary>
        /// <param name="renderer">The renderer.</param>
        public static void PopOrtho(this IRenderer renderer) => renderer.PopProjectionMatrix();

        /// <summary>
        /// Applies a new projection matrix so that all drawn vertices are transformed by <paramref name="matrix"/>. This also affects masking.
        /// </summary>
        /// <remarks>
        /// After usage, restore the last state with <see cref="PopLocalMatrix"/>.
        /// </remarks>
        /// <param name="renderer">The renderer.</param>
        /// <param name="matrix">The matrix.</param>
        public static void PushLocalMatrix(this IRenderer renderer, Matrix4 matrix)
        {
            var currentMasking = renderer.CurrentMaskingInfo;
            // normally toMaskingSpace is fed vertices already in screen space coordinates,
            // but since we are modifying the matrix the vertices are in local space
            currentMasking.ToMaskingSpace = new Matrix3(matrix) * currentMasking.ToMaskingSpace;
            renderer.PushMaskingInfo(currentMasking, true);
            renderer.PushProjectionMatrix(matrix * renderer.ProjectionMatrix);
        }

        /// <inheritdoc cref="PushLocalMatrix(IRenderer, Matrix4)"/>
        public static void PushLocalMatrix(this IRenderer renderer, Matrix3 matrix)
        {
            var currentMasking = renderer.CurrentMaskingInfo;
            // normally toMaskingSpace is fed vertices already in screen space coordinates,
            // but since we are modifying the matrix the vertices are in local space
            currentMasking.ToMaskingSpace = matrix * currentMasking.ToMaskingSpace;
            renderer.PushMaskingInfo(currentMasking, true);

            // this makes sure it also works for 3D vertices like the ones path uses
            Matrix4 mat = new Matrix4(matrix);
            mat.Row3.X = mat.Row2.X;
            mat.Row2.X = 0;
            mat.Row3.Y = mat.Row2.Y;
            mat.Row2.Y = 0;
            renderer.PushProjectionMatrix(mat * renderer.ProjectionMatrix);
        }

        /// <summary>
        /// Restores the last projection matrix after a call to <see cref="PushLocalMatrix(IRenderer, Matrix4)"/>.
        /// </summary>
        /// <param name="renderer">The renderer.</param>
        public static void PopLocalMatrix(this IRenderer renderer)
        {
            renderer.PopProjectionMatrix();
            renderer.PopMaskingInfo();
        }
    }
}
