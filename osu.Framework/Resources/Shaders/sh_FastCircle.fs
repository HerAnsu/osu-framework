#ifndef FAST_CIRCLE_FS
#define FAST_CIRCLE_FS

#undef HIGH_PRECISION_VERTEX
#define HIGH_PRECISION_VERTEX

#include "sh_Utils.h"
#include "sh_Masking.h"

layout(location = 2) in highp vec2 v_TexCoord;

layout(location = 0) out vec4 o_Colour;

void main(void)
{
    highp vec2 halfSize = v_TexRect.zw * 0.5;
    highp vec2 pixelPos = halfSize - abs(v_TexCoord - halfSize);
    highp float radius = min(halfSize.x, halfSize.y);

    highp float alpha;

    if (max(pixelPos.x, pixelPos.y) > radius)
    {
        highp float dst = radius - min(pixelPos.x, pixelPos.y);
        alpha = v_BlendRange.x == 0.0 ? float(dst < radius) : clamp((radius - dst) / v_BlendRange.x, 0.0, 1.0);
    }
    else
    {
        highp vec2 delta = vec2(radius) - pixelPos;
        highp float distSq = dot(delta, delta);
        highp float radiusSq = radius * radius;

        if (distSq >= radiusSq)
            alpha = 0.0;
        else if (v_BlendRange.x == 0.0)
            alpha = 1.0;
        else
            alpha = clamp((radius - sqrt(distSq)) / v_BlendRange.x, 0.0, 1.0);
    }

    if (!g_IsMasking)
    {
        o_Colour = alpha <= 0.0 ? vec4(0.0) : vec4(v_Colour.rgb, v_Colour.a * alpha);
        return;
    }

    if (alpha <= 0.0 && !g_DiscardInner)
    {
        o_Colour = vec4(0.0);
        return;
    }

    o_Colour = getRoundedColor(vec4(vec3(1.0), alpha), vec2(0.0));
}

#endif
