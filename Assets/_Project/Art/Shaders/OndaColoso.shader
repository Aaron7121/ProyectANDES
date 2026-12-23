Shader "ANDES/OndaColoso"
{
    Properties
    {
        [HDR] _Tint ("Luz del frente", Color) = (0.08,0.72,3.8,1)
        _Width ("Estela en metros", Float) = 1.8
        _Height ("Altura de los filos", Float) = 1.45
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "Queue"="Transparent+20" "RenderType"="Transparent" }
        Pass
        {
            Cull Off
            ZWrite Off
            Blend SrcAlpha OneMinusSrcAlpha
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            CBUFFER_START(UnityPerMaterial)
                half4 _Tint;
                float _Width;
                float _Height;
            CBUFFER_END
            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 coord : TEXCOORD0;
                float radius : TEXCOORD1;
                float blade : TEXCOORD2;
            };
            Varyings Vert(float3 positionOS : POSITION, half4 color : COLOR)
            {
                Varyings o;
                o.radius = max(length(TransformObjectToWorldDir(float3(1,0,0), false)), 0.001);
                o.blade = color.r;
                o.coord = positionOS.xz * o.radius;
                if (o.blade > 0.5)
                {
                    float trail = 2.0 * (1.0 - length(positionOS.xz));
                    o.coord = float2(trail, positionOS.y);
                    positionOS.xz = normalize(positionOS.xz) * (1.0 - trail * min(_Width / o.radius, 0.95));
                    positionOS.y *= min(_Height / o.radius, 1.0);
                }
                o.positionCS = TransformObjectToHClip(positionOS);
                return o;
            }
            half4 Frag(Varyings i) : SV_Target
            {
                float2 p = i.coord;
                if (i.blade > 0.5)
                {
                    // Media luna con punta fina, núcleo blanco y halo azul.
                    float bend = p.y - 0.37;
                    float edge = p.x - (0.07 + 1.85 * bend * bend);
                    float taper = 1.0 - p.y * p.y;
                    float blade = 1.0 - smoothstep(0.0, 0.16 * taper + 0.002, abs(edge));
                    float glow = exp2(-12.0 * abs(edge)) * taper;
                    return half4(_Tint.rgb * (glow + blade) + blade * blade,
                                 saturate(blade + glow) * smoothstep(0.0, 0.1, taper));
                }

                // La onda sigue siendo circular. Todo el dibujo queda detrás del contacto.
                float d = length(p);
                float u = saturate((i.radius - d) / max(_Width, 0.001));
                float crossDist = abs(abs(p.x) - abs(p.y)) * 0.7071;
                float aa = max(fwidth(crossDist), 0.001);
                float slash = 1.0 - smoothstep(0.015, 0.045 + aa, crossDist);
                float flare = exp2(-6.0 * crossDist);
                float noise = sin(7.0 * p.x + 4.0 * p.y) * sin(9.0 * p.y - 3.0 * p.x);
                float crest = 1.0 - smoothstep(0.018, 0.085 + fwidth(u), u);
                float echo = 1.0 - smoothstep(0.0, 0.05, abs(u - 0.28 - noise * 0.055));
                float wake = (1.0 - u) * (0.46 + 0.18 * noise);
                float heat = crest + 0.50 * echo + slash * 0.72;
                float alpha = saturate(heat + wake + flare * 0.65);
                half3 light = _Tint.rgb * (heat + wake * 0.42 + flare * 0.55);
                return half4(light + 0.72 * crest + 0.34 * slash, alpha);
            }
            ENDHLSL
        }
    }
}
