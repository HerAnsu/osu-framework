// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using NUnit.Framework;
using osu.Framework.Graphics.Primitives;
using osuTK;

namespace osu.Framework.Tests.Primitives
{
    [TestFixture]
    public class RectangleFTest
    {
        [Test]
        public void TestDistanceExponentiatedInnerPointAndExponents()
        {
            var rect = new RectangleF(10, 20, 100, 50);

            // Points inside the rectangle always have zero distance regardless of exponent.
            Assert.That(rect.DistanceExponentiated(new Vector2(50, 40), 2f), Is.EqualTo(0f));
            Assert.That(rect.DistanceExponentiated(new Vector2(50, 40), 4.5f), Is.EqualTo(0f));
            Assert.That(rect.DistanceExponentiated(new Vector2(10, 20), 2f), Is.EqualTo(0f));

            // Single-axis distance outside the rectangle.
            Assert.That(rect.DistanceExponentiated(new Vector2(5, 40), 2f), Is.EqualTo(25f));
            Assert.That(rect.DistanceExponentiated(new Vector2(5, 40), 3f), Is.EqualTo(125f));

            // Diagonal corner outside matches DistanceSquared at exponent == 2 and MathF.Pow for arbitrary exponent.
            var diagonal = new Vector2(113, 74); // dx = 3, dy = 4
            Assert.That(rect.DistanceExponentiated(diagonal, 2f), Is.EqualTo(rect.DistanceSquared(diagonal)));
            Assert.That(rect.DistanceExponentiated(diagonal, 2f), Is.EqualTo(25f));
            Assert.That(rect.DistanceExponentiated(diagonal, 3.5f), Is.EqualTo(MathF.Pow(3f, 3.5f) + MathF.Pow(4f, 3.5f)).Within(0.01f));
        }
    }
}
