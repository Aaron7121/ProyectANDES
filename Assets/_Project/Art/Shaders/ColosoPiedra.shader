// Piedra del coloso (GDD 5.2): piedra facetada cálida. Lee las zonas de la capa de agarre del color de vértice que
// escribe exportar_a_unity.py:
//   R = escalable, G = peso, B = liso, A = flora (lo escalable, sin el círculo de cada punto débil).
// Lo escalable lleva encima la flora de páramo (ANDES/ColosoFlora, capas que dibuja ColossusFlora); aquí solo se pinta
// el suelo oscuro de esa flora para que entre las hebras no asome la piedra.
// La posición de reposo de cada vértice llega en UV1 (x, y) y UV2 (x), en metros de Blender a tamaño 1: ranuras y
// grietas se calculan ahí, así que se quedan pegadas a la piedra aunque el coloso camine o se agrande.
// Se lee sin color (GDD 8): lo escalable lleva flora a manchas y es mate; lo liso, piedra pulida y más clara, sin flora;
// lo que cede (peso), agrietado y con menos flora. Lo único que brilla es el signo de los puntos débiles. Las ranuras
// talladas de lo liso están apagadas (Joel: se confundían con el signo); se encienden con «Ranuras talladas». De dos
// caras: el modelo de IA aún tiene caras al revés.
Shader "ANDES/ColosoPiedra"
{
    Properties
    {
        [MainTexture] _BaseMap ("Textura base", 2D) = "white" {}
        [Normal] _BumpMap ("Mapa de normales", 2D) = "bump" {}
        _BumpScale ("Fuerza de las normales", Range(0, 2)) = 1
        _StoneTint ("Tinte de la piedra", Color) = (1.08, 0.94, 0.80, 1)
        _Warmth ("Calidez", Range(0, 1)) = 0.35
        _WarmColor ("Color cálido", Color) = (0.62, 0.42, 0.28, 1)
        _Faceted ("Facetado (0 = suave)", Range(0, 1)) = 0

        _MossColor ("Suelo de la flora", Color) = (0.17, 0.14, 0.09, 1)
        _MossThreshold ("Umbral de la flora", Range(0, 1)) = 0.2
        _MossSoftness ("Borde de la flora", Range(0.01, 0.5)) = 0.15
        _MossNoiseScale ("Detalle del suelo (por m de Blender)", Float) = 2.2
        _ClimbSmoothness ("Brillo de lo escalable", Range(0, 1)) = 0.05

        _SmoothSmoothness ("Brillo de lo liso", Range(0, 1)) = 0.48
        _SmoothDarken ("Oscurecer lo liso", Range(0, 1)) = 0.12
        _GrooveDepth ("Ranuras talladas (0 = sin ranuras)", Range(0, 1)) = 0
        _GrooveScale ("Ranuras por m de Blender", Float) = 0.55
        _GrooveWidth ("Ancho de las ranuras", Range(0.005, 0.2)) = 0.016
        [HDR] _GrooveColor ("Brillo de las ranuras (negro = sin brillo)", Color) = (0, 0, 0, 1)
        _GroovePulseSpeed ("Pulso de las ranuras (Hz)", Float) = 0.25
        _GrooveOnClimbable ("Ranuras en lo escalable", Range(0, 1)) = 0.0

        _CrackScale ("Grietas del peso por m de Blender", Float) = 2.6
        _CrackColor ("Grietas del peso", Color) = (0.12, 0.09, 0.07, 1)
    }

    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" "Queue" = "Geometry" }

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

        TEXTURE2D(_BaseMap); SAMPLER(sampler_BaseMap);
        TEXTURE2D(_BumpMap); SAMPLER(sampler_BumpMap);

        CBUFFER_START(UnityPerMaterial)
            float4 _BaseMap_ST;
            half _BumpScale;
            half4 _StoneTint;
            half _Warmth;
            half4 _WarmColor;
            half _Faceted;
            half4 _MossColor;
            half _MossThreshold;
            half _MossSoftness;
            float _MossNoiseScale;
            half _ClimbSmoothness;
            half _SmoothSmoothness;
            half _SmoothDarken;
            half _GrooveDepth;
            float _GrooveScale;
            half _GrooveWidth;
            half4 _GrooveColor;
            float _GroovePulseSpeed;
            half _GrooveOnClimbable;
            float _CrackScale;
            half4 _CrackColor;
        CBUFFER_END

        float3 Hash33(float3 p)
        {
            p = float3(dot(p, float3(127.1, 311.7, 74.7)), dot(p, float3(269.5, 183.3, 246.1)),
                       dot(p, float3(113.5, 271.9, 124.6)));
            return frac(sin(p) * 43758.5453123);
        }

        float ValueNoise(float3 p)
        {
            float3 i = floor(p), f = frac(p);
            float3 u = f * f * (3.0 - 2.0 * f);
            float n000 = Hash33(i).x, n100 = Hash33(i + float3(1, 0, 0)).x;
            float n010 = Hash33(i + float3(0, 1, 0)).x, n110 = Hash33(i + float3(1, 1, 0)).x;
            float n001 = Hash33(i + float3(0, 0, 1)).x, n101 = Hash33(i + float3(1, 0, 1)).x;
            float n011 = Hash33(i + float3(0, 1, 1)).x, n111 = Hash33(i + float3(1, 1, 1)).x;
            return lerp(lerp(lerp(n000, n100, u.x), lerp(n010, n110, u.x), u.y),
                        lerp(lerp(n001, n101, u.x), lerp(n011, n111, u.x), u.y), u.z);
        }

        // Voronoi 3D: distancia al borde de celda (F2 − F1) y un azar por celda.
        float2 VoronoiEdge(float3 p)
        {
            float3 i = floor(p), f = frac(p);
            float d1 = 8.0, d2 = 8.0;
            float cell = 0.0;
            [unroll] for (int z = -1; z <= 1; z++)
            [unroll] for (int y = -1; y <= 1; y++)
            [unroll] for (int x = -1; x <= 1; x++)
            {
                float3 g = float3(x, y, z);
                float3 h = Hash33(i + g);
                float d = length(g + h - f);
                if (d < d1) { d2 = d1; d1 = d; cell = h.z; }
                else if (d < d2) { d2 = d; }
            }
            return float2(d2 - d1, cell);
        }

        // Línea antialiasada de ancho w sobre una distancia al borde.
        half Line(float edge, half w)
        {
            float aa = max(fwidth(edge), 1e-4);
            return 1.0 - smoothstep(w, w + aa * 1.5, edge);
        }
        ENDHLSL

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }
            Cull Off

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
                float4 tangentOS : TANGENT;
                float2 uv : TEXCOORD0;
                float2 restXY : TEXCOORD1;
                float2 restZ : TEXCOORD2;
                half4 color : COLOR;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
                float3 positionWS : TEXCOORD1;
                float3 normalWS : TEXCOORD2;
                float4 tangentWS : TEXCOORD3;
                float3 rest : TEXCOORD4;
                half4 zones : TEXCOORD5;
                half fog : TEXCOORD6;
            };

            Varyings Vert(Attributes input)
            {
                UNITY_SETUP_INSTANCE_ID(input);
                Varyings o;
                VertexPositionInputs pos = GetVertexPositionInputs(input.positionOS.xyz);
                VertexNormalInputs nrm = GetVertexNormalInputs(input.normalOS, input.tangentOS);
                o.positionCS = pos.positionCS;
                o.positionWS = pos.positionWS;
                o.normalWS = nrm.normalWS;
                o.tangentWS = float4(nrm.tangentWS, input.tangentOS.w * GetOddNegativeScale());
                o.uv = TRANSFORM_TEX(input.uv, _BaseMap);
                o.rest = float3(input.restXY, input.restZ.x);
                o.zones = input.color;
                o.fog = ComputeFogFactor(pos.positionCS.z);
                return o;
            }

            half4 Frag(Varyings i, FRONT_FACE_TYPE face : FRONT_FACE_SEMANTIC) : SV_Target
            {
                half side = IS_FRONT_VFACE(face, 1.0, -1.0);
                half climb = saturate(i.zones.r), weight = saturate(i.zones.g), smooth = saturate(i.zones.b);

                // Normal: la del mapa, mezclada con la de la cara (facetado) para que se lean las facetas.
                float3 n = normalize(i.normalWS) * side;
                float3 flat = normalize(cross(ddy(i.positionWS), ddx(i.positionWS)));
                flat *= sign(dot(flat, n) + 1e-5);
                n = normalize(lerp(n, flat, _Faceted));
                float3 t = normalize(i.tangentWS.xyz - n * dot(i.tangentWS.xyz, n));
                float3 b = cross(n, t) * i.tangentWS.w;
                half3 nts = UnpackNormalScale(SAMPLE_TEXTURE2D(_BumpMap, sampler_BumpMap, i.uv), _BumpScale);
                float3 normalWS = normalize(mul(nts, float3x3(t, b, n)));

                // Piedra cálida.
                half3 baseCol = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, i.uv).rgb;
                half lum = dot(baseCol, half3(0.299, 0.587, 0.114));
                half3 albedo = lerp(baseCol, lum * _WarmColor.rgb * 1.6, _Warmth) * _StoneTint.rgb;
                half smoothness = lerp(_SmoothSmoothness, _ClimbSmoothness, climb);
                albedo *= 1.0 - _SmoothDarken * smooth;

                // Suelo de la flora (A; el exportador ya lo dejó en 0 en lo liso y junto a los puntos débiles).
                float mossDetail = ValueNoise(i.rest * _MossNoiseScale) * 0.6 + ValueNoise(i.rest * _MossNoiseScale * 3.7) * 0.4;
                half moss = smoothstep(_MossThreshold - _MossSoftness, _MossThreshold + _MossSoftness,
                                       i.zones.a + (mossDetail - 0.5) * 0.45) * climb;
                albedo = lerp(albedo, _MossColor.rgb * (0.75 + 0.5 * mossDetail), moss);
                smoothness = lerp(smoothness, 0.05, moss);

                // Ranuras talladas que brillan, en lo liso (y, si se quiere, algo en lo escalable).
                // Apagadas por defecto (Joel, 12 dic 2026): sus líneas se confundían con el signo de los puntos débiles.
                half3 emission = 0;
                if (_GrooveDepth > 0.001 || any(_GrooveColor.rgb > 0.001))
                {
                    float2 groove = VoronoiEdge(i.rest * _GrooveScale);
                    half grooveMask = Line(groove.x, _GrooveWidth) * saturate(smooth + _GrooveOnClimbable * climb) * (1.0 - moss);
                    albedo *= 1.0 - 0.65 * _GrooveDepth * grooveMask; // tallada: el fondo de la ranura es oscuro
                    half pulse = 0.7 + 0.3 * sin((_Time.y * _GroovePulseSpeed + groove.y) * 6.2831853);
                    emission = _GrooveColor.rgb * grooveMask * pulse;
                }

                // Grietas finas donde el coloso cede (peso).
                float2 crack = VoronoiEdge(i.rest * _CrackScale + 17.3);
                half crackMask = Line(crack.x, _GrooveWidth * 0.6) * weight;
                albedo = lerp(albedo, _CrackColor.rgb, crackMask);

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
                surface.metallic = 0;
                surface.specular = half3(0, 0, 0);
                surface.smoothness = smoothness;
                surface.normalTS = half3(0, 0, 1);
                surface.emission = emission;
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
            Cull Off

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
            Cull Off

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
            Cull Off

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

            half4 NormalsFrag(Varyings i, FRONT_FACE_TYPE face : FRONT_FACE_SEMANTIC) : SV_Target
            {
                float3 n = normalize(i.normalWS) * IS_FRONT_VFACE(face, 1.0, -1.0);
                return half4(n, 0.0);
            }
            ENDHLSL
        }
    }

    FallBack "Universal Render Pipeline/Lit"
}
