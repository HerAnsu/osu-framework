// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Runtime.CompilerServices;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Primitives;
using osuTK;

namespace osu.Framework.Utils
{
    public readonly ref struct ConvexPolygonClipper<TClip, TSubject>
        where TClip : IConvexPolygon
        where TSubject : IConvexPolygon
    {
        private readonly TClip clipPolygon;
        private readonly TSubject subjectPolygon;

        public ConvexPolygonClipper(ref TClip clipPolygon, ref TSubject subjectPolygon)
        {
            this.clipPolygon = clipPolygon;
            this.subjectPolygon = subjectPolygon;
        }

        public ConvexPolygonClipper(TClip clipPolygon, TSubject subjectPolygon)
        {
            this.clipPolygon = clipPolygon;
            this.subjectPolygon = subjectPolygon;
        }

        /// <summary>
        /// Determines the minimum buffer size required to clip the two polygons.
        /// </summary>
        /// <returns>The minimum buffer size required for <see cref="clipPolygon"/> to clip <see cref="subjectPolygon"/>.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public int GetClipBufferSize()
        {
            // Assume every line can intersect every other line.
            // This clipper cannot handle concavity, however this allows for edge cases to be handled gracefully.
            return subjectPolygon.GetVertices().Length * clipPolygon.GetVertices().Length;
        }

        /// <summary>
        /// Clips <see cref="subjectPolygon"/> by <see cref="clipPolygon"/>.
        /// </summary>
        /// <returns>A clockwise-ordered set of vertices representing the result of clipping <see cref="subjectPolygon"/> by <see cref="clipPolygon"/>.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public Span<Vector2> Clip() => Clip(new Vector2[GetClipBufferSize()]);

        /// <summary>
        /// Clips <see cref="subjectPolygon"/> by <see cref="clipPolygon"/> using an intermediate buffer.
        /// </summary>
        /// <param name="buffer">The buffer to contain the clipped vertices. Must have a length of <see cref="GetClipBufferSize"/>.</param>
        /// <returns>A clockwise-ordered set of vertices representing the result of clipping <see cref="subjectPolygon"/> by <see cref="clipPolygon"/>.</returns>
        public Span<Vector2> Clip(Span<Vector2> buffer)
        {
            if (buffer.Length < GetClipBufferSize())
            {
                throw new ArgumentException($"Clip buffer must have a length of {GetClipBufferSize()}, but was {buffer.Length}."
                                            + "Use GetClipBufferSize() to calculate the size of the buffer.", nameof(buffer));
            }

            ReadOnlySpan<Vector2> origSubjectVertices = subjectPolygon.GetVertices();
            if (origSubjectVertices.Length == 0)
                return Span<Vector2>.Empty;

            ReadOnlySpan<Vector2> origClipVertices = clipPolygon.GetVertices();
            if (origClipVertices.Length == 0)
                return Span<Vector2>.Empty;

            // Add the subject vertices to the buffer and immediately normalise them
            Span<Vector2> subjectVertices = getNormalised(origSubjectVertices, buffer.Slice(0, origSubjectVertices.Length), true);

            // Since the clip vertices aren't modified, we can use them as they are if they are normalised
            // However if they are not normalised, then we must add them to the buffer and normalise them there
            bool clipNormalised = Vector2Extensions.GetOrientation(origClipVertices) >= 0;
            Span<Vector2> clipBuffer = clipNormalised ? null : stackalloc Vector2[origClipVertices.Length];
            ReadOnlySpan<Vector2> clipVertices = clipNormalised
                ? origClipVertices
                : getNormalised(origClipVertices, clipBuffer, false);

            // Number of vertices in the active buffer that need to be tested against.
            // Ping-pong between buffer and a single stackalloc scratch span to avoid per-edge stackalloc and full-buffer CopyTo.
            int inputCount = subjectVertices.Length;
            int validClipEdges = 0;

            Span<Vector2> scratch = stackalloc Vector2[buffer.Length];
            bool dataInScratch = false;

            // Process the clip edge connecting the last vertex to the first vertex
            if (processClipEdge(clipVertices[^1], clipVertices[0], buffer, scratch, ref inputCount, ref validClipEdges))
                dataInScratch = true;

            // Process all other edges
            for (int c = 1; c < clipVertices.Length; c++)
            {
                if (inputCount == 0)
                    break;

                bool swapped = dataInScratch
                    ? processClipEdge(clipVertices[c - 1], clipVertices[c], scratch, buffer, ref inputCount, ref validClipEdges)
                    : processClipEdge(clipVertices[c - 1], clipVertices[c], buffer, scratch, ref inputCount, ref validClipEdges);

                if (swapped)
                    dataInScratch = !dataInScratch;
            }

            if (validClipEdges < 3 || inputCount == 0)
                return Span<Vector2>.Empty;

            // If an odd number of valid clip edges ran, copy the final result back into the caller's buffer.
            if (dataInScratch)
                scratch.Slice(0, inputCount).CopyTo(buffer);

            return buffer.Slice(0, inputCount);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static bool processClipEdge(Vector2 clipStart, Vector2 clipEnd, ReadOnlySpan<Vector2> inputVertices, Span<Vector2> outputVertices, ref int count, ref int validClipEdges)
        {
            if (clipEnd == clipStart)
                return false;

            validClipEdges++;

            float clipDirX = clipEnd.X - clipStart.X;
            float clipDirY = clipEnd.Y - clipStart.Y;
            float clipStartX = clipStart.X;
            float clipStartY = clipStart.Y;

            int outputCount = 0;

            Vector2 prev = inputVertices[count - 1];
            float prevDist = clipDirX * (prev.Y - clipStartY) - clipDirY * (prev.X - clipStartX);
            bool prevInside = prevDist < 0;

            for (int i = 0; i < count; i++)
            {
                Vector2 curr = inputVertices[i];
                float currDist = clipDirX * (curr.Y - clipStartY) - clipDirY * (curr.X - clipStartX);
                bool currInside = currDist < 0;

                if (currInside)
                {
                    if (!prevInside)
                    {
                        float denom = prevDist - currDist;
                        float u = denom != 0 ? prevDist / denom : 0f;
                        outputVertices[outputCount++] = new Vector2(prev.X + (curr.X - prev.X) * u, prev.Y + (curr.Y - prev.Y) * u);
                    }

                    outputVertices[outputCount++] = curr;
                }
                else if (prevInside)
                {
                    float denom = prevDist - currDist;
                    float u = denom != 0 ? prevDist / denom : 0f;
                    outputVertices[outputCount++] = new Vector2(prev.X + (curr.X - prev.X) * u, prev.Y + (curr.Y - prev.Y) * u);
                }

                prev = curr;
                prevDist = currDist;
                prevInside = currInside;
            }

            count = outputCount;
            return true;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private Span<Vector2> getNormalised(in ReadOnlySpan<Vector2> original, in Span<Vector2> bufferSlice, bool verify)
        {
            original.CopyTo(bufferSlice);

            if (!verify || Vector2Extensions.GetOrientation(original) < 0)
                bufferSlice.Reverse();

            return bufferSlice;
        }
    }
}
