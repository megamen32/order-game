Shader "Order/Mana Vapor"
{
    Properties { _Tint ("Tint", Color) = (1,1,1,1) _Age ("Replay age", Float) = 0 _Smoke ("Candle smoke", Float) = 0 _Halo ("Flame halo", Float)=0 }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="Transparent" "Queue"="Transparent+8" }
        Pass
        {
            Tags { "LightMode"="SRPDefaultUnlit" }
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            Cull Off
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            CBUFFER_START(UnityPerMaterial)
                half4 _Tint;
                float _Age;
                float _Smoke;
                float _Halo;
            CBUFFER_END
            struct Input { float4 positionOS:POSITION; float2 uv:TEXCOORD0; float2 mote:TEXCOORD1; };
            struct Output { float4 positionCS:SV_POSITION; float2 uv:TEXCOORD0; float seed:TEXCOORD1; };
            Output Vert(Input v)
            {
                Output o;
                float t=_Smoke>.5?frac(_Age+v.mote.x):saturate(_Age),theta=v.mote.y;
                float3 p=v.positionOS.xyz;
                if(_Halo>.5)
                {
                    float3 view=TransformWorldToView(TransformObjectToWorld(p));
                    view.xy+=(v.uv-.5)*.26;
                    o.positionCS=TransformWViewToHClip(view);o.uv=v.uv;o.seed=0;return o;
                }
                if(_Smoke>.5)
                {
                    p.xz+=float2(cos(theta+t*2),sin(theta+t*2))*.045*t;
                    p.y+=.42*t;
                    float3 view=TransformWorldToView(TransformObjectToWorld(p));
                    view.xy+=(v.uv-.5)*(.07+.21*t);
                    o.positionCS=TransformWViewToHClip(view);o.uv=v.uv;o.seed=t;return o;
                }
                p.xz+=float2(cos(theta+t),sin(theta+t))*(.32*t+.06*sin(3*t+theta)*t);
                p.y+=(.72+.45*v.mote.x)*sqrt(t);
                float3 view=TransformWorldToView(TransformObjectToWorld(p));
                view.xy+=(v.uv-.5)*(.23+.65*sqrt(t))*(.8+.4*v.mote.x);
                o.positionCS=TransformWViewToHClip(view);
                o.uv=v.uv;o.seed=v.mote.x;
                return o;
            }
            half4 Frag(Output i):SV_Target
            {
                float2 p=(i.uv-.5)*2;
                float radius=dot(p,p);
                float soft=1-smoothstep(.08,1,radius);
                if(_Halo>.5)return half4(_Tint.rgb,soft*soft*(.15+.12*_Age));
                if(_Smoke>.5)return half4(_Tint.rgb,soft*soft*sin(i.seed*PI)*.19);
                float life=pow(saturate(1-_Age),1.6);
                half alpha=soft*soft*life*.38;
                return half4(_Tint.rgb,alpha);
            }
            ENDHLSL
        }
    }
}
