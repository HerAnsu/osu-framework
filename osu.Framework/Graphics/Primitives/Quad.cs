// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using osuTK;
using osu.Framework.Utils;

namespace osu.Framework.Graphics.Primitives
{
    [StructLayout(LayoutKind.Sequential)]
    public readonly struct Quad : IConvexPolygon, IEquatable<Quad>
    {
        // Note: Do not change the order of vertices. They are ordered in screen-space counter-clockwise fashion.
        // See: IPolygon.GetVertices()
        public readonly Vector2 TopLeft;
        public readonly Vector2 BottomLeft;
        public readonly Vector2 BottomRight;
        public readonly Vector2 TopRight;

        public Quad(Vector2 topLeft, Vector2 topRight, Vector2 bottomLeft, Vector2 bottomRight)
        {
            TopLeft = topLeft;
            TopRight = topRight;
            BottomLeft = bottomLeft;
            BottomRight = bottomRight;
        }

        public Quad(float x, float y, float width, float height)
            : this()
        {
            TopLeft = new Vector2(x, y);
            TopRight = new Vector2(x + width, y);
            BottomLeft = new Vector2(x, y + height);
            BottomRight = new Vector2(x + width, y + height);
        }

        public static implicit operator Quad(RectangleI r) => FromRectangle(r);
        public static implicit operator Quad(RectangleF r) => FromRectangle(r);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static Quad FromRectangle(RectangleF rectangle) =>
            new Quad(new Vector2(rectangle.Left, rectangle.Top),
                new Vector2(rectangle.Right, rectangle.Top),
                new Vector2(rectangle.Left, rectangle.Bottom),
                new Vector2(rectangle.Right, rectangle.Bottom));

        /// <summary>
        /// Constructs a screen-space <see cref="Quad"/> by transforming an axis-aligned <see cref="RectangleF"/> with an affine <see cref="Matrix3"/>,
        /// reusing shared X/Y products across corner pairs.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static Quad FromRectangle(RectangleF rectangle, in Matrix3 m)
        {
            float left = rectangle.Left;
            float right = rectangle.Right;
            float top = rectangle.Top;
            float bottom = rectangle.Bottom;

            float m11 = m.Row0.X, m12 = m.Row0.Y;
            float m21 = m.Row1.X, m22 = m.Row1.Y;
            float m31 = m.Row2.X, m32 = m.Row2.Y;

            float lx = m11 * left + m31;
            float ly = m12 * left + m32;
            float rx = m11 * right + m31;
            float ry = m12 * right + m32;

            float tx = m21 * top;
            float ty = m22 * top;
            float bx = m21 * bottom;
            float by = m22 * bottom;

            return new Quad(
                new Vector2(lx + tx, ly + ty),
                new Vector2(rx + tx, ry + ty),
                new Vector2(lx + bx, ly + by),
                new Vector2(rx + bx, ry + by));
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static Quad operator *(Quad r, Matrix3 m)
        {
            float m11 = m.Row0.X, m12 = m.Row0.Y;
            float m21 = m.Row1.X, m22 = m.Row1.Y;
            float m31 = m.Row2.X, m32 = m.Row2.Y;

            return new Quad(
                new Vector2(m11 * r.TopLeft.X + m21 * r.TopLeft.Y + m31, m12 * r.TopLeft.X + m22 * r.TopLeft.Y + m32),
                new Vector2(m11 * r.TopRight.X + m21 * r.TopRight.Y + m31, m12 * r.TopRight.X + m22 * r.TopRight.Y + m32),
                new Vector2(m11 * r.BottomLeft.X + m21 * r.BottomLeft.Y + m31, m12 * r.BottomLeft.X + m22 * r.BottomLeft.Y + m32),
                new Vector2(m11 * r.BottomRight.X + m21 * r.BottomRight.Y + m31, m12 * r.BottomRight.X + m22 * r.BottomRight.Y + m32));
        }

        public Matrix2 BasisTransform
        {
            get
            {
                Vector2 row0 = TopRight - TopLeft;
                Vector2 row1 = BottomLeft - TopLeft;

                if (row0 != Vector2.Zero)
                    row0 /= row0.LengthSquared;

                if (row1 != Vector2.Zero)
                    row1 /= row1.LengthSquared;

                return new Matrix2(
                    row0.X, row0.Y,
                    row1.X, row1.Y);
            }
        }

        public Vector2 Centre => (TopLeft + TopRight + BottomLeft + BottomRight) / 4;
        public Vector2 Size => new Vector2(Width, Height);

        public float Width => Vector2Extensions.Distance(TopLeft, TopRight);
        public float Height => Vector2Extensions.Distance(TopLeft, BottomLeft);

        public RectangleI AABB
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get
            {
                int xMin = (int)MathF.Floor(MathF.Min(MathF.Min(TopLeft.X, TopRight.X), MathF.Min(BottomLeft.X, BottomRight.X)));
                int yMin = (int)MathF.Floor(MathF.Min(MathF.Min(TopLeft.Y, TopRight.Y), MathF.Min(BottomLeft.Y, BottomRight.Y)));
                int xMax = (int)MathF.Ceiling(MathF.Max(MathF.Max(TopLeft.X, TopRight.X), MathF.Max(BottomLeft.X, BottomRight.X)));
                int yMax = (int)MathF.Ceiling(MathF.Max(MathF.Max(TopLeft.Y, TopRight.Y), MathF.Max(BottomLeft.Y, BottomRight.Y)));

                return new RectangleI(xMin, yMin, xMax - xMin, yMax - yMin);
            }
        }

        public RectangleF AABBFloat
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get
            {
                float xMin = MathF.Min(MathF.Min(TopLeft.X, TopRight.X), MathF.Min(BottomLeft.X, BottomRight.X));
                float yMin = MathF.Min(MathF.Min(TopLeft.Y, TopRight.Y), MathF.Min(BottomLeft.Y, BottomRight.Y));
                float xMax = MathF.Max(MathF.Max(TopLeft.X, TopRight.X), MathF.Max(BottomLeft.X, BottomRight.X));
                float yMax = MathF.Max(MathF.Max(TopLeft.Y, TopRight.Y), MathF.Max(BottomLeft.Y, BottomRight.Y));

                return new RectangleF(xMin, yMin, xMax - xMin, yMax - yMin);
            }
        }

