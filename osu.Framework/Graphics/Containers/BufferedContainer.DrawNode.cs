// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

#nullable disable

using System.Collections.Generic;
using osuTK;
using osuTK.Graphics;
using osu.Framework.Graphics.Primitives;
using osu.Framework.Graphics.Shaders;
using System;
using System.Runtime.InteropServices;
using osu.Framework.Graphics.Colour;
using osu.Framework.Graphics.Rendering;
using osu.Framework.Graphics.Shaders.Types;
using osu.Framework.Utils;

namespace osu.Framework.Graphics.Containers
{
    public partial class BufferedContainer<T>
    {
        private class BufferedContainerDrawNode : BufferedDrawNode, ICompositeDrawNode
        {
            protected new BufferedContainer<T> Source => (BufferedContainer<T>)base.Source;

            protected new CompositeDrawableDrawNode Child => (CompositeDrawableDrawNode)base.Child;

            private bool drawOriginal;
            private ColourInfo finalEffectColour;
            private BlendingParameters effectBlending;
            private EffectPlacement effectPlacement;

            private Vector2 blurSigma;
            private Vector2I blurRadius;
            private float blurRotation;
            private float grayscaleStrength;

            private long updateVersion;
            private IShader blurShader;
            private IShader grayscaleShader;

            public BufferedContainerDrawNode(BufferedContainer<T> source, BufferedContainerDrawNodeSharedData sharedData)
                : base(source, new CompositeDrawableDrawNode(source), sharedData)
            {
            }

            public override void ApplyState()
            {
                base.ApplyState();

                updateVersion = Source.updateVersion;

                finalEffectColour = DrawColourInfo.Colour;
                finalEffectColour.ApplyChild(Source.EffectColour);
                effectBlending = Source.DrawEffectBlending;
                effectPlacement = Source.EffectPlacement;

                drawOriginal = Source.DrawOriginal;
                blurSigma = Source.BlurSigma;
                blurRadius = blurSigma == Vector2.Zero ? Vector2I.Zero : new Vector2I(Blur.KernelSize(blurSigma.X), Blur.KernelSize(blurSigma.Y));
                blurRotation = Source.BlurRotation;
                grayscaleStrength = Source.GrayscaleStrength;

                blurShader = Source.blurShader;
                grayscaleShader = Source.grayscaleShader;
            }

            protected override long GetDrawVersion() => updateVersion;

            protected override void PopulateContents(IRenderer renderer)
            {
                base.PopulateContents(renderer);

                if (blurRadius.X > 0 || blurRadius.Y > 0 || grayscaleStrength > 0)
                {
                    renderer.PushScissorState(false);

                    if (blurRadius.X > 0 || blurRadius.Y > 0)
                    {
                        Vector2 fbSize = SharedData.MainBuffer.Size;
                        int downsampleScale = 1;

                        if (blurRotation == 0
                            && grayscaleStrength == 0
                            && !SharedData.PixelSnapping
                            && blurSigma.X >= 4f
                            && blurSigma.Y >= 4f
                            && fbSize.X >= 16
                            && fbSize.Y >= 16)
                        {
                            downsampleScale = blurSigma.X >= 10f && blurSigma.Y >= 10f && fbSize.X >= 64 && fbSize.Y >= 64 ? 4 : 2;
                        }

                        if (downsampleScale > 1)
                        {
                            Vector2 stepSize = new Vector2(Math.Max(1, MathF.Ceiling(fbSize.X * 0.5f)), Math.Max(1, MathF.Ceiling(fbSize.Y * 0.5f)));

                            if (downsampleScale == 4)
                            {
                                IFrameBuffer halfTarget = ((BufferedContainerDrawNodeSharedData)SharedData).GetDownsampleHalfBuffer(renderer);
                                downsampleFrameBuffer(renderer, SharedData.MainBuffer, halfTarget, stepSize);

                                stepSize = new Vector2(Math.Max(1, MathF.Ceiling(stepSize.X * 0.5f)), Math.Max(1, MathF.Ceiling(stepSize.Y * 0.5f)));
                                downsampleFrameBuffer(renderer, halfTarget, SharedData.GetNextEffectBuffer(), stepSize);
                            }
                            else
                            {
                                downsampleFrameBuffer(renderer, SharedData.MainBuffer, SharedData.GetNextEffectBuffer(), stepSize);
                            }

                            float scaledSigmaX = blurSigma.X / downsampleScale;
                            float scaledSigmaY = blurSigma.Y / downsampleScale;
                            int scaledRadiusX = Blur.KernelSize(scaledSigmaX);
                            int scaledRadiusY = Blur.KernelSize(scaledSigmaY);

                            if (scaledRadiusX > 0) drawBlurredFrameBuffer(renderer, scaledRadiusX, scaledSigmaX, Vector2.UnitX, stepSize);
                            if (scaledRadiusY > 0) drawBlurredFrameBuffer(renderer, scaledRadiusY, scaledSigmaY, Vector2.UnitY, stepSize);
                        }
                        else
                        {
                            Vector2 dirX;
                            Vector2 dirY;

                            if (blurRotation == 0)
                            {
                                dirX = Vector2.UnitX;
                                dirY = Vector2.UnitY;
                            }
                            else
                            {
                                (float sin, float cos) = MathF.SinCos(float.DegreesToRadians(blurRotation));
                                dirX = new Vector2(cos, sin);
                                dirY = new Vector2(-sin, cos);
                            }

                            if (blurRadius.X > 0) drawBlurredFrameBuffer(renderer, blurRadius.X, blurSigma.X, dirX);
                            if (blurRadius.Y > 0) drawBlurredFrameBuffer(renderer, blurRadius.Y, blurSigma.Y, dirY);
                        }
                    }

                    if (grayscaleStrength > 0) drawGrayscaleFrameBuffer(renderer, grayscaleStrength);

                    renderer.PopScissorState();
                }
            }

