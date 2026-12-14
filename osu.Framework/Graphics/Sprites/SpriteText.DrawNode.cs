// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using osu.Framework.Graphics.Colour;
using osu.Framework.Graphics.Primitives;
using osu.Framework.Graphics.Rendering;
using osu.Framework.Graphics.Textures;
using osuTK;
using osuTK.Graphics;

namespace osu.Framework.Graphics.Sprites
{
    public partial class SpriteText
    {
        internal class SpriteTextDrawNode : TexturedShaderDrawNode
        {
            protected new SpriteText Source => (SpriteText)base.Source;

            private bool shadow;
            private ColourInfo finalShadowColour;
            private Vector2 shadowOffset;

            private List<ScreenSpaceCharacterPart>? parts;

            public SpriteTextDrawNode(SpriteText source)
                : base(source)
            {
            }

            public override void ApplyState()
            {
                base.ApplyState();

                updateScreenSpaceCharacters();
                shadow = Source.Shadow;

                if (shadow)
                {
                    shadowOffset = Source.premultipliedShadowOffset;

                    // Adjust shadow alpha based on highest component intensity to avoid muddy display of darker text.
                    // Squared result for quadratic fall-off gives the best visual result.
                    var avgColour = (Color4)DrawColourInfo.Colour.AverageColour;
                    float maxComponent = Math.Max(Math.Max(avgColour.R, avgColour.G), avgColour.B);
                    float shadowAlpha = maxComponent * maxComponent;

                    finalShadowColour = DrawColourInfo.Colour;
                    finalShadowColour.ApplyChild(((ColourInfo)Source.ShadowColour).MultiplyAlpha(shadowAlpha));
                }
            }

            protected override void Draw(IRenderer renderer)
            {
                Debug.Assert(parts != null);

                base.Draw(renderer);

                if (parts.Count == 0)
                    return;

                BindTextureShader(renderer);

                ReadOnlySpan<ScreenSpaceCharacterPart> span = CollectionsMarshal.AsSpan(parts);

                if (shadow)
                {
                    for (int i = 0; i < span.Length; i++)
                    {
                        ref readonly var part = ref span[i];
                        var shadowQuad = part.DrawQuad;

                        renderer.DrawQuad(part.Texture,
                            new Quad(
                                shadowQuad.TopLeft + shadowOffset,
                                shadowQuad.TopRight + shadowOffset,
                                shadowQuad.BottomLeft + shadowOffset,
                                shadowQuad.BottomRight + shadowOffset),
                            finalShadowColour, inflationPercentage: part.InflationPercentage);

                        renderer.DrawQuad(part.Texture, part.DrawQuad, DrawColourInfo.Colour, inflationPercentage: part.InflationPercentage);
                    }
                }
                else
                {
                    for (int i = 0; i < span.Length; i++)
                    {
                        ref readonly var part = ref span[i];
                        renderer.DrawQuad(part.Texture, part.DrawQuad, DrawColourInfo.Colour, inflationPercentage: part.InflationPercentage);
                    }
                }

                UnbindTextureShader(renderer);
            }

            /// <summary>
            /// The characters in screen space. These are ready to be drawn.
            /// </summary>
            private void updateScreenSpaceCharacters()
            {
                var characters = Source.characters;
                int partCount = characters.Count;

                if (parts == null)
                    parts = new List<ScreenSpaceCharacterPart>(partCount);
                else
                {
                    parts.Clear();
                    parts.EnsureCapacity(partCount);
                }

                if (partCount == 0)
                    return;

                Vector2 inflationAmount = DrawInfo.MatrixInverse.ExtractScale().Xy;
                Matrix3 matrix = DrawInfo.Matrix;

                for (int i = 0; i < partCount; i++)
                {
                    var character = characters[i];
                    RectangleF drawRect = character.DrawRectangle;

                    parts.Add(new ScreenSpaceCharacterPart
                    {
                        DrawQuad = Quad.FromRectangle(drawRect.Inflate(inflationAmount), in matrix),
                        InflationPercentage = new Vector2(
                            drawRect.Width == 0 ? 0 : inflationAmount.X / drawRect.Width,
                            drawRect.Height == 0 ? 0 : inflationAmount.Y / drawRect.Height),
                        Texture = character.Texture
                    });
                }
            }
        }

        /// <summary>
        /// A character of a <see cref="SpriteText"/> provided with screen space draw coordinates.
        /// </summary>
        internal struct ScreenSpaceCharacterPart
        {
            /// <summary>
            /// The screen-space quad for the character to be drawn in.
            /// </summary>
            public Quad DrawQuad;

            /// <summary>
            /// Extra padding for the character's texture.
            /// </summary>
            public Vector2 InflationPercentage;

            /// <summary>
            /// The texture to draw the character with.
            /// </summary>
            public Texture Texture;
        }
    }
}
