// Roca de acantilado pintada, proyectada por el mundo (triplanar): no necesita UV y no se estira en paredes inclinadas.
// Las columnas quedan siempre verticales. Solo visual: no cambia colliders ni escalada.
// Límite conocido: solo recibe la luz direccional y el ambiente (las antorchas no iluminan este material).
Shader "ANDES/RocaAcantilado"
{
    Properties
    {
        [NoScaleOffset] _BaseMap ("Color", 2D) = "gray" {}
        [NoScaleOffset][Normal] _BumpMap ("Normal", 2D) = "bump" {}
        _Tint ("Tinte", Color) = (1, 1, 1, 1)
        _TileSize ("Tamano del dibujo (m)", Float) = 6
        _BumpScale ("Relieve", Range(0, 2)) = 0.6
        _Sharpness ("Corte entre proyecciones", Range(1, 16)) = 8
        _Faceted ("Facetado", Range(0, 1)) = 0
        _Wrap ("Suavidad de la sombra propia", Range(0, 1)) = 0.25
    }

    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" "Queue" = "Geometry" }

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

        CBUFFER_START(UnityPerMaterial)
            half4 _Tint;
            float _TileSize;
            half _BumpScale;
            half _Sharpness;
            half _Faceted;
            half _Wrap;
        CBUFFER_END

        struct Attributes
        {
            float4 positionOS : POSITION;
            float3 normalOS : NORMAL;
        };
        ENDHLSL

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #pragma multi_compile_fragment _ _SCREEN_SPACE_OCCLUSION
            #pragma multi_compile_fog
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            TEXTURE2D(_BaseMap); SAMPLER(sampler_BaseMap);
            TEXTURE2D(_BumpMap); SAMPLER(sampler_BumpMap);

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float3 normalWS : TEXCOORD1;
                half fog : TEXCOORD2;
            };

            Varyings Vert(Attributes input)
            {
                Varyings o;
                o.positionWS = TransformObjectToWorld(input.positionOS.xyz);
                o.positionCS = TransformWorldToHClip(o.positionWS);
                o.normalWS = TransformObjectToWorldNormal(input.normalOS);
                o.fog = ComputeFogFactor(o.positionCS.z);
                return o;
            }

            half3 Bump(float2 uv)
            {
                return UnpackNormalScale(SAMPLE_TEXTURE2D(_BumpMap, sampler_BumpMap, uv), _BumpScale);
            }

            half4 Frag(Varyings i) : SV_Target
            {
                float3 smoothN = normalize(i.normalWS);
                float3 faceN = normalize(cross(ddy(i.positionWS), ddx(i.positionWS)));
                faceN *= dot(faceN, smoothN) < 0.0 ? -1.0 : 1.0;
                float3 n = normalize(lerp(smoothN, faceN, _Faceted));

                float3 p = i.positionWS / max(_TileSize, 0.01);
                float3 s = float3(n.x < 0.0 ? -1.0 : 1.0, n.y < 0.0 ? -1.0 : 1.0, n.z < 0.0 ? -1.0 : 1.0);
                float2 uvX = float2(p.z * s.x, p.y);
                float2 uvY = float2(p.x * s.y, p.z);
                float2 uvZ = float2(-p.x * s.z, p.y);
                float3 w = pow(abs(n), _Sharpness);
                w /= w.x + w.y + w.z;

                half3 albedo = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, uvX).rgb * w.x
                             + SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, uvY).rgb * w.y
                             + SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, uvZ).rgb * w.z;
                albedo *= _Tint.rgb;

                // Relieve: se suma a la normal de la malla en cada proyección.
                half3 bx = Bump(uvX), by = Bump(uvY), bz = Bump(uvZ);
                n = normalize(n + float3(0, bx.y, bx.x * s.x) * w.x
                                + float3(by.x * s.y, 0, by.y) * w.y
                                + float3(-bz.x * s.z, bz.y, 0) * w.z);

                Light light = GetMainLight(TransformWorldToShadowCoord(i.positionWS), i.positionWS, half4(1, 1, 1, 1));
                half3 ambient = SampleSH(n);
                half direct = 1.0;
                #if defined(_SCREEN_SPACE_OCCLUSION)
                    AmbientOcclusionFactor ao = GetScreenSpaceAmbientOcclusion(GetNormalizedScreenSpaceUV(i.positionCS));
                    ambient *= ao.indirectAmbientOcclusion;
                    direct = ao.directAmbientOcclusion;
                #endif
                half wrap = saturate((dot(n, light.direction) + _Wrap) / (1.0 + _Wrap));
                half3 lit = albedo * (ambient + light.color * light.shadowAttenuation * wrap * direct);
                return half4(MixFog(lit, i.fog), 1);
            }
            ENDHLSL
        }

        Pass
        {
            Name "ShadowCaster"
            Tags { "LightMode" = "ShadowCaster" }
            ZWrite On
            ZTest LEqual
            ColorMask 0

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Shadows.hlsl"

            float3 _LightDirection;

            float4 Vert(Attributes input) : SV_POSITION
            {
                float3 p = TransformObjectToWorld(input.positionOS.xyz);
                float3 n = TransformObjectToWorldNormal(input.normalOS);
                float4 cs = TransformWorldToHClip(ApplyShadowBias(p, n, _LightDirection));
                return ApplyShadowClamping(cs);
            }

            half4 Frag() : SV_Target { return 0; }
            ENDHLSL
        }

        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode" = "DepthOnly" }
            ZWrite On
            ColorMask R

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment Frag

            float4 Vert(Attributes input) : SV_POSITION { return TransformObjectToHClip(input.positionOS.xyz); }
            half4 Frag(float4 cs : SV_POSITION) : SV_Target { return cs.z; }
            ENDHLSL
        }

        Pass
        {
            Name "DepthNormals"
            Tags { "LightMode" = "DepthNormals" }
            ZWrite On

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment Frag

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 normalWS : TEXCOORD0;
            };

            Varyings Vert(Attributes input)
            {
                Varyings o;
                o.positionCS = TransformObjectToHClip(input.positionOS.xyz);
                o.normalWS = TransformObjectToWorldNormal(input.normalOS);
                return o;
            }

            half4 Frag(Varyings i) : SV_Target { return half4(normalize(i.normalWS), 0); }
            ENDHLSL
        }
    }
}
