Shader "Order/URP Mana Volume"
{
    Properties
    {
        _BaseColor ("Mana color", Color) = (0.25, 0.8, 1, 0.9)
        _Tilt ("Slope XZ / speed tint", Vector) = (0, 0, 0, 0)
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "Queue"="Transparent-10" "RenderType"="Transparent" }
        Pass
        {
            Tags { "LightMode"="SRPDefaultUnlit" }
            Cull Back
            ZWrite Off
            Blend SrcAlpha OneMinusSrcAlpha
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            CBUFFER_START(UnityPerMaterial)
                half4 _BaseColor;
                float4 _Tilt;
            CBUFFER_END
            struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; float2 uv : TEXCOORD0; };
            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                half3 normalWS : TEXCOORD1;
                float2 uv : TEXCOORD2;
                float height : TEXCOORD3;
            };
            Varyings Vert(Attributes v)
            {
                Varyings o;
                o.positionWS = TransformObjectToWorld(v.positionOS.xyz);
                o.positionCS = TransformWorldToHClip(o.positionWS);
                o.normalWS = TransformObjectToWorldNormal(v.normalOS);
                o.uv = v.uv;
                o.height = v.positionOS.y;
                return o;
            }
            half4 Frag(Varyings i) : SV_Target
            {
                // Fully continuous speed gradient: team color, yellow, then red.
                // Smooth interpolation makes very small movement nearly invisible.
                half speed = saturate(_Tilt.z);
                half3 yellow = half3(1.0h, .82h, .08h);
                half3 tint = lerp(_BaseColor.rgb, yellow, smoothstep(0.0h, .5h, speed));
                tint = lerp(tint, half3(.88h, .085h, .035h), smoothstep(.5h, 1.0h, speed));
                half3 n = normalize(i.normalWS);
                half rim = pow(1 - saturate(dot(n, GetWorldSpaceNormalizeViewDir(i.positionWS))), 2.0h);
                half top = step(.5h, i.uv.x);
                half edge = smoothstep(.72h, 1.0h, i.uv.y) * top;
                half depth = saturate((i.height + .32h) / .34h);
                half3 side = tint * (.55h + .32h * depth) + rim * tint * .20h;
                half3 surface = saturate(tint + edge * tint * .31h + edge * .10h);
                return half4(lerp(side, surface, top), lerp(.69h, _BaseColor.a, top));
            }
            ENDHLSL
        }
    }
}
