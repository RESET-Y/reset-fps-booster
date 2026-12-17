// Real motion-compensated bidirectional interpolation - explicitly NOT a
// 50/50 crossfade. For each output pixel, the block's real motion vector
// (from motion_estimation.hlsl, smoothed by motion_smooth.hlsl) tells us
// where that content came from in the previous frame. We sample BOTH source
// frames at positions shifted halfway along that real motion path toward
// the midpoint, then blend those motion-compensated samples - not the
// pixel at the same fixed (x,y) in both frames.
//
// v0.3 quality pass, driven by live feedback that motion was visibly
// smoother but quality was visibly worse:
//   1. The motion field is bilinearly interpolated between neighbouring
//      blocks instead of read per-block. A single vector shared by a whole
//      32x32 block makes motion snap at block borders - textbook blocking.
//   2. Occlusion/mismatch rejection: where the two motion-compensated
//      samples disagree strongly the motion vector is simply wrong (newly
//      revealed background, thin fast-moving objects). Averaging two
//      unrelated pixels there is exactly what produced the ghosting and
//      washed-out contrast reported earlier, so those pixels fall back to
//      the real current frame instead of being blended.

Texture2D<float4> PrevFrame : register(t0);
Texture2D<float4> CurrFrame : register(t1);
Texture2D<float4> MotionVectors : register(t2); // block-resolution, from motion estimation
// x = flick amount 0..1 from flick_detect.hlsl. Unbound reads as 0 = no flick.
StructuredBuffer<float4> FlickState : register(t3);
RWTexture2D<float4> GeneratedFrame : register(u0);

SamplerState LinearClamp : register(s0);

cbuffer InterpolationParams : register(b0)
{
    uint FrameWidth;
    uint FrameHeight;
    uint BlockSize;
    uint DebugTintGenerated; // 1 = tint generated frames red, 2 = show occluded pixels green

    // Where on the timeline between the two real frames this generated
    // frame sits: 0 = exactly the previous frame, 1 = exactly the current
    // one. A hardcoded 0.5 can only ever produce ONE intermediate frame,
    // i.e. a fixed 2x factor. Making it a parameter is what allows 3x
    // (t = 1/3, 2/3), 4x (t = 1/4, 1/2, 3/4) and so on from the very same
    // motion field, estimated once per real frame pair.
    float PhaseT;

    // Predict forward from CurrFrame by this fraction of an interval, instead
    // of interpolating between PrevFrame and CurrFrame. 0 = interpolate.
    //
    // Interpolation must hold the newest real frame back so its generated
    // partner can be shown first, and that hold is half an interval of pure
    // added latency - 7.8 ms of a measured 13.4 ms at 64 FPS, which is why
    // the raw game still felt more responsive than the boosted output.
    // Extrapolating pays none of it: the real frame is shown the moment it
    // arrives and the predicted frame follows.
    //
    // The price is that nothing behind a moving object is known - there is no
    // later frame to copy it from - so revealed areas can only be filled with
    // what the current frame already shows there.
    float ExtrapolateAhead;
    // MousePrediction sat here - two floats of expected screen shift derived
    // from raw mouse movement, offered to every failing pixel as an extra
    // motion candidate. Removed on 2026-09-14; see the note on the C++ side.
    //
    // The layout below is what the removal left. Field order and padding must
    // match ParamsCB in interpolation.cpp register for register - that has been
    // wrong once already, and the symptom was silent: the mouse never reached
    // the shader at all and the status badge was never drawn.
    //
    //   b0  FrameWidth FrameHeight BlockSize DebugTintGenerated
    //   b1  PhaseT ExtrapolateAhead QualityRelief MotionCutoff
    //   b2  StatusFlags + three words of padding
    float QualityRelief;

    // Hard displacement cutoff in pixels per real-frame interval, 0 = off.
    // Above it the vector is treated as zero and the two real frames are
    // cross-faded instead. Set from the command line ("cutoff=24") so the
    // threshold can be tried against live gameplay without a rebuild - the
    // only way this number can be chosen, since it depends entirely on how
    // fast the content actually moves.
    float MotionCutoff;

    // Status indicator, drawn as small squares in the top-left corner so the
    // active modes are visible on screen. Needed because the hotkeys had no
    // visible feedback at all - the overlay window has no title bar and is
    // hidden from the taskbar, so mode changes could only be confirmed by
    // reading the log file.
    //   bit 0 - low-latency mode (generation factor capped at 2)
    //   bit 1 - transparency mode (real frames show the actual screen)
    uint StatusFlags;

    // HOW MANY OUTPUT PIXELS EACH INVOCATION COVERS, per axis. 1 = every pixel
    // computed; 2 = one computed and written to a 2x2 square.
    //
    // Framegen, which does the same job for video in the browser, renders its
    // inserted frames at 480 lines by default - "480 is the sweet spot" - and
    // upscales. Comparing per megapixel against their published figures:
    //
    //   Framegen 1080p   3.75 ms / 2.07 MP = 1.81 ms/MP
    //   Framegen  720p   2.00 ms / 0.92 MP = 2.17 ms/MP
    //   us at    1440p   4.90 ms / 3.69 MP = 1.33 ms/MP
    //
    // We are CHEAPER per pixel than a distilled neural network. We simply run
    // on nine times their default pixel count. The cost is the resolution, not
    // the algorithm - so the resolution is what to spend.
    //
    // A generated frame stands on screen for about 7 ms between two sharp real
    // ones. Half the sampling density there is not half the picture.
    //
    // Deliberately NOT implemented by running the shader in a halved coordinate
    // system. That would mean scaling the motion vectors, BlockSize, the
    // coherence floor and MotionCutoff, and one forgotten factor is a subtle
    // wrong picture rather than a compile error - the warp weights were exactly
    // that kind of bug and hid for months. Here every coordinate stays in full
    // resolution and only the sampling density changes.
    uint InterpScale;

    // 1 = Catmull-Rom for the final warp, 0 = bilinear. See the warp itself.
    uint WarpFilter;

    // FREE EXPERIMENT FLAGS, live via %LOCALAPPDATA%\ResetFpsBooster\qual.txt.
    // No bit is assigned. Removed on 2026-12-17 after
    // losing: bit 1 (scene-cut fallback, 1.12% wrong against 1.09% over 1227
    // self-checks on a film), bit 2 (no per-pixel corner choice), bit 4 (samples kept
    // inside letterbox bars), judged by eye; bit 8 (full-resolution refinement
    // in the motion search), judged by the self-check, 0.76% wrong pixels
    // against 0.72% over 896 checks. A new idea gets a free bit here first and
    // is made permanent only when it wins. Was _pad2; layout unchanged.

    uint QualityFlags;
};

// How quickly disagreement between the two motion-compensated samples turns
// into distrust of the motion vector. Tuned so ordinary lighting/noise
// differences still blend normally, while genuinely mismatched content
// (occlusion) falls back to the real frame.
//
// RAISED FROM 6 TO 14 against a trail behind moving bots that survived both
// finer blocks and edge-aware smoothing. The vectors there are not wrong at
// all: ground a bot has just left is background in the new frame and was the
// bot in the old one, so blending the two halfway paints a ghost of the bot
// where it used to be. This test is the only thing standing between that and
// the screen, and at 6 the two samples had to differ by a sixth of full range
// before it fully distrusted them - which a dark bot against a dark background
// never manages. At 14 a difference of 7% is enough.
//
// The cost is that genuinely difficult pixels stop being interpolated and hold
// on the nearer real frame. A patch that stands still for one frame is a
// smaller lie than a ghost of something that has already moved on.
// 4.0, cut from 14.0 - the same mistake as kBlockErrorSensitivity, at the
// other of the two tests that can discard an interpolated pixel.
//
// This one compares the two motion-compensated samples by COLOUR. At 14 a
// pixel loses all its confidence at a 7% mean channel difference, and two
// samples taken from different frames differ by more than that almost
// everywhere in a moving scene - from lighting, from noise, from the game.s
// own antialiasing and temporal accumulation, none of which mean the vector
// is wrong.
//
// Loosening the block test alone visibly reduced how much of the screen was
// being replaced by the real frame, and the result was better but still short
// of a doubled frame rate. Two gates in series: opening one leaves the other
// closed.
//
// At 4.0 a pixel keeps its interpolation up to a 25% difference, which is far
// beyond anything ordinary rendering produces between two neighbouring frames
// and still catches a sample that landed on entirely different content.
// 1.5, after testing where the limit actually is. At this value a
// pixel keeps its interpolation up to a 67% colour difference - effectively
// only content that is completely unrelated falls back.
static const float kMismatchSensitivity = 1.5;

// How sharply a RELATIVE disagreement between a vector and the field it points
// into turns into distrust - the ratio of that disagreement to the local
// motion speed, not a pixel count.
//
// At 2.2. The relative test aimed correctly from the first live run - camera
// turns stopped being flagged, the weapon stayed calm, the trail stood alone -
// and it shortened the trail. Raising it to 3.0 then changed nothing at all,
// which says the trail pixels already sat at zero confidence and are already
// showing the real frame. Strictness beyond that buys no removal, only the
// risk of freezing edges, so this sits just above where it saturated.
//
// During a camera turn of 40 px, a neighbour differing by 6 px scores
// 0.14 and still keeps 57% of its confidence, so the scene interpolates.
// Against still ground, a vector pointing into something moving 6 px already
// scores 1.2 and keeps nothing - and that is the faint tail end of the trail
// which 1.5 was still letting through.
static const float kOcclusionSensitivity = 2.2;

