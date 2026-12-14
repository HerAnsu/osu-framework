// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Buffers;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using osu.Framework.Development;
using osu.Framework.Statistics;

namespace osu.Framework.Graphics.Rendering.Deferred.Allocation
{
    /// <summary>
    /// Handles allocation of objects in a deferred rendering context.
    /// </summary>
    internal class ResourceAllocator
    {
        private const int min_buffer_size = 2 * 1024 * 1024; // 2MB per buffer.

        private readonly List<object?> resources = new List<object?>();
        private readonly List<MemoryBuffer> memoryBuffers = new List<MemoryBuffer>();

        /// <summary>
        /// Prepares this <see cref="ResourceAllocator"/> for a new frame.
        /// </summary>
        public void NewFrame()
        {
            ThreadSafety.EnsureDrawThread();

            // Keep the primary buffer allocated across frames to avoid renting/returning a 2MB ArrayPool buffer every frame.
            if (memoryBuffers.Count > 0)
            {
                memoryBuffers[0].Reset();

                for (int i = 1; i < memoryBuffers.Count; i++)
                    memoryBuffers[i].Dispose();

                if (memoryBuffers.Count > 1)
                    memoryBuffers.RemoveRange(1, memoryBuffers.Count - 1);
            }

            resources.Clear();
        }

        /// <summary>
        /// References an object.
        /// </summary>
        /// <param name="obj">The object.</param>
        /// <typeparam name="T">The object type.</typeparam>
        /// <returns>A reference to the object. May be dereferenced via <see cref="Dereference{T}"/>.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public ResourceReference Reference<T>(T obj)
            where T : class?
        {
            ThreadSafety.EnsureDrawThread();

            int id = resources.Count;
            resources.Add(obj);
            return new ResourceReference(id);
        }

        /// <summary>
        /// Dereferences an object.
        /// </summary>
        /// <param name="reference">The reference.</param>
        /// <typeparam name="T">The object type.</typeparam>
        /// <returns>The object.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public T Dereference<T>(ResourceReference reference)
            where T : class?
        {
            ThreadSafety.EnsureDrawThread();

            return (T)resources[reference.Id]!;
        }

        /// <summary>
        /// Allocates a region of memory containing an object.
        /// </summary>
        /// <param name="data">The object.</param>
        /// <typeparam name="T">The object type.</typeparam>
        /// <returns>A reference to the memory region containing the object.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public MemoryReference AllocateObject<T>(in T data)
            where T : unmanaged
        {
            ThreadSafety.EnsureDrawThread();

            int size = Unsafe.SizeOf<T>();
            MemoryBuffer buf = getOrCreateBuffer(size);
            MemoryReference reference = buf.Reserve(size);
            Unsafe.WriteUnaligned(ref Unsafe.Add(ref MemoryMarshal.GetArrayDataReference(buf.Buffer), reference.Offset), data);
            return reference;
        }

        /// <summary>
        /// Allocates a region of memory containing some data.
        /// </summary>
        /// <param name="data">The data.</param>
        /// <typeparam name="T">The data type.</typeparam>
        /// <returns>A reference to the memory region containing the data.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public MemoryReference AllocateRegion<T>(ReadOnlySpan<T> data)
            where T : unmanaged
        {
            ThreadSafety.EnsureDrawThread();

            int byteLength = data.Length * Unsafe.SizeOf<T>();
            MemoryBuffer buf = getOrCreateBuffer(byteLength);
            MemoryReference region = buf.Reserve(byteLength);

            if (byteLength > 0)
            {
                ref byte src = ref Unsafe.As<T, byte>(ref MemoryMarshal.GetReference(data));
                ref byte dst = ref Unsafe.Add(ref MemoryMarshal.GetArrayDataReference(buf.Buffer), region.Offset);
                Unsafe.CopyBlockUnaligned(ref dst, ref src, (uint)byteLength);
            }

            return region;
        }

        /// <summary>
        /// Allocates an empty memory region of the specified length.
        /// </summary>
        /// <param name="length">The length.</param>
        /// <returns>A reference to the memory region.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public MemoryReference AllocateRegion(int length)
        {
            ThreadSafety.EnsureDrawThread();

            return getOrCreateBuffer(length).Reserve(length);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private MemoryBuffer getOrCreateBuffer(int length)
        {
            int count = memoryBuffers.Count;
            if (count == 0 || memoryBuffers[count - 1].Remaining < length)
                return addNewBuffer(length);

            return memoryBuffers[count - 1];
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private MemoryBuffer addNewBuffer(int length)
        {
            var buf = new MemoryBuffer(memoryBuffers.Count, Math.Max(min_buffer_size, length));
            memoryBuffers.Add(buf);
            return buf;
        }

        /// <summary>
        /// Retrieves a <see cref="Span{T}"/> over a referenced memory region.
        /// </summary>
        /// <param name="reference">The memory reference.</param>
        /// <returns>The <see cref="Span{T}"/>.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public Span<byte> GetRegion(MemoryReference reference)
        {
            ThreadSafety.EnsureDrawThread();

            return memoryBuffers[reference.BufferId].GetBuffer(reference);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal unsafe void CopyTo(MemoryReference reference, byte* destination)
        {
            ThreadSafety.EnsureDrawThread();

            if (reference.Length == 0)
                return;

            byte[] srcBuffer = memoryBuffers[reference.BufferId].Buffer;
            ref byte src = ref Unsafe.Add(ref MemoryMarshal.GetArrayDataReference(srcBuffer), reference.Offset);
            Unsafe.CopyBlockUnaligned(ref *destination, ref src, (uint)reference.Length);
        }

        private sealed class MemoryBuffer : IDisposable
        {
            private static readonly GlobalStatistic<long> statistic = GlobalStatistics.Get<long>(nameof(ResourceAllocator), "Total Bytes");

            public readonly int Id;
            public readonly byte[] Buffer;
            public int Size => Buffer.Length;
            public int Remaining { get; private set; }

            public MemoryBuffer(int id, int minSize)
            {
                Id = id;
                Buffer = ArrayPool<byte>.Shared.Rent(minSize);
                Remaining = Size;

                statistic.Value += Buffer.Length;
            }

            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            public void Reset() => Remaining = Size;

            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            public MemoryReference Reserve(int length)
            {
                Debug.Assert(length <= Remaining);

                int start = Size - Remaining;
                Remaining -= length;
                return new MemoryReference(Id, start, length);
            }

            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            public Span<byte> GetBuffer(MemoryReference reference)
            {
                Debug.Assert(reference.BufferId == Id);
                return Buffer.AsSpan(reference.Offset, reference.Length);
            }

            public void Dispose()
            {
                ArrayPool<byte>.Shared.Return(Buffer);
                statistic.Value -= Buffer.Length;
            }
        }
    }
}
