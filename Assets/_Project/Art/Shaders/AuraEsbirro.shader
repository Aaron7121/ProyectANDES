Shader "ANDES/AuraEsbirro"
{
    Properties
    {
        _Mode ("Humo, destello o núcleo", Float) = 0
        [HDR] _Glow ("Luz", Color) = (4, 1.35, 0.22, 1)
        _Spin ("Rodadura", Float) = 0
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "Queue"="Transparent" "RenderType"="Transparent" }
        Pass
        {
            Cull Back
            ZWrite Off
            Blend SrcAlpha OneMinusSrcAlpha
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            CBUFFER_START(UnityPerMaterial)
                float _Mode, _Spin;
                half4 _Glow;
            CBUFFER_END
            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
                float3 local : TEXCOORD1;
                half4 color : COLOR;
            };
            Varyings Vert(float3 pos : POSITION, float2 uv : TEXCOORD0, half4 color : COLOR)
            {
                Varyings o;
                o.positionCS = TransformObjectToHClip(pos);
                o.uv = 2.0 * uv - 1.0;
                o.local = pos;
                o.color = color;
                return o;
            }
            float Hash(float2 p)
            {
                float3 q = frac(p.xyx * float3(0.1031, 0.1030, 0.0973));
                q += dot(q, q.yzx + 33.33);
                return frac((q.x + q.y) * q.z);
            }
            float Noise(float2 p)
            {
                float2 a = floor(p), f = frac(p);
                f = f * f * (3.0 - 2.0 * f);
                return lerp(lerp(Hash(a), Hash(a + float2(1,0)), f.x),
                            lerp(Hash(a + float2(0,1)), Hash(a + 1.0), f.x), f.y);
            }
            half4 Frag(Varyings i) : SV_Target
            {
                if (_Mode > 1.5)
                {
                    // Filamentos sobre el núcleo de humo, orientados por la distancia de la rodada.
                    float3 n = normalize(i.local);
                    float s, c;
                    sincos(_Spin, s, c);
                    float2 q = float2(c * n.y + s * n.z, c * n.z - s * n.y);
                    float cloud = Noise(4.0 * q + n.x) + 0.4 * Noise(10.0 * q);
                    float seam = abs(sin(n.x * 8.0 + q.y * 2.3 + cloud));
                    float fire = exp2(-16.0 * seam) * smoothstep(0.45, 1.15, cloud);
                    return half4(half3(0.018,0.016,0.028) * cloud + _Glow.rgb * fire, 1);
                }
                float2 p = i.uv;
                float r = length(p);
                if (_Mode > 0.5)
                {
                    float ray = exp2(-32.0 * min(abs(p.x), abs(p.y))) * (1.0 - saturate(r));
                    float spark = saturate(ray + exp2(-5.0 * r)) * (1.0 - smoothstep(0.48, 0.98, r));
                    return half4(_Glow.rgb + spark * spark, spark * i.color.a * _Glow.a);
                }
                float2 q = 2.2 * p - float2(0, _Time.y);
                float cloud = Noise(q) + 0.48 * Noise(q * 2.35) + 0.22 * Noise(q * 5.1);
                float density = smoothstep(0.0, 0.75, cloud - r * r) * (1.0 - smoothstep(0.6, 1.0, r));
                return half4(half3(0.014,0.012,0.022) * cloud, i.color.a * density);
            }
            ENDHLSL
        }
        UsePass "ANDES/ColosoPiedra/SHADOWCASTER"
    }
}
