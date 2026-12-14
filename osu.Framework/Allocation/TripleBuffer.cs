// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;

namespace osu.Framework.Allocation
{
    /// <summary>
    /// Handles triple-buffering of any object type.
    /// Thread safety assumes at most one writer and one reader.
    /// Comes with the added assurance that the most recent <see cref="GetForRead"/> object is not written to.
    /// </summary>
    internal class TripleBuffer<T>
        where T : class
    {
        /// <summary>
        /// The default amount of time (in milliseconds) to wait for a write to occur during <see cref="GetForRead"/>.
        /// </summary>
        public const int DEFAULT_READ_TIMEOUT = 100;

        private const int buffer_count = 3;
        private const int spin_iterations = 16;

        private readonly Buffer[] buffers = new Buffer[buffer_count];
        private readonly object writeSync = new object();

        // Pad each shared index onto its own 64-byte cache line to avoid false sharing between UpdateThread and DrawThread.
        private PaddedIndex writeIndex;
        private PaddedIndex flipIndex;
        private PaddedIndex readIndex;
        private int readWaiters;

        public TripleBuffer()
        {
            for (int i = 0; i < buffer_count; i++)
                buffers[i] = new Buffer(i, finishUsage);

            writeIndex.Value = 0;
            flipIndex.Value = 1;
            readIndex.Value = 2;
        }

        /// <summary>
        /// Retrieves a buffer to be written to.
        /// </summary>
        /// <returns>The buffer.</returns>
        public Buffer GetForWrite()
        {
            Buffer usage = buffers[writeIndex.Value];
            usage.LastUsage = UsageType.Write;
            return usage;
        }

        /// <summary>
        /// Attempts to retrieve a buffer to read.
        /// </summary>
        /// <param name="timeout">Amount of time (in milliseconds) to wait for a buffer to be written.</param>
        /// <returns>An available buffer to be read, or <c>null</c> if no buffer has been written.</returns>
        public Buffer? GetForRead(int timeout = DEFAULT_READ_TIMEOUT)
        {
            if (tryAcquireWriteBuffer(out Buffer? buffer))
                return buffer;

            if (timeout <= 0)
                return null;

            var spin = new SpinWait();

            for (int i = 0; i < spin_iterations; i++)
            {
                spin.SpinOnce();

                if (tryAcquireWriteBuffer(out buffer))
                    return buffer;
            }

            long startTimestamp = Stopwatch.GetTimestamp();

            while (true)
            {
                lock (writeSync)
                {
                    Interlocked.Increment(ref readWaiters);

                    try
                    {
                        while (buffers[Volatile.Read(ref flipIndex.Value)].LastUsage == UsageType.Read)
                        {
                            double elapsedMs = Stopwatch.GetElapsedTime(startTimestamp).TotalMilliseconds;
                            int remainingMs = (int)Math.Ceiling(timeout - elapsedMs);

                            if (remainingMs <= 0)
                                return null;

                            Monitor.Wait(writeSync, remainingMs);
                        }
                    }
                    finally
                    {
                        Interlocked.Decrement(ref readWaiters);
                    }
                }

                if (tryAcquireWriteBuffer(out buffer))
                    return buffer;

                if (Stopwatch.GetElapsedTime(startTimestamp).TotalMilliseconds >= timeout)
                    return null;
            }
        }

        private bool tryAcquireWriteBuffer(out Buffer? buffer)
        {
            // Peek without touching flipIndex while idle so we don't generate cross-core cache-line traffic against the writer.
            if (buffers[Volatile.Read(ref flipIndex.Value)].LastUsage == UsageType.Read)
            {
                buffer = null;
                return false;
            }

            flip(ref readIndex.Value);

            Buffer candidate = buffers[readIndex.Value];

            if (candidate.LastUsage == UsageType.Read)
            {
                buffer = null;
                return false;
            }

            Debug.Assert(candidate.LastUsage == UsageType.Write);
            candidate.LastUsage = UsageType.Read;
            buffer = candidate;
            return true;
        }

        private void finishUsage(Buffer usage)
        {
            if (usage.LastUsage == UsageType.Write)
            {
                flip(ref writeIndex.Value);

                if (Volatile.Read(ref readWaiters) > 0)
                {
                    lock (writeSync)
                        Monitor.PulseAll(writeSync);
                }
            }
        }

        private void flip(ref int localIndex)
        {
            localIndex = Interlocked.Exchange(ref flipIndex.Value, localIndex);
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct PaddedIndex
        {
            public int Value;
            private long pad0, pad1, pad2, pad3, pad4, pad5, pad6;
        }

        public class Buffer : IDisposable
        {
            public T? Object;

            public volatile UsageType LastUsage;

            public readonly int Index;

            private readonly Action<Buffer>? finish;

            public Buffer(int index, Action<Buffer>? finish)
            {
                Index = index;
                this.finish = finish;
            }

            public void Dispose()
            {
                finish?.Invoke(this);
            }
        }

        public enum UsageType
        {
            Read,
            Write
        }
    }
}
