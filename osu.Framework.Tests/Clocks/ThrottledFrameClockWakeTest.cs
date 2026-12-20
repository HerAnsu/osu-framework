// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Diagnostics;
using System.Runtime.Versioning;
using System.Threading;
using NUnit.Framework;
using osu.Framework.Development;
using osu.Framework.Platform;
using osu.Framework.Timing;

namespace osu.Framework.Tests.Clocks
{
    [TestFixture]
    [Platform("Win")]
    [SupportedOSPlatform("windows")]
    public class ThrottledFrameClockWakeTest
    {
        [Test]
        public void TestDrawThreadWakesEarlyOnSignal()
        {
            ExecutionMode previousMode = ThreadSafety.ExecutionMode;
            ThreadSafety.ExecutionMode = ExecutionMode.MultiThreaded;

            using var clock = new ThrottledFrameClock { MaximumUpdateHz = 100 }; // 10 ms period (> DEFAULT_INACTIVE_HZ=60)
            using var started = new ManualResetEventSlim();
            long signalTs = 0;
            double wakeLatencyMs = double.MaxValue;

            try
            {
                var thread = new Thread(() =>
                {
                    ThreadSafety.IsDrawThread = true;

                    try
                    {
                        clock.ProcessFrame();
                        started.Set();

                        clock.ProcessFrame();

                        long ts = Volatile.Read(ref signalTs);
                        if (ts > 0)
                            wakeLatencyMs = Stopwatch.GetElapsedTime(ts).TotalMilliseconds;
                    }
                    finally
                    {
                        ThreadSafety.ResetAllForCurrentThread();
                    }
                })
                {
                    IsBackground = true,
                };

                thread.Start();
                Assert.That(started.Wait(TimeSpan.FromSeconds(2)), Is.True);

                Thread.Sleep(2);
                Volatile.Write(ref signalTs, Stopwatch.GetTimestamp());
                clock.SignalWake();

                Assert.That(thread.Join(TimeSpan.FromSeconds(2)), Is.True);
                Assert.That(wakeLatencyMs, Is.LessThan(5.0));
                Assert.That(clock.TimeSlept, Is.LessThan(7.0));
            }
            finally
            {
                ThreadSafety.ExecutionMode = previousMode;
            }
        }

        [Test]
        public void TestActiveFramesDoNotDisableDrawWakeSignal()
        {
            ExecutionMode previousMode = ThreadSafety.ExecutionMode;
            ThreadSafety.ExecutionMode = ExecutionMode.MultiThreaded;

            using var clock = new ThrottledFrameClock { MaximumUpdateHz = 100 }; // 10 ms period (> DEFAULT_INACTIVE_HZ=60)
            using var started = new ManualResetEventSlim();
            long signalTs = 0;
            double wakeLatencyMs = double.MaxValue;

            try
            {
                var thread = new Thread(() =>
                {
                    ThreadSafety.IsDrawThread = true;

                    try
                    {
                        clock.ProcessFrame();

                        // Simulate >8 consecutive active frames (>= 0.1 ms work) where the next frame is already signaled before sleeping.
                        for (int i = 0; i < 12; i++)
                        {
                            Thread.Sleep(1);
                            clock.SignalWake();
                            clock.ProcessFrame();
                        }

                        started.Set();

                        // Ensure wake-on-signal is still active and interrupts a full 10 ms wait immediately.
                        clock.ProcessFrame();

                        long ts = Volatile.Read(ref signalTs);
                        if (ts > 0)
                            wakeLatencyMs = Stopwatch.GetElapsedTime(ts).TotalMilliseconds;
                    }
                    finally
                    {
                        ThreadSafety.ResetAllForCurrentThread();
                    }
                })
                {
                    IsBackground = true,
                };

                thread.Start();
                Assert.That(started.Wait(TimeSpan.FromSeconds(2)), Is.True);

                Thread.Sleep(2);
                Volatile.Write(ref signalTs, Stopwatch.GetTimestamp());
                clock.SignalWake();

                Assert.That(thread.Join(TimeSpan.FromSeconds(2)), Is.True);
                Assert.That(wakeLatencyMs, Is.LessThan(5.0));
            }
            finally
            {
                ThreadSafety.ExecutionMode = previousMode;
            }
        }
    }
}
