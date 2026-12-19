// Static highway rendering of the band fail meter bar.
//
// Uses the same textures and layering as the old uGUI meter, with the dynamic
// values read from the game state global texture
// (Assets/Art/Shaders/gamestate.hlsl) instead of tweened UI components.
// The bar is projected through the fixed static orthographic camera defined
// in highways.hlsl (world x < -50).
//
// Layering (old -> bottom, new -> top, same as the uGUI hierarchy):
//   1. Fill     - MeterFill.png (white rect), tinted red/yellow/green by the
//                 fill value, clipped bottom-up (was Image.type = Filled).
//   2. Tube     - FailMeter.png (dark outline + white sheen + segment gaps)
//                 drawn on top with full alpha.
//
// The mesh is a simple quad placed in the static region (around x = -100);
// see FailMeter.cs for the world-space layout and layer sizes.
Shader "YARG/Gameplay/FailMeterStatic"
{
    Properties
    {
        _TubeTex ("Tube (FailMeter.png)", 2D) = "white" {}
        _FillRect ("Fill Rect (x, y, w, h in tube UV)", Vector) = (0.3125, 0.0297, 0.375, 0.9406)
    }

    SubShader
    {
        Tags { "RenderType"="Transparent" "Queue"="Transparent" "UniversalMaterialType"="Unlit" }

        Pass
        {
            Tags { "LightMode"="UniversalForward" }

            ZWrite Off
            Cull Off
            // The static region is projected through its own ortho camera in the
            // vertex shader, so its depth is not comparable with the highway
            // plane's; skip the depth test like the meter's sprites do.
            ZTest Always
            Blend SrcAlpha OneMinusSrcAlpha

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Color.hlsl"
            #include "Assets/Art/Shaders/highways.hlsl"
            #include "Assets/Art/Shaders/gamestate.hlsl"

            TEXTURE2D(_TubeTex); SAMPLER(sampler_TubeTex);

            CBUFFER_START(UnityPerMaterial)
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

                // Fill value + color from game state (band happiness). The
                // color constants are sRGB (ColorProfile.Default*); the
                // highway output texture is linear, so convert before use.
                float fill = saturate(YargGameStateFailMeter());
                half3 fillColor = fill < 0.333 ? SRGBToLinear(half3(1.0, 0.114, 0.137))  // #FF1D23
                                : fill < 0.666 ? SRGBToLinear(half3(1.0, 0.914, 0.0))    // #FFE900
                                : SRGBToLinear(half3(0.474, 0.827, 0.016));              // #79D304

                // 1. Fill: white rect tinted by the fill color, clipped
                //    bottom-up across its rect (same mapping as the old
                //    Filled Image with fillMethod = vertical, origin bottom).
                float fillY = (uv.y - _FillRect.y) / _FillRect.w;
                float inFillRect = step(0.0, fillY) * step(fillY, 1.0) *
                                   step(_FillRect.x, uv.x) * step(uv.x, _FillRect.x + _FillRect.z);
                // 1 where fillY <= fill (bottom-up clip).
                float fillMask = step(fillY, fill) * inFillRect;

                half4 col = half4(fillColor.rgb, fillMask);

                // 2. Tube on top: dark outline + white sheen + segment gaps.
                // Composite "tube over fill" in straight alpha, matching the
                // old uGUI draw order (fill quad, then outline quad):
                //   outA = aTube + aFill * (1 - aTube)
                //   outRGB = (rgbTube*aTube + rgbFill*aFill*(1 - aTube)) / outA
                half4 tube = SAMPLE_TEXTURE2D(_TubeTex, sampler_TubeTex, uv);
                half outA = tube.a + col.a * (1.0 - tube.a);
                half3 outRGB = outA > 1e-4
                    ? (tube.rgb * tube.a + col.rgb * col.a * (1.0 - tube.a)) / outA
                    : half3(0.0, 0.0, 0.0);

                return half4(outRGB, outA);
            }
            ENDHLSL
        }
    }
}
