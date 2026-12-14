// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using NUnit.Framework;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Shapes;
using osu.Framework.Graphics.Transforms;
using osu.Framework.Timing;
using osuTK;

namespace osu.Framework.Tests.Graphics.Transforms
{
    [TestFixture]
    public partial class TargetGroupingTransformTrackerTest
    {
        [Test]
        public void TestSingleMemberFastPathAvoidsMultiMemberCollectionsAndRemovalQueue()
        {
            var clock = new ManualClock();
            var box = new TestBox { Clock = new FramedClock(clock) };

            var tracker = new TargetGroupingTransformTracker(box, nameof(Drawable.Alpha));
            var transform = new DelegateFloatTransform(box, b => b.Alpha, (b, v) => b.Alpha = v, nameof(Drawable.Alpha), nameof(Drawable.Alpha), 0, 100, 0.5f);

            tracker.AddTransform(transform);

            Assert.That(tracker.HasMultiMemberCollections, Is.False);
            Assert.That(tracker.HasRemovalActionsQueue, Is.False);
            Assert.That(tracker.HasTargetMember(nameof(Drawable.Alpha)), Is.True);
            Assert.That(tracker.HasTargetMember(nameof(Drawable.Scale)), Is.False);

            tracker.UpdateTransforms(50, rewinding: false);
            Assert.That(box.Alpha, Is.EqualTo(0.75f).Within(1e-4f));

            tracker.UpdateTransforms(100, rewinding: false);
            Assert.That(box.Alpha, Is.EqualTo(0.5f).Within(1e-4f));
            Assert.That(tracker.Transforms.Count, Is.EqualTo(0));
            Assert.That(tracker.HasMultiMemberCollections, Is.False);
            Assert.That(tracker.HasRemovalActionsQueue, Is.False);
        }

        [Test]
        public void TestMultiMemberPromotionRewindAndFinishTransforms()
        {
            var clock = new ManualClock();
            var box = new TestBox { Clock = new FramedClock(clock), RemoveCompletedTransforms = false };

            var tracker = new TargetGroupingTransformTracker(box, nameof(Drawable.Position));

            var moveX = new DelegateFloatTransform(box, b => b.X, (b, v) => b.X = v, nameof(Drawable.X), nameof(Drawable.Position), 0, 100, 100f, startValue: 0f);
            var moveY = new DelegateFloatTransform(box, b => b.Y, (b, v) => b.Y = v, nameof(Drawable.Y), nameof(Drawable.Position), 0, 200, 200f, startValue: 0f);

            tracker.AddTransform(moveX);
            Assert.That(tracker.HasMultiMemberCollections, Is.False);

            tracker.AddTransform(moveY);
            Assert.That(tracker.HasMultiMemberCollections, Is.True);
            Assert.That(tracker.HasTargetMember(nameof(Drawable.X)), Is.True);
            Assert.That(tracker.HasTargetMember(nameof(Drawable.Y)), Is.True);

            // At t=100, X completes while Y is halfway.
            tracker.UpdateTransforms(100, rewinding: false);
            Assert.That(box.X, Is.EqualTo(100f).Within(1e-4f));
            Assert.That(box.Y, Is.EqualTo(100f).Within(1e-4f));

            // At t=200, both complete (cachedMinLastAppliedIndex reaches transforms.Count).
            tracker.UpdateTransforms(200, rewinding: false);
            Assert.That(box.Position, Is.EqualTo(new Vector2(100f, 200f)));

            // Forward update past completion hits O(1) fast-out without altering values.
            tracker.UpdateTransforms(300, rewinding: false);
            Assert.That(box.Position, Is.EqualTo(new Vector2(100f, 200f)));

            // Rewind must bypass fast-out and restore intermediate state accurately.
            tracker.UpdateTransforms(50, rewinding: true);
            Assert.That(box.X, Is.EqualTo(50f).Within(1e-4f));
            Assert.That(box.Y, Is.EqualTo(50f).Within(1e-4f));

            // FinishTransforms for X only leaves Y intact.
            tracker.FinishTransforms(nameof(Drawable.X));
            Assert.That(box.X, Is.EqualTo(100f).Within(1e-4f));
            Assert.That(box.Y, Is.EqualTo(50f).Within(1e-4f));
            Assert.That(tracker.Transforms.Count, Is.EqualTo(1));

            // FinishTransforms for all finishes Y.
            tracker.FinishTransforms();
            Assert.That(box.Y, Is.EqualTo(200f).Within(1e-4f));
            Assert.That(tracker.Transforms.Count, Is.EqualTo(0));
        }

        private class DelegateFloatTransform : Transform<float, TestBox>
        {
            private readonly Func<TestBox, float> getter;
            private readonly Action<TestBox, float> setter;

            public override string TargetMember { get; }
            public override string TargetGrouping { get; }

            public DelegateFloatTransform(TestBox target, Func<TestBox, float> getter, Action<TestBox, float> setter, string targetMember, string targetGrouping, double startTime, double endTime, float endValue, float? startValue = null)
            {
                Target = target;
                this.getter = getter;
                this.setter = setter;
                TargetMember = targetMember;
                TargetGrouping = targetGrouping;
                StartTime = startTime;
                EndTime = endTime;
                EndValue = endValue;

                if (startValue.HasValue)
                {
                    StartValue = startValue.Value;
                    HasStartValue = true;
                }
            }

            protected override void Apply(TestBox d, double time)
            {
                double t = EndTime <= StartTime ? 1 : Math.Clamp((time - StartTime) / (EndTime - StartTime), 0, 1);
                setter(d, StartValue + (EndValue - StartValue) * (float)t);
            }

            protected override void ReadIntoStartValue(TestBox d) => StartValue = getter(d);
        }

        private partial class TestBox : Box
        {
            public new bool RemoveCompletedTransforms
            {
                get => base.RemoveCompletedTransforms;
                set => base.RemoveCompletedTransforms = value;
            }
        }
    }
}
