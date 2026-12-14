#ifndef PATH_PREPASS_FS
#define PATH_PREPASS_FS

#include "sh_CircularProgressUtils.h"
#include "sh_Utils.h"

layout(location = 0) in highp vec2 v_Position;
layout(location = 1) in highp vec2 v_StartPos;
layout(location = 2) in highp vec2 v_EndPos;

layout(std140, set = 0, binding = 0) uniform m_PathParameters
{
	mediump float radius;
};

layout(location = 0) out mediump float o_Colour;

void main(void) 
{
    highp vec2 dir = v_EndPos - v_StartPos;
    highp float lineLengthSquared = dot(dir, dir);
    highp vec2 dir2 = v_Position - v_StartPos;

    highp vec2 closestOffset = lineLengthSquared < 0.000001
        ? dir2
        : dir2 - dir * clamp(dot(dir2, dir) / lineLengthSquared, 0.0, 1.0);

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