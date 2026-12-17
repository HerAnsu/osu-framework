// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using osu.Framework.Development;
using osu.Framework.Graphics.Rendering.Deferred.Allocation;
using osu.Framework.Graphics.Rendering.Deferred.Events;
using osu.Framework.Graphics.Veldrid.Buffers;
using osu.Framework.Statistics;
using Veldrid;

namespace osu.Framework.Graphics.Rendering.Deferred
{
    internal class DeferredUniformBuffer<TData> : IUniformBuffer<TData>, IDeferredUniformBuffer
        where TData : unmanaged, IEquatable<TData>
    {
        private readonly DeferredRenderer renderer;

        private TData data;
        private ChunkReference currentChunk;
        private uint currentOffsetInBytes;
        private uint lastDisposalCount;
        private ResourceReference cachedBufferReference;
        private ulong cachedBufferReferenceFrame = ulong.MaxValue;
        private bool hasUploadedThisFrame;

        private ChunkReference lastChunk;
        private ResourceLayout? lastLayout;
        private ResourceSet? lastResourceSet;

        public uint CurrentOffsetInBytes => currentOffsetInBytes;

        public DeferredUniformBuffer(DeferredRenderer renderer)
        {
            Trace.Assert(ThreadSafety.IsDrawThread);

            this.renderer = renderer;
        }

        public ResourceReference GetReference()
        {
            ulong frameIndex = renderer.FrameIndex;
            if (cachedBufferReferenceFrame != frameIndex)
            {
                cachedBufferReference = renderer.Context.Reference(this);
                cachedBufferReferenceFrame = frameIndex;
            }

            return cachedBufferReference;
        }

        TData IUniformBuffer<TData>.Data
        {
            get => data;
            set
            {
                if (hasUploadedThisFrame && data.Equals(value))
                    return;

                data = value;

                if (!hasUploadedThisFrame)
                {
                    hasUploadedThisFrame = true;
                    GetReference();
                    renderer.RegisterUniformBufferForReset(this);
                }

                UniformBufferReference range = renderer.Context.UniformBufferManager.WriteDirect(in data);
                renderer.Context.EnqueueEvent(RenderEvent.Create(new SetUniformBufferDataRangeEvent(cachedBufferReference, range)));

                FrameStatistics.Increment(StatisticsCounterType.UniformUpl);
            }
        }

        public void EnsureDataUploaded()
        {
            if (hasUploadedThisFrame)
                return;

            hasUploadedThisFrame = true;
            GetReference();
            renderer.RegisterUniformBufferForReset(this);

            UniformBufferReference range = renderer.Context.UniformBufferManager.WriteDirect(in data);
            renderer.Context.EnqueueEvent(RenderEvent.Create(new SetUniformBufferDataRangeEvent(cachedBufferReference, range)));

            FrameStatistics.Increment(StatisticsCounterType.UniformUpl);
        }

        public UniformBufferReference Write(in MemoryReference memory)
            => renderer.Context.UniformBufferManager.Write(memory);

        public void Activate(UniformBufferChunk chunk, uint offsetInBytes)
        {
            currentChunk = new ChunkReference(renderer, chunk);
            currentOffsetInBytes = offsetInBytes;
        }

        ResourceSet IVeldridUniformBuffer.GetResourceSet(ResourceLayout layout)
        {
            var manager = renderer.Context.UniformBufferManager;
            uint disposalCount = manager.BufferDisposalCount;

            if (lastResourceSet != null
                && lastDisposalCount == disposalCount
                && ReferenceEquals(lastLayout, layout)
                && lastChunk.Equals(currentChunk))
            {
                return lastResourceSet;
            }

            ResourceSet existing = manager.GetResourceSet(currentChunk.Buffer, currentChunk.Offset, currentChunk.Size, layout);
            lastChunk = currentChunk;
            lastLayout = layout;
            lastResourceSet = existing;
            lastDisposalCount = disposalCount;
            return existing;
        }

        void IVeldridUniformBuffer.ResetCounters()
        {
            currentChunk = default;
            currentOffsetInBytes = 0;
            hasUploadedThisFrame = false;
        }

        public void Dispose()
        {
            Dispose(true);
            GC.SuppressFinalize(this);
        }

        protected virtual void Dispose(bool disposing)
        {
            lastResourceSet = null;
            lastLayout = null;
            lastChunk = default;
        }

        private readonly record struct ChunkReference
        {
            public readonly DeviceBuffer Buffer;
            public readonly int Size;
            public readonly int Offset;

            public ChunkReference(DeferredRenderer renderer, UniformBufferChunk chunk)
            {
                Buffer = renderer.Context.Dereference<DeviceBuffer>(chunk.Buffer);
                Size = chunk.Size;
                Offset = chunk.Offset;
            }
        }
    }
}
