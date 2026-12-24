// Niebla que se coloca a mano: ponle este material a un Cube, escálalo y la niebla llena la caja. Densa abajo, deshecha
// arriba, con jirones que avanzan con el viento (mismo rumbo que el pasto). Los bordes de la caja no se ven, se corta
// suave contra el suelo y las rocas, y nunca tapa más que "Opacidad maxima". La cámara puede entrar en ella.
// Solo visual. Necesita Depth Texture en el asset de URP (PC_RPAsset ya la tiene) y cámara en perspectiva.
Shader "ANDES/NieblaVolumen"
{
    Properties
    {
        [Header(Color)]
        _SunColor ("Color hacia el sol", Color) = (0.965, 0.757, 0.478, 1)
        _ShadeColor ("Color lejos del sol", Color) = (0.780, 0.565, 0.400, 1)
        _TopTint ("Color de la parte alta", Color) = (0.961, 0.835, 0.647, 1)

        [Header(Cantidad)]
        _Density ("Densidad", Range(0, 1)) = 0.35
        _MaxOpacity ("Opacidad maxima", Range(0, 1)) = 0.7
        _HeightFalloff ("Pegada al suelo", Range(0, 6)) = 2
        _EdgeSoftness ("Borde suave de la caja", Range(0.05, 1)) = 0.5
        _GroundSoftness ("Corte suave con el terreno (m)", Range(0.1, 20)) = 4

        [Header(Forma)]
        _NoiseSize ("Tamano de los jirones (m)", Float) = 22
        _Wisps ("Huecos entre jirones", Range(0, 1)) = 0.6
        _Stretch ("Aplastado (jirones alargados)", Range(1, 6)) = 2.5

        [Header(Viento)]
        _WindDirection ("Direccion (X, Y, Z)", Vector) = (0.8, 0, 0.6, 0)
        _WindSpeed ("Velocidad (m por segundo)", Range(0, 10)) = 1.2
        _Churn ("Remolino", Range(0, 1)) = 0.35

        [Header(Camara y rendimiento)]
        _NearFade ("Despejar cerca de la camara (m)", Range(0, 40)) = 8
        [IntRange] _Steps ("Calidad (pasos)", Range(6, 40)) = 16
    }

    SubShader
    {
        Tags { "Queue" = "Transparent" "RenderType" = "Transparent" "RenderPipeline" = "UniversalPipeline" "IgnoreProjector" = "True" "DisableBatching" = "True" }

        Pass
        {
            Name "Niebla"
            Tags { "LightMode" = "UniversalForward" }
            Blend One OneMinusSrcAlpha
            Cull Front   // caras de atras: se dibuja igual con la camara dentro
            ZTest Always // el corte con la escena lo hace la profundidad
            ZWrite Off

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _SunColor;
                half4 _ShadeColor;
                half4 _TopTint;
                float4 _WindDirection;
                float _Density;
                float _MaxOpacity;
                float _HeightFalloff;
                float _EdgeSoftness;
                float _GroundSoftness;
                float _NoiseSize;
                float _Wisps;
                float _Stretch;
                float _WindSpeed;
                float _Churn;
                float _NearFade;
                float _Steps;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
            };

            Varyings Vert(Attributes input)
            {
                Varyings o;
                o.positionWS = TransformObjectToWorld(input.positionOS.xyz);
                o.positionCS = TransformWorldToHClip(o.positionWS);
                return o;
            }

            float FogHash(float3 p)
            {
                p = frac(p * 0.1031);
                p += dot(p, p.zyx + 31.32);
                return frac((p.x + p.y) * p.z);
            }

            float FogNoise(float3 p)
            {
                float3 c = floor(p);
                float3 f = frac(p);
                f = f * f * (3.0 - 2.0 * f);
                float a = lerp(FogHash(c), FogHash(c + float3(1, 0, 0)), f.x);
                float b = lerp(FogHash(c + float3(0, 1, 0)), FogHash(c + float3(1, 1, 0)), f.x);
                float d = lerp(FogHash(c + float3(0, 0, 1)), FogHash(c + float3(1, 0, 1)), f.x);
                float e = lerp(FogHash(c + float3(0, 1, 1)), FogHash(c + float3(1, 1, 1)), f.x);
                return lerp(lerp(a, b, f.y), lerp(d, e, f.y), f.z);
            }

            // Densidad en un punto. box: posición dentro de la caja, de -0.5 a 0.5.
            float FogDensity(float3 world, float3 box)
            {
                // Se deshace hacia los costados (como un elipsoide, para que no se lea la caja) y hacia arriba.
                float around = length(box.xz) * 2.0;
                float sides = 1.0 - smoothstep(1.0 - _EdgeSoftness, 1.0, around);
                float up = box.y + 0.5;
                float height = exp(-up * _HeightFalloff) * (1.0 - smoothstep(0.55, 1.0, up)) * smoothstep(0.0, 0.2, up);
                float shape = sides * height;
                if (shape < 0.002) return 0.0;

                // Dos capas de ruido a distinta velocidad: la forma cambia mientras avanza, no solo se desliza.
                float3 wind = normalize(_WindDirection.xyz + float3(1e-4, 0, 0)) * _WindSpeed * _Time.y;
                float3 p = (world - wind) / max(_NoiseSize, 0.1);
                p.y *= _Stretch;
                float churn = _Time.y * _Churn * 0.12;
                float n = FogNoise(p + float3(0, -churn, 0)) * 0.62;
                n += FogNoise(p * 2.7 - wind * 0.35 / max(_NoiseSize, 0.1) + float3(5.2, churn * 2.0, 1.3)) * 0.38;
                float wisps = smoothstep(_Wisps * 0.62, _Wisps * 0.62 + 0.38, n);
                return shape * wisps;
            }

            half4 Frag(Varyings i) : SV_Target
            {
                float3 eye = GetCameraPositionWS();
                float3 ray = normalize(i.positionWS - eye);

                // Entrada y salida de la caja. El rayo en espacio del objeto no se normaliza: asi "t" son metros.
                float3 eyeOS = mul(UNITY_MATRIX_I_M, float4(eye, 1)).xyz;
                float3 rayOS = mul((float3x3)UNITY_MATRIX_I_M, ray);
                rayOS += (abs(rayOS) < 1e-6) * 1e-6;
                float3 t0 = (-0.5 - eyeOS) / rayOS;
                float3 t1 = (0.5 - eyeOS) / rayOS;
                float3 tMin = min(t0, t1);
                float3 tMax = max(t0, t1);
                float start = max(max(tMin.x, max(tMin.y, tMin.z)), 0.0);
                float end = min(tMax.x, min(tMax.y, tMax.z));

                // La escena corta la niebla.
                float2 uv = GetNormalizedScreenSpaceUV(i.positionCS);
                float eyeDepth = LinearEyeDepth(SampleSceneDepth(uv), _ZBufferParams);
                float3 forward = -UNITY_MATRIX_V[2].xyz;
                float scene = eyeDepth / max(dot(ray, forward), 1e-3);
                end = min(end, scene);
                clip(end - start);

                float count = max(_Steps, 1.0);
                float stepLength = (end - start) / count;
                float dither = frac(52.9829189 * frac(dot(i.positionCS.xy, float2(0.06711056, 0.00583715))));

                float thickness = 0.0; // metros de niebla atravesados, ya pesados por densidad
                float heightSum = 0.0;
                for (int s = 0; s < (int)count; s++)
                {
                    float t = start + (s + dither) * stepLength;
                    float3 world = eye + ray * t;
                    float3 box = eyeOS + rayOS * t;
                    float d = FogDensity(world, box);
                    d *= saturate((scene - t) / _GroundSoftness);
                    d *= smoothstep(0.0, max(_NearFade, 0.01), t);
                    thickness += d * stepLength;
                    heightSum += d * stepLength * (box.y + 0.5);
                }

                float alpha = (1.0 - exp(-thickness * _Density * 0.25)) * _MaxOpacity;
                float high = saturate(heightSum / max(thickness, 1e-4) * 2.0);

                // Mas dorada al mirar hacia el sol. Sigue la intensidad de la Directional Light hasta cierto punto.
                float toSun = dot(ray, normalize(_MainLightPosition.xyz + float3(0, 1e-4, 0))) * 0.5 + 0.5;
                float3 color = lerp(_ShadeColor.rgb, _SunColor.rgb, toSun * toSun);
                color = lerp(color, _TopTint.rgb, high * 0.5);

                return half4(color * alpha, alpha);
            }
            ENDHLSL
        }
    }
}
