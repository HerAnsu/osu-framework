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

    highp float dst = max(pixelPos.x, pixelPos.y) > radius ? radius - min(pixelPos.x, pixelPos.y) : distance(pixelPos, vec2(radius));

    highp float alpha = v_BlendRange.x == 0.0 ? float(dst < radius) : clamp((radius - dst) / v_BlendRange.x, 0.0, 1.0);

    o_Colour = getRoundedColor(vec4(vec3(1.0), alpha), vec2(0.0));
}

#endif
