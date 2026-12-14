// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Runtime.CompilerServices;
using osu.Framework.Graphics.Primitives;
using osuTK;

namespace osu.Framework.Extensions.PolygonExtensions
{
    /// <summary>
    /// Todo: Support segment containment and circles.
    /// Todo: Might be overkill, but possibly support convex decomposition?
    /// </summary>
    public static class ConvexPolygonExtensions
    {
        /// <summary>
        /// Fast-path intersection test for two <see cref="Quad"/>s using AABB quick-reject,
        /// exact axis-aligned fast path (0 SAT projections for unrotated UI quads), and zero-stackalloc on-the-fly SAT fallback.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static bool Intersects(this Quad first, Quad second)
        {
            float fMinX = MathF.Min(MathF.Min(first.TopLeft.X, first.TopRight.X), MathF.Min(first.BottomLeft.X, first.BottomRight.X));
            float fMaxX = MathF.Max(MathF.Max(first.TopLeft.X, first.TopRight.X), MathF.Max(first.BottomLeft.X, first.BottomRight.X));
            float sMinX = MathF.Min(MathF.Min(second.TopLeft.X, second.TopRight.X), MathF.Min(second.BottomLeft.X, second.BottomRight.X));
            float sMaxX = MathF.Max(MathF.Max(second.TopLeft.X, second.TopRight.X), MathF.Max(second.BottomLeft.X, second.BottomRight.X));

            if (fMaxX < sMinX || sMaxX < fMinX)
                return false;

            float fMinY = MathF.Min(MathF.Min(first.TopLeft.Y, first.TopRight.Y), MathF.Min(first.BottomLeft.Y, first.BottomRight.Y));
            float fMaxY = MathF.Max(MathF.Max(first.TopLeft.Y, first.TopRight.Y), MathF.Max(first.BottomLeft.Y, first.BottomRight.Y));
            float sMinY = MathF.Min(MathF.Min(second.TopLeft.Y, second.TopRight.Y), MathF.Min(second.BottomLeft.Y, second.BottomRight.Y));
            float sMaxY = MathF.Max(MathF.Max(second.TopLeft.Y, second.TopRight.Y), MathF.Max(second.BottomLeft.Y, second.BottomRight.Y));

            if (fMaxY < sMinY || sMaxY < fMinY)
                return false;

            // If both quads are axis-aligned rectangles, overlapping AABBs is necessary and sufficient.
            if (isAxisAligned(in first) && isAxisAligned(in second))
                return true;

            var firstVertices = first.GetVertices();
            var secondVertices = second.GetVertices();

            return intersectsOnTheFly(firstVertices, firstVertices, secondVertices)
                   && intersectsOnTheFly(secondVertices, firstVertices, secondVertices);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static bool isAxisAligned(in Quad q)
            => (q.TopLeft.X == q.BottomLeft.X && q.TopRight.X == q.BottomRight.X && q.TopLeft.Y == q.TopRight.Y && q.BottomLeft.Y == q.BottomRight.Y)
               || (q.TopLeft.Y == q.BottomLeft.Y && q.TopRight.Y == q.BottomRight.Y && q.TopLeft.X == q.TopRight.X && q.BottomLeft.X == q.BottomRight.X);

        /// <summary>
        /// Determines whether two convex polygons intersect.
        /// </summary>
        /// <param name="first">The first polygon.</param>
        /// <param name="second">The second polygon.</param>
        /// <returns>Whether the two polygons intersect.</returns>
        public static bool Intersects<TPolygon1, TPolygon2>(this TPolygon1 first, TPolygon2 second)
            where TPolygon1 : IConvexPolygon
            where TPolygon2 : IConvexPolygon
        {
            var firstVertices = first.GetVertices();
            var secondVertices = second.GetVertices();

            return intersectsOnTheFly(first.GetAxisVertices(), firstVertices, secondVertices)
                   && intersectsOnTheFly(second.GetAxisVertices(), firstVertices, secondVertices);
        }

        /// <summary>
        /// Computes each edge normal on-the-fly without stackalloc and exits immediately on the first separating axis.
        /// </summary>
        private static bool intersectsOnTheFly(ReadOnlySpan<Vector2> axisVertices, ReadOnlySpan<Vector2> firstVertices, ReadOnlySpan<Vector2> secondVertices)
        {
            int count = axisVertices.Length;

            for (int i = 0; i < count; i++)
            {
                Vector2 v1 = axisVertices[i];
                Vector2 v2 = axisVertices[i == count - 1 ? 0 : i + 1];
                Vector2 axis = new Vector2(-(v2.Y - v1.Y), v2.X - v1.X);

                ProjectionRange firstRange = new ProjectionRange(axis, firstVertices);
                ProjectionRange secondRange = new ProjectionRange(axis, secondVertices);

                if (!firstRange.Overlaps(secondRange))
                    return false;
            }

            return true;
        }
    }
}
