Shader "Order/Fluid Surface"
{
    Properties { _BaseColor("Water tint", Color)=(.14,.58,.78,.90) }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="Transparent" "Queue"="Transparent" }
        Pass
        {
            Tags { "LightMode"="UniversalForwardOnly" }
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite On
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
                half facing=saturate(dot(n,view)),rim=pow(1-facing,3);
                // Dark and clear in the middle, bright at the rim, lit from above and glowing on the far side from the light.
                half above=.5+.5*n.y;
                half3 tint=_BaseColor.rgb*lerp(.34,.95,above*above)+half3(.10,.34,.42)*pow(1-above,2)*facing;
                tint=lerp(tint,half3(.62,.88,.96),rim*.62);
                half3 left=normalize(normalize(half3(-.55,.80,-.25))+view),right=normalize(normalize(half3(.60,.75,-.20))+view);
                half shine=pow(saturate(dot(n,left)),70)+.7*pow(saturate(dot(n,right)),70);
                tint+=half3(1,.90,.74)*shine*.85;
                return half4(tint,saturate(_BaseColor.a*lerp(.70,1,1-facing)+rim*.2+shine));
            }
            ENDHLSL
        }
    }
}
