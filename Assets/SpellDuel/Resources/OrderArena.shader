Shader "Order/URP Arena"
{
    Properties
    {
        _BaseColor ("Body color", Color) = (1, 1, 1, 1)
        _Metal ("Metal", Range(0, 1)) = 0.15
        _Glow ("Glow", Range(0, 1)) = 0
        _Deck ("Stone top", Range(0, 1)) = 0
        _OrientationMark ("Engraved orientation mark", Range(0, 1)) = 0
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="Opaque" "Queue"="Geometry" }
        Pass
        {
            Name "Arena"
            Tags { "LightMode"="UniversalForwardOnly" }
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            CBUFFER_START(UnityPerMaterial)
                half4 _BaseColor;
                half _Metal, _Glow, _Deck, _OrientationMark;
            CBUFFER_END
            struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; };
            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                half3 normalWS : TEXCOORD1;
                float3 positionOS : TEXCOORD2;
            };
            Varyings Vert(Attributes v)
            {
                Varyings o;
                o.positionWS = TransformObjectToWorld(v.positionOS.xyz);
                o.positionCS = TransformWorldToHClip(o.positionWS);
                o.normalWS = TransformObjectToWorldNormal(v.normalOS);
                o.positionOS = v.positionOS.xyz;
                return o;
            }
            half4 Frag(Varyings i) : SV_Target
            {
                Light sun = GetMainLight();
                half3 n = normalize(i.normalWS);
                half3 view = GetWorldSpaceNormalizeViewDir(i.positionWS);
                half3 h = normalize(sun.direction + view);
                half diffuse = saturate(dot(n, sun.direction));
                half edge = pow(1 - saturate(dot(view, n)), 2.2h);
                half sheen = pow(saturate(dot(n, h)), lerp(16, 65, _Metal)) * _Metal;
                float2 position = i.positionWS.xz;
                float2 cell = abs(frac(position * .75 + .5) - .5);
                float grid = smoothstep(.472, .491, max(cell.x, cell.y));
                float grain = frac(sin(dot(floor(position * 146.0), float2(87.3, 31.7))) * 43758.54);
                half deck = _Deck * saturate(n.y);
                half3 tint = lerp(half3(.47h, .82h, 1), half3(1, .62h, .32h), smoothstep(-3.8, 3.8, position.x));
                half3 shaded = _BaseColor.rgb * (.37h + .52h * sun.color * diffuse);
                shaded *= 1 - (grid * .30h + grain * .12h) * deck;
                float3 p = i.positionOS;
                float streak = 1 - smoothstep(.024, .044, abs(p.x + .14 + p.z * .37));
                float crest = 1 - smoothstep(.070, .091, length((p.xz - float2(.20, -.10)) * float2(1, 1.4)));
                float lower = 1 - smoothstep(.018, .035, abs(p.z - .19 + p.y * .32));
                float engraving = max(streak * smoothstep(.12, .33, p.y) * smoothstep(-.40, -.25, p.z),
                                      max(crest * smoothstep(.10, .36, p.y), lower * smoothstep(.24, .45, p.x)));
                shaded *= 1 - engraving * .62h * _OrientationMark;
                shaded += tint * (edge * .07h + deck * .064h * (1 - abs(position.x) / 9));
                shaded += sheen * half3(.66h, .72h, .82h) + _BaseColor.rgb * _Glow * 1.4h;
                return half4(shaded, 1);
            }
            ENDHLSL
        }
    }
}
