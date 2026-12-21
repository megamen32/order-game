Shader "Order/URP Backdrop"
{
    Properties { _BaseColor ("Floor", Color) = (.025,.044,.081,1) }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="Opaque" "Queue"="Geometry" }
        Pass
        {
            Tags { "LightMode"="SRPDefaultUnlit" }
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            CBUFFER_START(UnityPerMaterial)
                half4 _BaseColor;
            CBUFFER_END
            struct Attributes { float4 positionOS : POSITION; };
            struct Varyings { float4 positionCS : SV_POSITION; float2 plane : TEXCOORD0; };
            Varyings Vert(Attributes v)
            {
                Varyings o;
                float3 p = TransformObjectToWorld(v.positionOS.xyz);
                o.positionCS = TransformWorldToHClip(p);
                o.plane = p.xz;
                return o;
            }
            half4 Frag(Varyings i) : SV_Target
            {
                float2 xy = i.plane;
                float2 ellipse = (xy - float2(.6,.95)) / float2(10.0,7.2);
                half wash = pow(saturate(1 - dot(ellipse, ellipse)), 1.45);
                half shade = smoothstep(0.1, .6, max(abs(xy.x)/10,abs(xy.y)/6));
                half3 cool = half3(.014h,.036h,.087h);
                half3 warm = half3(.060h,.028h,.021h);
                half3 from = lerp(cool, warm, smoothstep(-7,8,xy.x));
                half2 a = abs(frac(xy*.50 + .5) - .5);
                half rule = smoothstep(.491,.5,max(a.x,a.y)) * wash * .085h;
                return half4(_BaseColor.rgb * (.35h + shade * .32h) + wash * from + rule * half3(.14h,.25h,.49h), 1);
            }
            ENDHLSL
        }
    }
}
