// Niebla dinámica del horizonte (ADR-028). La pone HorizonBackdrop con los valores de HorizonTuning: un triángulo que
// cubre la pantalla y, con la profundidad, calcula cuánta niebla hay entre la cámara y cada punto. Dos partes:
//   - bruma: crece con la distancia y toma el color del sol al mirar hacia él (sigue a la luz direccional);
//   - niebla baja: densa en los valles, se deshace con la altura y avanza en jirones con el viento.
// Solo visual y local. Necesita Depth Texture en el asset de URP (PC_RPAsset ya la tiene) y cámara en perspectiva.
Shader "ANDES/HorizonMist"
{
    Properties
    {
        _SunColor ("Hacia el sol", Color) = (1, 0.78, 0.48, 1)
        _FarColor ("Lejos del sol", Color) = (0.72, 0.56, 0.48, 1)
        _LowColor ("Niebla baja", Color) = (0.78, 0.36, 0.22, 1)
        _Haze ("Bruma por km", Float) = 0.3
        _LowDensity ("Niebla baja por km", Float) = 1
        _BaseHeight ("Altura del valle (m)", Float) = 0
        _Thickness ("Grosor (m)", Float) = 60
        _Start ("Empieza a (m)", Float) = 30
        _MaxOpacity ("Opacidad maxima", Range(0, 1)) = 0.9
        _SkyAmount ("Sobre el cielo", Range(0, 1)) = 0.5
        _SunFocus ("Concentracion del sol", Range(1, 16)) = 4
        _Wisps ("Jirones", Range(0, 1)) = 0.6
        _WispSize ("Tamano de los jirones (m)", Float) = 180
        _Wind ("Viento (m por segundo)", Vector) = (4, 0, 3, 0)
    }

    SubShader
    {
        // Antes que los demás transparentes: partículas y nieblas puestas a mano se dibujan encima.
        Tags { "Queue" = "Transparent-50" "RenderType" = "Transparent" "RenderPipeline" = "UniversalPipeline" "IgnoreProjector" = "True" "DisableBatching" = "True" }

        Pass
        {
            Name "NieblaHorizonte"
            Tags { "LightMode" = "UniversalForward" }
            Blend One OneMinusSrcAlpha
            Cull Off
            ZTest Always
            ZWrite Off

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _SunColor, _FarColor, _LowColor;
                float4 _Wind;
                float _Haze, _LowDensity, _BaseHeight, _Thickness, _Start;
                float _MaxOpacity, _SkyAmount, _SunFocus, _Wisps, _WispSize;
            CBUFFER_END

            #define SKY_DISTANCE 12000.0
            #define SAMPLES 5

            float4 Vert(float4 positionOS : POSITION) : SV_POSITION
            {
                return float4(positionOS.xy, UNITY_NEAR_CLIP_VALUE, 1);
            }

            float MistHash(float3 p)
            {
                p = frac(p * 0.1031);
                p += dot(p, p.zyx + 31.32);
                return frac((p.x + p.y) * p.z);
            }

            float MistNoise(float3 p)
            {
                float3 c = floor(p);
                float3 f = frac(p);
                f = f * f * (3.0 - 2.0 * f);
                float a = lerp(MistHash(c), MistHash(c + float3(1, 0, 0)), f.x);
                float b = lerp(MistHash(c + float3(0, 1, 0)), MistHash(c + float3(1, 1, 0)), f.x);
                float d = lerp(MistHash(c + float3(0, 0, 1)), MistHash(c + float3(1, 0, 1)), f.x);
                float e = lerp(MistHash(c + float3(0, 1, 1)), MistHash(c + float3(1, 1, 1)), f.x);
                return lerp(lerp(a, b, f.y), lerp(d, e, f.y), f.z);
            }

            // Media de la densidad entre dos alturas (integral exacta de la exponencial, 1 en el fondo del valle).
            float MeanDensity(float y0, float y1)
            {
                float a = max(y0 - _BaseHeight, 0.0) / _Thickness;
                float b = max(y1 - _BaseHeight, 0.0) / _Thickness;
                float d = b - a;
                return abs(d) < 1e-3 ? exp(-a) : (exp(-a) - exp(-b)) / d;
            }

            half4 Frag(float4 positionCS : SV_POSITION) : SV_Target
            {
                float2 uv = GetNormalizedScreenSpaceUV(positionCS);
                float raw = SampleSceneDepth(uv);
                #if UNITY_REVERSED_Z
                    bool sky = raw <= 0.0;
                    float depth = max(raw, 1e-7);
                #else
                    bool sky = raw >= 1.0;
                    float depth = lerp(UNITY_NEAR_CLIP_VALUE, 1.0, min(raw, 0.9999999));
                #endif

                float3 eye = GetCameraPositionWS();
                float3 toPoint = ComputeWorldSpacePosition(uv, depth, UNITY_MATRIX_I_VP) - eye;
                float reach = length(toPoint);
                float3 ray = toPoint / max(reach, 1e-4);
                if (sky) reach = SKY_DISTANCE;
                float inside = max(reach - _Start, 0.0);

                // Jirones: muestras a distancias fijas, estiradas en horizontal y movidas por el viento.
                float wisp = 0.0, weight = 1e-4;
                float at = 70.0;
                for (int s = 0; s < SAMPLES; s++)
                {
                    float3 p = eye + ray * min(at, reach);
                    float w = exp(-max(p.y - _BaseHeight, 0.0) / _Thickness) * saturate(reach / at) + 0.02;
                    float3 q = (p - _Wind.xyz * _Time.y) / max(_WispSize, 1.0);
                    q.y *= 3.0;
                    float n = MistNoise(q) * 0.65 + MistNoise(q * 2.7 + float3(3.1, _Time.y * 0.03, 7.7)) * 0.35;
                    wisp += n * w;
                    weight += w;
                    at *= 2.1;
                }
                wisp = smoothstep(0.25, 0.75, wisp / weight);

                float low = _LowDensity * 0.001 * inside * MeanDensity(eye.y, eye.y + ray.y * reach);
                low *= lerp(1.0, wisp * 2.0, _Wisps);
                float haze = sky ? 0.0 : _Haze * 0.001 * inside;

                float amount = low + haze;
                float alpha = (1.0 - exp(-amount)) * _MaxOpacity * (sky ? _SkyAmount : 1.0);

                // Hacia el sol, dorada; al otro lado, apagada. La parte baja lleva su propio color.
                float3 toSun = normalize(_MainLightPosition.xyz + float3(0, 1e-4, 0));
                float facing = saturate(dot(ray, toSun) * 0.5 + 0.5);
                float focus = pow(facing, _SunFocus);
                float3 air = lerp(_FarColor.rgb, _SunColor.rgb, focus);
                float3 ground = _LowColor.rgb * lerp(0.75, 1.2, focus);
                float3 color = lerp(air, ground, saturate(low / max(amount, 1e-5)) * (1.0 - 0.6 * saturate(alpha * alpha) * focus));

                // Ruido mínimo contra las franjas del degradado.
                alpha = saturate(alpha + (MistHash(float3(positionCS.xy, 1.0)) - 0.5) / 255.0);
                return half4(color * alpha, alpha);
            }
            ENDHLSL
        }
    }
}
