// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using NUnit.Framework;
using osu.Framework.Graphics.Primitives;
using osu.Framework.Input;
using osu.Framework.Input.Handlers;
using osuTK;

namespace osu.Framework.Tests.Input
{
    [TestFixture]
    public class LiveCursorTrackerTest
    {
        [Test]
        public void TestAbsoluteAndRelativeTracking()
        {
            var tracker = new LiveCursorTracker();
            var handler = new DummyInputHandler();

            Assert.That(tracker.TryGetPosition(out _), Is.False);

            // Relative movement before any absolute position is ignored.
            tracker.RecordRelative(handler, new Vector2(10, 5));
            Assert.That(tracker.TryGetPosition(out _), Is.False);

            tracker.RecordAbsolute(handler, new Vector2(100, 200));
            Assert.That(tracker.TryGetPosition(out Vector2 pos), Is.True);
            Assert.That(pos, Is.EqualTo(new Vector2(100, 200)));

            tracker.RecordRelative(handler, new Vector2(15.5f, -4.5f));
            Assert.That(tracker.TryGetPosition(out pos), Is.True);
            Assert.That(pos, Is.EqualTo(new Vector2(115.5f, 195.5f)));
        }

        [Test]
        public void TestActiveHandlerIsolation()
        {
            var tracker = new LiveCursorTracker();
            var tablet = new DummyInputHandler();
            var mouse = new DummyInputHandler();

            long seq = tracker.CaptureSequence();
            tracker.SyncFromUpdate(tablet, new Vector2(50, 60), seq, null);

            // Secondary handler must not override active tablet handler.
            tracker.RecordAbsolute(mouse, new Vector2(999, 999));
            tracker.RecordRelative(mouse, new Vector2(50, 50));

            Assert.That(tracker.TryGetPosition(out Vector2 pos), Is.True);
            Assert.That(pos, Is.EqualTo(new Vector2(50, 60)));

            // Active handler updates normally.
            tracker.RecordAbsolute(tablet, new Vector2(75, 85));
            Assert.That(tracker.TryGetPosition(out pos), Is.True);
            Assert.That(pos, Is.EqualTo(new Vector2(75, 85)));
        }

        [Test]
        public void TestSyncFromUpdatePreservesNewerConcurrentLiveInput()
        {
            var tracker = new LiveCursorTracker();
            var handler = new DummyInputHandler();

            tracker.RecordAbsolute(handler, new Vector2(10, 20));
            long capturedBeforeDrain = tracker.CaptureSequence();

            // Simulate a newer hardware report arriving on InputThread while UpdateThread is still processing the previous batch.
            tracker.RecordAbsolute(handler, new Vector2(30, 40));

            // UpdateThread finishes processing the older batch and calls SyncFromUpdate with capturedBeforeDrain.
            tracker.SyncFromUpdate(handler, new Vector2(10, 20), capturedBeforeDrain, null);

            // The newer concurrent hardware position must be preserved.
            Assert.That(tracker.TryGetPosition(out Vector2 pos), Is.True);
            Assert.That(pos, Is.EqualTo(new Vector2(30, 40)));

            // Once no newer input arrives between CaptureSequence and SyncFromUpdate, UpdateThread authoritatively syncs position.
            long capturedSteady = tracker.CaptureSequence();
            tracker.SyncFromUpdate(handler, new Vector2(32, 42), capturedSteady, null);

            Assert.That(tracker.TryGetPosition(out pos), Is.True);
            Assert.That(pos, Is.EqualTo(new Vector2(32, 42)));
        }

        [Test]
        public void TestConfineRectClampingAndReset()
        {
            var tracker = new LiveCursorTracker();
            var handler = new DummyInputHandler();

            var confineRect = new RectangleF(10, 20, 100, 80); // max = (109, 99)
            long seq = tracker.CaptureSequence();
            tracker.SyncFromUpdate(handler, new Vector2(50, 50), seq, confineRect);

            tracker.RecordAbsolute(handler, new Vector2(500, -10));
            Assert.That(tracker.TryGetPosition(out Vector2 pos), Is.True);
            Assert.That(pos, Is.EqualTo(new Vector2(109, 20)));

            tracker.RecordRelative(handler, new Vector2(-200, 200));
            Assert.That(tracker.TryGetPosition(out pos), Is.True);
            Assert.That(pos, Is.EqualTo(new Vector2(10, 99)));

            tracker.Reset();
            Assert.That(tracker.TryGetPosition(out _), Is.False);
        }

        private class DummyInputHandler : InputHandler
        {
            public override bool IsActive => true;
        }
    }
}
