// Suelo y laderas low poly del escenario. Sin texturas: el color sale de la inclinación (pasto o roca), la altura (nieve)
// y un ruido a manchas (verde o paja). La normal se calcula por cara, así que la malla se ve facetada aunque venga
// suavizada de Blender. Sin brillo especular. Solo visual: no cambia colliders ni escalada.
// Límite conocido: solo recibe la luz direccional y el ambiente (las antorchas no iluminan este material).
Shader "ANDES/TerrenoLowPoly"
{
    Properties
    {
        [Header(Color)]
        _GrassColor ("Pasto", Color) = (0.27, 0.36, 0.14, 1)
        _StrawColor ("Paja", Color) = (0.52, 0.45, 0.24, 1)
        _RockColor ("Roca", Color) = (0.34, 0.30, 0.29, 1)
        _RockDark ("Roca, vetas", Color) = (0.23, 0.20, 0.21, 1)
        _SnowColor ("Nieve", Color) = (0.90, 0.92, 0.97, 1)

        [Header(Reparto)]
        _RockStart ("Inclinacion: empieza la roca (grados)", Range(0, 90)) = 32
        _RockEnd ("Inclinacion: todo roca (grados)", Range(0, 90)) = 42
        _StrawAmount ("Cantidad de paja", Range(0, 1)) = 0.5
        _PatchSize ("Tamano de las manchas (m)", Float) = 18
        [Toggle] _UseSnow ("Usar nieve", Float) = 0
        _SnowHeight ("Altura de la nieve (Y del mundo)", Float) = 100
        _SnowRagged ("Borde irregular de la nieve (m)", Float) = 15

        [Header(Luz)]
        _Faceted ("Facetado", Range(0, 1)) = 1
        _Wrap ("Suavidad de la sombra propia", Range(0, 1)) = 0.25
    }

    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" "Queue" = "Geometry" }

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

        CBUFFER_START(UnityPerMaterial)
            half4 _GrassColor;
            half4 _StrawColor;
            half4 _RockColor;
            half4 _RockDark;
            half4 _SnowColor;
            float _RockStart;
            float _RockEnd;
            half _StrawAmount;
            float _PatchSize;
            half _UseSnow;
            float _SnowHeight;
            float _SnowRagged;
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

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float3 normalWS : TEXCOORD1;
                half fog : TEXCOORD2;
            };

            float Hash(float2 p)
            {
                float3 q = frac(float3(p.xyx) * 0.1031);
                q += dot(q, q.yzx + 33.33);
                return frac((q.x + q.y) * q.z);
            }

            float Noise(float2 p)
            {
                float2 i = floor(p);
                float2 f = frac(p);
                f = f * f * (3.0 - 2.0 * f);
                return lerp(lerp(Hash(i), Hash(i + float2(1, 0)), f.x),
                            lerp(Hash(i + float2(0, 1)), Hash(i + float2(1, 1)), f.x), f.y);
            }

            Varyings Vert(Attributes input)
            {
                Varyings o;
                o.positionWS = TransformObjectToWorld(input.positionOS.xyz);
                o.positionCS = TransformWorldToHClip(o.positionWS);
                o.normalWS = TransformObjectToWorldNormal(input.normalOS);
                o.fog = ComputeFogFactor(o.positionCS.z);
                return o;
            }

            half4 Frag(Varyings i) : SV_Target
            {
                float3 smoothN = normalize(i.normalWS);
                float3 faceN = normalize(cross(ddy(i.positionWS), ddx(i.positionWS)));
                faceN *= dot(faceN, smoothN) < 0.0 ? -1.0 : 1.0; // mismo lado que la malla, en cualquier API
                float3 n = normalize(lerp(smoothN, faceN, _Faceted));

                float2 xz = i.positionWS.xz / max(_PatchSize, 0.1);
                float patches = Noise(xz) * 0.65 + Noise(xz * 2.7 + 17.0) * 0.35;
                float straw = smoothstep(0.62, 0.42, patches + 0.5 - _StrawAmount);
                half3 ground = lerp(_GrassColor.rgb, _StrawColor.rgb, straw);

                // Vetas horizontales de la roca, por altura.
                float strata = Noise(float2(i.positionWS.y * 0.9, (i.positionWS.x + i.positionWS.z) * 0.05));
                half3 rock = lerp(_RockColor.rgb, _RockDark.rgb, smoothstep(0.5, 0.6, strata));

                float slope = degrees(acos(clamp(n.y, -1.0, 1.0)));
                float rockMask = smoothstep(_RockStart, max(_RockStart + 0.1, _RockEnd), slope);
                half3 albedo = lerp(ground, rock, rockMask);

                float snowLine = _SnowHeight + (Noise(i.positionWS.xz * 0.06) - 0.5) * 2.0 * _SnowRagged;
                float snow = _UseSnow * smoothstep(snowLine - 0.5, snowLine + 0.5, i.positionWS.y)
                           * (1.0 - smoothstep(55.0, 65.0, slope));
                albedo = lerp(albedo, _SnowColor.rgb, snow);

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
