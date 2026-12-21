Shader "Order/Table Card"
{
    Properties
    {
        _BaseMap ("Original face atlas", 2D) = "white" {}
        _Atlas ("Atlas region", Vector) = (.2,.5,0,.5)
        _Accent ("Side ink", Color) = (.4,.2,.1,1)
        _Badge ("Card badge", Vector) = (0,0,0,0)
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="Opaque" "Queue"="Geometry+40" }
        Pass
        {
            Tags { "LightMode"="SRPDefaultUnlit" }
            Cull Off
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            TEXTURE2D(_BaseMap);
            SAMPLER(sampler_BaseMap);
            CBUFFER_START(UnityPerMaterial)
                float4 _Atlas;
                half4 _Accent;
                float4 _Badge;
            CBUFFER_END
            struct Input { float4 positionOS : POSITION; float2 uv : TEXCOORD0; };
            struct Output { float4 positionCS : SV_POSITION; float2 uv : TEXCOORD0; };
            Output Vert(Input v)
            {
                Output o;
                o.positionCS = TransformObjectToHClip(v.positionOS.xyz);
                o.uv = v.uv;
                return o;
            }
            half4 Frag(Output i) : SV_Target
            {
                float2 uv = i.uv;
                half3 paper = SAMPLE_TEXTURE2D(_BaseMap,sampler_BaseMap,
                    _Atlas.zw + saturate(uv * .987 + .0065) * _Atlas.xy).rgb;
                half edge = min(min(uv.x,1-uv.x),min(uv.y,1-uv.y));
                half ribbon = 1 - smoothstep(.031h,.042h,edge);
                paper = lerp(paper, _Accent.rgb, ribbon);
                if (_Badge.w > .5)
                {
                    half frame = 1 - smoothstep(.028,.052,edge);
                    float2 p = uv - .5;
                    half symbol = 0;
                    if (_Badge.z > 3.5)
                    {
                        symbol = 1 - smoothstep(.023,.037,abs(length(p)-.228));
                        float2 a = abs(p);
                        half notch = 1-smoothstep(.021,.036,min(a.x,a.y));
                        symbol = max(symbol, notch * smoothstep(.28,.29,max(a.x,a.y)) *
                            (1-smoothstep(.34,.36,max(a.x,a.y))));
                        symbol = max(symbol, 1-smoothstep(.046,.060,length(p)));
                    }
                    else
                    {
                        float2 a = abs(p);
                        if (_Badge.z < 1.5)
                            symbol = (1-smoothstep(.033,.050,abs(a.x-a.y))) * (1-smoothstep(.25,.28,max(a.x,a.y)));
                        else if (_Badge.z < 2.5)
                            symbol = p.y < .01 ? (1-smoothstep(.034,.051,a.x)) * (1-smoothstep(.27,.29,a.y))
                                : (1-smoothstep(.032,.052,abs(a.x-p.y*.82))) * (1-smoothstep(.25,.27,p.y));
                        else
                            symbol = max((1-smoothstep(.031,.050,abs(p.x+p.y))) *
                                (1-smoothstep(.24,.25,max(a.x,a.y))),
                                (1-smoothstep(.031,.050,abs(a.y-.245))) * (1-smoothstep(.23,.27,a.x)));
                    }
                    paper = lerp(half3(.060,.044,.035),_Accent.rgb,frame);
                    paper = lerp(paper,half3(.91,.70,.38),symbol);
                }
                return half4(paper,1);
            }
            ENDHLSL
        }
    }
}
