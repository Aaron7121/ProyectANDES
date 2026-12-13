// Signo de Joel sobre un punto débil (GDD 4.4; motivo propio validado por Joel, ADR-019). Solo se dibujan los trazos de
// la máscara: tallados en la piedra (oscuros, con relieve que recibe la luz) mientras el punto está oculto, y encendidos
// en dorado con un pulso cuando se revela. El brillo lo pone WeakPointVisual por MaterialPropertyBlock (_Glow,
// _GlowColor), con la hora del servidor, así el pulso va igual en todas las máquinas. Se lee sin color: el signo
// tallado se ve siempre, y al revelarse además pulsa y aparece el anillo de progreso.
Shader "ANDES/SignoPuntoDebil"
{
    Properties
    {
        [NoScaleOffset] _MaskMap ("Máscara del signo (trazos en blanco)", 2D) = "black" {}
        [NoScaleOffset] _ReliefMap ("Relieve del signo", 2D) = "black" {}
        _Cutoff ("Corte de la máscara", Range(0.05, 0.95)) = 0.35
        _CarveColor ("Color del tallado", Color) = (0.16, 0.11, 0.08, 1)
        _CarveDepth ("Profundidad del tallado", Range(0, 8)) = 3
        [HDR] _GlowColor ("Color del brillo", Color) = (3.0, 1.9, 0.5, 1)
        _Glow ("Brillo (lo pone el juego)", Range(0, 10)) = 0
    }

    SubShader
    {
        Tags { "RenderType" = "TransparentCutout" "RenderPipeline" = "UniversalPipeline" "Queue" = "AlphaTest+10" }

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }
            Cull Off
            ZWrite On
            Offset -2, -2

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #pragma multi_compile_fog
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            TEXTURE2D(_MaskMap); SAMPLER(sampler_MaskMap);
            TEXTURE2D(_ReliefMap); SAMPLER(sampler_ReliefMap);
            float4 _ReliefMap_TexelSize;

            CBUFFER_START(UnityPerMaterial)
                half _Cutoff;
                half4 _CarveColor;
                half _CarveDepth;
                half4 _GlowColor;
                half _Glow;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                float4 tangentOS : TANGENT;
                float2 uv : TEXCOORD0;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
                float3 positionWS : TEXCOORD1;
                float3 normalWS : TEXCOORD2;
                float3 tangentWS : TEXCOORD3;
                half fog : TEXCOORD4;
            };

            Varyings Vert(Attributes input)
            {
                Varyings o;
                VertexPositionInputs pos = GetVertexPositionInputs(input.positionOS.xyz);
                o.positionCS = pos.positionCS;
                o.positionWS = pos.positionWS;
                o.normalWS = TransformObjectToWorldNormal(input.normalOS);
                o.tangentWS = TransformObjectToWorldDir(input.tangentOS.xyz);
                o.uv = input.uv;
                o.fog = ComputeFogFactor(pos.positionCS.z);
                return o;
            }

            half4 Frag(Varyings i, FRONT_FACE_TYPE face : FRONT_FACE_SEMANTIC) : SV_Target
            {
                half mask = SAMPLE_TEXTURE2D(_MaskMap, sampler_MaskMap, i.uv).r;
                clip(mask - _Cutoff);

                // Tallado: el relieve (trazos altos) se invierte para que el trazo quede hundido.
                float2 e = _ReliefMap_TexelSize.xy * 2.0;
                half h = 1.0 - SAMPLE_TEXTURE2D(_ReliefMap, sampler_ReliefMap, i.uv).r;
                half hx = 1.0 - SAMPLE_TEXTURE2D(_ReliefMap, sampler_ReliefMap, i.uv + float2(e.x, 0)).r;
                half hy = 1.0 - SAMPLE_TEXTURE2D(_ReliefMap, sampler_ReliefMap, i.uv + float2(0, e.y)).r;
                float3 n = normalize(i.normalWS) * IS_FRONT_VFACE(face, 1.0, -1.0);
                float3 t = normalize(i.tangentWS - n * dot(i.tangentWS, n));
                float3 b = cross(n, t);
                float3 normalWS = normalize(n - (t * (hx - h) + b * (hy - h)) * _CarveDepth);

                Light light = GetMainLight(TransformWorldToShadowCoord(i.positionWS));
                half ndl = saturate(dot(normalWS, light.direction));
                half3 lit = _CarveColor.rgb * (SampleSH(normalWS) + light.color * ndl * light.shadowAttenuation);
                lit *= lerp(0.55, 1.0, h); // el fondo del trazo, más oscuro

                half3 color = lit + _GlowColor.rgb * _Glow * smoothstep(_Cutoff, 1.0, mask);
                color = MixFog(color, i.fog);
                return half4(color, 1);
            }
            ENDHLSL
        }
    }
}
