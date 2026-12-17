#ifndef PATH_PREPASS_VS
#define PATH_PREPASS_VS

#include "sh_Utils.h"

layout(location = 0) in highp vec2 m_Position;
layout(location = 1) in highp vec2 m_StartPos;
layout(location = 2) in highp vec2 m_EndPos;

layout(location = 0) out highp vec2 v_Offset;
layout(location = 1) out highp vec2 v_Dir;
layout(location = 2) out highp float v_InvLenSq;

void main(void)
{
    highp vec2 dir = m_EndPos - m_StartPos;
    highp float lenSq = dot(dir, dir);

    v_Offset = m_Position - m_StartPos;
    v_Dir = dir;
    v_InvLenSq = lenSq < 0.000001 ? 0.0 : 1.0 / lenSq;
    gl_Position = g_ProjMatrix * vec4(m_Position, 1.0, 1.0);
}

#endif