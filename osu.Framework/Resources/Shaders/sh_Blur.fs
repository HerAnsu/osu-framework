#ifndef BLUR_FS
#define BLUR_FS

#include "sh_Utils.h"

#undef INV_SQRT_2PI
#define INV_SQRT_2PI 0.39894

layout(location = 2) in mediump vec2 v_TexCoord;

layout(std140, set = 0, binding = 0) uniform m_BlurParameters
{
	mediump vec2 g_TexSize;
	int g_Radius;
	mediump float g_Sigma;
	highp vec2 g_BlurDirection;
};

layout(set = 1, binding = 0) uniform lowp texture2D m_Texture;
layout(set = 1, binding = 1) uniform lowp sampler m_Sampler;

layout(location = 0) out vec4 o_Colour;

lowp vec4 blur(int radius, highp vec2 direction, mediump vec2 texCoord, mediump vec2 texSize, mediump float sigma)
{
	highp float invNegTwoSigmaSq = -0.5 / (sigma * sigma);
	highp vec2 stepDir = direction / texSize;
	highp vec2 stepDir2 = stepDir * 2.0;
	highp vec2 offset = stepDir * 1.5;

	// Gaussian recurrence for x_k = 1.5, 3.5, 5.5, ...:
	// exp(a * (x + 2)^2) = exp(a * x^2) * exp(4a * (x + 1)), with ratio stepping by exp(8a).
	highp float factor = 2.0 * exp(2.25 * invNegTwoSigmaSq);
	highp float ratio = exp(10.0 * invNegTwoSigmaSq);
	highp float ratioStep = exp(8.0 * invNegTwoSigmaSq);

	highp vec4 sum = texture(sampler2D(m_Texture, m_Sampler), texCoord);
	highp float totalFactor = 1.0;

	for (int i = 2; i <= 200; i += 2)
	{
		totalFactor += 2.0 * factor;
		sum += (texture(sampler2D(m_Texture, m_Sampler), texCoord + offset)
		      + texture(sampler2D(m_Texture, m_Sampler), texCoord - offset)) * factor;
		if (i >= radius)
			break;
		factor *= ratio;
		ratio *= ratioStep;
		offset += stepDir2;
	}

	// this is supposed to be unnecessary with https://github.com/ppy/veldrid-spirv/pull/4,
	// but blurring is still broken on some Apple devices when removing it (at least on an M2 iPad Pro and an iPhone 12).
	// todo: investigate this.
	float one = g_BackbufferDraw ? 0 : 1;

	return sum / totalFactor * one;
}

void main(void)
{
	o_Colour = blur(g_Radius, g_BlurDirection, v_TexCoord, g_TexSize, g_Sigma);
}

#endif