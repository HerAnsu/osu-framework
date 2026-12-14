// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using NUnit.Framework;
using osu.Framework.Input.Handlers.Tablet;

namespace osu.Framework.Tests.Input
{
    [TestFixture]
    public class OpenTabletDriverHandlerTest
    {
        [Test]
        public void TestShouldEnqueueButtonReportDeduplication()
        {
            ulong lastMask = 0;
            bool hasLast = false;

            // Empty button array never enqueues.
            Assert.That(OpenTabletDriverHandler.ShouldEnqueueButtonReport([], ref lastMask, ref hasLast), Is.False);
            Assert.That(hasLast, Is.False);

            // First valid report always enqueues, even when all buttons are unpressed.
            bool[] idle = [false, false];
            Assert.That(OpenTabletDriverHandler.ShouldEnqueueButtonReport(idle, ref lastMask, ref hasLast), Is.True);
            Assert.That(hasLast, Is.True);
            Assert.That(lastMask, Is.EqualTo(0UL));

            // Subsequent identical idle packets are suppressed.
            Assert.That(OpenTabletDriverHandler.ShouldEnqueueButtonReport(idle, ref lastMask, ref hasLast), Is.False);

            // Pressing button 1 triggers an update, then holding it suppresses duplicates.
            bool[] btn1Down = [false, true];
            Assert.That(OpenTabletDriverHandler.ShouldEnqueueButtonReport(btn1Down, ref lastMask, ref hasLast), Is.True);
            Assert.That(lastMask, Is.EqualTo(2UL));
            Assert.That(OpenTabletDriverHandler.ShouldEnqueueButtonReport(btn1Down, ref lastMask, ref hasLast), Is.False);

            // Releasing button 1 triggers an update, then subsequent idle packets are suppressed again.
            Assert.That(OpenTabletDriverHandler.ShouldEnqueueButtonReport(idle, ref lastMask, ref hasLast), Is.True);
            Assert.That(lastMask, Is.EqualTo(0UL));
            Assert.That(OpenTabletDriverHandler.ShouldEnqueueButtonReport(idle, ref lastMask, ref hasLast), Is.False);

            // Fallback: >64 buttons bypasses bitmask compression and always enqueues.
            bool[] oversized = new bool[65];
            Assert.That(OpenTabletDriverHandler.ShouldEnqueueButtonReport(oversized, ref lastMask, ref hasLast), Is.True);
            Assert.That(OpenTabletDriverHandler.ShouldEnqueueButtonReport(oversized, ref lastMask, ref hasLast), Is.True);
        }
    }
}
