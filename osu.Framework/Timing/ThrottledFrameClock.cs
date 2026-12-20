// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Diagnostics;
using System.Threading;
using osu.Framework.Development;
using osu.Framework.Platform;
using osu.Framework.Platform.Linux.Native;
using osu.Framework.Platform.Windows.Native;
using osu.Framework.Threading;

namespace osu.Framework.Timing
{
    /// <summary>
    /// A FrameClock which will limit the number of frames processed by adding Thread.Sleep calls on each ProcessFrame.
    /// </summary>
    public class ThrottledFrameClock : FramedClock, IDisposable
    {
        /// <summary>
        /// The target number of updates per second. Only used when <see cref="Throttling"/> is <c>true</c>.
        /// </summary>
        /// <remarks>
        /// A value of 0 is treated the same as "unlimited" or <see cref="double.MaxValue"/>.
        /// </remarks>
        public double MaximumUpdateHz = 1000.0;

        /// <summary>
        /// Whether throttling should be enabled. Defaults to <c>true</c>.
        /// </summary>
        public bool Throttling = true;

        /// <summary>
        /// The time spent in a Thread.Sleep state during the last frame.
        /// </summary>
        public double TimeSlept { get; private set; }

        private readonly INativeSleep? nativeSleep;
        private readonly WindowsNativeSleep? windowsNativeSleep;

        internal ThrottledFrameClock()
        {
            if (RuntimeInfo.OS == RuntimeInfo.Platform.Windows)
                nativeSleep = windowsNativeSleep = new WindowsNativeSleep();
            else if (RuntimeInfo.IsUnix && UnixNativeSleep.Available)
                nativeSleep = new UnixNativeSleep();
        }

        public override void ProcessFrame()
        {
            Debug.Assert(MaximumUpdateHz >= 0);

            base.ProcessFrame();

            if (Throttling && MaximumUpdateHz > 0 && MaximumUpdateHz < double.MaxValue)
                throttle();
            else
                TimeSlept = 0;

            Debug.Assert(TimeSlept <= ElapsedFrameTime);
        }

        private double accumulatedSleepError;
        private int consecutiveImmediateWakeups;

        internal void SignalWake() => windowsNativeSleep?.SignalWake();

        internal void ResetPendingWake() => windowsNativeSleep?.ResetPendingWake();

        private void throttle()
        {
            double excessFrameTime = 1000d / MaximumUpdateHz - ElapsedFrameTime;

            bool isMultiThreadedActive = windowsNativeSleep != null
                                         && ThreadSafety.ExecutionMode == ExecutionMode.MultiThreaded
                                         && MaximumUpdateHz > GameThread.DEFAULT_INACTIVE_HZ
                                         && consecutiveImmediateWakeups <= 8;

            bool wakeOnInput = isMultiThreadedActive && ThreadSafety.IsInputThread;
            bool wakeOnSignal = isMultiThreadedActive && (ThreadSafety.IsUpdateThread || ThreadSafety.IsAudioThread || ThreadSafety.IsDrawThread);

            TimeSlept = sleepAndUpdateCurrent(Math.Max(0, excessFrameTime + accumulatedSleepError), wakeOnInput, wakeOnSignal, out bool wokenEarly);

            if (wokenEarly)
            {
                consecutiveImmediateWakeups = TimeSlept < 0.02 && ElapsedFrameTime < 0.1 ? consecutiveImmediateWakeups + 1 : 0;
                // Do not carry positive sleep debt from an input-triggered early wake into subsequent idle frames.
                accumulatedSleepError = Math.Min(accumulatedSleepError, 0);
            }
            else
            {
                consecutiveImmediateWakeups = 0;
                accumulatedSleepError += excessFrameTime - TimeSlept;

                // Never allow the sleep error to become too negative and induce too many catch-up frames
                accumulatedSleepError = Math.Max(-1000 / 30.0, accumulatedSleepError);
            }
        }

        private double sleepAndUpdateCurrent(double milliseconds, bool wakeOnInput, bool wakeOnSignal, out bool wokenEarly)
        {
            wokenEarly = false;

            // By returning here, in cases where the game is not keeping up, we don't yield.
            // Not 100% sure if we want to do this, but let's give it a try.
            if (milliseconds <= 0)
                return 0;

            double before = CurrentTime;

            TimeSpan timeSpan = TimeSpan.FromMilliseconds(milliseconds);

            if (windowsNativeSleep != null && (wakeOnInput || wakeOnSignal))
            {
                bool slept = wakeOnInput
                    ? windowsNativeSleep.SleepUntilInput(timeSpan, out wokenEarly)
                    : windowsNativeSleep.SleepUntilWake(timeSpan, out wokenEarly);

                if (!slept)
                    Thread.Sleep(timeSpan);
            }
            else if (nativeSleep?.Sleep(timeSpan) != true)
                Thread.Sleep(timeSpan);

            return (CurrentTime = SourceTime) - before;
        }

        public void Dispose()
        {
            nativeSleep?.Dispose();
        }
    }
}