// How quickly a block`s own match error turns into distrust. Measured in a
// game: a clean match scores 0.002-0.015, while a block that found nothing
// resembling itself scores above 0.06.
//
// RAISED FROM 15 TO 30 on a live report of patches of the picture visibly
// shifting - "as if the generated frames move some areas". At 15 a block is
// only fully distrusted at an error of 0.067, so the middling cases - a wrong
// vector that still half-matches - were displaced by more than half their
// distance. Measured at the same moment: 0.26% of blocks find no real match
// when little is moving, 6.34% during fast motion, which over 14,400 blocks is
// some 870 scattered patches per frame, each one moving content that did not
// move.
//
// At 30 the same full distrust arrives at 0.033, so those middling blocks now
// show the real frame at that spot instead. The cost is that genuinely
// difficult areas stop being interpolated and simply hold - a small judder in
// a corner of the picture rather than a wrong shift, which is the better
// failure of the two.
// 3.0, cut from 30.0 - the single most damaging constant in the engine.
//
// This decides how far a block.s match error pushes a pixel away from the
// interpolated result and onto the unwarped real frame. At 30 a pixel loses
// ALL confidence at an error of 0.033, and the field measures a mean error of
// 0.0177 with a maximum of 0.37 - ten times over the line. The average pixel
// was therefore already half real frame, and most of the picture was entirely
// real frame.
//
// Which means the generated frames were copies of their neighbours. Measured
// from outside, watching the screen with the same instrument used on a
// competing product: 59.9 distinct pictures a second reaching the display
// while the engine reported 144 output FPS, against 118.6 for the other
// product on the same machine in the same game. That is the whole of "it
// feels like half the frame rate", and it explains why hours of pacing work
// changed nothing: the timing of frames that carry no new content cannot
// matter. Confirmed directly by painting the fallback magenta - almost the
// entire screen was magenta.
//
// The value came from motion_smooth.hlsl, where 30 weights a NEIGHBOUR.s
// influence and a tenth of the weight at error 0.3 is sensible. Here the same
// number decides whether a pixel is interpolated at all, which is not the
// same question. At 3.0 a block with no real match at all (error ~0.3) still
// falls back completely, while the ordinary 0.0177 keeps 95% of its
// interpolation.
// 1.0 - the fallback is now almost never taken, so what is left
// is whatever the interpolation itself can do. Tested live at these values:
// smoother AND no new artifacts, which settles what these gates were doing.
// They were not catching bad interpolation. They were preventing good
// interpolation, and the picture they fell back to looked cleaner only
// because a copy of a real frame always does.
// 2.0. At 1.0 a block that matched nothing (error around 0.3) still kept 70%
// of its interpolation, and that shows up where content CHANGES without
// moving: a menu entry lighting up under the cursor has no true motion, the
// search has to name a winner anyway, and the wrong vector it names then warps
// the still layout around it. Reported as the layout sliding slightly - not
// judder, a shift, which is what a wrong vector does to text.
//
// At 2.0 that same block keeps 40% and a clean match (0.0177) still keeps 96%,
// so real motion is untouched. The right value sits between the 30 that threw
// away nearly everything and the 1.0 that trusts a block which matched
// nothing.
static const float kBlockErrorSensitivity = 2.0;

// Blending has to happen in LINEAR light, not in the gamma-encoded values
// the frame is stored in. This was the cause of the contrast loss and
// darkening noted early on and deliberately deferred: averaging two
// gamma-encoded values does not give the average brightness. The midpoint
// of 0 and 255 encoded is 128, which is only ~22% of the light - the
// correct 50% is encoded as ~188. Every pixel where the two source frames
// differ came out too dark, which is every edge and everything in motion.
//
// At two generated frames out of every three displayed, that darkening also
// arrived periodically, so the brightness itself flickered at the real
// frame rate - seen as "not quite smooth" even with perfect frame pacing.
//
// Exact sRGB transfer function, not a 2.2 power approximation: the linear
// segment near black is where banding in dark scenes would otherwise show.
float3 SrgbToLinear(float3 c)
{
    float3 low = c / 12.92;
    float3 high = pow(max(c + 0.055, 0.0) / 1.055, 2.4);
    return lerp(low, high, step(0.04045, c));
}

float3 LinearToSrgb(float3 c)
{
    c = max(c, 0.0);
    float3 low = c * 12.92;
    float3 high = 1.055 * pow(c, 1.0 / 2.4) - 0.055;
    return lerp(low, high, step(0.0031308, c));
}

// Bilinear read of the low-resolution motion field. Done with four explicit
// Loads rather than a sampler so it does not depend on linear-filtering
// support for 32-bit float formats.
// Returns the motion vector in .xy and the block`s MATCH ERROR in .z - how
// well the winning candidate actually fitted, measured over 16 samples by the
// estimator. That is a far more reliable signal than comparing two single
// pixels: in a grey industrial scene two entirely different places often
// differ by less than the per-pixel test`s threshold, so it waves them
// through and the two get blended into a ghost.
// The block vectors around a pixel, so a pixel can choose between them instead
// of being handed their average.
//
// Four - the blocks this pixel.s own vector was interpolated from.
//
// It was nine, the full 3x3 neighbourhood, which reaches further into the
// band that bilinear blending spoils. But nine candidates plus standstill
// plus the mouse is eleven residuals of two samples each, and with the
// quality regulator no longer suppressing it that put interpolation at 10.5-
// 11.4 ms against a 6.94 ms deadline - output collapsed from 144 to 52 while
// motion estimation sat at a comfortable 1.4-2.1 ms.
//
// Four candidates is the version that measured 0.55 ms and was reported as
// clearly better when it first appeared. The move to nine was never A/B
// tested on its own - it went in together with other changes, and the
// regulator hid its cost immediately afterwards.
static const int kMotionCandidates = 4;

// The four block vectors around a pixel, read ONCE.
//
// They were being read three times over: four Loads for the bilinear vector,
// four more for the candidate list, four more for the occlusion diagnostic.
// The same four texels every time. One read, three uses.
void LoadBlockMotion(float2 pixelCenter, uint2 blockCount,
                     out float3 corners[kMotionCandidates], out float2 frac)
{
    // Position within the block grid, offset by half a block so that a block's
    // vector is anchored at the block's CENTRE.
    const float2 gridPos = pixelCenter / BlockSize - 0.5;
    const float2 baseF = floor(gridPos);
    frac = gridPos - baseF;

    const int2 b00 = clamp(int2(baseF), int2(0, 0), int2(blockCount) - 1);
    const int2 b11 = clamp(b00 + int2(1, 1), int2(0, 0), int2(blockCount) - 1);

    corners[0] = MotionVectors.Load(int3(b00, 0)).xyz;                  // 00
    corners[1] = MotionVectors.Load(int3(int2(b11.x, b00.y), 0)).xyz;   // 10
    corners[2] = MotionVectors.Load(int3(int2(b00.x, b11.y), 0)).xyz;   // 01
    corners[3] = MotionVectors.Load(int3(b11, 0)).xyz;                  // 11
}

float3 BilinearFromCorners(float3 corners[kMotionCandidates], float2 frac)
{
    return lerp(lerp(corners[0], corners[1], frac.x),
                lerp(corners[2], corners[3], frac.x), frac.y);
}

// ---------------------------------------------------------------------------
// VECTOR VALIDATION - two questions asked BEFORE a pixel is moved at all.
//
// Everything else in this shader judges a vector by its RESULT: sample the two
// frames along it and see whether they agree. That test has a blind spot, and
// it is the one behind "in Apex ist jetzt alles komplett doppelt". When the
// camera whips around, a block moves further between two frames than the
// estimator can reliably resolve; the vector it returns is then not a
// measurement but a guess, and a wrong vector in a detailed scene can still
// make two arbitrary patches of texture agree well enough to pass the test.
// The result is content moved to a place it never was - a hard, displaced
// second copy.
//
// These two ask about the VECTOR ITSELF rather than about its result, and
// where they fail the pixel is not moved at all. See the cross-fade below.
// ---------------------------------------------------------------------------

// 1. MAGNITUDE - REMOVED, and the measurement is worth keeping.
//
//    There was a gate here that refused to displace anything moving faster
//    than 64 px, then 240 px, per real-frame interval. It came from a sound-
//    sounding premise: during a fast turn the displacement exceeds what the
//    search can resolve, so the vector is a guess.
//
//    Our own counters do not support it. Measured in Apex during hard turns,
//    with peak motion of 308 px:
//
//        search-saturated blocks     0%  (one 1.5% outlier)
//        blocks with no real match   mostly under 0.3%, 8.5% at the peak
//
//    Zero blocks pinned at the edge of the search window means the pyramid is
//    reaching the motion, not running out of road. And that fits what block
//    matching is actually good at: a fast camera pan moves the whole picture
//    TOGETHER, which is the easiest thing a coarse search can find. Large
//    motion is not the failure case; large INCOHERENT motion is.
//
//    So the gate was refusing to displace exactly the frames it estimates
//    best. On screen: the whole picture blue on every turn, and a stutter with
//    it, because a cross-fade carries no step of motion. Diagnosed by looking,
//    which is the only reason the premise ever got tested.

