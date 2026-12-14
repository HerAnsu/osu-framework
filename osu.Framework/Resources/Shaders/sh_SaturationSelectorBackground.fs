#ifndef SATURATION_SELECTOR_BACKGROUND_FS
#define SATURATION_SELECTOR_BACKGROUND_FS

#undef HIGH_PRECISION_VERTEX
#define HIGH_PRECISION_VERTEX

#include "sh_Utils.h"
#include "sh_Masking.h"

layout(location = 2) in highp vec2 v_TexCoord;

layout(location = 0) out vec4 o_Colour;

void main(void)
{
    highp float y = v_TexCoord.y / (v_TexRect.w - v_TexRect.y);
    o_Colour = getRoundedColor(vec4(vec3(1.0 - y), 1.0), v_TexCoord);
}

#endif