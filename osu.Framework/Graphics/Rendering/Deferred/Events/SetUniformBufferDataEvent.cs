// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using osu.Framework.Graphics.Rendering.Deferred.Allocation;

namespace osu.Framework.Graphics.Rendering.Deferred.Events
{
    internal readonly record struct SetUniformBufferDataEvent(ResourceReference Buffer, MemoryReference Data)
    {
        public static RenderEvent Create<T>(DeferredRenderer renderer, IDeferredUniformBuffer uniformBuffer, in T data)
            where T : unmanaged, IEquatable<T>
            => RenderEvent.Create(new SetUniformBufferDataEvent(renderer.Context.Reference(uniformBuffer), renderer.Context.AllocateObject(in data)));

        public static RenderEvent Create<T>(DeferredRenderer renderer, ResourceReference bufferRef, in T data)
            where T : unmanaged, IEquatable<T>
            => RenderEvent.Create(new SetUniformBufferDataEvent(bufferRef, renderer.Context.AllocateObject(in data)));
    }
}
