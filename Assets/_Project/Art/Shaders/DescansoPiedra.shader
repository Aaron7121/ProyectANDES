// Piedra de las plataformas de descanso del coloso. Copia en Unity el material procedural «AG_Piedra_Descanso» de Joel
// en Blender, que el FBX no puede llevar (solo lleva texturas de imagen):
//   Voronoi F1 (escala 4) y ruido fBm (escala 9, detalle 8, rugosidad 0,6) en coordenadas de objeto, mezclados al 0,45,
//   pasados por una rampa de tres colores y usados también como relieve (Bump 0,35); rugosidad 0,88.
// Los números por defecto son los de esos nodos; los colores de la rampa están pasados de lineal (Blender) a sRGB.
// Si cambias el material en Blender, cambia aquí Descanso.mat a mano: el montador no toca sus números.
// Las coordenadas de objeto se agrandan con la plataforma, como en Blender, así que el dibujo no cambia con el tamaño.
Shader "ANDES/DescansoPiedra"
{
    Properties
    {
        _VoronoiScale ("Voronoi: escala", Float) = 4
        _VoronoiRandomness ("Voronoi: aleatoriedad", Range(0, 1)) = 1
        _NoiseScale ("Ruido: escala", Float) = 9
        [IntRange] _NoiseDetail ("Ruido: detalle (octavas)", Range(1, 8)) = 8
        _NoiseRoughness ("Ruido: rugosidad", Range(0, 1)) = 0.6
        _Mix ("Mezcla Voronoi → ruido", Range(0, 1)) = 0.45

        _Color1 ("Rampa: color 1", Color) = (0.070, 0.061, 0.051, 1)
        _Pos1 ("Rampa: posición 1", Range(0, 1)) = 0.25
        _Color2 ("Rampa: color 2", Color) = (0.258, 0.229, 0.176, 1)
        _Pos2 ("Rampa: posición 2", Range(0, 1)) = 0.55
        _Color3 ("Rampa: color 3", Color) = (0.461, 0.414, 0.326, 1)
        _Pos3 ("Rampa: posición 3", Range(0, 1)) = 0.85

        _BumpStrength ("Relieve: fuerza", Range(0, 1)) = 0.35
        _BumpDistance ("Relieve: distancia", Float) = 0.02
        _Roughness ("Rugosidad", Range(0, 1)) = 0.88
    }

    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" "Queue" = "Geometry" }

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

        CBUFFER_START(UnityPerMaterial)
            float _VoronoiScale;
            float _VoronoiRandomness;
            float _NoiseScale;
            float _NoiseDetail;
            float _NoiseRoughness;
            float _Mix;
            half4 _Color1;
            float _Pos1;
            half4 _Color2;
            float _Pos2;
            half4 _Color3;
            float _Pos3;
            float _BumpStrength;
            float _BumpDistance;
            float _Roughness;
        CBUFFER_END

        float3 Hash33(float3 p)
        {
            p = float3(dot(p, float3(127.1, 311.7, 74.7)), dot(p, float3(269.5, 183.3, 246.1)),
                       dot(p, float3(113.5, 271.9, 124.6)));
            return frac(sin(p) * 43758.5453123);
        }

        // Ruido de gradiente 3D en [-1, 1] (como el de Blender, no el mismo dibujo).
        float GradientNoise(float3 p)
        {
            float3 i = floor(p), f = frac(p);
            float3 u = f * f * f * (f * (f * 6.0 - 15.0) + 10.0);
            float n[8];
            [unroll] for (int k = 0; k < 8; k++)
            {
                float3 o = float3(k & 1, (k >> 1) & 1, (k >> 2) & 1);
                float3 g = Hash33(i + o) * 2.0 - 1.0;
                n[k] = dot(g, f - o);
            }
            return lerp(lerp(lerp(n[0], n[1], u.x), lerp(n[2], n[3], u.x), u.y),
                        lerp(lerp(n[4], n[5], u.x), lerp(n[6], n[7], u.x), u.y), u.z) * 1.6;
        }

        // fBm normalizado a [0, 1], como el «Fac» del nodo Noise Texture.
        float Fbm(float3 p)
        {
            float sum = 0.0, amp = 1.0, norm = 0.0;
            [loop] for (int o = 0; o < 8; o++)
            {
                if (o >= (int)_NoiseDetail) break;
                sum += GradientNoise(p) * amp;
                norm += amp;
                amp *= _NoiseRoughness;
                p *= 2.0;
            }
            return saturate(sum / norm * 0.5 + 0.5);
        }

        // Voronoi F1: distancia al punto de celda más cercano.
        float VoronoiF1(float3 p)
        {
            float3 i = floor(p), f = frac(p);
            float d1 = 8.0;
            [unroll] for (int z = -1; z <= 1; z++)
            [unroll] for (int y = -1; y <= 1; y++)
            [unroll] for (int x = -1; x <= 1; x++)
            {
                float3 g = float3(x, y, z);
                d1 = min(d1, length(g + Hash33(i + g) * _VoronoiRandomness - f));
            }
            return d1;
        }

        float StoneHeight(float3 positionOS)
        {
            return lerp(VoronoiF1(positionOS * _VoronoiScale), Fbm(positionOS * _NoiseScale), _Mix);
        }

        half3 Ramp(float t)
        {
            half3 c = _Color1.rgb;
            c = lerp(c, _Color2.rgb, saturate((t - _Pos1) / max(_Pos2 - _Pos1, 1e-4)));
            c = lerp(c, _Color3.rgb, saturate((t - _Pos2) / max(_Pos3 - _Pos2, 1e-4)));
            return c;
        }
        ENDHLSL

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }
            Cull Back

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile _ _ADDITIONAL_LIGHTS_VERTEX _ADDITIONAL_LIGHTS
            #pragma multi_compile_fragment _ _ADDITIONAL_LIGHT_SHADOWS
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #pragma multi_compile _ _CLUSTER_LIGHT_LOOP
            #pragma multi_compile_fragment _ _SCREEN_SPACE_OCCLUSION
            #pragma multi_compile_fog
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float3 normalWS : TEXCOORD1;
                float3 positionOS : TEXCOORD2;
                half fog : TEXCOORD3;
            };

            Varyings Vert(Attributes input)
            {
                UNITY_SETUP_INSTANCE_ID(input);
                Varyings o;
                VertexPositionInputs pos = GetVertexPositionInputs(input.positionOS.xyz);
                o.positionCS = pos.positionCS;
                o.positionWS = pos.positionWS;
                o.normalWS = TransformObjectToWorldNormal(input.normalOS);
                o.positionOS = input.positionOS.xyz;
                o.fog = ComputeFogFactor(pos.positionCS.z);
                return o;
            }

            half4 Frag(Varyings i) : SV_Target
            {
                float h = StoneHeight(i.positionOS);
                half3 albedo = Ramp(h);

                // Relieve como el nodo Bump: la pendiente de la altura en pantalla inclina la normal.
                float3 n = normalize(i.normalWS);
                float3 dpdx = ddx(i.positionWS), dpdy = ddy(i.positionWS);
                float dhdx = ddx(h) * _BumpDistance, dhdy = ddy(h) * _BumpDistance;
                float3 r1 = cross(dpdy, n), r2 = cross(n, dpdx);
                float det = dot(dpdx, r1);
                float3 grad = sign(det) * (dhdx * r1 + dhdy * r2);
                float3 bumped = normalize(abs(det) * n - grad);
                float3 normalWS = normalize(lerp(n, bumped, _BumpStrength * step(1e-12, abs(det))));

                InputData inputData = (InputData)0;
                inputData.positionWS = i.positionWS;
                inputData.positionCS = i.positionCS;
                inputData.normalWS = normalWS;
                inputData.viewDirectionWS = GetWorldSpaceNormalizeViewDir(i.positionWS);
                inputData.shadowCoord = TransformWorldToShadowCoord(i.positionWS);
                inputData.fogCoord = i.fog;
                inputData.bakedGI = SampleSH(normalWS);
                inputData.normalizedScreenSpaceUV = GetNormalizedScreenSpaceUV(i.positionCS);
                inputData.shadowMask = half4(1, 1, 1, 1);

                SurfaceData surface = (SurfaceData)0;
                surface.albedo = albedo;
                surface.smoothness = 1.0 - _Roughness;
                surface.normalTS = half3(0, 0, 1);
                surface.occlusion = 1;
                surface.alpha = 1;

                half4 color = UniversalFragmentPBR(inputData, surface);
                color.rgb = MixFog(color.rgb, i.fog);
                return half4(color.rgb, 1);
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
            #pragma vertex ShadowVert
            #pragma fragment ShadowFrag
            #pragma multi_compile_vertex _ _CASTING_PUNCTUAL_LIGHT_SHADOW
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Shadows.hlsl"

            float3 _LightDirection;
            float3 _LightPosition;

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            float4 ShadowVert(Attributes input) : SV_POSITION
            {
                UNITY_SETUP_INSTANCE_ID(input);
                float3 positionWS = TransformObjectToWorld(input.positionOS.xyz);
                float3 normalWS = TransformObjectToWorldNormal(input.normalOS);
            #if _CASTING_PUNCTUAL_LIGHT_SHADOW
                float3 lightDirectionWS = normalize(_LightPosition - positionWS);
            #else
                float3 lightDirectionWS = _LightDirection;
            #endif
                float4 positionCS = TransformWorldToHClip(ApplyShadowBias(positionWS, normalWS, lightDirectionWS));
            #if UNITY_REVERSED_Z
                positionCS.z = min(positionCS.z, UNITY_NEAR_CLIP_VALUE);
            #else
                positionCS.z = max(positionCS.z, UNITY_NEAR_CLIP_VALUE);
            #endif
                return positionCS;
            }

            half4 ShadowFrag() : SV_Target { return 0; }
            ENDHLSL
        }

        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode" = "DepthOnly" }
            ZWrite On
            ColorMask R

            HLSLPROGRAM
            #pragma vertex DepthVert
            #pragma fragment DepthFrag
            #pragma multi_compile_instancing

            struct Attributes
            {
                float4 positionOS : POSITION;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            float4 DepthVert(Attributes input) : SV_POSITION
            {
                UNITY_SETUP_INSTANCE_ID(input);
                return TransformObjectToHClip(input.positionOS.xyz);
            }

            half DepthFrag() : SV_Target { return 0; }
            ENDHLSL
        }

        Pass
        {
            Name "DepthNormals"
            Tags { "LightMode" = "DepthNormals" }
            ZWrite On

            HLSLPROGRAM
            #pragma vertex NormalsVert
            #pragma fragment NormalsFrag
            #pragma multi_compile_instancing

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 normalWS : TEXCOORD0;
            };

            Varyings NormalsVert(Attributes input)
            {
                UNITY_SETUP_INSTANCE_ID(input);
                Varyings o;
                o.positionCS = TransformObjectToHClip(input.positionOS.xyz);
                o.normalWS = TransformObjectToWorldNormal(input.normalOS);
                return o;
            }

            half4 NormalsFrag(Varyings i) : SV_Target
            {
                return half4(normalize(i.normalWS), 0.0);
            }
            ENDHLSL
        }
    }

    FallBack "Universal Render Pipeline/Lit"
}
