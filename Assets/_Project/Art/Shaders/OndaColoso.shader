Shader "ANDES/OndaColoso"
{
    Properties
    {
        [HDR] _Tint ("Luz del frente", Color) = (2.5,1.05,0.22,1)
        _Width ("Estela en metros", Float) = 1.8
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "Queue"="Transparent+20" "RenderType"="Transparent" }
        Pass
        {
            Cull Off
            ZWrite Off
            Blend SrcAlpha OneMinusSrcAlpha
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            CBUFFER_START(UnityPerMaterial)
                half4 _Tint;
                float _Width;
            CBUFFER_END
            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float trail : TEXCOORD0;
                float2 world : TEXCOORD1;
            };
            Varyings Vert(float3 positionOS : POSITION)
            {
                Varyings o;
                float r = length(positionOS.xz);
                o.trail = saturate(2.0 * (1.0 - r));
                float3 center = TransformObjectToWorld(float3(0,0,0));
                float3 radial = TransformObjectToWorld(positionOS / r) - center;
                float radius = max(length(radial), 0.001);
                float3 pos = center + radial * (1.0 - o.trail * min(_Width / radius, 0.95));
                o.positionCS = TransformWorldToHClip(pos);
                o.world = pos.xz;
                return o;
            }
            half4 Frag(Varyings i) : SV_Target
            {
                float u = i.trail;
                // El borde exterior coincide con el instante de daño. Las estrías quedan detrás.
                float ripple = sin(i.world.x * 3.1) * sin(i.world.y * 4.3);
                float crest = 1.0 - smoothstep(0.045, 0.17, u);
                float echo = 1.0 - smoothstep(0.01, 0.07, abs(u - 0.46 + ripple * 0.06));
                float alpha = saturate(crest + echo * 0.7 + (1.0 - u) * (0.44 + ripple * 0.18));
                half3 color = _Tint.rgb * (0.10 + crest + 0.43 * echo) + 0.72 * crest;
                return half4(color, alpha);
            }
            ENDHLSL
        }
    }
}
