// SELF-CHECK (2026-12-17): how far is a generated frame from the truth?
//
// Every few pairs the engine keeps three consecutive real frames A, B, C,
// builds B from A and C alone with its own interpolation (a separate
// estimator and interpolator, same settings) and compares the result with
// the real B. That is the measure frame-generation networks are trained on,
// and it needs no one to look: where the engine is wrong, it shows here.
//
// For scale the same comparison is made for a plain 50/50 blend of A and C:
// a score near the blend's means the motion search bought nothing, a score
// far below it means it works.
//
// Two variants of the engine's settings can be judged on the SAME frames:
// each writes its sums at its own Offset (0 or 32 bytes).
//
// Sums (one dispatch per variant, every second pixel each way):
//   [0] interpolation error, mean absolute per channel x 1000, summed
//   [1] blend error, same
//   [2] pixels where the interpolation is visibly wrong (> 10%)
//   [3] pixels where the blend is
//   [4] pixels compared

Texture2D<float4> Generated : register(t0);
Texture2D<float4> Truth     : register(t1);
Texture2D<float4> FrameA    : register(t2);
Texture2D<float4> FrameC    : register(t3);
RWByteAddressBuffer Sums    : register(u0);

cbuffer Dims : register(b0)
{
    uint Width;
    uint Height;
    uint Step;
    uint Offset;   // byte offset of this variant's five sums (0 or 32)
};

groupshared uint s_errI[64];
groupshared uint s_errB[64];
groupshared uint s_badI[64];
groupshared uint s_badB[64];
groupshared uint s_n[64];

[numthreads(8, 8, 1)]
void CSMain(uint3 id : SV_DispatchThreadID, uint gi : SV_GroupIndex)
{
    const uint2 p = id.xy * Step;
    uint errI = 0, errB = 0, badI = 0, badB = 0, n = 0;
    if (p.x < Width && p.y < Height)
    {
        const float3 g = Generated.Load(int3(p, 0)).rgb;
        const float3 t = Truth.Load(int3(p, 0)).rgb;
        const float3 b = 0.5 * (FrameA.Load(int3(p, 0)).rgb + FrameC.Load(int3(p, 0)).rgb);
        const float eI = dot(abs(g - t), float3(1.0, 1.0, 1.0)) / 3.0;
        const float eB = dot(abs(b - t), float3(1.0, 1.0, 1.0)) / 3.0;
        errI = (uint)(eI * 1000.0 + 0.5);
        errB = (uint)(eB * 1000.0 + 0.5);
        badI = eI > 0.1 ? 1u : 0u;
        badB = eB > 0.1 ? 1u : 0u;
        n = 1;
    }
    s_errI[gi] = errI; s_errB[gi] = errB; s_badI[gi] = badI; s_badB[gi] = badB; s_n[gi] = n;
    GroupMemoryBarrierWithGroupSync();
    for (uint stride = 32; stride > 0; stride >>= 1)
    {
        if (gi < stride)
        {
            s_errI[gi] += s_errI[gi + stride];
            s_errB[gi] += s_errB[gi + stride];
            s_badI[gi] += s_badI[gi + stride];
            s_badB[gi] += s_badB[gi + stride];
            s_n[gi] += s_n[gi + stride];
        }
        GroupMemoryBarrierWithGroupSync();
    }
    if (gi == 0)
    {
        uint dummy;
        Sums.InterlockedAdd(Offset + 0, s_errI[0], dummy);
        Sums.InterlockedAdd(Offset + 4, s_errB[0], dummy);
        Sums.InterlockedAdd(Offset + 8, s_badI[0], dummy);
        Sums.InterlockedAdd(Offset + 12, s_badB[0], dummy);
        Sums.InterlockedAdd(Offset + 16, s_n[0], dummy);
    }
}