// 2. COHERENCE. How far the four surrounding block vectors may disagree with
//    the one this pixel was handed.
//
//    Real motion is shared: an object moves as one, a camera pan moves the
//    whole picture together. Four neighbouring blocks pointing four different
//    ways is not a scene that does that - it is a search that found nothing
//    and returned noise. Which is precisely the case in foliage at speed and
//    in ground texture during a low pass, where the SAD surface is almost flat
//    and a different candidate wins in every block.
//
//    Judged RELATIVE to how fast this area is moving, for the reason the
//    occlusion work established the hard way: during a camera pan neighbouring
//    blocks differ by several pixels from perspective alone, everywhere at
//    once. An absolute threshold fires across the whole screen the moment the
//    view turns, which is worthless. The floor plus a share of the local speed
//    asks "disagreeing by more than this scene's own perspective can explain".
//
//    16 px, up from 6 and then 12. At 6 the floor sat below ordinary estimator
//    noise: standing perfectly still, ten pixels of disagreement between two
//    neighbouring blocks already pulled trust down, and the diagnostic duly
//    showed blue on a motionless screen. At 12 the weapon in the player's own
//    hands was still going blue - a near-field object with its own sway
//    against a still world genuinely does have two motions along its edge, and
//    that edge is precisely what the per-pixel candidate selection below
//    already handles well. It does not need rescuing by a cross-fade.
//
//    The slope matters more, and is now 1.0 - full proportionality. Perspective
//    spread grows WITH speed: the near half of a scene sweeps past faster than
//    the far half, in proportion. A quarter, then a half, understated it at
//    exactly the speeds this test has to survive, so an honest 200 px pan was
//    read as chaos.
//
//    What survives at 1.0 is only real incoherence: neighbours pointing
//    OPPOSITE ways, where the spread is about twice the speed rather than a
//    fraction of it. That is foliage at speed and ground texture in a low pass
//    - the cases this was built for.
static const float kCoherenceFloor = 16.0;
static const float kCoherenceSlope = 1.0;

float3 SampleMotionBilinear(float2 pixelCenter, uint2 blockCount)
{
    // Position within the block grid, offset by half a block so that a
    // block's vector is anchored at the block's CENTRE.
    float2 gridPos = pixelCenter / BlockSize - 0.5;
    float2 baseF = floor(gridPos);
    float2 frac = gridPos - baseF;

    int2 b00 = clamp(int2(baseF), int2(0, 0), int2(blockCount) - 1);
    int2 b11 = clamp(b00 + int2(1, 1), int2(0, 0), int2(blockCount) - 1);
    int2 b10 = int2(b11.x, b00.y);
    int2 b01 = int2(b00.x, b11.y);

    float3 m00 = MotionVectors.Load(int3(b00, 0)).xyz;
    float3 m10 = MotionVectors.Load(int3(b10, 0)).xyz;
    float3 m01 = MotionVectors.Load(int3(b01, 0)).xyz;
    float3 m11 = MotionVectors.Load(int3(b11, 0)).xyz;

    return lerp(lerp(m00, m10, frac.x), lerp(m01, m11, frac.x), frac.y);
}

// How badly the two frames disagree around this pixel when read along v. Zero
// means both frames show the same content there, which is what a correct
// vector produces.
//
float Residual(float2 pixelCenter, float2 dims, float2 v)
{
    // Sampled at the SAME two positions the warp will use, so a candidate is
    // judged where it will actually be applied. Either weighting compares
    // points exactly v apart and is a valid test on its own, but only this one
    // tests the pixel that gets written.
    const float3 p = PrevFrame.SampleLevel(LinearClamp, (pixelCenter + PhaseT * v) / dims, 0).rgb;
    const float3 q = CurrFrame.SampleLevel(LinearClamp, (pixelCenter - (1.0 - PhaseT) * v) / dims, 0).rgb;
    return dot(abs(p - q), float3(1.0, 1.0, 1.0));
}

// A five-tap window version of this lived here and was removed with the
// per-pixel search it was built for. It broke ties honestly - on a wall, in
// sky, in smoke, a dozen vectors land on the same colour and a single pixel
// lets noise pick the winner - but five times the samples is five times the
// cost on exactly the pixels that already cost the most, and in a moving game
// that is most of the screen.

// Catmull-Rom sampling, for the two motion-compensated reads that become the
// generated frame.
//
// Those reads are at fractional positions - "6.3 pixels left of here" - and
// bilinear filtering at a fractional position is a low-pass filter: it mixes
// four neighbours and throws away detail every time. Two such reads, averaged,
// give a frame measurably softer than either real frame beside it. A soft
// frame between two sharp ones does not read as a step of motion; the eye
// takes it for blur on the previous one. That is the difference the tester
// sees between this and a product whose generated frames are sharp: measured
// on screen, both deliver about the same number of frames at about the same
// spacing - 112 against 119 per second - so what is left is what they contain.
//
// Catmull-Rom is the standard answer: it reconstructs the value between
// samples from a cubic through them instead of a straight line, which keeps
// edges crisp rather than averaging them away. Nine bilinear taps in the
// usual formulation, five in this one - the corner weights are small enough
// that dropping them is invisible, and it is the form everyone ships.
float3 SampleCatmullRom(Texture2D<float4> tex, float2 posPixels, float2 dims)
{
    const float2 samplePos = posPixels;
    const float2 texPos1 = floor(samplePos - 0.5) + 0.5;
    const float2 f = samplePos - texPos1;

    // Catmull-Rom weights for the four taps along each axis.
    const float2 w0 = f * (-0.5 + f * (1.0 - 0.5 * f));
    const float2 w1 = 1.0 + f * f * (-2.5 + 1.5 * f);
    const float2 w2 = f * (0.5 + f * (2.0 - 1.5 * f));
    const float2 w3 = f * f * (-0.5 + 0.5 * f);

    // The middle two taps are fetched as one bilinear sample at a weighted
    // position - the trick that turns nine taps into five.
    const float2 w12 = w1 + w2;
    const float2 offset12 = w2 / max(w12, 1e-5);

    const float2 texPos0 = (texPos1 - 1.0) / dims;
    const float2 texPos3 = (texPos1 + 2.0) / dims;
    const float2 texPos12 = (texPos1 + offset12) / dims;

    float3 result = 0.0;
    result += tex.SampleLevel(LinearClamp, float2(texPos12.x, texPos0.y), 0).rgb * w12.x * w0.y;
    result += tex.SampleLevel(LinearClamp, float2(texPos0.x, texPos12.y), 0).rgb * w0.x * w12.y;
    result += tex.SampleLevel(LinearClamp, float2(texPos12.x, texPos12.y), 0).rgb * w12.x * w12.y;
    result += tex.SampleLevel(LinearClamp, float2(texPos3.x, texPos12.y), 0).rgb * w3.x * w12.y;
    result += tex.SampleLevel(LinearClamp, float2(texPos12.x, texPos3.y), 0).rgb * w12.x * w3.y;

    // The five taps do not sum to one, so the result is renormalised rather
    // than left darker or brighter than the source.
    const float weightSum = w12.x * w0.y + w0.x * w12.y + w12.x * w12.y
                          + w3.x * w12.y + w12.x * w3.y;
    return max(result / max(weightSum, 1e-5), 0.0);
}

// Writes one computed colour to the square of output pixels this invocation
// covers. At InterpScale 1 that is the single pixel it always was.
//
// ONE TEXEL, and the same line serves both scales.
//
// It used to replicate the colour across a scale x scale square, which is a
// nearest-neighbour upscale and looked exactly like one. Now the target itself
// is half resolution when InterpScale is 2, and a second pass resamples it
// bilinearly - so this writes a single texel either way:
//
//   scale 1: GeneratedFrame is full resolution and id.xy IS the pixel.
//   scale 2: GeneratedFrame is the half-resolution intermediate and id.xy is
//            its texel. The upscale pass turns it into pixels.
//
// Which makes the write index id.xy in both cases. The bounds test moved to
// the top of CSMain, where the dispatch is already sized to the target.
void WriteCovered(uint2 targetTexel, float4 colour)
{
    GeneratedFrame[targetTexel] = colour;
}

