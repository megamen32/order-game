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
                float2 ellipse = (xy - float2(.1,.45)) / float2(10.8,7.8);
                half wash = pow(saturate(1 - dot(ellipse, ellipse)), 1.95);
                float row = floor(xy.y / 1.22);
                float2 block = float2(xy.x / 1.77 + frac(row * .5), xy.y / 1.22);
                float2 f = frac(block);
                float2 edge = min(f, 1 - f);
                half mortar = 1 - smoothstep(.007, .023, min(edge.x, edge.y));
                half stone = .77h + .26h * frac(sin(dot(floor(block), float2(14.1, 93.7))) * 113.1);
                half textureGrain = .94h + .11h * frac(sin(dot(floor(xy * 49), float2(31.3, 57.19))) * 3951.4);
                return half4(_BaseColor.rgb * (.16h + .83h * wash) * stone * textureGrain * (1 - mortar * .48h), 1);
            }
            ENDHLSL
        }
    }
}
