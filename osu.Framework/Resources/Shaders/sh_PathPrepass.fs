#ifndef PATH_PREPASS_FS
#define PATH_PREPASS_FS

#include "sh_Utils.h"

layout(location = 0) in highp vec2 v_Offset;
layout(location = 1) in highp vec2 v_Dir;
layout(location = 2) in highp float v_InvLenSq;

layout(std140, set = 0, binding = 0) uniform m_PathParameters
{
	mediump float radius;
};

layout(location = 0) out mediump float o_Colour;

void main(void) 
{
    highp float t = clamp(dot(v_Offset, v_Dir) * v_InvLenSq, 0.0, 1.0);
    highp vec2 closestOffset = v_Offset - v_Dir * t;

    highp float distSq = dot(closestOffset, closestOffset);
    highp float radiusSq = radius * radius;
    if (distSq >= radiusSq)
    {
        o_Colour = 0.0;
        return;
    }

    o_Colour = 1.0 - sqrt(distSq) / radius;
}

#endif