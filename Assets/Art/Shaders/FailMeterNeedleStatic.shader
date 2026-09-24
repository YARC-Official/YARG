// Static highway rendering of a single fail meter player needle.
//
// One quad per player. The needle shape (circular ring + pointer) is sampled
// from two sprite textures that share the same 512x350 canvas space (the ring
// sits on the right, the pointer on the left), and the player's instrument
// icon is composited inside the ring from an atlas.
//
// Unlike the meter bar, the needles are driven from the C# side
// (Assets/Script/Gameplay/HUD/FailMeter.cs): the position (happiness height on
// the bar) and the icon UV rect are set per player each frame / on initialize.
// The quad is placed in the static region (around x = -100) and projected
// through the fixed static orthographic camera defined in highways.hlsl.
Shader "YARG/Gameplay/FailMeterNeedleStatic"
{
    Properties
    {
        _RingTex ("Ring", 2D) = "white" {}
        _PointerTex ("Pointer", 2D) = "white" {}
        _IconTex ("Icon Atlas", 2D) = "white" {}
        _IconRect ("Icon Atlas UV Rect", Vector) = (0.0, 0.75, 0.2, 0.25)
        _IconColor ("Icon Tint", Color) = (1.0, 1.0, 1.0, 1.0)
    }

    SubShader
    {
        // Drawn after the meter bar (Queue +1) so the needles composite on
        // top of it, like the old uGUI hierarchy (needles were instantiated
        // after the meter container).
        Tags { "RenderType"="Transparent" "Queue"="Transparent+1" "UniversalMaterialType"="Unlit" }

        Pass
        {
            Tags { "LightMode"="UniversalForward" }

            ZWrite Off
            Cull Off
            Blend SrcAlpha OneMinusSrcAlpha

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Assets/Art/Shaders/highways.hlsl"

            TEXTURE2D(_RingTex);    SAMPLER(sampler_RingTex);
            TEXTURE2D(_PointerTex); SAMPLER(sampler_PointerTex);
            TEXTURE2D(_IconTex);    SAMPLER(sampler_IconTex);

            CBUFFER_START(UnityPerMaterial)
            float4 _IconRect;
            half4  _IconColor;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float2 uv         : TEXCOORD0;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float2 uv         : TEXCOORD1;
            };

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                OUT.positionWS = TransformObjectToWorld(IN.positionOS.xyz);
                OUT.positionCS = YargTransformWorldToHClip(OUT.positionWS);
                OUT.uv = IN.uv;
                return OUT;
            }

            // Ring center + icon half-extent within the shared 512x350 canvas,
            // expressed in that canvas's UV space. The icon region is square in
            // canvas pixels (the sub-sprites are 512x512), which stays square on
            // screen because the quad preserves the canvas aspect.
            static const float2 IconCenter = float2(361.0 / 512.0, 0.5);
            static const float2 IconHalf   = float2(180.0 / 512.0, 180.0 / 350.0);

            half4 frag(Varyings IN) : SV_Target
            {
                float2 uv = IN.uv;

                half4 ring    = SAMPLE_TEXTURE2D(_RingTex,    sampler_RingTex,    uv);
                half4 pointer = SAMPLE_TEXTURE2D(_PointerTex, sampler_PointerTex, uv);

                // Pointer over ring (standard alpha-over composite).
                half4 col;
                col.rgb = pointer.rgb * pointer.a + ring.rgb * ring.a * (1.0 - pointer.a);
                col.a   = saturate(pointer.a + ring.a * (1.0 - pointer.a));

                // Instrument icon inside the ring.
                float2 iconUv = (uv - (IconCenter - IconHalf)) / (2.0 * IconHalf);
                if (iconUv.x >= 0.0 && iconUv.x <= 1.0 && iconUv.y >= 0.0 && iconUv.y <= 1.0)
                {
                    float2 atlasUv = _IconRect.xy + iconUv * _IconRect.zw;
                    half4 icon = SAMPLE_TEXTURE2D(_IconTex, sampler_IconTex, atlasUv);
                    icon.rgb *= _IconColor.rgb;
                    col = lerp(col, icon, icon.a * _IconColor.a);
                }

                return col;
            }
            ENDHLSL
        }
    }
}
