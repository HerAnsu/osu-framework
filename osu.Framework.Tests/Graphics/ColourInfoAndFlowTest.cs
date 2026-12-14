// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System.Linq;
using NUnit.Framework;
using osu.Framework.Allocation;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Colour;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Shapes;
using osu.Framework.Timing;
using osuTK;
using osuTK.Graphics;

namespace osu.Framework.Tests.Graphics
{
    [TestFixture]
    public class ColourInfoAndFlowTest
    {
        [Test]
        public void TestColourInfoSingleAndMultiColourMultiplyAndAlpha()
        {
            ColourInfo red = ColourInfo.SingleColour(new Color4(1f, 0.25f, 0.5f, 0.8f));
            ColourInfo tint = ColourInfo.SingleColour(new Color4(0.5f, 1f, 0.5f, 0.5f));

            Assert.That(red.MinAlpha, Is.EqualTo(0.8f).Within(1e-6f));
            Assert.That(red.MaxAlpha, Is.EqualTo(0.8f).Within(1e-6f));

            ColourInfo product = ColourInfo.Multiply(red, tint);
            Assert.That(product.HasSingleColour, Is.True);
            Assert.That(product.TopLeft, Is.EqualTo(red.TopLeft * tint.TopLeft));
            Assert.That(product.BottomRight, Is.EqualTo(product.TopLeft));

            ColourInfo gradient = ColourInfo.GradientHorizontal(new Color4(1f, 1f, 1f, 0.2f), new Color4(1f, 1f, 1f, 0.9f));
            Assert.That(gradient.HasSingleColour, Is.False);
            Assert.That(gradient.MinAlpha, Is.EqualTo(0.2f).Within(1e-6f));
            Assert.That(gradient.MaxAlpha, Is.EqualTo(0.9f).Within(1e-6f));

            ColourInfo mixedProduct = ColourInfo.Multiply(gradient, tint);
            Assert.That(mixedProduct.HasSingleColour, Is.False);
            Assert.That(mixedProduct.TopLeft, Is.EqualTo(gradient.TopLeft * tint.TopLeft));
            Assert.That(mixedProduct.TopRight, Is.EqualTo(gradient.TopRight * tint.TopRight));
        }

        [Test]
        public void TestFillFlowContainerOrderingAndSetLayoutPosition()
        {
            var a = new Container { Size = new Vector2(10, 10) };
            var b = new Container { Size = new Vector2(10, 10) };
            var c = new Container { Size = new Vector2(10, 10) };

            var flow = new FillFlowContainer
            {
                AutoSizeAxes = Axes.Both,
                Direction = FillDirection.Horizontal,
                Children = new Drawable[] { a, b, c },
            };

            flow.Load(new FramedClock(new ManualClock()), new DependencyContainer());
            flow.UpdateSubTree();

            // Default order matches insertion (ChildID) order without custom layout positions.
            Assert.That(flow.FlowingChildren.ToArray(), Is.EqualTo(new Drawable[] { a, b, c }));
            Assert.That(a.X, Is.EqualTo(0f));
            Assert.That(b.X, Is.EqualTo(10f));
            Assert.That(c.X, Is.EqualTo(20f));

            // Reorder via SetLayoutPosition: c (-1), a (0), b (2).
            flow.SetLayoutPosition(c, -1f);
            flow.SetLayoutPosition(b, 2f);
            flow.UpdateSubTree();
            Assert.That(flow.FlowingChildren.ToArray(), Is.EqualTo(new Drawable[] { c, a, b }));
            Assert.That(c.X, Is.EqualTo(0f));
            Assert.That(a.X, Is.EqualTo(10f));
            Assert.That(b.X, Is.EqualTo(20f));

            // Setting same position is a no-op and preserves ordering.
            flow.SetLayoutPosition(b, 2f);
            Assert.That(flow.FlowingChildren.ToArray(), Is.EqualTo(new Drawable[] { c, a, b }));

            // Ties break by ChildID: a and b both at 2 -> a before b.
            flow.SetLayoutPosition(a, 2f);
            flow.UpdateSubTree();
            Assert.That(flow.FlowingChildren.ToArray(), Is.EqualTo(new Drawable[] { c, a, b }));
        }
    }
}
