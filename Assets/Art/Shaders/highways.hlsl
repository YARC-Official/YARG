#ifndef YARG_HIGHWAYS_INCLUDED
#define YARG_HIGHWAYS_INCLUDED
#define MAX_MATRICES 32
uniform int _YargHighwaysN;
uniform float4x4 _YargCamViewMatrices[MAX_MATRICES];
uniform float4x4 _YargCamInvViewMatrices[MAX_MATRICES];
uniform float4x4 _YargCamProjMatrices[MAX_MATRICES];
uniform float _YargCurveFactors[MAX_MATRICES];
uniform float _YargFadeParams[MAX_MATRICES * 2];

// World position to highway index
inline int WorldPosToIndex(float3 positionWS)
{
    float index = (positionWS.x + 10) / 100;
    index = clamp(index, 0, _YargHighwaysN - 1);
    return index;
}

// ---------------------------------------------------------------------------
// Static highway-space elements
// ---------------------------------------------------------------------------
// Static elements are authored inside a reserved region around world x = -100
// (the static region spans x in [-116, -84], see STATIC_REGION_* in
// HighwayCameraRendering.cs) to keep them clearly separate from the highways
// (which live at x = index * 100, i.e. 0, 100, ...).
// They are rendered in the context of the highway camera but through a fixed
// orthographic camera whose matrices are hardcoded below. This keeps them in
// the same output texture as the highways while giving them a static,
// per-screen framing (no per-highway tilt, curve or NDC tiling).
//
// Statics share the highway plane (world y = 100) and differ only in x. This is
// required: the Highway Renderer looks straight down -Y and only frustum-culls
// content whose y falls in its depth slab (y in ~[72.66, 112.65]). Authoring
// statics at the highway plane keeps them inside that slab so they survive
// culling. Their z should stay within the highway depth range too.
//
// The hardcoded matrices mirror the "... Preview Camera (DO NOT MODIFY ...)"
// GameObject in the Gameplay scene: position (-100, 100, -20), rotation
// identity, orthographic half-height 9 / half-width 16 (16:9), near 0.3, far 100.
// The framing is a fixed 16:9 mapping onto the entire highway output, so on
// other aspect ratios the statics stretch horizontally with it (C# side
// matches, see HighwayCameraRendering.StaticWorldToScreenPoint).
//
// Do NOT move that camera or change its settings without updating these
// constants; the preview camera and these matrices must stay in lockstep.
#define YARG_STATIC_X_THRESHOLD (-50.0)
#define YARG_STATIC_ORTHO_HALF_HEIGHT (9.0)
#define YARG_STATIC_ORTHO_HALF_WIDTH (16.0)
#define YARG_STATIC_NEAR (0.3)
#define YARG_STATIC_FAR (100.0)

// World-space position of the static orthographic camera (its forward is +Z).
static const float3 YargStaticCameraPos = float3(-100.0, 100.0, -20.0);

// True when positionWS belongs to a static element rather than a highway.
inline bool YargIsStaticPos(float3 positionWS)
{
    return positionWS.x < YARG_STATIC_X_THRESHOLD;
}

// Fixed world -> camera matrix (camera.worldToCameraMatrix equivalent) for the
// static camera at (-100, 100, -20) with identity rotation.
inline float4x4 YargStaticViewMatrix()
{
    return float4x4(
        1.0,  0.0,  0.0,  100.0,
        0.0,  1.0,  0.0, -100.0,
        0.0,  0.0, -1.0,  -20.0,
        0.0,  0.0,  0.0,    1.0);
}

// Fixed orthographic projection (Matrix4x4.Ortho symmetric) transformed through
// the same platform clip-space convention that GL.GetGPUProjectionMatrix applies
// to the highway projection matrices:
//   - Y is negated when the render target's UV origin is at the top (we render
//     into a render texture on D3D/Metal/Vulkan), and
//   - Z is remapped to the reversed-Z [0,1] range when UNITY_REVERSED_Z is
//     defined. Otherwise (OpenGL/GLES) the clip-space z stays in [-1,1], which
//     is exactly the unmodified Matrix4x4.Ortho (m22/m23) base value below.
inline float4x4 YargStaticProjMatrix()
{
    float m11 = 1.0 / YARG_STATIC_ORTHO_HALF_HEIGHT;
#if defined(UNITY_UV_STARTS_AT_TOP)
    m11 = -m11;
#endif

    float m22 = -2.0 / (YARG_STATIC_FAR - YARG_STATIC_NEAR);
    float m23 = -(YARG_STATIC_FAR + YARG_STATIC_NEAR) / (YARG_STATIC_FAR - YARG_STATIC_NEAR);
#if defined(UNITY_REVERSED_Z)
    // Remap GL [-1,1] to the platform's reversed-Z [0,1]: z' = (1 - z) / 2.
    m22 = -0.5 * m22;
    m23 = 0.5 * (1.0 - m23);
#endif

    return float4x4(
        1.0 / YARG_STATIC_ORTHO_HALF_WIDTH, 0.0, 0.0, 0.0,
        0.0, m11, 0.0, 0.0,
        0.0, 0.0, m22, m23,
        0.0, 0.0, 0.0, 1.0);
}

// Default transform
inline float4 DefTransformWorldToHClip(float3 positionWS)
{
    return mul(UNITY_MATRIX_VP, float4(positionWS, 1.0));
}

inline float3 YargWorldSpaceCameraPos(float3 positionWS) {
    if (_YargHighwaysN < 1)
        return _WorldSpaceCameraPos;
    if (YargIsStaticPos(positionWS))
        return YargStaticCameraPos;
    else {
        int index = WorldPosToIndex(positionWS);
        // Camera world position is the translation column of inverse view matrix
        return _YargCamInvViewMatrices[index]._m03_m13_m23;
    }
}

