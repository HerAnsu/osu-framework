// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using NUnit.Framework;
using osu.Framework.Graphics.Primitives;
using osu.Framework.Graphics.Rendering.Dummy;
using osu.Framework.Graphics.Textures;

namespace osu.Framework.Tests.Graphics
{
    [TestFixture]
    public class TextureRectTest
    {
        [Test]
        public void TestTextureAndTextureRegionGetTextureRectCachingAndSubArea()
        {
            var renderer = new DummyRenderer();
            var parent = renderer.CreateTexture(512, 256);
            parent.ScaleAdjust = 2f;

            Assert.That(parent.GetTextureRect(), Is.EqualTo(new RectangleF(0, 0, 1, 1)));
            Assert.That(parent.GetTextureRect(new RectangleF(64, 32, 128, 64)), Is.EqualTo(new RectangleF(0.25f, 0.25f, 0.5f, 0.5f)));

            var region = new TextureRegion(parent, new RectangleI(128, 64, 256, 128), WrapMode.None, WrapMode.None) { ScaleAdjust = 2f };

            // Default area hits direct-parent cached fast path.
            var expectedDefault = new RectangleF(0.25f, 0.25f, 0.5f, 0.5f);
            Assert.That(region.GetTextureRect(), Is.EqualTo(expectedDefault));
            Assert.That(region.GetTextureRect(), Is.EqualTo(expectedDefault));

            // Sub-area in display space (ScaleAdjust=2 -> 32x16 in texture space at offset (16, 8)).
            var sub = region.GetTextureRect(new RectangleF(8, 4, 16, 8));
            Assert.That(sub.X, Is.EqualTo((128 + 16) / 512f).Within(1e-6f));
            Assert.That(sub.Y, Is.EqualTo((64 + 8) / 256f).Within(1e-6f));
            Assert.That(sub.Width, Is.EqualTo(32 / 512f).Within(1e-6f));
            Assert.That(sub.Height, Is.EqualTo(16 / 256f).Within(1e-6f));

            // Nested TextureRegion falls back to recursive parent.GetTextureRect cleanly.
            var nested = new TextureRegion(region, new RectangleI(64, 32, 64, 32), WrapMode.None, WrapMode.None) { ScaleAdjust = 2f };
            var nestedRect = nested.GetTextureRect();
            Assert.That(nestedRect.X, Is.EqualTo((128 + 64) / 512f).Within(1e-6f));
            Assert.That(nestedRect.Y, Is.EqualTo((64 + 32) / 256f).Within(1e-6f));
            Assert.That(nestedRect.Width, Is.EqualTo(64 / 512f).Within(1e-6f));
            Assert.That(nestedRect.Height, Is.EqualTo(32 / 256f).Within(1e-6f));
        }
    }
}
