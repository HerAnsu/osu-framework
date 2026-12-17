// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System.Collections.Generic;
using osu.Framework.Graphics.Rendering;
using osu.Framework.Graphics.Rendering.Deferred;
using osu.Framework.Graphics.Rendering.Deferred.Allocation;

namespace osu.Framework.Graphics.Veldrid.Textures
{
    internal interface IVeldridTexture : INativeTexture
    {
        IReadOnlyList<VeldridTextureResources> GetResourceList();

        ResourceReference GetReference(DeferredContext context) => context.Reference(this);
    }
}
