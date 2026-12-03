// Cielo del horizonte (ADR-028): degradado de tres tramos (horizonte → medio → cénit), otro bajo el horizonte, un halo
// suave hacia el sol y nubes alargadas en horizontal, como en la referencia de atardecer. Lo usa HorizonBackdrop como
// skybox, solo en Play. Procedural: sin texturas.
Shader "ANDES/SkyGradient"
{
    Properties
    {
        _TopColor ("Cénit", Color) = (0.22, 0.58, 0.95, 1)
        _MiddleColor ("Medio", Color) = (0.78, 0.56, 0.86, 1)
        _HorizonColor ("Horizonte", Color) = (1, 0.52, 0.46, 1)
        _BottomColor ("Bajo el horizonte", Color) = (0.95, 0.6, 0.68, 1)
        _MiddleHeight ("Altura del color medio", Range(0.05, 0.95)) = 0.28
        _CloudColor ("Nubes", Color) = (1, 0.86, 0.92, 0.75)
        _CloudCoverage ("Cobertura de nubes", Range(0, 1)) = 0.45
        _SunDirection ("Dirección del sol", Vector) = (-0.4, 0.55, 0.75, 0)
        _SunGlow ("Halo del sol", Range(0, 1)) = 0.25
    }

    SubShader
    {
        Tags { "Queue" = "Background" "RenderType" = "Background" "PreviewType" = "Skybox" "RenderPipeline" = "UniversalPipeline" }
        Cull Off
        ZWrite Off

        Pass
        {
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _TopColor, _MiddleColor, _HorizonColor, _BottomColor, _CloudColor;
                float _MiddleHeight, _CloudCoverage, _SunGlow;
                float4 _SunDirection;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 direction : TEXCOORD0;
            };

            Varyings Vert(Attributes input)
            {
                Varyings output;
                output.positionCS = TransformObjectToHClip(input.positionOS.xyz);
                output.direction = input.positionOS.xyz;
                return output;
            }

            float Hash(float2 p)
            {
                p = frac(p * float2(123.34, 456.21));
                p += dot(p, p + 45.32);
                return frac(p.x * p.y);
            }

            float Noise(float2 p)
            {
                float2 i = floor(p);
                float2 f = frac(p);
                float2 u = f * f * (3.0 - 2.0 * f);
                float a = Hash(i), b = Hash(i + float2(1, 0)), c = Hash(i + float2(0, 1)), d = Hash(i + float2(1, 1));
                return lerp(lerp(a, b, u.x), lerp(c, d, u.x), u.y);
            }

            half4 Frag(Varyings input) : SV_Target
            {
                float3 d = normalize(input.direction);
                float y = d.y;

                // Degradado: horizonte → medio → cénit arriba, y otro hacia abajo.
                half3 sky;
                if (y >= 0)
                {
                    float m = saturate(y / _MiddleHeight);
                    float t = saturate((y - _MiddleHeight) / (1.0 - _MiddleHeight));
                    sky = y < _MiddleHeight
                        ? lerp(_HorizonColor.rgb, _MiddleColor.rgb, smoothstep(0, 1, m))
                        : lerp(_MiddleColor.rgb, _TopColor.rgb, smoothstep(0, 1, t));
                }
                else
                {
                    sky = lerp(_HorizonColor.rgb, _BottomColor.rgb, saturate(-y * 4.0));
                }

                // Halo hacia el sol.
                float sun = saturate(dot(d, normalize(_SunDirection.xyz)));
                sky += _HorizonColor.rgb * pow(sun, 8.0) * _SunGlow;

                // Nubes: ruido estirado en horizontal, solo entre el horizonte y media altura.
                float azimuth = atan2(d.x, d.z);
                float2 uv = float2(azimuth * 2.0, y * 22.0);
                float n = Noise(uv) * 0.6 + Noise(uv * 2.1 + 7.3) * 0.3 + Noise(uv * 4.3 + 1.7) * 0.1;
                float band = smoothstep(0.02, 0.12, y) * (1.0 - smoothstep(0.35, 0.6, y));
                float cloud = smoothstep(1.0 - _CloudCoverage, 1.0 - _CloudCoverage + 0.25, n) * band;
                sky = lerp(sky, _CloudColor.rgb, cloud * _CloudColor.a);

                return half4(sky, 1);
            }
            ENDHLSL
        }
    }
}
