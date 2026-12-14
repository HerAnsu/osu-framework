// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using osuTK;

namespace osu.Framework.Utils
{
    public readonly struct CircularArcProperties
    {
        public readonly bool IsValid;
        public readonly double ThetaStart;
        public readonly double ThetaRange;
        public readonly double Direction;
        public readonly float Radius;
        public readonly Vector2 Centre;

        public double ThetaEnd => ThetaStart + ThetaRange * Direction;

        public CircularArcProperties(double thetaStart, double thetaRange, double direction, float radius, Vector2 centre)
        {
            IsValid = true;
            ThetaStart = thetaStart;
            ThetaRange = thetaRange;
            Direction = direction;
            Radius = radius;
            Centre = centre;
        }

        /// <summary>
        /// Computes various properties that can be used to approximate the circular arc.
        /// </summary>
        /// <param name="controlPoints">Three distinct points on the arc.</param>
        public CircularArcProperties(ReadOnlySpan<Vector2> controlPoints)
        {
            Vector2 a = controlPoints[0];
            Vector2 b = controlPoints[1];
            Vector2 c = controlPoints[2];

            float abX = b.X - a.X;
            float abY = b.Y - a.Y;
            float acX = c.X - a.X;
            float acY = c.Y - a.Y;

            // If we have a degenerate triangle where a side-length is almost zero, then give up and fallback to a more numerically stable method.
            float cross = abY * acX - abX * acY;
            if (Precision.AlmostEquals(0, cross))
            {
                IsValid = false;
                ThetaStart = 0;
                ThetaRange = 0;
                Direction = 0;
                Radius = 0;
                Centre = default;
                return;
            }

            // See: https://en.wikipedia.org/wiki/Circumscribed_circle#Cartesian_coordinates_2
            float bcY = b.Y - c.Y;
            float cbX = c.X - b.X;

            float invD = 1f / (2f * (a.X * bcY + b.X * acY - c.X * abY));
            float aSq = a.LengthSquared;
            float bSq = b.LengthSquared;
            float cSq = c.LengthSquared;

            Centre = new Vector2(
                (aSq * bcY + bSq * acY - cSq * abY) * invD,
                (aSq * cbX - bSq * acX + cSq * abX) * invD);

            Vector2 dA = a - Centre;
            Vector2 dC = c - Centre;

            Radius = dA.Length;

            ThetaStart = Math.Atan2(dA.Y, dA.X);
            double thetaEnd = Math.Atan2(dC.Y, dC.X);

            if (thetaEnd < ThetaStart)
                thetaEnd += 2 * Math.PI;

            Direction = 1;
            ThetaRange = thetaEnd - ThetaStart;

            // Decide in which direction to draw the circle, depending on which side of
            // AC B lies (orthoAtoC = (acY, -acX), dot with (abX, abY) = acY * abX - acX * abY = -cross).
            if (-cross < 0)
            {
                Direction = -Direction;
                ThetaRange = 2 * Math.PI - ThetaRange;
            }

            IsValid = true;
        }
    }
}
