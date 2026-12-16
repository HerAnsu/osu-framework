// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Runtime.CompilerServices;
using osuTK;

namespace osu.Framework.Extensions.MatrixExtensions
{
    public static class MatrixExtensions
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void TranslateFromLeft(ref Matrix3 m, Vector2 v)
        {
            m.M31 += m.M11 * v.X + m.M21 * v.Y;
            m.M32 += m.M12 * v.X + m.M22 * v.Y;
            m.M33 += m.M13 * v.X + m.M23 * v.Y;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void TranslateFromRight(ref Matrix3 m, Vector2 v)
        {
            if (m.M13 == 0f && m.M23 == 0f && m.M33 == 1f)
            {
                m.M31 += v.X;
                m.M32 += v.Y;
                return;
            }

            //m.Column0 += m.Column2 * v.X;
            m.M11 += m.M13 * v.X;
            m.M21 += m.M23 * v.X;
            m.M31 += m.M33 * v.X;

            //m.Column1 += m.Column2 * v.Y;
            m.M12 += m.M13 * v.Y;
            m.M22 += m.M23 * v.Y;
            m.M32 += m.M33 * v.Y;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void RotateFromLeft(ref Matrix3 m, float radians)
        {
            (float sin, float cos) = MathF.SinCos(radians);
            RotateFromLeft(ref m, sin, cos);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static void RotateFromLeft(ref Matrix3 m, float sin, float cos)
        {
            Vector3 row0 = m.Row0 * cos + m.Row1 * sin;
            m.Row1 = m.Row1 * cos - m.Row0 * sin;
            m.Row0 = row0;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void RotateFromRight(ref Matrix3 m, float radians)
        {
            (float sin, float cos) = MathF.SinCos(radians);
            RotateFromRight(ref m, sin, cos);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static void RotateFromRight(ref Matrix3 m, float sin, float cos)
        {
            //Vector3 column0 = m.Column0 * cos + m.Column1 * sin;
            float m11 = m.M11 * cos - m.M12 * sin;
            float m21 = m.M21 * cos - m.M22 * sin;
            float m31 = m.M31 * cos - m.M32 * sin;

            //m.Column1 = m.Column1 * cos - m.Column0 * sin;
            m.M12 = m.M12 * cos + m.M11 * sin;
            m.M22 = m.M22 * cos + m.M21 * sin;
            m.M32 = m.M32 * cos + m.M31 * sin;

            //m.Column0 = row0;
            m.M11 = m11;
            m.M21 = m21;
            m.M31 = m31;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void ScaleFromLeft(ref Matrix3 m, Vector2 v)
        {
            m.Row0 *= v.X;
            m.Row1 *= v.Y;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void ScaleFromRight(ref Matrix3 m, Vector2 v)
        {
            //m.Column0 *= v.X;
            m.M11 *= v.X;
            m.M21 *= v.X;
            m.M31 *= v.X;

            //m.Column1 *= v.Y;
            m.M12 *= v.Y;
            m.M22 *= v.Y;
            m.M32 *= v.Y;
        }

        /// <summary>
        /// Apply shearing in X and Y direction from the left hand side.
        /// Since shearing is non-commutative it is important to note that we
        /// first shear in the X direction, and then in the Y direction.
        /// </summary>
        /// <param name="m">The matrix to apply the shearing operation to.</param>
        /// <param name="v">The X and Y amounts of shearing.</param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void ShearFromLeft(ref Matrix3 m, Vector2 v)
        {
            Vector3 row0 = m.Row0 + m.Row1 * v.Y + m.Row0 * v.X * v.Y;
            m.Row1 += m.Row0 * v.X;
            m.Row0 = row0;
        }

        /// <summary>
        /// Apply shearing in X and Y direction from the right hand side.
        /// Since shearing is non-commutative it is important to note that we
        /// first shear in the Y direction, and then in the X direction.
        /// </summary>
        /// <param name="m">The matrix to apply the shearing operation to.</param>
        /// <param name="v">The X and Y amounts of shearing.</param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void ShearFromRight(ref Matrix3 m, Vector2 v)
        {
            float xy = v.X * v.Y;

            //m.Column0 += m.Column1 * v.X;
            float m11 = m.M11 + m.M12 * v.X;
            float m21 = m.M21 + m.M22 * v.X;
            float m31 = m.M31 + m.M32 * v.X;

            //m.Column1 += m.Column0 * v.Y + m.Column1 * xy;
            m.M12 += m.M11 * v.Y + m.M12 * xy;
            m.M22 += m.M21 * v.Y + m.M22 * xy;
            m.M32 += m.M31 * v.Y + m.M32 * xy;

            m.M11 = m11;
            m.M21 = m21;
            m.M31 = m31;
        }

        public static void FastInvert(ref Matrix3 value)
        {
            // Fast path for 2D affine transforms (99.9%+ of matrices in 2D rendering): 10 multiplies instead of 33.
            if (value.M13 == 0f && value.M23 == 0f && value.M33 == 1f)
            {
                float m11 = value.M11, m12 = value.M12;
                float m21 = value.M21, m22 = value.M22;
                float m31 = value.M31, m32 = value.M32;

                float affineDet = m11 * m22 - m12 * m21;

                if (affineDet == 0f)
                {
                    value = Matrix3.Zero;
                    return;
                }

                float invDet = 1f / affineDet;

                value.M11 = m22 * invDet;
                value.M12 = -m12 * invDet;
                value.M21 = -m21 * invDet;
                value.M22 = m11 * invDet;
                value.M31 = (m21 * m32 - m22 * m31) * invDet;
                value.M32 = (m12 * m31 - m11 * m32) * invDet;
                return;
            }

            float d11 = value.M22 * value.M33 - value.M23 * value.M32;
            float d12 = value.M21 * value.M33 - value.M23 * value.M31;
            float d13 = value.M21 * value.M32 - value.M22 * value.M31;

            float det = value.M11 * d11 - value.M12 * d12 + value.M13 * d13;

            if (det == 0.0f)
            {
                value = Matrix3.Zero;
                return;
            }

            det = 1f / det;

            float d21 = value.M12 * value.M33 - value.M13 * value.M32;
            float d22 = value.M11 * value.M33 - value.M13 * value.M31;
            float d23 = value.M11 * value.M32 - value.M12 * value.M31;

            float d31 = value.M12 * value.M23 - value.M13 * value.M22;
            float d32 = value.M11 * value.M23 - value.M13 * value.M21;
            float d33 = value.M11 * value.M22 - value.M12 * value.M21;

            value.M11 = +d11 * det;
            value.M12 = -d21 * det;
            value.M13 = +d31 * det;
            value.M21 = -d12 * det;
            value.M22 = +d22 * det;
            value.M23 = -d32 * det;
            value.M31 = +d13 * det;
            value.M32 = -d23 * det;
            value.M33 = +d33 * det;
        }
    }
}
