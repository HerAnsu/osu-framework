// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using osu.Framework.Development;
using osu.Framework.Graphics.Rendering.Deferred.Allocation;
using osu.Framework.Graphics.Rendering.Deferred.Events;
using osu.Framework.Graphics.Veldrid.Buffers;
using Veldrid;

namespace osu.Framework.Graphics.Rendering.Deferred
{
    internal class DeferredShaderStorageBufferObject<TData> : IShaderStorageBufferObject<TData>, IDeferredShaderStorageBufferObject, IVeldridUniformBuffer
        where TData : unmanaged, IEquatable<TData>
    {
        public int Size { get; }

        private readonly TData[] data;
        private readonly DeviceBuffer buffer;
        private readonly DeferredRenderer renderer;
        private readonly int elementSize;
        private ResourceReference cachedReference;
        private ulong cachedReferenceFrame = ulong.MaxValue;

        public DeferredShaderStorageBufferObject(DeferredRenderer renderer, int ssboSize)
        {
            Trace.Assert(ThreadSafety.IsDrawThread);

            this.renderer = renderer;

            elementSize = Unsafe.SizeOf<TData>();

            Size = ssboSize;
            buffer = renderer.Factory.CreateBuffer(new BufferDescription((uint)(elementSize * Size), BufferUsage.StructuredBufferReadOnly | BufferUsage.Dynamic, (uint)elementSize, true));

            data = new TData[Size];
        }

        public ResourceReference GetReference()
        {
            ulong frameIndex = renderer.FrameIndex;
            if (cachedReferenceFrame != frameIndex)
            {
                cachedReference = renderer.Context.Reference(this);
                cachedReferenceFrame = frameIndex;
            }

            return cachedReference;
        }

        public TData this[int index]
        {
            get => data[index];
            set
            {
                if (value.Equals(data[index]))
                    return;

                data[index] = value;
                renderer.Context.EnqueueEvent(SetShaderStorageBufferObjectDataEvent.Create(renderer, this, index, value));
            }
        }

        public void Write(int index, MemoryReference memory)
            => memory.WriteTo(renderer.Context, buffer, index * elementSize);

        private ResourceLayout? cachedLayout;
        private ResourceSet? cachedResourceSet;

        public ResourceSet GetResourceSet(ResourceLayout layout)
        {
            if (cachedResourceSet == null || !ReferenceEquals(cachedLayout, layout))
            {
                if (cachedResourceSet != null)
                    renderer.ScheduleDisposal(static s => s.Dispose(), cachedResourceSet);

                cachedLayout = layout;
                cachedResourceSet = renderer.Factory.CreateResourceSet(new ResourceSetDescription(layout, buffer));
            }

            return cachedResourceSet;
        }

        public void ResetCounters()
        {
        }

        public void Dispose()
        {
            cachedResourceSet?.Dispose();
            cachedResourceSet = null;
            cachedLayout = null;

            buffer.Dispose();
        }
    }
}
