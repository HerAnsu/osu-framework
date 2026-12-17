// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Diagnostics;
using osu.Framework.Utils;

namespace osu.Framework.Timing
{
    /// <summary>
    /// A clock which uses an internal stopwatch to interpolate (smooth out) a source.
    /// </summary>
    public sealed class InterpolatingFramedClock : IFrameBasedClock, ISourceChangeableClock
    {
        /// <summary>
        /// The amount of error that is allowed between the source and interpolated time before the interpolated time is ignored and the source time is used.
        /// Defaults to two 60 fps frames (~33.3 ms).
        /// </summary>
        /// <remarks>
        /// This is internally adjusted for the current playback rate (so that the actual precision is constant regardless of the rate applied).
        /// </remarks>
        public double AllowableErrorMilliseconds { get; set; } = 1000.0 / 60 * 2;

        /// <summary>
        /// Drift recovery half-life in milliseconds. Defaults to 50 ms.
        /// </summary>
        /// <remarks>
        /// The time error decays exponentially toward the source.
        /// Every <see cref="DriftRecoveryHalfLife"/> ms, the remaining error halves.
        ///
        /// An example, starting at 10 ms error with an 50 ms half-life:
        ///
        /// - at 0 ms, error is 10 ms.
        /// - at 50 ms, error is 5 ms.
        /// - at 100 ms, error is 2.5 ms.
        /// - at 150 ms, error is 1.25 ms.
        /// ...
        ///
        /// To an observer, it will look like time has a temporary ramp applied to it:
        ///
        /// - If source is ahead, time will speed up and gradually approach original speed.
        /// - If source is behind, time will slow down and gradually approach original speed.
        ///
        /// Only applies when the error is within <see cref="AllowableErrorMilliseconds"/>.
        /// </remarks>
        public double DriftRecoveryHalfLife { get; set; } = 50;

        /// <summary>
        /// Whether interpolation was applied at the last processed frame.
        /// </summary>
        /// <remarks>
        /// If <see cref="Drift"/> becomes too high (as defined by <see cref="AllowableErrorMilliseconds"/>),
        /// interpolation will be bypassed in order to provide a more correct time value.
        /// </remarks>
        public bool IsInterpolating { get; private set; }

        /// <summary>
        /// The drift in milliseconds between the source and interpolation at the last processed frame.
        /// </summary>
        public double Drift => CurrentTime - framedSourceClock.CurrentTime;

        public double Rate => framedSourceClock.Rate;

        public bool IsRunning { get; private set; }

        public double ElapsedFrameTime { get; private set; }

        public IClock Source { get; private set; }

        private IFrameBasedClock framedSourceClock;

        public double CurrentTime { get; private set; }

        private static readonly double tick_to_ms = 1000.0 / Stopwatch.Frequency;

        private long lastRealtimeTimestamp = Stopwatch.GetTimestamp();

        private double currentTime;

        public InterpolatingFramedClock(IFrameBasedClock? source = null)
        {
            ChangeSource(source);
            Debug.Assert(Source != null);
            Debug.Assert(framedSourceClock != null);
        }

        public void ChangeSource(IClock? source)
        {
            if (source != null && source == Source)
                return;

            Source = source ?? new StopwatchClock(true);

            // We need a frame-based source to correctly process interpolation.
            // If the provided source is not already a framed clock, encapsulate it in one.
            framedSourceClock = Source as IFrameBasedClock ?? new FramedClock(source);

            IsInterpolating = false;
            currentTime = framedSourceClock.CurrentTime;
        }

        public void ProcessFrame()
        {
            double lastTime = currentTime;

            long timestamp = Stopwatch.GetTimestamp();
            double realtimeElapsed = (timestamp - lastRealtimeTimestamp) * tick_to_ms;
            lastRealtimeTimestamp = timestamp;

            framedSourceClock.ProcessFrame();

            bool sourceIsRunning = framedSourceClock.IsRunning;
            double sourceTime = framedSourceClock.CurrentTime;
            double sourceElapsed = framedSourceClock.ElapsedFrameTime;
            bool sourceHasElapsed = sourceElapsed != 0;

            try
            {
                if (!sourceIsRunning)
                {
                    // While the source isn't running, we remain in the current interpolation mode unless there's a seek.
                    // This is to ensure the most consistent playback possible, and avoid fractional differences when stopping/starting the source.
                    if (sourceHasElapsed)
                    {
                        IsInterpolating = false;
                        currentTime = sourceTime;
                    }

                    return;
                }

                double rate = framedSourceClock.Rate;

                if (IsInterpolating)
                {
                    // Apply time increase from interpolation.
                    currentTime += realtimeElapsed * rate;

                    // Then check the post-interpolated time.
                    // If we differ from the current time of the source, gradually approach the ground truth.
                    //
                    // The remaining error halves every half-life ms.
                    if (currentTime != sourceTime && realtimeElapsed > 0)
                        currentTime = Interpolation.DampContinuously(currentTime, sourceTime, DriftRecoveryHalfLife, realtimeElapsed);

                    bool withinAllowableError = Math.Abs(sourceTime - currentTime) <= AllowableErrorMilliseconds * rate;

                    if (!withinAllowableError)
                    {
                        // if we've exceeded the allowable error, we should use the source clock's time value.
                        IsInterpolating = false;
                        currentTime = sourceTime;
                    }
                }
                else
                {
                    currentTime = sourceTime;

                    // Of importance, only start interpolating from the next frame.
                    // The first frame after a clock starts may give very incorrect results, ie. due to a seek in the frame before.
                    if (sourceHasElapsed)
                        IsInterpolating = true;
                }

                // seeking backwards should only be allowed if the source is explicitly doing that.
                bool elapsedInOpposingDirection = sourceHasElapsed && Math.Sign(sourceElapsed) != Math.Sign(rate);
                if (!elapsedInOpposingDirection)
                    currentTime = rate >= 0 ? Math.Max(lastTime, currentTime) : Math.Min(lastTime, currentTime);
            }
            finally
            {
                IsRunning = sourceIsRunning;
                CurrentTime = currentTime;
                ElapsedFrameTime = currentTime - lastTime;
            }
        }

        double IFrameBasedClock.FramesPerSecond => 0;
    }
}
