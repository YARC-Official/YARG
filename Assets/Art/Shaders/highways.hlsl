#ifndef YARG_HIGHWAYS_INCLUDED
#define YARG_HIGHWAYS_INCLUDED
#define MAX_MATRICES 32
uniform int _YargHighwaysN;
uniform float4x4 _YargCamViewMatrices[MAX_MATRICES];
uniform float4x4 _YargCamInvViewMatrices[MAX_MATRICES];
uniform float4x4 _YargCamProjMatrices[MAX_MATRICES];
uniform float _YargCurveFactors[MAX_MATRICES];
uniform float _YargFadeParams[MAX_MATRICES * 2];
uniform float4x4 _YargStaticViewMatrix;
uniform float4x4 _YargStaticInvViewMatrix;
uniform float4x4 _YargStaticProjMatrix;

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
// (starting at left edge x = -116, see STATIC_REGION_* in
// HighwayCameraRendering.cs) to keep them clearly separate from the highways
// (which live at x = index * 100, i.e. 0, 100, ...).
// They are rendered in the context of the highway camera through an
// orthographic static camera whose view/projection matrices are computed and
// uploaded by HighwayCameraRendering to match the highway output aspect ratio.
// This keeps them in the same output texture as the highways with per-screen
// framing (no per-highway tilt, curve, NDC tiling, or aspect stretching).
//
// Statics share the highway plane (world y = 100) and differ only in x. This is
// required: the Highway Renderer looks straight down -Y and only frustum-culls
// content whose y falls in its depth slab (y in ~[72.66, 112.65]). Authoring
// statics at the highway plane keeps them inside that slab so they survive
// culling. Their z should stay within the highway depth range too.
#define YARG_STATIC_X_THRESHOLD (-50.0)

// True when positionWS belongs to a static element rather than a highway.
inline bool YargIsStaticPos(float3 positionWS)
{
    return positionWS.x < YARG_STATIC_X_THRESHOLD;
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
        return _YargStaticInvViewMatrix._m03_m13_m23;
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
            return _YargStaticProjMatrix;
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
            return _YargStaticViewMatrix;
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
        // Static element: project through the static ortho camera. No highway
        // curve, tiling or per-index depth separation is applied.
        float4 staticView = mul(_YargStaticViewMatrix, float4(positionWS, 1.0));
        float4 staticClip = mul(_YargStaticProjMatrix, staticView);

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
