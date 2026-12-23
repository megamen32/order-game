Shader "Order/Spawn Smoke"
{
    Properties{_Tint("Tint",Color)=(1,1,1,1) _Age("Recorded age",Float)=0 _Seed("Deterministic phase",Float)=0 _Split("Actual split pulse",Float)=0}
    SubShader
    {
        Tags{"RenderPipeline"="UniversalPipeline" "RenderType"="Transparent" "Queue"="Transparent+7"}
        Pass
        {
            Tags{"LightMode"="SRPDefaultUnlit"}
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            Cull Off
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            CBUFFER_START(UnityPerMaterial)
                half4 _Tint; float _Age; float _Seed;float _Split;
            CBUFFER_END
            struct Input{float4 positionOS:POSITION;float2 uv:TEXCOORD0;float2 mote:TEXCOORD1;};
            struct Output{float4 positionCS:SV_POSITION;float2 uv:TEXCOORD0;float seed:TEXCOORD1;};
            Output Vert(Input v)
            {
                Output o;
                float t=saturate(_Age),theta=v.mote.y+_Seed+t*1.65;
                float3 p=v.positionOS.xyz;
                p.xz+=float2(cos(theta),sin(theta))*lerp(.26+.42*t,.24+.48*t,_Split);
                p.y=lerp(p.y+(.22+.25*v.mote.x)*t,p.y*.25,_Split);
                float3 view=TransformWorldToView(TransformObjectToWorld(p));
                view.xy+=(v.uv-.5)*lerp(.58+.42*t,.22+.12*t,_Split)*(.85+.3*v.mote.x);
                o.positionCS=TransformWViewToHClip(view);o.uv=v.uv;o.seed=v.mote.x;
                return o;
            }
            half4 Frag(Output i):SV_Target
            {
                float2 p=(i.uv-.5)*2;
                float edge=dot(p,p)+.08*sin(5*p.x+3*p.y+12*i.seed)*sin(6*p.y-2*p.x);
                float soft=1-smoothstep(.04,1,edge);
                float life=pow(saturate(1-_Age),1.75);
                return half4(lerp(_Tint.rgb,half3(.86,.84,1),_Split*.5),soft*soft*life*lerp(.28,.50,_Split));
            }
            ENDHLSL
        }
    }
}
