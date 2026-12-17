// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Diagnostics;
using osu.Framework.Extensions.TypeExtensions;

namespace osu.Framework.Timing
{
    /// <summary>
    /// Takes a clock source and separates time reading on a per-frame level.
    /// The CurrentTime value will only change on initial construction and whenever ProcessFrame is run.
    /// </summary>
    public class FramedClock : IFrameBasedClock, ISourceChangeableClock
    {
        public IClock Source { get; private set; }

        /// <summary>
        /// Construct a new FramedClock with an optional source clock.
        /// </summary>
        /// <param name="source">A source clock which will be used as the backing time source. If null, a StopwatchClock will be created. When provided, the CurrentTime of <paramref name="source"/> will be transferred instantly.</param>
        /// <param name="processSource">Whether the source clock's <see cref="ProcessFrame"/> method should be called during this clock's process call.</param>
        public FramedClock(IClock? source = null, bool processSource = true)
        {
            this.processSource = processSource;

            ChangeSource(source ?? new StopwatchClock(true));
            Debug.Assert(Source != null);
        }

        private readonly double[] betweenFrameTimes = new double[128];

        private long totalFramesProcessed;

        public double FramesPerSecond { get; private set; }

        private double jitter;
        private bool trackJitter;
        private bool jitterDirty;

        public double Jitter
        {
            get
            {
                if (!trackJitter)
                {
                    trackJitter = true;

                    if (jitterDirty)
                    {
                        jitter = computeJitter();
                        jitterDirty = false;
                    }
                }

                return jitter;
            }
        }

        public virtual double CurrentTime { get; protected set; }

        protected virtual double LastFrameTime { get; set; }

        public double Rate => Source.Rate;

        protected double SourceTime => Source.CurrentTime;

        public double ElapsedFrameTime => CurrentTime - LastFrameTime;

        public bool IsRunning => Source.IsRunning;

        private readonly bool processSource;
        private IFrameBasedClock? framedSource;

        private double timeUntilNextCalculation;
        private double timeSinceLastCalculation;
        private int framesSinceLastCalculation;

        private const int fps_calculation_interval = 250;

        public void ChangeSource(IClock source)
        {
            Source = source;
            framedSource = processSource ? source as IFrameBasedClock : null;
            CurrentTime = LastFrameTime = source.CurrentTime;
        }

        public virtual void ProcessFrame()
        {
            double currentTime = CurrentTime;
            double elapsed = currentTime - LastFrameTime;

            betweenFrameTimes[(int)totalFramesProcessed & (betweenFrameTimes.Length - 1)] = elapsed;
            totalFramesProcessed++;

            framedSource?.ProcessFrame();

            if (timeUntilNextCalculation <= 0)
            {
                timeUntilNextCalculation += fps_calculation_interval;

                if (framesSinceLastCalculation == 0)
                {
                    FramesPerSecond = 0;
                    jitter = 0;
                    jitterDirty = false;
                }
                else
                {
                    FramesPerSecond = (int)Math.Ceiling(framesSinceLastCalculation * 1000f / timeSinceLastCalculation);

                    if (trackJitter)
                    {
                        jitter = computeJitter();
                        jitterDirty = false;
                    }
                    else
                        jitterDirty = true;
                }

                timeSinceLastCalculation = framesSinceLastCalculation = 0;
            }

            framesSinceLastCalculation++;
            timeUntilNextCalculation -= elapsed;
            timeSinceLastCalculation += elapsed;

            LastFrameTime = currentTime;
            CurrentTime = SourceTime;
        }

        private double computeJitter()
        {
            double sum = 0;
            double sumOfSquares = 0;

            foreach (double v in betweenFrameTimes)
            {
                sum += v;
                sumOfSquares += v * v;
            }

            double avg = sum / betweenFrameTimes.Length;
            double variance = Math.Max(0, (sumOfSquares / betweenFrameTimes.Length) - (avg * avg));
            return Math.Sqrt(variance);
        }

        public override string ToString() => $@"{GetType().ReadableName()} ({Math.Truncate(CurrentTime)}ms, {FramesPerSecond} FPS)";
    }
}
