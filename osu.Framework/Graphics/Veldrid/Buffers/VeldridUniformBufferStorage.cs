// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Runtime.InteropServices;
using osu.Framework.Platform;
using Veldrid;

namespace osu.Framework.Graphics.Veldrid.Buffers
{
    internal class VeldridUniformBufferStorage<TData> : IDisposable
        where TData : unmanaged, IEquatable<TData>
    {
        private static readonly uint buffer_size = (uint)Marshal.SizeOf<TData>();

        private readonly VeldridRenderer renderer;
        private readonly DeviceBuffer buffer;
        private readonly NativeMemoryTracker.NativeMemoryLease memoryLease;

        private ResourceSet? set;
        private TData data;

        public VeldridUniformBufferStorage(VeldridRenderer renderer)
        {
            this.renderer = renderer;

            buffer = renderer.Factory.CreateBuffer(new BufferDescription(buffer_size, BufferUsage.UniformBuffer));
            memoryLease = NativeMemoryTracker.AddMemory(this, buffer.SizeInBytes);
        }

        public ref readonly TData DataRef => ref data;

        public TData Data
        {
            get => data;
            set => SetData(in value);
        }

        public void SetData(in TData value)
        {
            data = value;
            renderer.BufferUpdateCommands.UpdateBuffer(buffer, 0, ref data);
        }

        public ResourceSet GetResourceSet(ResourceLayout layout) => set ??= renderer.Factory.CreateResourceSet(new ResourceSetDescription(layout, buffer));

        ~VeldridUniformBufferStorage()
        {
            Dispose(false);
        }

        public void Dispose()
        {
            Dispose(true);
            GC.SuppressFinalize(this);
        }

        protected bool IsDisposed { get; private set; }

        protected virtual void Dispose(bool disposing)
        {
            if (IsDisposed)
                return;

            renderer.ScheduleDisposal(static s =>
            {
                s.buffer.Dispose();
                s.memoryLease.Dispose();
                s.set?.Dispose();
            }, this);

            IsDisposed = true;
        }
    }
}
