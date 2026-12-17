// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using osu.Framework.Graphics.Veldrid.Pipelines;
using Veldrid;

namespace osu.Framework.Graphics.Veldrid
{
    internal class VeldridStagingTexturePool : VeldridStagingResourcePool<Texture>
    {
        public VeldridStagingTexturePool(GraphicsPipeline pipeline)
            : base(pipeline, nameof(VeldridStagingTexturePool))
        {
        }

        public Texture Get(int width, int height, PixelFormat format)
        {
            int bestIndex = -1;
            long bestArea = long.MaxValue;

            for (int i = AvailableCount - 1; i >= 0; i--)
            {
                Texture candidate = GetAvailableResource(i);

                if (candidate.Format != format || candidate.Width < width || candidate.Height < height)
                    continue;

                if (candidate.Width == width && candidate.Height == height)
                    return TakeAvailable(i);

                long area = (long)candidate.Width * candidate.Height;

                if (area < bestArea)
                {
                    bestArea = area;
                    bestIndex = i;
                }
            }

            if (bestIndex >= 0)
                return TakeAvailable(bestIndex);

            var texture = Pipeline.Factory.CreateTexture(TextureDescription.Texture2D((uint)width, (uint)height, 1, 1, format, TextureUsage.Staging));
            AddNewResource(texture);
            return texture;
        }
    }
}
