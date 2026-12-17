#ifndef TEXTURE2D_VS
#define TEXTURE2D_VS

#include "sh_Utils.h"

layout(location = 0) in highp vec2 m_Position;
layout(location = 1) in lowp vec4 m_Colour;
layout(location = 2) in highp vec2 m_TexCoord;
layout(location = 3) in highp vec4 m_TexRect;
layout(location = 4) in mediump vec2 m_BlendRange;
layout(location = 5) in highp float m_BackbufferDrawDepth;

layout(location = 0) out highp vec2 v_MaskingPosition;
layout(location = 1) out lowp vec4 v_Colour;
layout(location = 2) out highp vec2 v_TexCoord;
layout(location = 3) out highp vec4 v_TexRect;
layout(location = 4) out mediump vec2 v_BlendRange;

void main(void)
{
    if (g_IsMasking)
    {
        // Transform from screen space to masking space, skipping perspective divide for affine 2D transforms.
        if (g_ToMaskingSpace[0].z == 0.0 && g_ToMaskingSpace[1].z == 0.0 && g_ToMaskingSpace[2].z == 1.0)
        {
            v_MaskingPosition = g_ToMaskingSpace[0].xy * m_Position.x + g_ToMaskingSpace[1].xy * m_Position.y + g_ToMaskingSpace[2].xy;
        }
        else
        {
            highp vec3 maskingPos = g_ToMaskingSpace * vec3(m_Position, 1.0);
            v_MaskingPosition = maskingPos.xy / maskingPos.z;
        }
    }
    else
    {
        v_MaskingPosition = vec2(0.0);
    }

    v_Colour = m_Colour;
    v_TexCoord = m_TexCoord;
    v_TexRect = m_TexRect;
    v_BlendRange = m_BlendRange;

    gl_Position = g_ProjMatrix * vec4(m_Position, 1.0, 1.0);

    if (g_BackbufferDraw)
        gl_Position.z = m_BackbufferDrawDepth;
}

#endif