inline float4x4 YargCamProjMatrix(float3 positionWS)
{
    if (_YargHighwaysN > 0)
    {
        if (YargIsStaticPos(positionWS))
            return YargStaticProjMatrix();
        int index = WorldPosToIndex(positionWS);
        return _YargCamProjMatrices[index];
    } else {
        return UNITY_MATRIX_P;
    }
}

inline float4x4 YargViewMatrix(float3 positionWS)
{
    if (_YargHighwaysN > 0)
    {
        if (YargIsStaticPos(positionWS))
            return YargStaticViewMatrix();
        int index = WorldPosToIndex(positionWS);
        return _YargCamViewMatrices[index];
    } else {
        return UNITY_MATRIX_V;
    }
}

inline float3 YargTransformWorldToView(float3 positionWS)
{
    return mul(YargViewMatrix(positionWS), float4(positionWS, 1.0)).xyz;
}


#ifdef UNITY_CG_INCLUDED
// Computes world space view direction, from object space position
inline float3 YargWorldSpaceViewDir(float4 localPos)
{
    if (_YargHighwaysN > 0)
    {
        float3 worldPos = mul(unity_ObjectToWorld, localPos).xyz;
        return YargWorldSpaceCameraPos(worldPos).xyz - worldPos;

    } else {
        return WorldSpaceViewDir(localPos);
    }
}
#endif

// Tranforms position from world to homogenous space
inline float4 YargTransformWorldToHClip(float3 positionWS)
{
    if (_YargHighwaysN < 1)
        return DefTransformWorldToHClip(positionWS);

    if (YargIsStaticPos(positionWS))
    {
        // Static element: project through the fixed ortho camera. No highway
        // curve, tiling or per-index depth separation is applied.
        float4 staticView = mul(YargStaticViewMatrix(), float4(positionWS, 1.0));
        float4 staticClip = mul(YargStaticProjMatrix(), staticView);

#ifdef _RAISE_Z
    #ifdef UNITY_REVERSED_Z
        staticClip.z += 0.002;
    #else
        staticClip.z -= 0.002;
    #endif
#endif
        return staticClip;
    }

    int index = WorldPosToIndex(positionWS);

#if 1
    // d = sqrt((x - t_x) * (x - t_x) + (z - t_z) * (z - t_z))
    // (x', y', z') = sin(d / R) * (R + y - t_y) / d * (x - t_x, 0, z - t_z) + (t_x, cos(d / R) * (R + y - t_y) - R + t_y, t_z)
    // Where (x', y', z') is the transformation of (x, y, z) when curving the world around a sphere with radius R whose top is at (t_x, t_y, t_z).
    //
    // Adjusting for the circle (removing Z) we get`
    // d = sqrt((x - t_x) * (x - t_x))
    // (x', y') = sin(d / R) * (R + y - t_y) / d * (x - t_x, 0) + (t_x, cos(d / R) * (R + y - t_y) - R + t_y)


    // We're not doing the sphere so from the above formula removing z components
    // TOP of the circle
    float t_x = index * 100;
    float t_y = 100;

    float R = _YargCurveFactors[index];
#define MAX_R 15.0
#define MIN_R 2.0

    if (R != 0)
    {
        R = sign(R) * MAX_R - R * ((MAX_R - MIN_R) / 3.0);
        float d = abs(positionWS.x - t_x);

        // Handle the sin(d/R)/d discontinuity using Taylor series approximation
        float sinc_factor;
        if (d < 0.001) // Very close to center
        {
            // sin(x)/x ≈ 1 - x²/6 + x⁴/120 for small x
            float d_over_R = d / R;
            sinc_factor = 1.0 - (d_over_R * d_over_R) / 6.0;
        }
        else
        {
            sinc_factor = sin(d / R) / d;
        }

        positionWS.xy = sinc_factor * (R + positionWS.y - t_y) * float2(positionWS.x - t_x, 0) +
                        float2(t_x, cos(d / R) * (R + positionWS.y - t_y) - R + t_y);
    }
#else
    // Old basic y-only parabolic shift
    float delta_x = abs(index * 100 - positionWS.x);
    positionWS.y += pow(delta_x, 2) * -_YargCurveFactors[index] * 0.05;
#endif

    // Present as if its a single highway, using corresponding
    // camera's matrices
    float4 viewPOS = mul(_YargCamViewMatrices[index], float4(positionWS, 1.0));
    float4 clipPOS = mul(_YargCamProjMatrices[index], viewPOS);

#ifdef _RAISE_Z
    // We use this to raise certain elements to be rendered on top of the others without actually
    // raising them in the world space
    #ifdef UNITY_REVERSED_Z
        clipPOS.z += 0.002;
    #else
        clipPOS.z -= 0.002;
    #endif
#endif

    // separate highways to avoid clashes when there are a lot of them on at the same time
    float ndcZ = clipPOS.z / clipPOS.w;
#ifdef UNITY_REVERSED_Z
    ndcZ += 0.005 * (index % (uint) 2);
#else
    ndcZ -= 0.005 * (index % (uint) 2);
#endif
    clipPOS.z = ndcZ * clipPOS.w;

    return clipPOS;
}

// Tranforms position from object to homogenous space
inline float4 YargObjectToClipPos( in float3 pos )
{
    return YargTransformWorldToHClip(mul(unity_ObjectToWorld, float4(pos, 1.0)).xyz);
}
#endif