            protected override void DrawContents(IRenderer renderer)
            {
                if (drawOriginal && effectPlacement == EffectPlacement.InFront)
                    base.DrawContents(renderer);

                renderer.SetBlend(effectBlending);
                renderer.DrawFrameBuffer(SharedData.CurrentEffectBuffer, DrawRectangle, finalEffectColour);

                if (drawOriginal && effectPlacement == EffectPlacement.Behind)
                    base.DrawContents(renderer);
            }

            private IUniformBuffer<BlurParameters> blurParametersBuffer;
            private IUniformBuffer<GrayscaleParameters> grayscaleParametersBuffer;

            private void downsampleFrameBuffer(IRenderer renderer, IFrameBuffer current, IFrameBuffer target, Vector2 targetSize)
            {

                int width = (int)targetSize.X;
                int height = (int)targetSize.Y;

                renderer.SetBlend(BlendingParameters.None);

                target.Size = targetSize;
                target.Bind();

                renderer.PushViewport(new RectangleI(0, 0, width, height));
                renderer.PushScissor(new RectangleI(0, 0, width, height));
                renderer.PushOrtho(new RectangleF(0, 0, width, height));
                renderer.PushMaskingInfo(new MaskingInfo
                {
                    ScreenSpaceAABB = new RectangleI(0, 0, width, height),
                    MaskingRect = new RectangleF(0, 0, width, height),
                    ToMaskingSpace = Matrix3.Identity,
                    BlendRange = 1,
                    AlphaExponent = 1,
                }, true);

                BindTextureShader(renderer);
                renderer.DrawFrameBuffer(current, new RectangleF(0, 0, width, height), ColourInfo.SingleColour(Color4.White));
                UnbindTextureShader(renderer);

                renderer.PopMaskingInfo();
                renderer.PopOrtho();
                renderer.PopScissor();
                renderer.PopViewport();

                target.Unbind();
            }

