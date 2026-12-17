// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using osu.Framework.Extensions.TypeExtensions;
using System;
using System.Diagnostics;

namespace osu.Framework.Timing
{
    public class StopwatchClock : Stopwatch, IAdjustableClock
    {
        private static readonly double tick_to_ms = 1000.0 / Frequency;

        private double seekOffset;

        /// <summary>
        /// Keep track of how much stopwatch time we have used at previous rates.
        /// </summary>
        private double rateChangeUsed;

        /// <summary>
        /// Keep track of the resultant time that was accumulated at previous rates.
        /// </summary>
        private double rateChangeAccumulated;

        /// <summary>
        /// Precomputed constant offset component: seekOffset + rateChangeAccumulated - rateChangeUsed * rate.
        /// </summary>
        private double combinedOffset;

        public StopwatchClock(bool start = false)
        {
            if (start)
                Start();
        }

        public virtual double CurrentTime
        {
            get
            {
                double elapsedMs = ElapsedTicks * tick_to_ms;
                return (rate == 1 ? elapsedMs : elapsedMs * rate) + combinedOffset;
            }
        }

        /// <summary>
        /// The current time, represented solely by the accumulated <see cref="Stopwatch"/> time.
        /// </summary>
        private double stopwatchCurrentTime => (ElapsedTicks * tick_to_ms - rateChangeUsed) * rate + rateChangeAccumulated;

        private double rate = 1;

        public double Rate
        {
            get => rate;
            set
            {
                if (rate == value) return;

                double elapsedMs = ElapsedTicks * tick_to_ms;
                rateChangeAccumulated += (elapsedMs - rateChangeUsed) * rate;
                rateChangeUsed = elapsedMs;

                rate = value;
                updateCachedTimeParameters();
            }
        }

        public new void Reset()
        {
            resetAccumulatedRate();
            base.Reset();
        }

        public new void Restart()
        {
            resetAccumulatedRate();
            base.Restart();
        }

        public void ResetSpeedAdjustments() => Rate = 1;

        public virtual bool Seek(double position)
        {
            // Determine the offset that when added to stopwatchCurrentTime; results in the requested time value
            seekOffset = position - stopwatchCurrentTime;
            updateCachedTimeParameters();
            return true;
        }

        public override string ToString() => $@"{GetType().ReadableName()} ({Math.Truncate(CurrentTime)}ms)";

        private void resetAccumulatedRate()
        {
            rateChangeAccumulated = 0;
            rateChangeUsed = 0;
            updateCachedTimeParameters();
        }

        private void updateCachedTimeParameters()
        {
            combinedOffset = seekOffset + rateChangeAccumulated - rateChangeUsed * rate;
        }
    }
}
