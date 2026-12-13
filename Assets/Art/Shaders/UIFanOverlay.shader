// A crowd fan's layer: the grayscale painting blended with its palette colour the way an Overlay
// layer does in a paint program (mid-gray shows the colour itself, lighter and darker grays brighten
// and darken it), in sRGB like the artist's canvas. The colour and the fan's depth come in UV1 (see
// CareerFanLayer.cs); a negative red there draws the layer as painted. Before blending, the painting's
// highlights and shadows are pulled toward mid-gray for a flatter, less glossy look, all but the darkest
// values (line art), which stay as painted.
Shader "UI/Fan Overlay"
{
    Properties
    {
        [PerRendererData] _MainTex ("Sprite Texture", 2D) = "white" {}
        _BackTint ("Back Row Tint", Vector) = (0.42, 0.52, 0.68, 1)
        _Highlights ("Highlight Contrast", Range(0, 1)) = 1
        _Shadows ("Shadow Contrast", Range(0, 1)) = 1
        // Fans are drawn far smaller than painted; the default mip level softens their edges into a pale
        // fringe against the background at 1080p and below.
        _MipBias ("Mip Bias", Range(-2, 0)) = -1
        // Darkens the partly covered pixels along a layer's outline, so its anti-aliased edge blends dark
        // into what is behind it instead of a pale gray (the canvas renders in linear colour).
        _EdgeDarken ("Edge Darken", Range(0, 1)) = 0.6

        _StencilComp ("Stencil Comparison", Float) = 8
        _Stencil ("Stencil ID", Float) = 0
        _StencilOp ("Stencil Operation", Float) = 0
        _StencilWriteMask ("Stencil Write Mask", Float) = 255
        _StencilReadMask ("Stencil Read Mask", Float) = 255

        _ColorMask ("Color Mask", Float) = 15

        [Toggle(UNITY_UI_ALPHACLIP)] _UseUIAlphaClip ("Use Alpha Clip", Float) = 0
    }

    SubShader
    {
        Tags
        {
            "Queue"="Transparent"
            "IgnoreProjector"="True"
            "RenderType"="Transparent"
            "PreviewType"="Plane"
            "CanUseSpriteAtlas"="True"
        }

        Stencil
        {
            Ref [_Stencil]
            Comp [_StencilComp]
            Pass [_StencilOp]
            ReadMask [_StencilReadMask]
            WriteMask [_StencilWriteMask]
        }

        Cull Off
        Lighting Off
        ZWrite Off
        ZTest [unity_GUIZTestMode]
        Blend SrcAlpha OneMinusSrcAlpha
        ColorMask [_ColorMask]

        Pass
        {
            Name "Default"
        CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0

            #include "UnityCG.cginc"
            #include "UnityUI.cginc"

            #pragma multi_compile_local _ UNITY_UI_CLIP_RECT
            #pragma multi_compile_local _ UNITY_UI_ALPHACLIP

            struct appdata_t
            {
                float4 vertex   : POSITION;
                float4 color    : COLOR;
                float2 texcoord : TEXCOORD0;
                float4 fan      : TEXCOORD1;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct v2f
            {
                float4 vertex        : SV_POSITION;
                fixed4 color         : COLOR;
                float2 texcoord      : TEXCOORD0;
                float4 worldPosition : TEXCOORD1;
                float4 fan           : TEXCOORD2;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            sampler2D _MainTex;
            float4 _MainTex_ST;
            fixed4 _TextureSampleAdd;
            float4 _ClipRect;
            float4 _BackTint;
            half _Highlights;
            half _Shadows;
            float _MipBias;
            half _EdgeDarken;

            v2f vert(appdata_t v)
            {
                v2f OUT;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(OUT);
                OUT.worldPosition = v.vertex;
                OUT.vertex = UnityObjectToClipPos(OUT.worldPosition);
                OUT.texcoord = TRANSFORM_TEX(v.texcoord, _MainTex);
                OUT.color = v.color;
                OUT.fan = v.fan;
                return OUT;
            }

            fixed4 frag(v2f IN) : SV_Target
            {
                half4 tex = tex2Dbias(_MainTex, float4(IN.texcoord, 0, _MipBias)) + _TextureSampleAdd;

                half3 base = tex.rgb;
                #ifndef UNITY_COLORSPACE_GAMMA
                base = LinearToGammaSpace(base);
                #endif

                half3 rgb = base;
                if (IN.fan.r >= 0)
                {
                    half3 contrast = lerp(_Shadows.xxx, _Highlights.xxx, step(0.5, base));
                    half3 flat = 0.5 + (base - 0.5) * contrast;
                    base = lerp(base, flat, smoothstep(0.12, 0.3, base));

                    half3 swatch = IN.fan.rgb;
                    half3 darker = 2.0 * base * swatch;
                    half3 lighter = 1.0 - 2.0 * (1.0 - base) * (1.0 - swatch);
                    rgb = lerp(darker, lighter, step(0.5, base));
                }

                rgb *= lerp(half3(1, 1, 1), _BackTint.rgb, saturate(IN.fan.a));

                // Only where alpha changes quickly on screen: an outline, not a translucent area
                half edge = saturate(fwidth(tex.a) * 2) * saturate((1 - tex.a) * 4);
                rgb *= 1 - _EdgeDarken * edge;

                #ifndef UNITY_COLORSPACE_GAMMA
                rgb = GammaToLinearSpace(rgb);
                #endif

                half4 color = half4(rgb, tex.a) * IN.color;

                #ifdef UNITY_UI_CLIP_RECT
                color.a *= UnityGet2DClipping(IN.worldPosition.xy, _ClipRect);
                #endif

                #ifdef UNITY_UI_ALPHACLIP
                clip (color.a - 0.001);
                #endif

                return color;
            }
        ENDCG
        }
    }
}
