Shader "UI/GradientScroll"
{
    Properties
    {
        [PerRendererData] _MainTex ("Sprite Texture", 2D) = "white" {}
        _Color ("Tint", Color) = (1,1,1,1)

        _GradientTex ("Gradient (1D)", 2D) = "white" {}
        _Offset ("Offset", Float) = 0
        _UseVertical ("Use Vertical (0=X, 1=Y)", Float) = 0

        // --- UI Stencil props (как у UI/Default)
        _StencilComp ("Stencil Comparison", Float) = 8
        _Stencil ("Stencil ID", Float) = 0
        _StencilOp ("Stencil Operation", Float) = 0
        _StencilWriteMask ("Stencil Write Mask", Float) = 255
        _StencilReadMask ("Stencil Read Mask", Float) = 255
        _ColorMask ("Color Mask", Float) = 15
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
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"

            struct appdata_t
            {
                float4 vertex   : POSITION;
                float4 color    : COLOR;
                float2 texcoord : TEXCOORD0;
            };

            struct v2f
            {
                float4 vertex   : SV_POSITION;
                fixed4 color    : COLOR;
                float2 uv       : TEXCOORD0;
            };

            sampler2D _MainTex;
            sampler2D _GradientTex;
            fixed4 _Color;
            float _Offset;
            float _UseVertical;

            v2f vert (appdata_t v)
            {
                v2f o;
                o.vertex = UnityObjectToClipPos(v.vertex);
                o.uv = v.texcoord;
                o.color = v.color * _Color;
                return o;
            }

            fixed4 frag (v2f i) : SV_Target
            {
                // базовая текстура (если нужна)
                fixed4 baseCol = tex2D(_MainTex, i.uv) * i.color;

                // координата для градиента
                float t = lerp(i.uv.x, i.uv.y, saturate(_UseVertical));
                t = frac(t + _Offset);

                // 1D texture как 2D: берём по X, Y фиксируем 0.5
                fixed4 g = tex2D(_GradientTex, float2(t, 0.5));

                // если хочешь чистый градиент — убери baseCol и оставь g * i.color
                fixed4 outCol = baseCol * g;

                return outCol;
            }
            ENDCG
        }
    }
}