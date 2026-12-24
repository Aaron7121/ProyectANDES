// Roca de acantilado pintada, proyectada por el mundo (triplanar): no necesita UV y no se estira en paredes inclinadas.
// Las columnas quedan siempre verticales. Solo visual: no cambia colliders ni escalada.
// Variación: la pared se divide en zonas irregulares y cada una usa el dibujo desplazado a otro sitio. En los bordes
// gana la piedra que más sobresale (altura guardada en el alfa de _BaseMap), así que no se ven fundidos borrosos.
// Límite conocido: solo recibe la luz direccional y el ambiente (las antorchas no iluminan este material).
Shader "ANDES/RocaAcantilado"
{
    Properties
    {
        [NoScaleOffset] _BaseMap ("Color", 2D) = "gray" {}
        [NoScaleOffset][Normal] _BumpMap ("Normal", 2D) = "bump" {}
        _Tint ("Tinte", Color) = (1, 1, 1, 1)
        _TileSize ("Tamano del dibujo (m)", Float) = 9
        [Header(Variacion)]
        [Toggle] _Variation ("Evitar repeticion", Float) = 1
        _VariationSize ("Tamano de las zonas (m)", Float) = 10
        _VariationSharpness ("Corte entre zonas", Range(1, 20)) = 10
        _ToneVariation ("Manchas claras y oscuras", Range(0, 1)) = 0.35
        _HueVariation ("Manchas calidas y frias", Range(0, 1)) = 0.15
        [Header(Relieve y luz)]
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
            half _Variation;
            float _VariationSize;
            half _VariationSharpness;
            half _ToneVariation;
            half _HueVariation;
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

            float RockHash(float2 p)
            {
                float3 q = frac(float3(p.xyx) * 0.1031);
                q += dot(q, q.yzx + 33.33);
                return frac((q.x + q.y) * q.z);
            }

            float RockNoise(float2 p)
            {
                float2 c = floor(p);
                float2 f = frac(p);
                f = f * f * (3.0 - 2.0 * f);
                return lerp(lerp(RockHash(c), RockHash(c + float2(1, 0)), f.x),
                            lerp(RockHash(c + float2(0, 1)), RockHash(c + float2(1, 1)), f.x), f.y);
            }

            float2 ZoneOffset(float zone)
            {
                return frac(float2(zone * 0.7549, zone * 0.5698) + 0.13);
            }

            // Una proyección: color y relieve, mezclando dos copias desplazadas del dibujo.
            void SampleRock(float2 uv, float weight, out half3 color, out half3 bump)
            {
                color = 0;
                bump = half3(0, 0, 1);
                float2 dx = ddx(uv), dy = ddy(uv);
                if (weight < 0.004) return;

                float2 cell = uv * _TileSize / max(_VariationSize, 0.1);
                float zones = (RockNoise(cell) * 0.7 + RockNoise(cell * 2.3 + 31.7) * 0.3) * 9.0 * _Variation;
                float zone = floor(zones);
                float2 uvA = uv + ZoneOffset(zone);
                float2 uvB = uv + ZoneOffset(zone + 1.0);

                half4 a = SAMPLE_TEXTURE2D_GRAD(_BaseMap, sampler_BaseMap, uvA, dx, dy);
                half4 b = SAMPLE_TEXTURE2D_GRAD(_BaseMap, sampler_BaseMap, uvB, dx, dy);
                float t = (zones - zone) * 2.0 - 1.0 + (b.a - a.a) * 0.9;
                t = saturate(t * _VariationSharpness + 0.5) * _Variation;

                color = lerp(a.rgb, b.rgb, t);
                half3 na = UnpackNormalScale(SAMPLE_TEXTURE2D_GRAD(_BumpMap, sampler_BumpMap, uvA, dx, dy), _BumpScale);
                half3 nb = UnpackNormalScale(SAMPLE_TEXTURE2D_GRAD(_BumpMap, sampler_BumpMap, uvB, dx, dy), _BumpScale);
                bump = lerp(na, nb, t);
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

                half3 cx, cy, cz, bx, by, bz;
                SampleRock(uvX, w.x, cx, bx);
                SampleRock(uvY, w.y, cy, by);
                SampleRock(uvZ, w.z, cz, bz);
                half3 albedo = (cx * w.x + cy * w.y + cz * w.z) * _Tint.rgb;

                // Manchas grandes de tono y de temperatura, para que no se vea todo del mismo gris.
                float2 big = float2(i.positionWS.x + i.positionWS.z, i.positionWS.y * 1.3 + i.positionWS.x * 0.4);
                float tone = RockNoise(big * 0.09) * 0.65 + RockNoise(big * 0.27 + 9.1) * 0.35 - 0.5;
                float hue = RockNoise(big * 0.06 + 71.3) - 0.5;
                albedo *= 1.0 + tone * _ToneVariation * 1.6;
                albedo *= 1.0 + half3(0.22, 0.02, -0.2) * hue * _HueVariation * 2.0;

                // Relieve: se suma a la normal de la malla en cada proyección.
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
