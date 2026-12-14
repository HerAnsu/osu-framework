// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Runtime.CompilerServices;
using Veldrid;

namespace osu.Framework.Graphics.Veldrid.Buffers.Staging
{
    /// <summary>
    /// A staging buffer that uses a persistently-mapped device buffer as its storage medium.
    /// </summary>
    internal sealed class PersistentStagingBuffer<T> : IStagingBuffer<T>
        where T : unmanaged
    {
        private readonly VeldridRenderer renderer;
        private readonly DeviceBuffer stagingBuffer;
        private unsafe T* mappedPointer;

        public PersistentStagingBuffer(VeldridRenderer renderer, uint count)
        {
            this.renderer = renderer;

            Count = count;
            SizeInBytes = (uint)(Unsafe.SizeOf<T>() * count);

            stagingBuffer = renderer.Factory.CreateBuffer(new BufferDescription(SizeInBytes, BufferUsage.Staging));

            Data.Clear();
        }

        public uint SizeInBytes { get; }

        public uint Count { get; }

        public BufferUsage CopyTargetUsageFlags => 0;

        public Span<T> Data
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get
            {
                unsafe
                {
                    if (mappedPointer == null)
                        map();

                    return new Span<T>(mappedPointer, (int)Count);
                }
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal unsafe ref T GetVertexRef(int index)
        {
            if ((uint)index >= Count)
                throwIndexOutOfRange();

            if (mappedPointer == null)
                map();

            return ref mappedPointer[index];
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private unsafe void map()
            => mappedPointer = (T*)renderer.Device.Map(stagingBuffer, MapMode.ReadWrite).Data.ToPointer();

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void throwIndexOutOfRange()
            => throw new ArgumentOutOfRangeException("index");

        public void CopyTo(DeviceBuffer buffer, uint srcOffset, uint dstOffset, uint size)
        {
            unmap();

            renderer.BufferUpdateCommands.CopyBuffer(
                stagingBuffer,
                (uint)(srcOffset * Unsafe.SizeOf<T>()),
                buffer,
                (uint)(dstOffset * Unsafe.SizeOf<T>()),
                (uint)(size * Unsafe.SizeOf<T>()));
        }

        private void unmap()
        {
            unsafe
            {
                if (mappedPointer == null)
                    return;

                renderer.Device.Unmap(stagingBuffer);
                mappedPointer = null;
            }
        }

        public void Dispose()
        {
            unmap();
            stagingBuffer.Dispose();
        }
    }
}
