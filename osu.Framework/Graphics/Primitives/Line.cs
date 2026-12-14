// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Runtime.CompilerServices;
using osu.Framework.Utils;
using osuTK;

namespace osu.Framework.Graphics.Primitives
{
    /// <summary>
    /// Represents a single line segment.
    /// </summary>
    public readonly struct Line
    {
        /// <summary>
        /// Begin point of the line.
        /// </summary>
        public readonly Vector2 StartPoint;

        /// <summary>
        /// End point of the line.
        /// </summary>
        public readonly Vector2 EndPoint;

        /// <summary>
        /// The length of the line.
        /// </summary>
        public float Rho
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get => (EndPoint - StartPoint).Length;
        }

        /// <summary>
        /// The direction of the second point from the first.
        /// </summary>
        public float Theta
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get => MathF.Atan2(EndPoint.Y - StartPoint.Y, EndPoint.X - StartPoint.X);
        }

        /// <summary>
        /// The direction of this <see cref="Line"/>.
        /// </summary>
        public Vector2 Direction
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get => EndPoint - StartPoint;
        }

        /// <summary>
        /// The normalized direction of this <see cref="Line"/>.
        /// </summary>
        public Vector2 DirectionNormalized
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get => Direction.Normalized();
        }

        public Vector2 OrthogonalDirection
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get
            {
                Vector2 dir = DirectionNormalized;
                return new Vector2(-dir.Y, dir.X);
            }
        }

        public Line(Vector2 p1, Vector2 p2)
        {
            StartPoint = p1;
            EndPoint = p2;
        }

        /// <summary>
        /// Computes a position along this line.
        /// </summary>
        /// <param name="t">A parameter representing the position along the line to compute. 0 yields the start point and 1 yields the end point.</param>
        /// <returns>The position along the line.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public Vector2 At(float t) => new Vector2(StartPoint.X + (EndPoint.X - StartPoint.X) * t, StartPoint.Y + (EndPoint.Y - StartPoint.Y) * t);

        /// <summary>
        /// Intersects this line with another.
        /// </summary>
        /// <param name="other">The line to intersect with.</param>
        /// <returns>Whether the two lines intersect and, if so, the distance along this line at which the intersection occurs.
        /// An intersection may occur even if the two lines don't touch, at which point the parameter will be outside the [0, 1] range.
        /// To compute the point of intersection, <see cref="At"/>.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public (bool success, float distance) IntersectWith(in Line other)
        {
            bool success = TryIntersectWith(other, out float distance);
            return (success, distance);
        }

        /// <summary>
        /// Intersects this line with another.
        /// </summary>
        /// <param name="other">The line to intersect with.</param>
        /// <param name="distance">The distance along this line at which the intersection occurs. To compute the point of intersection, <see cref="At"/>.</param>
        /// <returns>Whether the two lines intersect. An intersection may occur even if the two lines don't touch, at which point the parameter will be outside the [0, 1] range.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool TryIntersectWith(in Line other, out float distance)
        {
            var startPoint = other.StartPoint;
            var endPoint = other.EndPoint;

            return TryIntersectWith(ref startPoint, ref endPoint, out distance);
        }

        /// <summary>
        /// Intersects this line with another.
        /// </summary>
        /// <param name="otherStart">The start point of the other line to intersect with.</param>
        /// <param name="otherEnd">The end point of the other line to intersect with.</param>
        /// <param name="distance">The distance along this line at which the intersection occurs. To compute the point of intersection, <see cref="At"/>.</param>
        /// <returns>Whether the two lines intersect. An intersection may occur even if the two lines don't touch, at which point the parameter will be outside the [0, 1] range.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool TryIntersectWith(ref Vector2 otherStart, ref Vector2 otherEnd, out float distance)
        {
            float otherYDist = otherEnd.Y - otherStart.Y;
            float otherXDist = otherEnd.X - otherStart.X;

            float denom = (EndPoint.X - StartPoint.X) * otherYDist - (EndPoint.Y - StartPoint.Y) * otherXDist;

            if (Precision.AlmostEquals(denom, 0))
            {
                distance = 0;
                return false;
            }

            distance = ((otherStart.X - StartPoint.X) * otherYDist - (otherStart.Y - StartPoint.Y) * otherXDist) / denom;
            return true;
        }

        /// <summary>
        /// Distance squared from an arbitrary point p to this line.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public float DistanceSquaredToPoint(Vector2 p)
        {
            float vx = EndPoint.X - StartPoint.X;
            float vy = EndPoint.Y - StartPoint.Y;
            float wx = p.X - StartPoint.X;
            float wy = p.Y - StartPoint.Y;

            float c1 = wx * vx + wy * vy;
            if (c1 <= 0f)
                return wx * wx + wy * wy;

            float c2 = vx * vx + vy * vy;
            if (c2 <= c1)
            {
                float ex = p.X - EndPoint.X;
                float ey = p.Y - EndPoint.Y;
                return ex * ex + ey * ey;
            }

            float b = c1 / c2;
            float dx = wx - b * vx;
            float dy = wy - b * vy;
            return dx * dx + dy * dy;
        }

        /// <summary>
        /// Distance from an arbitrary point to this line.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public float DistanceToPoint(Vector2 p) => MathF.Sqrt(DistanceSquaredToPoint(p));

        /// <summary>
        /// Finds the point closest to the given point on this line.
        /// </summary>
        /// <remarks>
        /// See http://geometryalgorithms.com/Archive/algorithm_0102/algorithm_0102.htm, near the bottom.
        /// </remarks>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public Vector2 ClosestPointTo(Vector2 p)
        {
            Vector2 v = EndPoint - StartPoint; // Vector from line's p1 to p2
            Vector2 w = p - StartPoint; // Vector from line's p1 to p

            // See if p is closer to p1 than to the segment
            float c1 = w.X * v.X + w.Y * v.Y;
            if (c1 <= 0)
                return StartPoint;

            // See if p is closer to p2 than to the segment
            float c2 = v.X * v.X + v.Y * v.Y;
            if (c2 <= c1)
                return EndPoint;

            // p is closest to point pB, between p1 and p2
            float b = c1 / c2;
            return new Vector2(StartPoint.X + b * v.X, StartPoint.Y + b * v.Y);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public Matrix4 WorldMatrix() => createMatrixAt(StartPoint);

        /// <summary>
        /// It's the end of the world as we know it
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public Matrix4 EndWorldMatrix() => createMatrixAt(EndPoint);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private Matrix4 createMatrixAt(Vector2 translation)
        {
            float dx = EndPoint.X - StartPoint.X;
            float dy = EndPoint.Y - StartPoint.Y;
            float lenSq = dx * dx + dy * dy;

            float cos = 1f;
            float sin = 0f;

            if (lenSq > 0f)
            {
                float invLen = 1f / MathF.Sqrt(lenSq);
                cos = dx * invLen;
                sin = dy * invLen;
            }

            return new Matrix4(
                cos, sin, 0f, 0f,
                -sin, cos, 0f, 0f,
                0f, 0f, 1f, 0f,
                translation.X, translation.Y, 0f, 1f
            );
        }

        public override string ToString() => $"{StartPoint} -> {EndPoint}";
    }
}
