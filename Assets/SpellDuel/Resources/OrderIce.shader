Shader "Order/Ice"
{
    // Clear ice: flat faces, worn bright edges, clouds and cracks deep inside, the table seen through it.
    Properties { _BaseColor("Ice", Color) = (.70,.90,1,1) _Glow("Heat", Range(0,1)) = 0 _Fade("Seen", Range(0,1)) = 1 _Clear("Clear", Range(0,1)) = 0 }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="Transparent" "Queue"="Transparent+1" }
        Pass
        {
            Tags { "LightMode"="SRPDefaultUnlit" }
            ZWrite On
            Cull Back
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareOpaqueTexture.hlsl"
            CBUFFER_START(UnityPerMaterial)
                half4 _BaseColor;
                half _Glow;
                half _Fade;         // how much of the ice has grown
                half _Clear;        // one: ice around an object, which has to stay readable
            CBUFFER_END
            float4 _OrderCandles[2];
            struct Input { float4 positionOS:POSITION; float3 normalOS:NORMAL; float3 side:TEXCOORD0; };
            struct Output { float4 positionCS:SV_POSITION; float3 world:TEXCOORD0; float3 normal:TEXCOORD1; float3 side:TEXCOORD2; float3 own:TEXCOORD3; float3 ray:TEXCOORD4; float3 round:TEXCOORD5; };
            Output Vert(Input v)
            {
                Output o;
                o.world=TransformObjectToWorld(v.positionOS.xyz);
                o.positionCS=TransformWorldToHClip(o.world);
                o.normal=TransformObjectToWorldNormal(v.normalOS);
                o.round=TransformObjectToWorldNormal(v.positionOS.xyz);
                o.side=v.side;o.own=v.positionOS.xyz;
                float3 way=unity_OrthoParams.w>.5?-UNITY_MATRIX_V[2].xyz:normalize(o.world-GetCameraPositionWS());
                o.ray=mul(way,(float3x3)UNITY_MATRIX_M);        // the view inside the lump
                return o;
            }
            float Hash(float3 p){p=frac(p*.3183099+.1);p*=17;return frac(p.x*p.y*p.z*(p.x+p.y+p.z));}
            float Noise(float3 x)
            {
                float3 i=floor(x),f=frac(x);f=f*f*(3-2*f);
                return lerp(lerp(lerp(Hash(i),Hash(i+float3(1,0,0)),f.x),lerp(Hash(i+float3(0,1,0)),Hash(i+float3(1,1,0)),f.x),f.y),
                    lerp(lerp(Hash(i+float3(0,0,1)),Hash(i+float3(1,0,1)),f.x),lerp(Hash(i+float3(0,1,1)),Hash(i+1),f.x),f.y),f.z);
            }
            half4 Frag(Output i):SV_Target
            {
                float3 n=normalize(i.normal),way=unity_OrthoParams.w>.5?-UNITY_MATRIX_V[2].xyz:normalize(i.world-GetCameraPositionWS());
                float3 deep=normalize(i.ray);
                // An edge is worn: wide in one place, almost gone in the next, and rounded.
                float edge=i.side.x,soft=fwidth(edge),grain=Noise(i.own*21);
                float worn=smoothstep(.050+soft,.004,edge+(grain-.5)*.045)*smoothstep(.12,.70,Noise(i.own*3.1+5));
                n=normalize(lerp(n,normalize(i.round),worn*.65)+(float3(grain,Noise(i.own*17+9),Noise(i.own*15+23))-.5)*.16);
                float facing=saturate(-dot(n,way)),rim=pow(1-facing,3);
                // Two layers under the face: they slide past each other when the lump turns.
                float cloud=Noise(i.own*5+deep*1.3)*.55+Noise(i.own*12+deep*3.3)*.45;
                float vein=abs(Noise(i.own*4.6+deep*1.7+9)-.5),crack=smoothstep(.026,.003,vein)*smoothstep(.45,.70,Noise(i.own*3+deep+4));
                float2 bend=mul((float3x3)UNITY_MATRIX_V,n).xy*float2(.020,-.028)*(1-.55*_Clear)+(cloud-.5)*.010;
                float2 screen=GetNormalizedScreenSpaceUV(i.positionCS);
                half3 behind=SampleSceneColor(clamp(screen+bend,.002,.998));
                half above=.5+.5*n.y,fog=lerp(1,.34,_Clear);
                half3 color=behind*lerp(_BaseColor.rgb*.78,half3(.80,.98,1.10),_Clear);
                color+=_BaseColor.rgb*half3(.09,.17,.21)*(.25+.95*above+.45*i.side.y)*fog;
                color+=_BaseColor.rgb*smoothstep(.45,.85,cloud)*(.08+.34*above)*fog;
                color+=half3(.66,.86,.95)*crack*.26;
                color+=half3(.60,.82,.92)*worn*(.10+.34*above);
                color+=half3(.26,.52,.64)*rim*.50;
                [unroll] for(int l=0;l<2;l++)
                {
                    float3 light=normalize(_OrderCandles[l].xyz-i.world);
                    half glint=saturate(dot(n,normalize(light-way)));
                    color+=half3(1,.90,.70)*min(pow(glint,70)*.55+pow(glint,12)*.13,.42)*_OrderCandles[l].w;
                }
                color+=half3(1,.34,.08)*_Glow*(.30+.6*rim);
                if(_Fade<.999)color=lerp(SampleSceneColor(screen),color,_Fade*saturate(.25+.75*_Fade+cloud*.5));
                return half4(color,1);
            }
            ENDHLSL
        }
    }
}
