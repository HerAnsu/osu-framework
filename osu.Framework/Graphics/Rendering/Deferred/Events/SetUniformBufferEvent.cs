// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using osu.Framework.Graphics.Rendering.Deferred.Allocation;
using osu.Framework.Graphics.Veldrid.Shaders;

namespace osu.Framework.Graphics.Rendering.Deferred.Events
{
    internal readonly record struct SetUniformBufferEvent(int BlockId, ResourceReference Buffer)
    {
        public static RenderEvent Create(DeferredRenderer renderer, string name, IUniformBuffer buffer)
            => RenderEvent.Create(new SetUniformBufferEvent(
                VeldridShader.GetUniformBlockId(name),
                buffer is IDeferredUniformBuffer deferred ? deferred.GetReference() : renderer.Context.Reference(buffer)));
    }
}
