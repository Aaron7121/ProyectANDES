// Cielo de atardecer dorado (skybox procedural, sin texturas). Dorado del lado del sol, durazno al otro lado y gris perla
// arriba. El sol sale de la Directional Light de la escena: al girarla, el brillo del cielo se mueve con ella.
Shader "ANDES/CieloAtardecer"
{
    Properties
    {
        [Header(Colores)]
        _HorizonSun ("Horizonte, lado del sol", Color) = (0.996, 0.902, 0.690, 1)
        _HorizonFar ("Horizonte, lado contrario", Color) = (0.910, 0.784, 0.631, 1)
        _MiddleColor ("Medio", Color) = (0.949, 0.902, 0.808, 1)
        _TopColor ("Arriba", Color) = (0.800, 0.804, 0.816, 1)
        _BottomColor ("Bajo el horizonte", Color) = (0.827, 0.663, 0.459, 1)
        _MiddleHeight ("Altura del color medio", Range(0.05, 0.6)) = 0.34
        _Exposure ("Brillo general", Range(0.3, 1.5)) = 0.95

        [Header(Sol)]
        _GlowColor ("Color del brillo", Color) = (1, 0.824, 0.478, 1)
        _GlowAmount ("Brillo alrededor del sol", Range(0, 1)) = 0.45
        _GlowSize ("Tamano del brillo", Range(0, 1)) = 0.5
        _SunSize ("Disco del sol (0 = sin disco)", Range(0, 0.1)) = 0

        [Header(Nubes low poly)]
        _CloudColor ("Cara iluminada", Color) = (1.000, 0.968, 0.925, 1)
        _CloudShade ("Cara en sombra", Color) = (0.835, 0.665, 0.500, 1)
        _PolyAmount ("Cantidad de nubes", Range(0, 1)) = 0.6
        _PolySize ("Tamano", Range(0.3, 2)) = 1.3
        _PolyHeight ("Altura en el cielo", Range(0, 0.6)) = 0.2
        _PolySpeed ("Velocidad", Range(0, 1)) = 0.15
        _PolyFade ("Fundido con el cielo", Range(0, 1)) = 0.08

        [Header(Velos suaves)]
        _VeilAmount ("Cantidad de velos", Range(0, 1)) = 0.3
        _VeilOpacity ("Opacidad de velos", Range(0, 1)) = 0.08
    }

    SubShader
    {
        Tags { "Queue" = "Background" "RenderType" = "Background" "PreviewType" = "Skybox" "RenderPipeline" = "UniversalPipeline" }
        Cull Off
        ZWrite Off

        Pass
        {
            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _HorizonSun, _HorizonFar, _MiddleColor, _TopColor, _BottomColor, _GlowColor, _CloudColor, _CloudShade;
                float _MiddleHeight, _Exposure, _GlowAmount, _GlowSize, _SunSize;
                float _PolyAmount, _PolySize, _PolyHeight, _PolySpeed, _PolyFade;
                float _VeilAmount, _VeilOpacity;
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
                Varyings o;
                o.positionCS = TransformObjectToHClip(input.positionOS.xyz);
                o.direction = input.positionOS.xyz;
                return o;
            }

            float SkyHash(float2 p)
            {
                float3 q = frac(float3(p.xyx) * 0.1031);
                q += dot(q, q.yzx + 33.33);
                return frac((q.x + q.y) * q.z);
            }

            float SkyNoise(float2 p)
            {
                float2 c = floor(p);
                float2 f = frac(p);
                f = f * f * (3.0 - 2.0 * f);
                return lerp(lerp(SkyHash(c), SkyHash(c + float2(1, 0)), f.x),
                            lerp(SkyHash(c + float2(0, 1)), SkyHash(c + float2(1, 1)), f.x), f.y);
            }

            // Una nube: tres bloques convexos de caras planas. Devuelve lo que sobresale (<= 0 fuera) y la luz de la cara.
            float2 PolyCloud(float2 p, float seed, float2 lightDir)
            {
                float best = 0.0;
                float shade = 0.0;
                for (int l = 0; l < 3; l++)
                {
                    float2 r = float2(SkyHash(float2(seed, l + 3.1)), SkyHash(float2(seed + 5.7, l)));
                    float2 center = float2((l - 1) * 0.55 + (r.x - 0.5) * 0.3, l == 1 ? 0.07 : -0.05 + r.y * 0.06);
                    float2 radius = l == 1 ? float2(0.62, 0.30) : float2(0.50, 0.19);
                    float2 q = (p - center) / (radius * lerp(0.85, 1.15, r.y));

                    // Dos caras de frente.
                    float tilt = lerp(-0.25, 0.25, r.x);
                    float faceA = 0.30 + dot(q, float2(tilt, 0.22));
                    float faceB = 0.30 + dot(q, float2(-tilt * 0.6, -0.26));
                    float h = min(faceA, faceB);
                    float light = faceA < faceB ? 0.42 : 0.74;

                    // Seis caras alrededor.
                    for (int k = 0; k < 6; k++)
                    {
                        float angle = (k + 0.45 * SkyHash(float2(seed + l * 9.0, k + 0.5))) * 1.0471976;
                        float2 n = float2(cos(angle), sin(angle));
                        float side = (0.92 - dot(q, n)) * lerp(0.6, 1.0, SkyHash(float2(k, seed + l)));
                        if (side < h)
                        {
                            h = side;
                            light = saturate(0.5 + 0.5 * dot(n, lightDir));
                        }
                    }
                    if (h > best)
                    {
                        best = h;
                        shade = light;
                    }
                }
                return float2(best, shade);
            }

            // Una fila de nubes alrededor del horizonte. Devuelve (luz de la cara, opacidad).
            float2 CloudRow(float3 d, float count, float height, float size, float row, float pixel, float2 lightDir)
            {
                float turn = atan2(d.x, d.z) / 6.2831853 + 0.5 + _Time.y * _PolySpeed * 0.0006 * (row + 1.0);
                float cell = turn * count;
                float2 result = 0;
                for (int j = -1; j <= 1; j++)
                {
                    float id = floor(cell) + j;
                    float seed = frac(id / count) * count + row * 57.0; // mismo numero al dar la vuelta
                    seed = floor(seed + 0.5);
                    if (SkyHash(float2(seed, 1.7)) > _PolyAmount) continue;
                    float place = id + 0.5 + (SkyHash(float2(seed, 4.2)) - 0.5) * 0.5;
                    float scale = size * _PolySize * lerp(0.65, 1.25, SkyHash(float2(seed, 8.8)));
                    float y0 = height + (SkyHash(float2(seed, 6.4)) - 0.5) * 0.12;
                    float2 p = float2((cell - place) / count * 6.2831853, d.y - y0) / scale;
                    if (abs(p.x) > 1.4 || abs(p.y) > 0.6) continue;
                    float2 cloud = PolyCloud(p, seed, lightDir);
                    float alpha = saturate(cloud.x * scale * 0.2 / max(pixel, 1e-5));
                    if (alpha > result.y) result = float2(cloud.y, alpha);
                }
                return result;
            }

            half4 Frag(Varyings i) : SV_Target
            {
                float3 d = normalize(i.direction);
                float3 sun = normalize(_MainLightPosition.xyz + float3(0, 1e-4, 0));
                float up = max(d.y, 0.0);

                // Que tan hacia el sol mira este punto, solo en horizontal.
                float2 flatD = d.xz / max(length(d.xz), 1e-4);
                float2 flatS = sun.xz / max(length(sun.xz), 1e-4);
                float side = smoothstep(-0.6, 1.0, dot(flatD, flatS));

                float3 horizon = lerp(_HorizonFar.rgb, _HorizonSun.rgb, side);
                float3 middle = _MiddleColor.rgb * lerp(0.86, 1.0, side);
                float3 sky = lerp(horizon, middle, smoothstep(0.0, _MiddleHeight, up));
                sky = lerp(sky, _TopColor.rgb, smoothstep(_MiddleHeight * 0.7, 0.85, up));
                sky = lerp(sky, _BottomColor.rgb * lerp(0.8, 1.0, side), smoothstep(0.0, 0.25, -d.y));

                // Velos finos proyectados en un plano, que se deshacen cerca del horizonte.
                float2 uv = d.xz / (up + 0.18) * float2(0.9, 2.2) + _Time.y * _PolySpeed * float2(0.03, 0.0);
                float n = SkyNoise(uv) * 0.5 + SkyNoise(uv * 2.3 + 7.3) * 0.3 + SkyNoise(uv * 5.1 + 1.7) * 0.2;
                float cloud = smoothstep(1.0 - _VeilAmount - 0.25, 1.0 - _VeilAmount + 0.2, n + 0.1);
                cloud *= smoothstep(0.05, 0.4, d.y) * _VeilOpacity;
                sky = lerp(sky, _CloudColor.rgb * lerp(0.9, 1.05, side), cloud);

                // Brillo ancho y nucleo del sol.
                float toSun = saturate(dot(d, sun));
                float wide = pow(toSun, lerp(24.0, 3.0, _GlowSize));
                float core = pow(toSun, 60.0);
                sky += _GlowColor.rgb * wide * 0.25 * _GlowAmount;
                sky = lerp(sky, float3(1.0, 0.95, 0.80), core * _GlowAmount);
                if (_SunSize > 0.0)
                    sky += _GlowColor.rgb * smoothstep(cos(_SunSize), cos(_SunSize * 0.8), dot(d, sun)) * 3.0;

                // Nubes low poly: una fila lejana y pequena, otra mas alta y grande.
                float pixel = length(fwidth(d));
                float2 across = float2(flatD.y, -flatD.x);
                float2 lightDir = normalize(float2(dot(across, flatS) * 0.5, 0.9));
                for (int row = 0; row < 2; row++)
                {
                    float2 c = CloudRow(d, row == 0 ? 13.0 : 8.0, _PolyHeight + row * 0.17, row == 0 ? 0.10 : 0.19, row, pixel, lightDir);
                    float3 paint = lerp(_CloudShade.rgb, _CloudColor.rgb, c.x) * lerp(0.88, 1.03, side);
                    paint = lerp(paint, sky, saturate(_PolyFade + (row == 0 ? 0.2 : 0.0)));
                    sky = lerp(sky, paint, c.y);
                }

                // Ruido minimo: evita las franjas en el degradado.
                sky += (SkyHash(i.positionCS.xy) - 0.5) / 255.0;
                return half4(max(sky * _Exposure, 0.0), 1);
            }
            ENDHLSL
        }
    }
}
