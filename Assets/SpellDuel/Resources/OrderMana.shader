Shader "Order/URP Mana Surface"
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
            Cull Off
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
            struct Attributes { float4 positionOS : POSITION; };
            struct Varyings { float4 positionCS : SV_POSITION; float2 planar : TEXCOORD0; };
            Varyings Vert(Attributes v)
            {
                Varyings o;
                v.positionOS.y += dot(v.positionOS.xz, _Tilt.xy) * 20.0;
                o.positionCS = TransformObjectToHClip(v.positionOS.xyz);
                o.planar = v.positionOS.xz;
                return o;
            }
            half4 Frag(Varyings i) : SV_Target
            {
                half edge = smoothstep(0.35h, 0.5h, length(i.planar));
                half3 tint = lerp(_BaseColor.rgb, half3(.88h, .085h, .035h), saturate(_Tilt.z));
                return half4(saturate(tint + edge * tint * .42h + edge * .12h), _BaseColor.a);
            }
            ENDHLSL
        }
    }
}
