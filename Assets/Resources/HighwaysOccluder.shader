Shader "HighwaysOccluder"
{
    SubShader
    {
        Tags { "RenderType"="Opaque" "Queue"="Geometry-100" }

        Pass
        {
            Tags { "LightMode"="UniversalForward" }

            ZWrite On
            ZTest LEqual
            Cull Off
            ColorMask 0

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Assets/Art/Shaders/highways.hlsl"

            struct Attributes
            {
                float4 positionOS : POSITION;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
            };

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                OUT.positionCS = YargTransformWorldToHClip(TransformObjectToWorld(IN.positionOS.xyz));

                float margin = YARG_HIGHWAY_DEPTH_STEP * 0.5;
#ifdef UNITY_REVERSED_Z
                OUT.positionCS.z -= margin * OUT.positionCS.w;
#else
                OUT.positionCS.z += margin * OUT.positionCS.w;
#endif
                return OUT;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                return 0;
            }
            ENDHLSL
        }
    }
}