            private void drawBlurredFrameBuffer(IRenderer renderer, int kernelRadius, float sigma, Vector2 direction, Vector2? targetSizeOverride = null)
            {
                blurParametersBuffer ??= renderer.CreateUniformBuffer<BlurParameters>();

                IFrameBuffer current = SharedData.CurrentEffectBuffer;
                IFrameBuffer target = SharedData.GetNextEffectBuffer();

                renderer.SetBlend(BlendingParameters.None);

                if (targetSizeOverride is { } targetSize)
                {
                    int width = (int)targetSize.X;
                    int height = (int)targetSize.Y;

                    target.Size = targetSize;
                    target.Bind();

                    renderer.PushViewport(new RectangleI(0, 0, width, height));
                    renderer.PushScissor(new RectangleI(0, 0, width, height));
                    renderer.PushOrtho(new RectangleF(0, 0, width, height));

                    blurParametersBuffer.Data = new BlurParameters
                    {
                        Radius = kernelRadius,
                        Sigma = sigma,
                        TexSize = current.Size,
                        Direction = direction
                    };

                    blurShader.BindUniformBlock("m_BlurParameters", blurParametersBuffer);
                    blurShader.Bind();
                    renderer.DrawFrameBuffer(current, new RectangleF(0, 0, width, height), ColourInfo.SingleColour(Color4.White));
                    blurShader.Unbind();

                    renderer.PopOrtho();
                    renderer.PopScissor();
                    renderer.PopViewport();

                    target.Unbind();
                }
                else
                {
                    using (BindFrameBuffer(target))
                    {
                        blurParametersBuffer.Data = new BlurParameters
                        {
                            Radius = kernelRadius,
                            Sigma = sigma,
                            TexSize = current.Size,
                            Direction = direction
                        };

                        blurShader.BindUniformBlock("m_BlurParameters", blurParametersBuffer);
                        blurShader.Bind();
                        renderer.DrawFrameBuffer(current, new RectangleF(0, 0, current.Texture.Width, current.Texture.Height), ColourInfo.SingleColour(Color4.White));
                        blurShader.Unbind();
                    }
                }
            }

            private void drawGrayscaleFrameBuffer(IRenderer renderer, float strength)
            {
                grayscaleParametersBuffer ??= renderer.CreateUniformBuffer<GrayscaleParameters>();

                IFrameBuffer current = SharedData.CurrentEffectBuffer;
                IFrameBuffer target = SharedData.GetNextEffectBuffer();

                renderer.SetBlend(BlendingParameters.None);

                using (BindFrameBuffer(target))
                {
                    grayscaleParametersBuffer.Data = new GrayscaleParameters
                    {
                        Strength = strength
                    };

                    grayscaleShader.BindUniformBlock("m_GrayscaleParameters", grayscaleParametersBuffer);
                    grayscaleShader.Bind();
                    renderer.DrawFrameBuffer(current, new RectangleF(0, 0, current.Texture.Width, current.Texture.Height), ColourInfo.SingleColour(Color4.White));
                    grayscaleShader.Unbind();
                }
            }

            public List<DrawNode> Children
            {
                get => Child.Children;
                set => Child.Children = value;
            }

            public bool AddChildDrawNodes => RequiresRedraw;

            protected override void Dispose(bool isDisposing)
            {
                base.Dispose(isDisposing);
                blurParametersBuffer?.Dispose();
                grayscaleParametersBuffer?.Dispose();
            }

            [StructLayout(LayoutKind.Sequential, Pack = 1)]
            private record struct BlurParameters
            {
                public UniformVector2 TexSize;
                public UniformInt Radius;
                public UniformFloat Sigma;
                public UniformVector2 Direction;
                private readonly UniformPadding8 pad1;
            }

            [StructLayout(LayoutKind.Sequential, Pack = 1)]
            private record struct GrayscaleParameters
            {
                public UniformFloat Strength;
                private readonly UniformPadding12 pad1;
            }
        }

        private class BufferedContainerDrawNodeSharedData : BufferedDrawNodeSharedData
        {
            private IFrameBuffer downsampleHalfBuffer;

            public BufferedContainerDrawNodeSharedData(TexturePixelFormat mainBufferTextureFormat, RenderBufferFormat[] mainBufferFormats, bool pixelSnapping, bool clipToRootNode)
                : base(2, mainBufferTextureFormat, mainBufferFormats, pixelSnapping, clipToRootNode)
            {
            }

            public IFrameBuffer GetDownsampleHalfBuffer(IRenderer renderer)
                => downsampleHalfBuffer ??= renderer.CreateFrameBuffer(filteringMode: osu.Framework.Graphics.Textures.TextureFilteringMode.Linear);

            protected override void Dispose(bool isDisposing)
            {
                base.Dispose(isDisposing);
                downsampleHalfBuffer?.Dispose();
                downsampleHalfBuffer = null;
            }
        }
    }
}