[numthreads(8, 8, 1)]
void CSMain(uint3 id : SV_DispatchThreadID)
{
    // id now indexes the SQUARE, not the pixel. The dispatch is divided by the
    // same scale on the C++ side.
    const uint kScale = max(InterpScale, 1u);
    // Where this invocation WRITES: a texel of the target, which is the full
    // frame at scale 1 and the half-resolution intermediate at scale 2.
    const uint2 targetTexel = id.xy;
    // Where this invocation SAMPLES FROM: full-resolution coordinates, always.
    // Every vector, block lookup, residual and warp below works in that system
    // unchanged - only the sampling density and the write target change.
    const uint2 coverBase = id.xy * kScale;

    if (coverBase.x >= FrameWidth || coverBase.y >= FrameHeight)
        return;

    uint2 blockCount = (uint2(FrameWidth, FrameHeight) + BlockSize - 1) / BlockSize;
    // The centre of the square, in full-resolution pixels. Everything below -
    // vectors, block lookups, residuals, the warp - works in that coordinate
    // system unchanged.
    float2 pixelCenter = float2(coverBase) + float2(kScale, kScale) * 0.5;
    float2 dims = float2(FrameWidth, FrameHeight);

    // mv is defined (see motion_estimation.hlsl) such that
    // CurrFrame(p) approx= PrevFrame(p + mv) - i.e. mv points from this
    // pixel's current position back to where that content was previously.
    float3 blockCorners[kMotionCandidates];
    float2 blockFrac;
    LoadBlockMotion(pixelCenter, blockCount, blockCorners, blockFrac);

    float3 motionAndError = BilinearFromCorners(blockCorners, blockFrac);
    float2 mv = motionAndError.xy;
    float blockMatchError = motionAndError.z;

    // --- vector validation, on the vector the block grid handed us ---------
    //
    // Deliberately judged BEFORE the per-pixel selection below. A pixel that
    // picks one of four chaotic neighbours has not found the truth; it has
    // picked a different piece of noise, and it would pick it ON RESIDUAL - so
    // the residual test cannot be the one to catch this.
    const float motionMagnitude = length(mv);

    // The largest disagreement among the four, not their average: an average
    // hides one wild neighbour among three sane ones, and one wild neighbour
    // already means the block grid does not know what is happening here.
    float coherenceSpread = 0.0;
    [unroll]
    for (int nb = 0; nb < kMotionCandidates; ++nb)
        coherenceSpread = max(coherenceSpread, length(blockCorners[nb].xy - mv));

    // A ramp rather than a switch. A hard switch would trade the double image
    // for a visible outline around every fast object, popping on and off at
    // the generated frame rate - the shape of every per-pixel switch that has
    // been tried in this shader and reverted.
    //
    // Full trust up to the limit, zero at twice it.
    const float coherenceLimit = kCoherenceFloor + motionMagnitude * kCoherenceSlope;
    const float coherenceTrust = saturate(2.0 - coherenceSpread / max(coherenceLimit, 1e-3));

    // How much of this pixel's displacement is allowed to happen.
    //
    // MotionCutoff is a hard override on top of it: above that many pixels of
    // displacement nothing is moved at all, whatever the coherence says.
    //
    // Measured context for choosing it - in Apex the MEAN motion is 44 px with
    // peaks over 300, so a cutoff of 24 disables displacement almost
    // permanently and what is left is two real frames cross-faded. That is not
    // motion blur: real blur integrates a continuum, two samples give two
    // copies. It trades a hard double image for a soft one.
    const float vectorTrust = (MotionCutoff > 0.0 && motionMagnitude > MotionCutoff)
        ? 0.0 : coherenceTrust;

    // Where nothing may be displaced, nothing is COMPUTED either.
    //
    // This skips the per-pixel candidate search, two Catmull-Rom
    // reconstructions and an eight-tap unsharp pass - about forty texture
    // reads - on exactly the pixels that are currently the most expensive,
    // because fast chaotic motion is what makes the incumbent fail and the
    // search run. The safety fix and the cost fix are the same edit.
    if (vectorTrust <= 0.0 && ExtrapolateAhead <= 0.0)
    {
        // Weighted by PhaseT rather than a fixed half: at a factor of 2 the
        // generated frame sits at t = 0.5 and this IS 50/50, but at 3x it sits
        // at 1/3 and 2/3, where a fixed half would place the picture at the
        // wrong instant - the same mistake the confidence fallback further
        // down already had to be corrected for.
        const float3 pLin = SrgbToLinear(PrevFrame.SampleLevel(LinearClamp, pixelCenter / dims, 0).rgb);
        const float3 cLin = SrgbToLinear(CurrFrame.SampleLevel(LinearClamp, pixelCenter / dims, 0).rgb);
        float4 outColor = float4(LinearToSrgb(lerp(pLin, cLin, PhaseT)), 1.0);

        if (DebugTintGenerated == 1) outColor.r = min(outColor.r + 0.35, 1.0);
        // "showblend": paint every cross-faded pixel blue, so the area this
        // fallback actually covers can be seen instead of guessed at. If the
        // screen turns blue during an ordinary turn, the thresholds are wrong
        // and this is costing picture everywhere rather than rescuing edges.
        if (DebugTintGenerated == 5) outColor.rgb = float3(0.1, 0.3, 1.0);

        // The badge belongs on every path that writes a frame. It was once
        // missing from the extrapolation branch and therefore never drawn at
        // all, while 60 frames a second were being generated.
        if ((StatusFlags & 4u) != 0)
        {
            const int kBarWidth = 64, kBarHeight = 6, kBarMargin = 12;
            const int2 b = int2(coverBase) - int2(kBarMargin, kBarMargin + 20);
            if (b.x >= 0 && b.x < kBarWidth && b.y >= 0 && b.y < kBarHeight)
                outColor.rgb = float3(0.1, 0.95, 0.3);
        }

        WriteCovered(targetTexel, outColor);
        return;
    }

    // PER-PIXEL vector selection, between the interpolated vector and the four
    // block vectors it was interpolated from.
    //
    // The interpolated vector is right in the middle of an object and right in
    // the middle of the background, and wrong along the boundary between them -
    // where it is a mixture of two motions that no content actually has. A
    // pixel there is pulled to a position that belongs to neither, which is
    // what draws a moving object a second time a few pixels off. Blocks are 8
    // px and the interpolation spans two of them, so this band is 16 px wide
    // around every moving edge in the picture.
    //
    // A pixel can settle this for itself without any search: a vector is right
    // for this pixel when the two frames, sampled along it, agree HERE. So the
    // candidates are tested and the one with the smallest disagreement wins.
    // Five candidates, no extra motion-field reads beyond the four corners,
    // and every pixel inside an object keeps the vector it already had,
    // because there all five candidates are the same.
    //
    // This is the standard answer in frame-rate conversion for exactly this
    // artefact - per-pixel selection among neighbouring block vectors rather
    // than smoothing the vector field, which cannot help: the field is not
    // noisy, it is correct on both sides and undefined in between.
    {

        // ASKED OF EVERY PIXEL, before anything else: are these two frames
        // showing the SAME pixel here?
        //
        // This used to sit inside the search below, which only runs for pixels
        // whose incumbent vector already failed. A letter being dragged along
        // by the background behind it often produces a residual UNDER the
        // tolerance by accident - anti-aliased glyph edges are half background
        // to begin with - so the pixels that most needed the question were
        // never asked it. Reported as the tearing receding but not going: the
        // solid interior of the letters was rescued and their edges were not.
        //
        // It costs one residual - two texture samples - on every pixel rather
        // than on the failing ones. That is the price of asking a question
        // whose whole value is that it is asked where nothing looks wrong.
        const float stillResidualEarly = Residual(pixelCenter, dims, float2(0.0, 0.0));
        bool pixelIdenticalAtZero = stillResidualEarly < 0.02;

        // PREDICTION ONLY: a flat surface is not an overlay.
        //
        // A dark, even wall looks identical at zero in both frames while the
        // camera sweeps it sideways, so it took the still path and stood
        // still while the sky beside it moved - a staircase along its edge in
        // every predicted frame (Destiny 2 capture, 2026-11-21). Interpolation
        // hides this by mixing both frames; a prediction shows it.
        //
        // An overlay matches at zero and NOT along the scene's motion, because
        // the motion carries it onto other content. A flat surface matches
        // both ways. Where both match, prediction takes the motion.
        if (ExtrapolateAhead > 0.0 && pixelIdenticalAtZero
            && Residual(pixelCenter, dims, mv) < 0.04)
            pixelIdenticalAtZero = false;

        // The interpolated vector is the incumbent: it starts as the winner, so
        // a neighbour has to be strictly better to displace it.
        float bestResidual = pixelIdenticalAtZero ? stillResidualEarly
                                                  : Residual(pixelCenter, dims, mv);
        if (pixelIdenticalAtZero) mv = float2(0.0, 0.0);
        float2 bestMv = mv;
        float bestError = blockMatchError;

        // Only pixels the incumbent FAILS pay for the rest.
        //
        // Where the blended vector already brings the two frames into
        // agreement, no other candidate can do better than agreement, and the
        // search is nine residuals spent to confirm what one already said. That
        // is most of the picture: the interior of every object and of the
        // background, where all the neighbouring blocks agree anyway.
        //
        // Triggering on how much the neighbouring VECTORS differ was tried
        // first and does not work - during a camera pan, neighbouring blocks
        // differ by several pixels from perspective alone, everywhere at once,
        // so it fired across the whole picture and saved nothing. The residual
        // asks the question that actually matters: not "do the blocks around me
        // disagree" but "is what I have wrong HERE".
        //
        // 0.045 is a mean absolute difference of 1.5% per channel across three
        // channels - comfortably above sampling noise on a clean match, well
        // below the disagreement at an edge where two motions meet.
        // Scaled by the measured headroom. At relief 1 this is the tolerance the
        // quality work was tuned with; at 4 only badly broken pixels still pay
        // for the search, which is the difference between a game where we have
        // a third of the graphics card and one where we have a tenth.
        //
        // Backing off beats missing the deadline: a slightly worse pixel is
        // shown on time, and a better one that arrives late is not shown at
        // all. Measured in War Thunder before this existed - 40% of generated
        // frames late, 80-91% of the card taken from a game that needed it.
        const float kIncumbentTolerance = 0.045 * max(QualityRelief, 1.0);
        if (!pixelIdenticalAtZero && bestResidual > kIncumbentTolerance)
        {
            // The same four corners already loaded at the top of CSMain.
            float3 candidates[kMotionCandidates] = blockCorners;



        [unroll]
        for (int c = 0; c < kMotionCandidates; ++c)
        {
            const float residual = Residual(pixelCenter, dims, candidates[c].xy);
            if (residual < bestResidual)
            {
                bestResidual = residual;
                bestMv = candidates[c].xy;
                bestError = candidates[c].z;
            }
        }

        // STANDING STILL is always a candidate, whatever the blocks report.
        //
        // A crosshair, an ammo counter, a health bar: screen-space overlays do
        // not move while the camera sweeps the world behind them at 100 px a
        // frame. Every block covering them is dominated by that world, so no
        // block reports "still" and until now no pixel could choose it - the
        // HUD was dragged along with the scene. The estimator has a zero-motion
        // candidate for the same reason; this is its per-pixel counterpart, and
        // it costs one more residual.
        //
        // It has to be clearly better, not merely equal: where the picture is
        // flat, standing still looks as good as any real motion, and letting it
        // win ties would freeze smooth surfaces.
        //
        // And it is only offered where this pixel.s block has ACTUALLY been
        // standing still for a while - .w counts the frames.
        //
        // Without that condition any pixel could take it, and next to a
        // crosshair that is a real trap: the world rushes past at over a
        // hundred pixels a frame while the HUD holds perfectly still, so at
        // that boundary a landscape pixel can find "did not move" a better
        // match than its own vector by pure coincidence, and freezes. The HUD
        // stays sharp, the landscape beside it tears - which is exactly how it
        // was reported from a low-altitude pass in a flight game.
        //
        // Eight frames is long enough that an accident does not qualify and
        // short enough that a menu closing stops being treated as static
        // almost at once.
        const float staticFrames = MotionVectors.Load(int3(clamp(int2(pixelCenter / BlockSize),
            int2(0, 0), int2(blockCount) - 1), 0)).w;
        const float stillResidual = stillResidualEarly;

        // The block-history rule stays here: where a block has genuinely been
        // still for a while, zero may win by merely being a fifth better. The
        // stricter pixel-identity test that used to sit beside it now runs
        // before the search, for every pixel - see stillResidualEarly.
        if (staticFrames >= 8.0 && stillResidual < bestResidual * 0.8)
        {
            bestResidual = stillResidual;
            bestMv = float2(0.0, 0.0);
        }

        // THE MOUSE was a candidate here, and is not any more.
        //
        // Raw mouse movement converted to expected screen shift, offered to
        // every pixel the block vectors had failed. The idea is sound - input
        // exists a whole frame before the picture it produces, and in a shooter
        // the mouse IS the camera, which is what VR calls reprojection.
        //
        // It was removed because it was MEASURED to do nothing. Running with
        // the prediction fully disabled and then enabled changed no artefact
        // anyone could see: "nein nichts". The conversion from mouse counts to
        // pixels also refused to settle - 0.397 px per count in one session,
        // 0.185 in the next, with the raw least-squares fit agreeing with the
        // smoothed value to three digits each time, so it was the measurement
        // and not convergence. Horizontal picture motion comes from strafing as
        // well as from turning, and the mix decides the number.
        //
        // What it cost while it did nothing: a calibration loop, a file on
        // disk, a field in the constant buffer, and three separate occasions
        // where it was blamed for artefacts it had not caused.
        //
        // The full implementation is in git before this commit if the idea is
        // ever worth retrying - with a conversion that does not depend on
        // fitting against motion the player also produces by strafing.

        // A per-pixel SEARCH around the winner was tried here and removed.
        //
        // The idea is sound and nothing else covers it: everything above is
        // selection, so an object narrower than a block, or moving unlike every
        // block that overlaps it, never had its vector estimated at all. A
        // weapon barrel or an arm is exactly that.
        //
        // It cost too much, and the reason the first measurements missed that
        // is worth more than the feature: they were taken on an idle desktop,
        // where almost nothing moves, almost no pixel fails and the expensive
        // branch is almost never entered - 0.5 ms. In a game half the screen is
        // moving, the branch fires across all of it, and the same code measured
        // up to 18.5 ms with 59 of 212 seconds over budget and eight stalls.
        // Reported as the booster switching itself off, which it was.
        //
        // Anything whose cost depends on picture content has to be measured on
        // picture content.

        }

        mv = bestMv;
        blockMatchError = bestError;
    }

    // OCCLUSION, found in the motion field itself rather than in the colours.
    //
    // The trail behind a moving object is not a wrong vector - every vector
    // there is right. The ground an object has just left is background in the
    // new frame and was the object in the old one, so blending the two halfway
    // paints a ghost of the object where it used to be. The colour test that
    // was supposed to catch this needs the two samples to look different, and a
    // dark bot against a dark background never does; raising its sensitivity
    // from 6 to 14 changed nothing visible.
    //
    // This asks a geometric question instead: follow this pixel's own vector to
    // where it says the content came from, and read the field THERE. On honest
    // motion the two agree - the whole object is moving together. Across an
    // occlusion they disagree, because the place a vector points into belongs
    // to something else entirely. Colour-blind by construction, so darkness
    // does not hide it.
    //
    // One extra motion-field read per pixel, against 169 candidates per block
    // for the search that produced it.
    // Only computed when the diagnostic that uses it is on.
    //
    // This costs four motion-field reads per pixel and its result drives
    // nothing: occlusionConfidence was taken out of the confidence calculation
    // after three attempts at using it all made the picture worse, and it now
    // feeds only the "showocclusion" tint. Four reads per pixel on every pixel
    // of every generated frame, to colour a diagnostic nobody is looking at.
    const float3 motionAtSource = (DebugTintGenerated == 2)
        ? SampleMotionBilinear(pixelCenter + mv, blockCount)
        : float3(0.0, 0.0, 0.0);
    const float2 motionDisagreement = motionAtSource.xy - mv;

    // Judged RELATIVE to how fast this area is moving, not in absolute pixels.
    //
    // An absolute threshold marked the whole picture as occluded during any
    // camera movement, which the diagnostic showed directly: the trail lit up
    // green, and so did every surface in the scene as soon as the view turned.
    // Of course it did - a turning camera moves the entire image, and
    // perspective makes neighbouring areas differ by several pixels while
    // every one of those vectors is correct. At 40 px of camera motion, 6 px
    // of difference is agreement; against still ground, 20 px is an object
    // that does not belong there.
    //
    // Dividing by the local speed asks the right question: not "how
    // different", but "how different compared to what is happening here". The
    // 4 px floor keeps a still area from dividing by nearly zero.
    const float localSpeed = length(mv) + 4.0;
    const float relativeDisagreement = length(motionDisagreement) / localSpeed;
    const float occlusionConfidence = saturate(1.0 - relativeDisagreement * kOcclusionSensitivity);

    // Motion-compensated sample positions - THIS is what makes this real
    // interpolation rather than a static blend: both samples are pulled
    // along the actual estimated motion path toward this frame's point in
    // time, not read from the same (x,y) in both frames. Each source is
    // shifted by its own temporal distance to that point, so both land on
    // the same content: the previous frame is (1 - t) away, the current
    // frame t. At t = 0.5 this reduces to the original halfway case.
    // Extrapolation: there is only one frame to read from, and the content is
    // carried FORWARD along the motion it already had. Content moved by -mv
    // between the two real frames, so the pixel at p a fraction a later was at
    // p + a*mv in the current frame.
    if (ExtrapolateAhead > 0.0)
    {
        float2 aheadPos = pixelCenter + ExtrapolateAhead * mv;
        float4 aheadColor = CurrFrame.SampleLevel(LinearClamp, aheadPos / dims, 0);

        // NOT FROM THE WEAPON OR THE HUD (2026-11-21, prediction mode). Same
        // reasoning as the interpolation path below: a moving pixel whose
        // source spot is identical in both real frames is reading something
        // that stands still - in a turn, the content about to appear here is
        // still hidden behind the weapon in the newest frame. One interval
        // earlier it was further along its path and may have been in the
        // open, so the previous frame is asked first; failing that, the pixel
        // keeps what the newest frame shows here, which does not smear.
        if (length(mv) > 8.0)
        {
            const float aheadStill = dot(abs(
                PrevFrame.SampleLevel(LinearClamp, aheadPos / dims, 0).rgb - aheadColor.rgb),
                float3(1.0, 1.0, 1.0));
            if (aheadStill < 0.06)
            {
                const float2 olderPos = pixelCenter + (1.0 + ExtrapolateAhead) * mv;
                const float3 older = PrevFrame.SampleLevel(LinearClamp, olderPos / dims, 0).rgb;
                const float olderStill = dot(abs(
                    older - CurrFrame.SampleLevel(LinearClamp, olderPos / dims, 0).rgb),
                    float3(1.0, 1.0, 1.0));
                aheadColor.rgb = (olderStill >= 0.06)
                    ? older
                    : CurrFrame.SampleLevel(LinearClamp, pixelCenter / dims, 0).rgb;
            }
        }

        // No second frame exists at this instant, so the per-pixel agreement
        // test that interpolation uses is not available. The block's own match
        // error is: where the estimator found no real match, the vector is a
        // guess and moving the picture by it would smear.
        float aheadConfidence = saturate(1.0 - blockMatchError * kBlockErrorSensitivity);

        // THE FALLBACK MOVES WITH ITS SURROUNDINGS. Holding an unsure pixel
        // where it was drew everything twice: the pixel stayed at the old
        // place while its sure neighbours moved on - a glowing beam in Destiny
        // 2 appeared once where it was and once where it was going. The
        // smoothed block field is the motion of the area around this pixel;
        // in a camera turn that is nearly the same everywhere, so the unsure
        // pixel moves along with the rest. A pixel that chose standing still
        // (HUD) keeps standing still.
        const float2 areaMv = all(mv == float2(0.0, 0.0))
            ? float2(0.0, 0.0)
            : SampleMotionBilinear(pixelCenter, blockCount).xy;
        float4 aheadFallback = CurrFrame.SampleLevel(LinearClamp,
            (pixelCenter + ExtrapolateAhead * areaMv) / dims, 0);

        float3 aheadLinear = SrgbToLinear(aheadColor.rgb);
        float3 aheadFallbackLinear = SrgbToLinear(aheadFallback.rgb);
        // EITHER-OR, NOT A MIX. Interpolation can blend toward the fallback
        // because both of its samples sit near the same place. Here the
        // shifted and the unshifted picture are 50-120 px apart in an ordinary
        // turn, and any blend of the two is a double image - which is what
        // "alles ist doppelt" was (Destiny 2 capture, 2026-11-21). The same
        // goes for the flick fallback: below half it predicts, above it holds.
        const bool trustPrediction = aheadConfidence >= 0.5 && FlickState[0].x < 0.5;
        float3 aheadResult = trustPrediction ? aheadLinear : aheadFallbackLinear;

        float4 outColor = float4(LinearToSrgb(aheadResult), 1.0);
        if (DebugTintGenerated) outColor.r = min(outColor.r + 0.35, 1.0);

        // The badge has to be drawn here as well.
        //
        // This branch writes its frame and returns, and everything below it -
        // including the status drawing at the end - is skipped. Since this is
        // the branch the engine uses by default, the badge was never drawn at
        // all: reported as "kein Balken" while 59-64 frames a second were
        // being generated. A status light behind an early return reports
        // nothing about anything.
        if ((StatusFlags & 4u) != 0)
        {
            const int kBarWidth = 64, kBarHeight = 6, kBarMargin = 12;
            const int2 b = int2(coverBase) - int2(kBarMargin, kBarMargin + 20);
            if (b.x >= 0 && b.x < kBarWidth && b.y >= 0 && b.y < kBarHeight)
                outColor.rgb = float3(0.1, 0.95, 0.3);
        }

        WriteCovered(targetTexel, outColor);
        return;
    }

    // THE TWO WEIGHTS WERE SWAPPED, and at a factor of two nothing showed it.
    //
    // Derivation, from this shader's own definition of mv:
    //
    //     CurrFrame(p) ~= PrevFrame(p + mv)
    //
    // So content sitting at p in the current frame sat at p + mv in the
    // previous one - it moved by -mv. Take one piece of content, at a in Prev
    // and b in Curr, with b = a - mv. At fraction t between them it is at
    // a - t*mv. The pixel p we are filling at time t therefore holds the
    // content for which
    //
    //     p = a - t*mv        ->  a = p + t*mv
    //     b = a - mv          ->  b = p - (1 - t)*mv
    //
    // which is Prev sampled at p + PhaseT*mv, and Curr at p - (1 - PhaseT)*mv.
    //
    // The code had (1 - PhaseT) on the previous frame and PhaseT on the
    // current one. At PhaseT = 0.5 those are the same expression, which is why
    // this survived every test: a factor of two puts the generated frame at the
    // midpoint and the error is identically zero there. At any other phase the
    // frame is placed at the MIRRORED instant, 1 - t instead of t - so it
    // drifts the wrong way in time while the real frames advance normally.
    // Reported as the generated frames appearing to stand still while the real
    // ones move on, and settling again as soon as the camera stops.
    //
    // The phase is not fixed at 0.5 here: it is measured from the actual
    // real-to-generated display gap and clamped to 0.2-0.8, so it leaves the
    // midpoint whenever the source is irregular - which is exactly when the
    // artefact was reported.
    //
    // Everything else in the shader already followed the documented convention
    // - nearestSource and the confidence fallback both read PhaseT < 0.5 as
    // "nearer to the previous frame" - so the warp was the one place that
    // disagreed with the rest.
    float2 prevSamplePos = pixelCenter + PhaseT * mv;
    float2 currSamplePos = pixelCenter - (1.0 - PhaseT) * mv;

    // Catmull-Rom, and it earns its ten texture reads after all.
    //
    // It was removed as dead weight: it is the better reconstruction filter,
    // but tested on its own it made no visible difference, and at five reads
    // per sample against one it was a third of an interpolation pass that had
    // grown to 9 ms against an 8.3 ms deadline.
    //
    // Removing it brought the double images straight back. Bilinear filtering
    // at a fractional position mixes four neighbours, so each of the two
    // warped samples is smeared before they are combined - and two smeared
    // samples that disagree even slightly overlap visibly, where two sharp
    // ones do not. It was not invisible; it was invisible in isolation, at a
    // time when the doubling had other causes large enough to hide it.
    // WHICH FILTER WARPS THE TWO FRAMES.
    //
    // Catmull-Rom costs five bilinear taps per sample and is taken twice per
    // pixel - ten texture fetches, on an engine that has twice been shown to be
    // limited by memory traffic rather than arithmetic (full-resolution search
    // collapsed the output at an unchanged sample count; staging the
    // motion-estimation operands in groupshared took that stage from 3.19 ms to
    // 0.90). Bilinear costs one tap, so two per pixel.
    //
    // The trade being made: full resolution with a simpler filter against half
    // resolution with a better one. A generated frame stands on screen about
    // 7 ms between two sharp real ones, and over that time the difference
    // between Catmull-Rom and bilinear is far smaller than the difference
    // between 1280x720 and 2560x1440 - which is what the half-density path was
    // giving up, and what came back as "Unschaerfe".
    //
    // Selectable rather than replaced, because this is reasoning and the
    // measurement decides: "catmull" restores the old filter for an A/B.
    float4 prevColor = (WarpFilter == 1u)
        ? float4(SampleCatmullRom(PrevFrame, prevSamplePos, dims), 1.0)
        : PrevFrame.SampleLevel(LinearClamp, prevSamplePos / dims, 0);
    float4 currColor = (WarpFilter == 1u)
        ? float4(SampleCatmullRom(CurrFrame, currSamplePos, dims), 1.0)
        : CurrFrame.SampleLevel(LinearClamp, currSamplePos / dims, 0);

    // Confidence in this pixel's motion vector: if the two samples the
    // vector claims are "the same content, half a frame apart" do not
    // actually look alike, the vector is wrong here.
    // A MOVING PIXEL MUST NOT FETCH ITS COLOUR FROM THE HUD.
    //
    // Seen in a Destiny 2 replay capture (2026-11-21, a 264 px camera turn): the
    // generated frames carried extra copies of the ability icons and the ammo
    // counter pasted into the landscape above and below the real HUD. The HUD
    // itself was right - the still-pixel test keeps it in place. The copies came
    // from the BACKGROUND pixels around it: following their own (correct)
    // vector, one of their two samples landed on the HUD in that frame, and
    // whenever the nearer frame's sample was the HUD one, the HUD was painted
    // there.
    //
    // A source position that shows the same thing in both real frames while
    // this pixel moves by tens of pixels belongs to something standing still -
    // an overlay - not to the moving world this pixel is part of. When exactly
    // one of the two samples comes from such a place, the other one is used
    // for both. Wrong calls are cheap by construction: a flat patch of sky also
    // looks "still", and taking the other sample there changes nothing
    // visible. When both or neither look still, nothing changes.
    //
    // 0.06 over three channels (2% each), looser than the 0.02 of the
    // still-pixel test, because Destiny's HUD panels are translucent and the
    // world sliding behind them changes them a little.
    if (length(mv) > 8.0)
    {
        const float prevSourceStill = dot(abs(
            PrevFrame.SampleLevel(LinearClamp, prevSamplePos / dims, 0).rgb -
            CurrFrame.SampleLevel(LinearClamp, prevSamplePos / dims, 0).rgb), float3(1.0, 1.0, 1.0));
        const float currSourceStill = dot(abs(
            PrevFrame.SampleLevel(LinearClamp, currSamplePos / dims, 0).rgb -
            CurrFrame.SampleLevel(LinearClamp, currSamplePos / dims, 0).rgb), float3(1.0, 1.0, 1.0));
        const bool prevFromOverlay = prevSourceStill < 0.06;
        const bool currFromOverlay = currSourceStill < 0.06;
        if (prevFromOverlay && !currFromOverlay) prevColor = currColor;
        else if (currFromOverlay && !prevFromOverlay) currColor = prevColor;
    }

    float mismatch = dot(abs(prevColor.rgb - currColor.rgb), float3(1.0, 1.0, 1.0)) / 3.0;
    float pixelConfidence = saturate(1.0 - mismatch * kMismatchSensitivity);

    // The block's own match error decides as well, and the stricter of the two
    // wins. Seen in a dumped frame during a fast turn: the half of the picture
    // that the turn was revealing came out as two views superimposed - a clean
    // double image. Those pixels are blended because the per-pixel test finds
    // them similar enough, which in a grey industrial scene two entirely
    // different places often are. The block's error, measured over 16 samples
    // by the estimator, does not make that mistake: where no real match was
    // found it is high regardless of how similar two individual pixels happen
    // to look.
    float blockConfidence = saturate(1.0 - blockMatchError * kBlockErrorSensitivity);

    // The stricter of the pixel and block tests decides how far to fall back
    // to an UNWARPED real frame. Both describe content that is not properly
    // present in both frames, and for those a still patch is the least bad
    // answer.
    //
    // The occlusion test is deliberately NOT part of this minimum, although it
    // was at first, and that was the bug behind the trail.
    //
    // Painting the fallback magenta showed it immediately: magenta covered
    // every moving object, not just the area being uncovered behind one. That
    // is what the cross-check actually detects - an object's own vectors point
    // back into a region the field describes differently, so the whole object
    // disagrees, not only its trailing edge. Feeding that into the static
    // fallback froze each moving object on its previous position for one
    // generated frame, so it appeared twice in the same place and then jumped.
    // That doubling IS the trail: it was reported as trailing behind moving
    // bots, it disappeared when the booster was switched off, and raising the
    // strictness from 1.5 to 3.0 changed nothing because the whole object was
    // already pinned at zero.
    //
    // An occluded pixel is not missing content - it is content that one of the
    // two frames shows properly and the other does not. So it still gets
    // motion compensation; it just stops being an average of both frames and
    // is taken from the nearer one alone, below.
    float confidence = min(pixelConfidence, blockConfidence);

    // Where the motion vector cannot be trusted, fall back to the real frame
    // this generated frame is NEARER TO IN TIME - not always the current one.
    //
    // Always falling back to CurrFrame is correct only at the symmetric
    // midpoint. At phase 1/3 the current frame is two thirds of an interval
    // in the future, so every low-confidence pixel jumped forward and then
    // back again on the next frame. That flicker appears only at the
    // asymmetric phases, which is to say only at factors above 2 - matching
    // the report that a factor of 2 looked better even after its latency
    // advantage was gone.
    float4 safeFallback = (PhaseT < 0.5)
        ? PrevFrame.SampleLevel(LinearClamp, pixelCenter / dims, 0)
        : CurrFrame.SampleLevel(LinearClamp, pixelCenter / dims, 0);

    // Diagnostic (DebugTintGenerated == 3): paint the FALLBACK itself, not the
    // pixels the occlusion test flags.
    //
    // Every reading so far agreed that trail pixels end at zero confidence and
    // are therefore replaced by the untouched real frame - which contains no
    // trail. The trail survives anyway, and raising the strictness from 1.5 to
    // 3.0 changed nothing. One assumption in that chain was never tested: that
    // the region the detector marks IS the region the trail occupies. They
    // only looked alike on screen.
    //
    // Colouring the replacement answers it without ambiguity. If the trail
    // comes out magenta, those pixels really are being replaced. If the trail
    // keeps its normal colours while magenta sits somewhere else, the detector
    // has been marking the wrong place all along.
    if (DebugTintGenerated == 3)
        safeFallback.rgb = float3(1.0, 0.0, 1.0);

    // Both mixes - the temporal blend and the confidence fallback - are done
    // in linear light and converted back once at the end. See the transfer
    // functions above for why this is not optional.
    float3 prevLinear = SrgbToLinear(prevColor.rgb);
    float3 currLinear = SrgbToLinear(currColor.rgb);

    // Both samples are motion-compensated to the SAME instant t, so when they
    // agree their average is the best estimate - and the sharpest, since
    // averaging two views of the same content cancels sampling noise. Only
    // when they disagree does it matter which one to believe, and then the
    // temporally NEARER frame wins: its sample was pulled a shorter distance
    // along the motion path, so it is the less likely of the two to have
    // landed on the wrong content.
    //
    // The previous rule weighted purely by temporal position (weight = t),
    // which had it backwards at the asymmetric phases. At t = 1/3 the
    // previous frame is sampled 2/3 of the way along the motion - the larger
    // displacement, the higher error risk - and was then given 2/3 of the
    // weight. That is why a factor of 3, whose frames sit at 1/3 and 2/3,
    // looked worse than a factor of 2, whose single frame sits at the
    // symmetric midpoint: reported directly, "low latency mode is better",
    // and it stayed better after the latency gap was closed to ~5 ms.
    float nearestSource = (PhaseT < 0.5) ? 0.0 : 1.0; // 0 = previous frame
    // Occlusion was applied here for one build, and that was worse again: the
    // cross-check fires on every moving pixel, so half the picture switched to
    // a single source on generated frames and pulsed against the real ones -
    // reported as everything flickering, "like a trail effect was put on top".
    //
    // The test does not detect occlusion. It detects MOTION, which is why both
    // ways of consuming it hurt: as a fallback it froze moving objects, as a
    // source selector it de-blended them. A signal that fires on every moving
    // pixel carries no information to act on, so it now drives nothing and is
    // kept only for the "showocclusion" diagnostic.
    //
    // Worth recording plainly: the trail existed before this test was written.
    // It was an attempted fix, never the cause, and it fixed nothing.
    //
    // How much of the FARTHER frame is allowed into the mix at full confidence.
    //
    // 0.5 - a straight average - is the textbook answer and is right only when
    // the vectors are exact. They never are: a few pixels of error in a
    // detailed scene lays two slightly offset views of the same content on top
    // of each other, which is the definition of blur. Sharp real frames then
    // alternate with soft generated ones, and the eye reads the pair as one
    // blurred image rather than two crisp ones - reported exactly that way,
    // "like 30 fps with high motion blur".
    //
    // 0.3 was tried and reverted. It did reduce the blur, but the generated
    // frame is supposed to stand in the MIDDLE between two real ones, and
    // weighting it toward the nearer source moves it there in space as well as
    // in colour. The output then arrives in pairs - two nearly identical
    // pictures, a jump, two more - which is worse than softness. Reported as
    // looking worse the SLOWER the camera moved, which fits exactly: at speed
    // the pairing is lost in the motion, while a slow pan lets the eye track
    // an edge and see it stall.
    //
    // The blur is real, but the cure is better vectors or sharpening, not a
    // weight that buys sharpness by putting the frame at the wrong instant.
    //
    // Originally: at 0.3 the generated frame is mostly the temporally nearer source,
    // motion-compensated to this instant, with the other frame contributing
    // enough to cancel sampling noise but not enough to ghost. Applied
    // uniformly across the whole picture, unlike the per-pixel switch that
    // produced a flickering patchwork.
    static const float kFarFrameWeight = 0.5;

    // ...but only while the two samples land on the SAME content, and that
    // depends on speed.
    //
    // A vector's error scales with its length. At 200 px of displacement a 1%
    // error is 2 px, and averaging two copies of an edge 2 px apart IS a
    // double edge - which is what came back the moment the cross-fade stopped
    // covering fast turns. blendTrust cannot catch this by construction: 2 px
    // of offset on similar content produces only a small colour difference, so
    // the test waves it through. The doubling appears exactly where the
    // diagnostic says the vectors are FINE - coherent neighbours, no search
    // saturation, low match error. Slightly wrong, not wrong.
    //
    // So the mixture narrows as the displacement grows: the far frame's share
    // falls from a half to an eighth between 24 px and 120 px per interval.
    //
    // This is a narrowed form of something already tried and reverted. A flat
    // 0.3 everywhere failed because it moves the generated frame toward one
    // source in SPACE as well as in colour, so the output arrives in pairs -
    // two near-identical pictures, a jump, two more - and it was reported as
    // looking worse the SLOWER the camera moved, because a slow pan lets the
    // eye track an edge and see it stall.
    //
    // That failure mode is what the threshold is for. Below 24 px per interval
    // - 1700 px per second at 72 fps - nothing changes and the symmetric
    // average stands. Above it no eye is tracking an edge, and a sharp frame
    // taken mostly from one source beats two overlaid copies.
    const float finalSpeed = length(mv);
    const float speedFade = saturate((finalSpeed - 24.0) / 96.0);
    // NEVER MORE OF THE FAR FRAME THAN ITS SHARE OF THE TIME (2026-12-14).
    // The 0.5 above was chosen for 2x, where every generated frame sits at the
    // midpoint. At 5x the first one sits at 0.2 and still took half its
    // picture from the frame 0.8 away: a path-map capture in War Thunder
    // showed a doubled, half-transparent tank painted entirely by this blend.
    // Capped at min(t, 1 - t): unchanged at 0.5, 1/3 at 3x, 1/5 at the outer
    // frames of 5x. Judged "leicht besser" alone against the 1.5.3 shader,
    // while three other changes of that day were judged worse or equal and
    // were taken out again (five-tap vector choice, fallback moved with the
    // area, area-based confidence) - see git history before this commit.
    const float farFrameWeight = min(lerp(kFarFrameWeight, 0.125, speedFade),
                                     min(PhaseT, 1.0 - PhaseT));

    // Mirrored around which source is the nearer one: at a phase below 0.5 the
    // previous frame leads, so the far weight belongs to the current frame.
    const float trustedWeight = (nearestSource > 0.5) ? (1.0 - farFrameWeight)
                                                      : farFrameWeight;
    // WHETHER TO BLEND is judged more strictly than whether to interpolate.
    //
    // Two questions that were sharing one number. "Is this vector usable at
    // all" should be lenient - being strict there discarded most of every
    // generated frame and made the output feel like half the frame rate.
    // "Should these two samples be AVERAGED" is a different question, and
    // averaging two samples that disagree is precisely what a double image is.
    //
    // They disagree wherever one block covers content at two depths: in a
    // low-altitude pass a near tree crosses the screen at 130 px a frame
    // while the ground behind it moves 20, and one vector per block cannot be
    // right for both. The search is not at fault - saturated blocks measure
    // 0%, so it finds what it looks for - the block simply contains two
    // motions.
    //
    // Where that happens the answer is not to blend more carefully but to
    // stop blending: take the temporally nearer sample alone, still motion
    // compensated. One slightly wrong picture beats two overlaid.
    // 12.0: blending stops at roughly an 8% disagreement between the two
    // samples. Averaging two samples that disagree is what a double image is.
    const float blendTrust = saturate(1.0 - mismatch * 12.0);
    float sourceWeight = lerp(nearestSource, trustedWeight, min(confidence, blendTrust));
    float3 blendedLinear = lerp(prevLinear, currLinear, sourceWeight);
    float3 fallbackLinear = SrgbToLinear(safeFallback.rgb);

    // Interpolation is systematically softer than a real frame: both source
    // samples are read with bilinear filtering at non-integer positions, and
    // then the two are mixed. On its own that reads as slight blur - but two
    // generated frames alternating with one untouched real frame make the
    // sharpness pulse at the real frame rate, which is what makes generated
    // frames identifiable at a glance.
    //
    // A mild unsharp mask compensates for that specific loss. It adds no
    // detail that is not already in the source frames - it restores local
    // contrast the resampling removed, using the same motion-compensated
    // neighbourhood the pixel itself came from.
    // 0.0 - the unsharp pass is OFF, and this is an experiment with a number
    // attached, not a quality decision.
    //
    // Measured: estimation plus interpolation takes 39-45% of the graphics
    // card at 72 source FPS. Our own output is fine at that price - 144 fps,
    // 0.3 ms jitter, doubling never pausing - but Apex is left with barely
    // half a card and swings between 52 and 80 source FPS as the scene gets
    // heavy. Reported as "als wuerde meine Grafikkarte 100% arbeiten und dann
    // auf einmal hop nur 50%". The deadline is no longer the problem; the game
    // is, and every millisecond we give back is a millisecond it renders with.
    //
    // These eight taps are about a quarter of the per-pixel texture reads, for
    // a 0.15 unsharp mask. They were removed once before, TOGETHER with
    // Catmull-Rom, and the double images came straight back - so both went back
    // in. What that actually proved is that Catmull-Rom is needed. This half
    // has never been tested on its own.
    //
    // If the generated frames now look softer than the real ones - a sharpness
    // that pulses at 72 Hz - put it back at 0.15. If nothing is visible, it was
    // a quarter of the pass for nothing.
    static const float kSharpenAmount = 0.0;

    float3 blurLinear = float3(0.0, 0.0, 0.0);
    if (kSharpenAmount > 0.0)
    {
        const float2 offsets[4] = {
            float2(-1.0, 0.0), float2(1.0, 0.0), float2(0.0, -1.0), float2(0.0, 1.0)
        };
        [unroll]
        for (int i = 0; i < 4; ++i)
        {
            float3 p = SrgbToLinear(PrevFrame.SampleLevel(LinearClamp, (prevSamplePos + offsets[i]) / dims, 0).rgb);
            float3 c = SrgbToLinear(CurrFrame.SampleLevel(LinearClamp, (currSamplePos + offsets[i]) / dims, 0).rgb);
            blurLinear += lerp(p, c, sourceWeight);
        }
        blurLinear *= 0.25;
    }
    // Deliberately gentle: enough to match a real frame's perceived
    // sharpness, not enough to ring on edges.
    // 0.15, down from 0.35, now that the two samples are reconstructed with
    // Catmull-Rom instead of bilinear. That already keeps the detail this was
    // compensating for, and the tester suspected slight over-sharpening after
    // the change - two sharpeners stacked on the same image.
    float3 sharpenedLinear = max(blendedLinear + (blendedLinear - blurLinear) * kSharpenAmount, 0.0);

    float3 warpedLinear = lerp(fallbackLinear, sharpenedLinear, confidence);

    // THE OUTER GATE: how much of the displacement this pixel is allowed to
    // keep, decided at the top of CSMain from the vector rather than from its
    // result.
    //
    // Note what this is NOT mixed with. The confidence fallback above replaces
    // a pixel with an UNWARPED SINGLE frame - sharp, but frozen for the
    // duration of the generated frame, which is why it may only ever cover
    // small patches. This one replaces it with both frames cross-faded: softer,
    // but it moves, because the two sources are half a frame apart in content.
    // Over a large area - a fast turn, a low pass over foliage - a soft moving
    // region is the lesser evil, and a frozen one would read as the picture
    // sticking.
    //
    // Straight, honest statement of the cost: at 130 px of real displacement
    // this cross-fade IS a double image, just a symmetric and low-contrast one
    // instead of a hard displaced copy. It is the right answer only while it
    // stays local. "showblend" exists to check that it does.
    if (vectorTrust < 1.0)
    {
        const float3 pLin = SrgbToLinear(PrevFrame.SampleLevel(LinearClamp, pixelCenter / dims, 0).rgb);
        const float3 cLin = SrgbToLinear(CurrFrame.SampleLevel(LinearClamp, pixelCenter / dims, 0).rgb);
        warpedLinear = lerp(lerp(pLin, cLin, PhaseT), warpedLinear, vectorTrust);
    }

    // FLICK: the nearest real frame, unwarped, instead of an interpolation
    // across a jump no estimate can bridge. See flick_detect.hlsl. Pixels that
    // took the still-pixel path above never reach this, which is right: the
    // HUD looks the same either way.
    const float flick = FlickState[0].x;
    if (flick > 0.0)
        warpedLinear = lerp(warpedLinear, fallbackLinear, saturate(flick));

    float4 result;
    result.rgb = LinearToSrgb(warpedLinear);

    // PATH MAP (DebugTintGenerated == 6, live via pathmap.on, 2026-12-14).
    // Which part of this shader produced the pixel, painted over its own
    // brightness so the scene stays readable: red = fell back (low
    // confidence), blue = coherence crossfade, green = both frames blended,
    // grey = one frame moved cleanly. Diagnostic only; it found the doubled
    // tank of the 5x War Thunder captures in one pass.
    if (DebugTintGenerated == 6)
    {
        const float fellBack = 1.0 - confidence;
        const float crossfade = 1.0 - vectorTrust;
        const float blended = 1.0 - abs(2.0 * sourceWeight - 1.0);
        const float lum = dot(result.rgb, float3(0.299, 0.587, 0.114));
        float3 tint = float3(lum, lum, lum);
        tint = lerp(tint, float3(0.15, 0.95, 0.25), saturate(blended) * 0.6);
        tint = lerp(tint, float3(0.2, 0.35, 1.0), saturate(crossfade));
        tint = lerp(tint, float3(1.0, 0.1, 0.1), saturate(fellBack));
        result.rgb = tint;
    }

    // Diagnostic: the amount of blue IS the amount of displacement given up.
    if (DebugTintGenerated == 5 && vectorTrust < 1.0)
        result.rgb = lerp(float3(0.1, 0.3, 1.0), result.rgb, vectorTrust);
    // Fully opaque, NOT the source frames' alpha. The presenter's composition
    // swapchain uses premultiplied alpha, so whatever ends up here decides how
    // much of the screen behind shows through. Captured desktop frames carry
    // an alpha channel that is often 0 or otherwise meaningless - inheriting
    // it made generated frames semi-transparent and washed out. Because they
    // now alternate with untouched real frames, that difference showed up as a
    // brightness pulse at the real frame rate rather than as uniform softness.
    result.a = 1.0;

    // Developer aid: makes it unambiguous on screen whether generated frames
    // are actually reaching the display, and which ones they are.
    // THE BADGE: a green bar in the top-left corner while the booster is
    // actually doubling.
    //
    // It is honest by construction rather than by care. This shader runs only
    // when a generated frame is being produced, so the bar cannot be drawn
    // while nothing is being generated - and when the engine stands aside for
    // lack of GPU room it hides its overlay entirely, so the bar disappears
    // with it. A status light that is wired to the thing it reports, not to a
    // variable that says what the thing is supposed to be doing.
    //
    // Bit 2 of StatusFlags. Bits 0 and 1 stay the small amber and cyan squares
    // beside it.
    if ((StatusFlags & 4u) != 0)
    {
        const int kBarWidth = 64, kBarHeight = 6, kBarMargin = 12;
        const int2 b = int2(coverBase) - int2(kBarMargin, kBarMargin + 20);
        if (b.x >= 0 && b.x < kBarWidth && b.y >= 0 && b.y < kBarHeight)
        {
            // Drawn over whatever is underneath rather than blended, so it
            // reads the same on a bright sky and in a dark corridor.
            result.rgb = float3(0.1, 0.95, 0.3);
        }
    }

    // Status squares: 14x14 px each, 4 px apart, starting 12 px from the
    // top-left corner. Amber = low latency, cyan = transparency. Drawn only
    // into generated frames, which is all we produce - enough to read at a
    // glance without covering anything that matters.
    if (StatusFlags != 0)
    {
        const int kSize = 14, kGap = 4, kMargin = 12;
        int2 p = int2(coverBase) - int2(kMargin, kMargin);
        if (p.y >= 0 && p.y < kSize && p.x >= 0)
        {
            int slot = p.x / (kSize + kGap);
            int withinSlot = p.x % (kSize + kGap);
            if (withinSlot < kSize && slot < 2 && (StatusFlags & (1u << (uint)slot)) != 0)
            {
                result.rgb = (slot == 0) ? float3(1.0, 0.65, 0.0)   // amber: low latency
                                         : float3(0.0, 0.8, 1.0);   // cyan: transparency
            }
        }
    }

    // 1 = paint every generated frame red, so it is obvious which frames are
    // ours. 2 = paint only the pixels the occlusion test distrusts, so it is
    // obvious WHERE it fires: the trail behind a moving object either lights up
    // green - the detector sees it and the fallback is too weak - or it does
    // not, and no amount of tuning the constant will help. Guessing between
    // those two has already cost several rounds.
    if (DebugTintGenerated == 1)
        result.rgb = lerp(result.rgb, float3(1.0, 0.0, 0.0), 0.45);
    else if (DebugTintGenerated == 2 && occlusionConfidence < 0.5)
        result.rgb = lerp(result.rgb, float3(0.0, 1.0, 0.0), 0.8);
    // Mode 4: show the MOTION FIELD itself instead of the picture.
    //
    // Four hypotheses about the trail have now been tested and all four were
    // wrong - the confidence fallback, the occlusion cross-check, the temporal
    // carry-over and the spatial averaging. Every one of them judged the
    // OUTPUT. None of them looked at what the field says where the trail is,
    // which is the input that everything else is derived from.
    //
    // Still content must read black. If the ground a bot has just crossed
    // glows while the rest of the still scene stays dark, the field claims
    // motion where there is none and the trail is made in the estimator. If
    // that ground is black, the field is right and the trail is made after it
    // - in the warp or the blend - and no amount of work on the estimator
    // will touch it.
    //
    // Green is horizontal speed, red vertical, blue the total, each saturating
    // at 20 px so slow motion is still clearly visible.
    else if (DebugTintGenerated == 4)
    {
        const float2 m = mv;
        const float speed = length(m);
        result.rgb = float3(saturate(abs(m.y) / 20.0),
                            saturate(abs(m.x) / 20.0),
                            saturate(speed / 20.0));
    }

    WriteCovered(targetTexel, result);
}
