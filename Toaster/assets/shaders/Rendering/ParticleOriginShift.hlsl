#type compute
#include "ParticleCommon.hlsli"

RWStructuredBuffer<GPUParticle> ParticleBuffer : register(u0);
RWStructuredBuffer<uint> AliveList : register(u1);
RWStructuredBuffer<uint> Counters : register(u2);

cbuffer ParticleShiftCB : register(b2)
{
    float3 OriginShift;
    float _Pad0;
};

[numthreads(PARTICLE_THREADGROUP_SIZE, 1, 1)]
void main( uint3 DTid : SV_DispatchThreadID )
{
    if (DTid.x >= Counters[PARTICLECOUNTER_ALIVE])
        return;

    uint particleIndex = AliveList[DTid.x];
    ParticleBuffer[particleIndex].Position += OriginShift;
}