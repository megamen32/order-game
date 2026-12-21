Shader "Order/URP Arena"
{
    Properties
    {
        _BaseColor ("Body color", Color) = (1, 1, 1, 1)
        _Metal ("Metal", Range(0, 1)) = 0.15
        _Glow ("Glow", Range(0, 1)) = 0
        _Deck ("Oak grain", Range(0, 1)) = 0
        _Stone ("Limestone grain", Range(0, 1)) = 0
        _OrientationMark ("Engraved orientation mark", Range(0, 1)) = 0
        _WoodBlock ("Carved wooden piece", Range(0, 1)) = 0
        _TeamInk ("Team tint", Color) = (.4,.2,.1,1)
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
                half _Metal, _Glow, _Deck, _OrientationMark, _Stone, _WoodBlock;
                half4 _TeamInk;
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
                float course = (position.y + 3.0) / .76;
                float plank = floor(course);
                float plankTint = frac(sin(plank * 37.41) * 114.31);
                float phase = position.y + sin(position.x * .91 + plank * 1.87) * .072 +
                    sin(position.x * 2.7 + position.y * 2.4) * .013;
                float fiber = sin(phase * 113 + sin(position.x * 2.1 + plank) * .91);
                float fine = sin(phase * 299 + sin(position.x * 4.7) * 2.0);
                float join = 1 - smoothstep(.015, .048, min(frac(course), 1 - frac(course)));
                float wood = (.74 + plankTint * .24 + fiber * .067 + fine * .025) * (1 - join * .56);
                half3 shaded = _BaseColor.rgb * (.42h + .65h * sun.color * diffuse);
                shaded *= lerp(1, wood, _Deck);
                float2 gritPick = i.positionWS.xz + i.positionWS.y * float2(.63, .93);
                float grain = frac(sin(dot(floor(gritPick * 91 + .5), float2(87.3, 31.7))) * 43758.54);
                half mineral = .83h + .11h * grain + .075h * sin(gritPick.x * 6 + sin(gritPick.y * 4));
                shaded *= lerp(1, mineral, _Stone);
                float2 candleOffset = float2(abs(position.x) - 7.46, position.y - 2.85);
                half pool = .11h * exp(-dot(candleOffset, candleOffset) * .93 - .7 * abs(i.positionWS.y - .24));
                shaded += half3(1, .61h, .28h) * pool;
                float3 p = i.positionOS;
                float streak = 1 - smoothstep(.024, .044, abs(p.x + .14 + p.z * .37));
                float crest = 1 - smoothstep(.070, .091, length((p.xz - float2(.20, -.10)) * float2(1, 1.4)));
                float lower = 1 - smoothstep(.018, .035, abs(p.z - .19 + p.y * .32));
                float engraving = max(streak * smoothstep(.12, .33, p.y) * smoothstep(-.40, -.25, p.z),
                                      max(crest * smoothstep(.10, .36, p.y), lower * smoothstep(.24, .45, p.x)));
                // Grain and the natural knot are local to the piece, so they rotate with it.
                float2 k = (p.xz - float2(.19,-.17)) * float2(1.0,1.58);
                float knotDist = length(k);
                float bend = .086 * exp(-knotDist * 7.5) * sin(p.x * 17 - p.z * 3);
                float flow = p.z + p.y * .37 + .027 * sin(p.x * 11+p.y*5.7) + bend;
                float coarse = sin(flow * 78 + sin(p.x * 10) * .75);
                float fineCut = sin(flow * 178 - p.x * 8);
                half nearTop = smoothstep(.20,.45,p.y);
                half knot = (1-smoothstep(.095,.18,knotDist)) * nearTop;
                half darkRing = (.5 + .5 * sin(knotDist * 111)) * knot;
                half woodFinish = .89h + .105h * coarse + .043h * fineCut - knot * .18h - darkRing * .16h;
                shaded *= lerp(1, woodFinish, _WoodBlock);
                shaded = lerp(shaded, _TeamInk.rgb * .58h, _WoodBlock * edge * .19h);
                shaded *= 1 - engraving * .62h * _OrientationMark;
                shaded += half3(.65h, .42h, .23h) * edge * .035h;
                shaded += sheen * half3(.66h, .72h, .82h) + _BaseColor.rgb * _Glow * 1.4h;
                return half4(shaded, 1);
            }
            ENDHLSL
        }
    }
}
