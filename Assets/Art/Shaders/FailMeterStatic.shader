// Static highway rendering of the band fail meter bar.
//
// Uses the SAME textures and layering as the old uGUI meter, with the dynamic
// values read from the game state global texture
// (Assets/Art/Shaders/gamestate.hlsl) instead of tweened UI components.
// The bar is projected through the fixed static orthographic camera defined
// in highways.hlsl (world x < -50).
//
// Layering (old -> bottom, new -> top, same as the uGUI hierarchy):
//   1. Fill     - MeterFill.png (white rect), tinted red/yellow/green by the
//                 fill value, clipped bottom-up (was Image.type = Filled).
//   2. SP glow  - MeterGlowMask.png (hollow tube frame), tinted yellow-white,
//                 filled bottom-up to the glow height while star power is
//                 active. Uses the same fill height as the fill sprite.
//   3. Tube     - FailMeter.png (dark outline + white sheen + segment gaps)
//                 drawn on top with full alpha.
//
// The mesh is a simple quad placed in the static region (around x = -100);
// see FailMeter.cs for the world-space layout and layer sizes.
Shader "YARG/Gameplay/FailMeterStatic"
{
    Properties
    {
        _TubeTex ("Tube (FailMeter.png)", 2D) = "white" {}
        _FillRect ("Fill Rect (x, y, w, h in tube UV)", Vector) = (0.1474, 0.1069, 0.7052, 0.7862)
    }

    SubShader
    {
        Tags { "RenderType"="Transparent" "Queue"="Transparent" "UniversalMaterialType"="Unlit" }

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
            #include "Assets/Art/Shaders/gamestate.hlsl"

            TEXTURE2D(_TubeTex); SAMPLER(sampler_TubeTex);
            TEXTURE2D(_FillTex); SAMPLER(sampler_FillTex);
            TEXTURE2D(_GlowTex); SAMPLER(sampler_GlowTex);

            CBUFFER_START(UnityPerMaterial)
            half4 _GlowColor;
            float4 _FillRect;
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

            half4 frag(Varyings IN) : SV_Target
            {
                float2 uv = IN.uv;

                // Fill value + color from game state (band happiness).
                float fill = saturate(YargGameStateFailMeter());
                half3 fillColor = fill < 0.333 ? half3(1.0, 0.114, 0.137)   // #FF1D23
                                : fill < 0.666 ? half3(1.0, 0.914, 0.0)     // #FFE900
                                : half3(0.474, 0.827, 0.016);               // #79D304

                // 1. Fill: white rect tinted by the fill color, clipped
                //    bottom-up across its rect (same mapping as the old
                //    Filled Image with fillMethod = vertical, origin bottom).
                float fillY = (uv.y - _FillRect.y) / _FillRect.w;
                float inFillRect = step(0.0, fillY) * step(fillY, 1.0) *
                                   step(_FillRect.x, uv.x) * step(uv.x, _FillRect.x + _FillRect.z);
                // 1 where fillY <= fill (bottom-up clip).
                float fillMask = step(fillY, fill) * inFillRect;

                half4 col = half4(fillColor.rgb, fillMask);


                // 3. Tube on top: dark outline + white sheen + segment gaps.
                half4 tube = SAMPLE_TEXTURE2D(_TubeTex, sampler_TubeTex, uv);
                col.rgb = tube.rgb * tube.a + col.rgb * (1.0 - tube.a);
                col.a   = tube.a + col.a * (1.0 - tube.a);

                return col;
            }
            ENDHLSL
        }
    }
}
