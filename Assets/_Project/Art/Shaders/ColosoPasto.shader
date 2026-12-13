// Pasto de páramo del coloso (Joel, 12 dic 2026): hojas de verdad, finas y en punta, en vez de puntos. Como el pasto
// de Ghost of Tsushima (GDC 2021, «Procedural Grass in Ghost of Tsushima»): cada hoja es geometría propia y su forma la
// da este shader (curva que se dobla más hacia la punta, viento, se afina hasta la punta), y las hojas se agrupan en
// matas con un ruido. ColossusFlora genera las hojas sobre lo escalable, a manchas, con los pesos de la piel del coloso,
// así que se mueven con él. Todos los vértices de una hoja llegan en su raíz; aquí se estiran.
//   uv0 = (lado -1..1, altura en la hoja 0..1), uv1 = (alto m, ancho m)
//   color = (azar, paja 0..1, almohadilla rojiza 0..1, azar de curva)
//   normal = normal de la piedra, tangente = hacia dónde mira la hoja
// Solo visual y local: no cambia la escalada ni se replica.
Shader "ANDES/ColosoPasto"
{
    Properties
    {
        [Header(Reparto (lo lee ColossusFlora al arrancar))]
        _BladeDensity ("Hojas por m² donde hay pasto", Range(1, 80)) = 40
        _GrassCoverage ("Parte de lo escalable con pasto", Range(0, 1)) = 0.4
        _TallAmount ("Parte del pasto que es alto", Range(0, 1)) = 0.35
        _BladeHeight ("Alto del pasto bajo (m)", Range(0.05, 2)) = 0.35
        _TallHeight ("Alto del pasto alto (m)", Range(0.1, 3)) = 1.4
        _BladeWidth ("Ancho de la hoja (m)", Range(0.005, 0.3)) = 0.05
        _PatchScale ("Tamaño de las manchas (por m de Blender)", Float) = 0.45
        _MaxBlades ("Máximo de hojas", Float) = 120000

        [Header(Forma y viento)]
        _Bend ("Curva de la hoja", Range(0, 1.5)) = 0.45
        _UpBias ("Cuánto busca el cielo", Range(0, 1)) = 0.35
        _WindStrength ("Viento", Range(0, 1)) = 0.18
        _WindSpeed ("Velocidad del viento", Float) = 0.6
        _WindScale ("Tamaño de las ráfagas (m)", Float) = 6

        [Header(Color)]
        _RootColor ("Raíz", Color) = (0.06, 0.07, 0.03, 1)
        _MossColor ("Verde", Color) = (0.19, 0.29, 0.08, 1)
        _GrassColor ("Paja", Color) = (0.55, 0.45, 0.22, 1)
        _TipColor ("Puntas de la paja", Color) = (0.78, 0.70, 0.45, 1)
        _AccentColor ("Rojizo", Color) = (0.45, 0.22, 0.10, 1)
        _Translucency ("Luz a través de las hojas", Range(0, 1)) = 0.45
    }

    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" "Queue" = "Geometry+10" }

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }
            Cull Off
            ZWrite On

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #pragma multi_compile_fog
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float _BladeDensity;
                float _GrassCoverage;
                float _TallAmount;
                float _BladeHeight;
                float _TallHeight;
                float _BladeWidth;
                float _PatchScale;
                float _MaxBlades;
                half _Bend;
                half _UpBias;
                half _WindStrength;
                float _WindSpeed;
                float _WindScale;
                half4 _RootColor;
                half4 _MossColor;
                half4 _GrassColor;
                half4 _TipColor;
                half4 _AccentColor;
                half _Translucency;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                float4 tangentOS : TANGENT;
                float2 uv : TEXCOORD0;
                float2 size : TEXCOORD1;
                half4 color : COLOR;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float3 normalWS : TEXCOORD1;
                float3 upWS : TEXCOORD2;
                half4 data : TEXCOORD3; // t, azar, paja, rojizo
                half fog : TEXCOORD4;
            };

            Varyings Vert(Attributes input)
            {
                Varyings o;
                float3 root = TransformObjectToWorld(input.positionOS.xyz);
                float3 n = normalize(TransformObjectToWorldNormal(input.normalOS));
                float3 side = TransformObjectToWorldDir(input.tangentOS.xyz);
                side = normalize(side - n * dot(side, n));
                float3 up = normalize(n + float3(0, 1, 0) * _UpBias);
                float3 fwd = normalize(cross(side, up));

                float t = input.uv.y;
                float h = input.size.x;
                float rnd = input.color.r;
                float bend = _Bend * lerp(0.4, 1.4, input.color.a);

                // Viento: ráfagas que recorren el coloso, más fuertes arriba de la hoja.
                float phase = _Time.y * _WindSpeed * 6.2831853 - dot(root, float3(0.8, 0, 0.6)) / max(_WindScale, 0.1);
                float gust = sin(phase) * 0.6 + sin(phase * 2.3 + rnd * 6.0) * 0.4;
                float3 wind = float3(0.8, 0, 0.6) * gust * _WindStrength;

                float t2 = t * t;
                float3 pos = root + up * h * t * (1.0 - 0.25 * bend * t) + (fwd * bend + wind) * h * t2;
                // Se afina hasta la punta.
                pos += side * input.uv.x * input.size.y * 0.5 * (1.0 - pow(saturate(t), 1.4));

                o.positionWS = pos;
                o.positionCS = TransformWorldToHClip(pos);
                // Normal de la cara, algo redondeada hacia los bordes para que la hoja no se vea plana.
                float3 bentUp = normalize(up + fwd * bend * 2.0 * t);
                float3 faceN = normalize(cross(side, bentUp));
                o.normalWS = normalize(faceN + side * input.uv.x * 0.45);
                o.upWS = up;
                o.data = half4(t, rnd, input.color.g, input.color.b);
                o.fog = ComputeFogFactor(o.positionCS.z);
                return o;
            }

            half4 Frag(Varyings i, FRONT_FACE_TYPE face : FRONT_FACE_SEMANTIC) : SV_Target
            {
                half t = i.data.x, rnd = i.data.y, straw = i.data.z, accent = i.data.w;
                half3 body = lerp(_MossColor.rgb, _GrassColor.rgb, straw);
                body = lerp(body, _AccentColor.rgb, accent);
                body *= lerp(0.8, 1.2, rnd);
                half3 tip = lerp(body * 1.15, _TipColor.rgb, straw * 0.75);
                half3 albedo = lerp(_RootColor.rgb, body, smoothstep(0.0, 0.35, t));
                albedo = lerp(albedo, tip, smoothstep(0.6, 1.0, t));

                float3 n = normalize(i.normalWS) * IS_FRONT_VFACE(face, 1.0, -1.0);
                // Mezcla con la dirección de la hoja: el pasto se ilumina como un volumen, no como un papel.
                n = normalize(lerp(n, i.upWS, 0.4));
                Light light = GetMainLight(TransformWorldToShadowCoord(i.positionWS));
                half wrap = saturate((dot(n, light.direction) + 0.6) / 1.6);
                float3 v = GetWorldSpaceNormalizeViewDir(i.positionWS);
                half back = pow(saturate(dot(v, -light.direction)), 3.0) * _Translucency * t;
                half occlusion = lerp(0.4, 1.0, t);
                half3 lit = albedo * (SampleSH(n) * occlusion + light.color * light.shadowAttenuation * (wrap + back));
                lit = MixFog(lit, i.fog);
                return half4(lit, 1);
            }
            ENDHLSL
        }
    }
}
