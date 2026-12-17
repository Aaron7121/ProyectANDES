// Flora de páramo sobre lo escalable del coloso (GDD 5.2; Joel, 12 dic 2026): musgo, paja y almohadillas que se leen
// como un pelaje sin serlo. Técnica de capas (shell texturing), la misma del pelaje de los colosos de Shadow of the
// Colossus: la malla se dibuja N veces, cada capa un poco más afuera por la normal, y en cada capa solo quedan los
// puntos donde hay una hebra lo bastante alta. Las capas las crea ColossusFlora (una copia de este material por capa,
// con _ShellIndex) y solo se dibujan sobre los triángulos escalables.
// Cubre según el canal A del color de vértice que escribe exportar_a_unity.py (flora: lo escalable, más rala donde el
// coloso cede, y sin flora en un círculo alrededor de cada punto débil para que se vea el signo). Las hebras se colocan
// en la posición de reposo (UV1 xy y UV2 x, m de Blender a tamaño 1), así que no resbalan cuando el coloso se mueve.
// Solo visual y local: no cambia la escalada (que va sobre la capa de agarre) ni se replica.
Shader "ANDES/ColosoFlora"
{
    Properties
    {
        // Valores por defecto = los que dejó Joel en GolemFlora.mat el 12 dic 2026.
        _ShellCount ("Capas", Range(4, 32)) = 8
        _FurLength ("Alto del musgo (m en el juego)", Range(0.02, 1.5)) = 0.57
        _CarpetCoverage ("Parte de lo escalable con musgo", Range(0, 1)) = 0.7
        _CarpetPatchScale ("Tamaño de las manchas de musgo (por m de Blender)", Float) = 0.5
        _StrandDensity ("Hebras por m de Blender", Float) = 200
        _StrandThickness ("Alto mínimo de una hebra (fracción)", Range(0.05, 1)) = 0.05
        _ClumpScale ("Tamaño de las matas (por m de Blender)", Float) = 1.6
        _ClumpHeight ("Diferencia de alto entre matas", Range(0, 1)) = 0.867
        _MinCoverage ("Flora mínima para crecer", Range(0, 1)) = 0

        _RootColor ("Raíz (sombra)", Color) = (0.05, 0.065, 0.03, 1)
        _MossColor ("Musgo", Color) = (0.176, 0.291, 0.083, 1)
        _GrassColor ("Paja", Color) = (0.555, 0.46, 0, 1)
        _TipColor ("Puntas", Color) = (0.72, 0.64, 0.38, 1)
        _AccentColor ("Almohadillas rojizas", Color) = (0.238, 0.16, 0.123, 1)
        _PatchScale ("Tamaño de las manchas de color (por m de Blender)", Float) = 0.35
        _GrassAmount ("Cuánta paja", Range(0, 1)) = 0.065
        _AccentAmount ("Cuántas almohadillas", Range(0, 1)) = 0.549

        _Gravity ("Caída de las puntas", Range(0, 1)) = 1
        _WindStrength ("Viento", Range(0, 0.5)) = 0.373
        _WindSpeed ("Velocidad del viento", Float) = 0.7
        _Translucency ("Luz a través de las puntas", Range(0, 1)) = 0.494

        [HideInInspector] _ShellIndex ("Capa (la pone ColossusFlora)", Float) = 1
    }

    SubShader
    {
        Tags { "RenderType" = "TransparentCutout" "RenderPipeline" = "UniversalPipeline" "Queue" = "AlphaTest" }

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }
            Cull Back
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
                float _ShellCount;
                float _FurLength;
                float _StrandDensity;
                half _StrandThickness;
                float _ClumpScale;
                half _ClumpHeight;
                half _MinCoverage;
                half4 _RootColor;
                half4 _MossColor;
                half4 _GrassColor;
                half4 _TipColor;
                half4 _AccentColor;
                float _PatchScale;
                half _GrassAmount;
                half _AccentAmount;
                half _Gravity;
                half _WindStrength;
                float _WindSpeed;
                half _Translucency;
                float _ShellIndex;
                half _CarpetCoverage;
                float _CarpetPatchScale;
            CBUFFER_END

            float Hash13(float3 p)
            {
                p = frac(p * 0.1031);
                p += dot(p, p.zyx + 31.32);
                return frac((p.x + p.y) * p.z);
            }

            float3 Hash33(float3 p)
            {
                p = frac(p * float3(0.1031, 0.1030, 0.0973));
                p += dot(p, p.yxz + 33.33);
                return frac((p.xxy + p.yxx) * p.zyx);
            }

            float ValueNoise(float3 p)
            {
                float3 i = floor(p), f = frac(p);
                float3 u = f * f * (3.0 - 2.0 * f);
                return lerp(lerp(lerp(Hash13(i), Hash13(i + float3(1, 0, 0)), u.x),
                                 lerp(Hash13(i + float3(0, 1, 0)), Hash13(i + float3(1, 1, 0)), u.x), u.y),
                            lerp(lerp(Hash13(i + float3(0, 0, 1)), Hash13(i + float3(1, 0, 1)), u.x),
                                 lerp(Hash13(i + float3(0, 1, 1)), Hash13(i + float3(1, 1, 1)), u.x), u.y), u.z);
            }

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                float2 restXY : TEXCOORD1;
                float2 restZ : TEXCOORD2;
                half4 color : COLOR;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float3 normalWS : TEXCOORD1;
                float3 rest : TEXCOORD2;
                half flora : TEXCOORD3;
                half clump : TEXCOORD4;
                half fog : TEXCOORD5;
            };

            Varyings Vert(Attributes input)
            {
                Varyings o;
                float h = saturate(_ShellIndex / max(_ShellCount, 1.0));
                float3 rest = float3(input.restXY, input.restZ.x);
                float3 positionWS = TransformObjectToWorld(input.positionOS.xyz);
                float3 normalWS = normalize(TransformObjectToWorldNormal(input.normalOS));
                half flora = input.color.a;

                // Matas: zonas más altas y más bajas, como el musgo y la paja del páramo.
                half clump = ValueNoise(rest * _ClumpScale);
                float len = _FurLength * flora * lerp(1.0 - _ClumpHeight, 1.0, clump);

                // Las puntas caen un poco y se mecen con el viento (solo la parte alta de la hebra).
                float bend = h * h;
                float3 down = float3(0, -1, 0);
                float wave = sin(_Time.y * _WindSpeed * 6.2831853 + dot(rest, float3(0.9, 0.4, 0.7)))
                           + 0.5 * sin(_Time.y * _WindSpeed * 14.1 + dot(rest, float3(2.3, 1.7, 0.6)));
                float3 wind = float3(0.8, 0, 0.6) * wave * _WindStrength;
                float3 offset = normalWS * len * h + (down * _Gravity + wind) * len * bend;
                positionWS += offset;

                o.positionWS = positionWS;
                o.positionCS = TransformWorldToHClip(positionWS);
                o.normalWS = normalWS;
                o.rest = rest;
                o.flora = flora;
                o.clump = clump;
                o.fog = ComputeFogFactor(o.positionCS.z);
                return o;
            }

            half4 Frag(Varyings i) : SV_Target
            {
                float h = saturate(_ShellIndex / max(_ShellCount, 1.0));
                half flora = saturate(i.flora);
                clip(flora - _MinCoverage);

                // Alto de cada punto: matas (ruido suave) por hebras (una por celda de una rejilla fina en la posición de
                // reposo, con alto al azar). Abajo casi todo pasa: una alfombra densa; arriba solo las hebras altas de las
                // matas altas: así se lee como pelaje.
                float3 p = i.rest * _StrandDensity;
                float3 r = Hash33(floor(p));
                half tuft = ValueNoise(p * 0.22) * 0.6 + ValueNoise(p * 0.07 + 5.0) * 0.4;
                float strandHeight = saturate(lerp(1.0 - _ClumpHeight, 1.0, tuft) * lerp(_StrandThickness, 1.0, r.x));
                // Manchas de musgo con borde continuo (no puntos sueltos): donde no llega, se ve el suelo de piedra.
                float3 cp = i.rest * _CarpetPatchScale;
                half carpet = ValueNoise(cp) * 0.6 + ValueNoise(cp * 2.9 + 7.0) * 0.3 + ValueNoise(cp * 9.0 + 3.0) * 0.1;
                half reach = flora * smoothstep(1.0 - _CarpetCoverage - 0.06, 1.0 - _CarpetCoverage + 0.06, carpet);
                // Hacia el borde de la mancha el musgo es más bajo, así que la mancha termina en pendiente, no en escalón.
                clip(reach - 0.02 - h * 0.9);
                clip(strandHeight - h);
                // La hebra se afina hacia la punta: redonda y ancha abajo (alfombra), fina arriba.
                half tt = h / max(strandHeight, 1e-3);
                clip(lerp(0.9, 0.18, tt) - length(frac(p) - (0.3 + 0.4 * r)));

                // Color: manchas de musgo, paja y almohadillas rojizas, y de la raíz oscura a la punta clara.
                float3 q = i.rest * _PatchScale;
                half patch = ValueNoise(q) * 0.65 + ValueNoise(q * 3.3 + 11.0) * 0.35;
                half grass = smoothstep(1.0 - _GrassAmount - 0.15, 1.0 - _GrassAmount + 0.15, patch);
                half accent = smoothstep(1.0 - _AccentAmount * 0.5 - 0.05, 1.0 - _AccentAmount * 0.5 + 0.05,
                                         ValueNoise(q * 1.7 + 37.0));
                half3 body = lerp(_MossColor.rgb, _GrassColor.rgb, grass);
                body = lerp(body, _AccentColor.rgb, accent * (1.0 - grass * 0.5));
                body *= lerp(0.8, 1.2, r.z);
                half3 tip = lerp(body * 1.2, _TipColor.rgb, grass * 0.6);
                half t = h / strandHeight;
                half3 albedo = lerp(_RootColor.rgb, lerp(body, tip, smoothstep(0.55, 1.0, t)), smoothstep(0.0, 0.45, t));

                // Luz: difusa envolvente (la flora no tiene una normal clara), sombras recibidas y algo de luz a contraluz.
                float3 n = normalize(i.normalWS);
                Light light = GetMainLight(TransformWorldToShadowCoord(i.positionWS));
                half wrap = saturate((dot(n, light.direction) + 0.5) / 1.5);
                float3 v = GetWorldSpaceNormalizeViewDir(i.positionWS);
                half back = pow(saturate(dot(v, -light.direction)), 4.0) * _Translucency * t;
                half occlusion = lerp(0.35, 1.0, t);
                half3 lit = albedo * (SampleSH(n) * occlusion + light.color * light.shadowAttenuation * (wrap + back));
                lit = MixFog(lit, i.fog);
                return half4(lit, 1);
            }
            ENDHLSL
        }
    }
}
