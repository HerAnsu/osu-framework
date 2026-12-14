// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using osu.Framework.Audio;
using osu.Framework.Development;
using osu.Framework.Platform;
using osu.Framework.Threading;

namespace osu.Framework.Tests.Audio
{
    [TestFixture]
    public class AudioComponentQueueTest
    {
        [Test]
        public void TestFifoOrderingAcrossTaskAndFireAndForgetActions()
        {
            ExecutionMode previousMode = ThreadSafety.ExecutionMode;
            ThreadSafety.ExecutionMode = ExecutionMode.MultiThreaded;
            ThreadSafety.ResetAllForCurrentThread();

            try
            {
                var component = new TestAudioComponent();
                var order = new List<int>();

                Assert.That(component.HasPendingActions, Is.False);

                component.QueueFireAndForget(() => order.Add(1));
                Task t2 = component.QueueTask(() => order.Add(2));
                component.QueueFireAndForget(() => order.Add(3));
                Task t4 = component.QueueTask(() => order.Add(4));
                component.QueueFireAndForget(() => order.Add(5));

                Assert.That(component.HasPendingActions, Is.True);
                Assert.That(order, Is.Empty);

                component.Update();

                Assert.That(order, Is.EqualTo(new[] { 1, 2, 3, 4, 5 }));
                Assert.That(t2.IsCompletedSuccessfully, Is.True);
                Assert.That(t4.IsCompletedSuccessfully, Is.True);
                Assert.That(component.HasPendingActions, Is.False);
            }
            finally
            {
                ThreadSafety.ExecutionMode = previousMode;
                ThreadSafety.ResetAllForCurrentThread();
            }
        }

        [Test]
        public void TestAdjustableAudioComponentDisposeDoesNotAllocateUnusedAdjustments()
        {
            ExecutionMode previousMode = ThreadSafety.ExecutionMode;
            ThreadSafety.ExecutionMode = ExecutionMode.MultiThreaded;
            ThreadSafety.ResetAllForCurrentThread();

            try
            {
                var component = new TestAudioComponent();
                Assert.That(component.HasAdjustments, Is.False);

                component.Dispose();
                Assert.That(component.HasPendingActions, Is.True);

                component.Update();
                Assert.That(component.IsDisposed, Is.True);
                Assert.That(component.HasAdjustments, Is.False);
            }
            finally
            {
                ThreadSafety.ExecutionMode = previousMode;
                ThreadSafety.ResetAllForCurrentThread();
            }
        }

        [Test]
        [Platform("Win")]
        public void TestUrgentAudioSignalWakesAudioThreadEarly()
        {
            ExecutionMode previousMode = ThreadSafety.ExecutionMode;
            ThreadSafety.ExecutionMode = ExecutionMode.MultiThreaded;

            var audioThread = new AudioThread();
            var started = new ManualResetEventSlim(false);
            var elapsedMs = new List<double>();
            long wakeSignalTimestamp = 0;

            try
            {
                var thread = new Thread(() =>
                {
                    audioThread.Initialize(true);

                    try
                    {
                        audioThread.Clock.MaximumUpdateHz = 100; // 10 ms frame period (> DEFAULT_INACTIVE_HZ=60)
                        audioThread.Clock.ProcessFrame();

                        started.Set();

                        // Block inside ThrottledFrameClock.ProcessFrame() waiting for the 10 ms timer or urgent audio wake.
                        audioThread.Clock.ProcessFrame();

                        long signalTs = Volatile.Read(ref wakeSignalTimestamp);
                        if (signalTs > 0)
                            elapsedMs.Add(Stopwatch.GetElapsedTime(signalTs).TotalMilliseconds);
                    }
                    finally
                    {
                        audioThread.Exit();
                        ThreadSafety.ResetAllForCurrentThread();
                    }
                })
                {
                    IsBackground = true,
                };

                thread.Start();
                Assert.That(started.Wait(TimeSpan.FromSeconds(2)), Is.True);

                // Give the thread a brief moment to enter WaitForMultipleObjects, then signal urgent audio work.
                Thread.Sleep(2);
                Volatile.Write(ref wakeSignalTimestamp, Stopwatch.GetTimestamp());
                AudioThread.SignalUrgentAudioWork();

                Assert.That(thread.Join(TimeSpan.FromSeconds(2)), Is.True);
                Assert.That(elapsedMs.Count, Is.EqualTo(1));
                Assert.That(elapsedMs[0], Is.LessThan(5.0));
            }
            finally
            {
                ThreadSafety.ExecutionMode = previousMode;
                ThreadSafety.ResetAllForCurrentThread();
            }
        }

        private class TestAudioComponent : AdjustableAudioComponent
        {
            public Task QueueTask(Action action) => EnqueueAction(action);
            public void QueueFireAndForget(Action action, bool isUrgent = false) => EnqueueFireAndForget(action, isUrgent);
        }
    }
}