        public ReadOnlySpan<Vector2> GetAxisVertices() => GetVertices();

        public ReadOnlySpan<Vector2> GetVertices() => MemoryMarshal.CreateReadOnlySpan(ref Unsafe.AsRef(in TopLeft), 4);

        /// <summary>
        /// Checks whether <paramref name="pos"/> is inside of this quad.
        /// </summary>
        /// <remarks>
        /// <para>
        /// This method assumes a convex quad. The convexity of the quad is not checked.
        /// Vertices of the quad as returned by <see cref="GetVertices"/> must be arranged either in clockwise or counter-clockwise order.
        /// </para>
        /// <para>
        /// The method works by checking whether the point lies on the same side of all four sides of the quad.
        /// Note that the quad vertices are *not* using the standard Cartesian coordinates, but rather a Y-inverted version of them
        /// (as in higher Y is *down*),
        /// which is why the sign of the perpendicular dot product is opposite to what would be normally expected on the Cartesian plane.
        /// </para>
        /// </remarks>
        public bool Contains(Vector2 pos)
        {
            if (TopLeft == TopRight && TopLeft == BottomLeft)
                return pos == TopLeft;

            // to check if the point is inside the quad, we will calculate on which side of each quad segment the tested point is using the sign of the perp dot product.
            // note that the order in which we walk the segments matters - it must be clockwise or counterclockwise.
            // in theory quads should always be CCW (see note at top of class), but this is not necessarily true after applying negative horizontal or vertical scale.
            // if the signs all match (all positive or negative), then the point is inside of the quad.
            // a zero perp dot anywhere means that the point lies on one of the lines going through one of the quad sides, so zeroes are treated like positive values.

            // we test if two perp dots have matching signs by multiplying them and testing against 0.
            // if the result is positive, both perp dots were nonzero and had matching signs => don't reject point.
            // if the result is zero, one (or both) perp dots was zero, so the point may lie on the quad boundary => don't reject point.
            // if the result is negative, both perp dots were nonzero and had different signs => reject point.

            // note that we don't generally care about overflows there as long as the sign is right.
            // however, NaN values may come from Infinity - Infinity subtractions in `Vector2.PerpDot`.
            // there's not much good left to be done in such cases, so we err on the side of caution and reject points that generate any NaNs on sight.

            float perpDot1 = Vector2.PerpDot(BottomLeft - TopLeft, pos - TopLeft);
            if (float.IsNaN(perpDot1))
                return false;

            float perpDot2 = Vector2.PerpDot(BottomRight - BottomLeft, pos - BottomLeft);
            if (float.IsNaN(perpDot2) || perpDot1 * perpDot2 < 0)
                return false;

            float perpDot3 = Vector2.PerpDot(TopRight - BottomRight, pos - BottomRight);
            if (float.IsNaN(perpDot3) || perpDot1 * perpDot3 < 0 || perpDot2 * perpDot3 < 0)
                return false;

            float perpDot4 = Vector2.PerpDot(TopLeft - TopRight, pos - TopRight);
            if (float.IsNaN(perpDot4) || perpDot1 * perpDot4 < 0 || perpDot2 * perpDot4 < 0 || perpDot3 * perpDot4 < 0)
                return false;

            return true;
        }

        /// <summary>
        /// Computes the area of this <see cref="Quad"/>.
        /// </summary>
        /// <remarks>
        /// If the quad is self-intersecting the area is interpreted as the sum of all positive and negative areas and not the "visible area" enclosed by the <see cref="Quad"/>.
        /// </remarks>
        public float Area => 0.5f * MathF.Abs((BottomRight.X - TopLeft.X) * (TopRight.Y - BottomLeft.Y) - (BottomRight.Y - TopLeft.Y) * (TopRight.X - BottomLeft.X));

        public bool Equals(Quad other) =>
            TopLeft == other.TopLeft &&
            TopRight == other.TopRight &&
            BottomLeft == other.BottomLeft &&
            BottomRight == other.BottomRight;

        public bool AlmostEquals(Quad other) =>
            Precision.AlmostEquals(TopLeft.X, other.TopLeft.X) &&
            Precision.AlmostEquals(TopLeft.Y, other.TopLeft.Y) &&
            Precision.AlmostEquals(TopRight.X, other.TopRight.X) &&
            Precision.AlmostEquals(TopRight.Y, other.TopRight.Y) &&
            Precision.AlmostEquals(BottomLeft.X, other.BottomLeft.X) &&
            Precision.AlmostEquals(BottomLeft.Y, other.BottomLeft.Y) &&
            Precision.AlmostEquals(BottomRight.X, other.BottomRight.X) &&
            Precision.AlmostEquals(BottomRight.Y, other.BottomRight.Y);

        public override string ToString() => $"{TopLeft} {TopRight} {BottomLeft} {BottomRight}";
    }
}
