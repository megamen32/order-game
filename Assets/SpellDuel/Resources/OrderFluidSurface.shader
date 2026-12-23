Shader "Order/Fluid Surface"
{
    Properties { _BaseColor("Water tint", Color)=(.14,.58,.78,.72) }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="Transparent" "Queue"="Transparent" }
        Pass
        {
            Tags { "LightMode"="UniversalForwardOnly" }
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            Cull Back
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            CBUFFER_START(UnityPerMaterial)
                half4 _BaseColor;
            CBUFFER_END
            struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; };
            struct Varyings { float4 positionCS : SV_POSITION; float3 posWS : TEXCOORD0; half3 normalWS : TEXCOORD1; };
            Varyings Vert(Attributes v)
            {
                Varyings o;
                o.posWS=TransformObjectToWorld(v.positionOS.xyz);
                o.positionCS=TransformWorldToHClip(o.posWS);
                o.normalWS=TransformObjectToWorldNormal(v.normalOS);
                return o;
            }
            half4 Frag(Varyings i) : SV_Target
            {
                half3 n=normalize(i.normalWS);
                half3 view=normalize(GetWorldSpaceViewDir(i.posWS));
                half fresnel=pow(1-saturate(dot(n,view)),3);
                half diffuse=.55+.45*saturate(dot(n,normalize(half3(.4,.8,.2))));
                half3 tint=lerp(_BaseColor.rgb*diffuse,half3(.74,.94,1),fresnel*.8);
                return half4(tint, saturate(_BaseColor.a+fresnel*.22));
            }
            ENDHLSL
        }
    }
}
