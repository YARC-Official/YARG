Shader "Unlit/LavaLamp"
{
    Properties
    {
        [HDR] _LavaColor ("Lava Color", Color) = (1, 0.4, 0.0, 1.0)
        _BackgroundColor ("Background Color", Color) = (0.2, 0.0, 0.4, 1.0)
        _FlowSpeed ("Flow Speed", Range(0.01, 2.0)) = 0.5
        _BlobDensity ("Blob Density", Range(1.0, 10.0)) = 3.0
        _BlobSmoothness ("Blob Smoothness", Range(0.01, 1.0)) = 0.2
        _BlobSize ("Blob Scale", Range(0.5, 5.0)) = 2.0
        _MovementVariation ("Movement Variation", Range(0.0, 5.0)) = 1.0
        _SpBlobSizePulseMultiplier ("Active SP Blob scale multiplier", Range(0.0, 5.0)) = 1.0
        _SpColorPulseMultiplier ("Active SP Lava Color multiplier", Range(0.0, 5.0)) = 1.0

    }
    SubShader
    {
        Tags { "RenderType"="Opaque" }
        LOD 100

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0 
            
            #include "UnityCG.cginc"
            // Game state global texture accessors (append-only layout,
            // see file header)
            #include "Assets/Art/Shaders/gamestate.hlsl"

            struct appdata
            {
                float4 vertex : POSITION;
                float2 uv : TEXCOORD0;
            };

            struct v2f
            {
                float2 uv : TEXCOORD0;
                float4 vertex : SV_POSITION;
            };

            fixed4 _LavaColor;
            fixed4 _BackgroundColor;
            float _FlowSpeed;
            float _BlobDensity;
            float _BlobSmoothness;
            float _BlobSize;
            float _SpBlobSizePulseMultiplier;
            float _SpColorPulseMultiplier;
            float _MovementVariation;

            float rand(float2 n)
            {
                return frac(sin(dot(n, float2(12.9898, 4.1414))) * 43758.5453);
            }

            float noise(float2 p)
            {
                float2 i = floor(p);
                float2 f = frac(p);
                f = f * f * (3.0 - 2.0 * f);
                
                float a = rand(i);
                float b = rand(i + float2(1.0, 0.0));
                float c = rand(i + float2(0.0, 1.0));
                float d = rand(i + float2(1.0, 1.0));
                
                return lerp(lerp(a, b, f.x), lerp(c, d, f.x), f.y);
            }
            
            float fbm(float2 p) {
                float sum = 0.0;
                float freq = 1.0;
                float amp = 0.5;

                // FIXED FOR METAL: [unroll] forces the compiler to duplicate the loop 
                // body 3 times explicitly, removing the loop logic entirely.
                [unroll]
                for(int i = 0; i < 3; i++) { 
                    sum += noise(p * freq) * amp;
                    freq *= 2.0;
                    amp *= 0.5;
                }
                return sum;
            }

            v2f vert (appdata v)
            {
                v2f o;
                o.vertex = UnityObjectToClipPos(v.vertex);
                o.uv = v.uv; 
                return o;
            }

            fixed4 frag (v2f i) : SV_Target
            {
                float time = _Time.y * _FlowSpeed;
                float2 base_uv = i.uv * _BlobDensity;

                float2 offset1 = float2(fbm(base_uv * 0.5 + time * 0.1), fbm(base_uv * 0.5 + time * 0.2)) * _MovementVariation;
                float2 offset2 = float2(fbm(base_uv * 0.7 + time * 0.15 + 10.0), fbm(base_uv * 0.25 + 20.0)) * _MovementVariation * 0.5;

                float2 uv1 = base_uv + offset1;
                float2 uv2 = base_uv + offset2;

                // Beat-synced pulse: sharp hit at beat start, exponential decay
                // within the beat (phase is 0..1). Multiply by SP so it only
                // pulses while star power is active.
                float sp = YargGameStateStarPowerActive();
                float phase = YargGameStateBeatPhase();
                float pulse = exp(-phase * 5.0) * sp;

                // Blob size: lerp from rest size to the SP size with the pulse,
                // so blobs thump on the beat and settle before the next one.
                float spBlobSize = _BlobSize * _SpBlobSizePulseMultiplier;
                float blobSize = lerp(_BlobSize, spBlobSize, pulse);

                float n = fbm(uv1 * blobSize) * 0.7 + fbm(uv2 * blobSize * 1.5) * 0.3;
                float lava_mask = smoothstep(_BlobSmoothness, _BlobSmoothness + 0.2, n);

                // Lava color: brighter at beat start while SP is active.
                float4 lavaColor = _LavaColor * lerp(1.0, _SpColorPulseMultiplier, pulse);

                fixed4 col = lerp(_BackgroundColor, lavaColor, lava_mask);
                return col;
            }
            ENDCG
        }
    }
}
