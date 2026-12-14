// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System.Threading;
using osu.Framework.Graphics.Primitives;
using osu.Framework.Input.Handlers;
using osuTK;

namespace osu.Framework.Input
{
    /// <summary>
    /// Tracks the latest live hardware cursor position in window client (screen) coordinates across threads
    /// so the draw thread can late-latch cursor rendering without waiting for an extra Update/TripleBuffer cycle.
    /// </summary>
    internal sealed class LiveCursorTracker
    {
        private readonly Lock sync = new Lock();

        private InputHandler? activeMouseHandler;
        private Vector2 position;
        private bool hasPosition;
        private long liveSequence;

        private bool hasBounds;
        private Vector2 boundsMin;
        private Vector2 boundsMax;

        /// <summary>
        /// Captures the current live-input sequence number before <see cref="UserInputManager"/> drains pending handler queues.
        /// </summary>
        public long CaptureSequence()
        {
            lock (sync)
                return liveSequence;
        }

        /// <summary>
        /// Records an absolute pointer position from a live hardware <see cref="InputHandler"/>.
        /// </summary>
        public void RecordAbsolute(InputHandler handler, Vector2 absolutePosition)
        {
            lock (sync)
            {
                if (activeMouseHandler != null && !ReferenceEquals(activeMouseHandler, handler))
                    return;

                position = clamp(absolutePosition);
                hasPosition = true;
                liveSequence++;
            }
        }

        /// <summary>
        /// Records a relative pointer delta from a live hardware <see cref="InputHandler"/>.
        /// </summary>
        public void RecordRelative(InputHandler handler, Vector2 delta)
        {
            lock (sync)
            {
                if (!hasPosition || (activeMouseHandler != null && !ReferenceEquals(activeMouseHandler, handler)))
                    return;

                position = clamp(position + delta);
                liveSequence++;
            }
        }

        /// <summary>
        /// Synchronizes the tracker with the authoritative cursor state and confinement bounds computed on the update thread.
        /// </summary>
        public void SyncFromUpdate(InputHandler? mouseSource, Vector2 updatePosition, long capturedSequence, RectangleF? confineRect)
        {
            lock (sync)
            {
                activeMouseHandler = mouseSource;

                if (confineRect.HasValue)
                {
                    hasBounds = true;
                    boundsMin = confineRect.Value.Location;
                    boundsMax = confineRect.Value.Location + confineRect.Value.Size - Vector2.One;
                }
                else
                {
                    hasBounds = false;
                }

                // Only overwrite position if no newer live hardware input arrived since Update started draining queues,
                // or if we have not established an initial position yet.
                if (!hasPosition || liveSequence == capturedSequence)
                {
                    position = updatePosition;
                    hasPosition = true;
                }
                else if (hasBounds)
                {
                    position = clamp(position);
                }
            }
        }

        /// <summary>
        /// Attempts to read the latest live cursor position in screen space.
        /// </summary>
        public bool TryGetPosition(out Vector2 currentPosition)
        {
            lock (sync)
            {
                if (!hasPosition)
                {
                    currentPosition = Vector2.Zero;
                    return false;
                }

                currentPosition = position;
                return true;
            }
        }

        public void Reset()
        {
            lock (sync)
            {
                activeMouseHandler = null;
                position = Vector2.Zero;
                hasPosition = false;
                hasBounds = false;
                liveSequence++;
            }
        }

        private Vector2 clamp(Vector2 pos) => hasBounds ? Vector2.Clamp(pos, boundsMin, boundsMax) : pos;
    }
}
