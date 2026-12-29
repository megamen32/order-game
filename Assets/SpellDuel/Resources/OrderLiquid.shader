Shader "Order/Liquid"
{
    // Water made of drops that flow into one another. The surface is found per pixel, so it stays smooth
    // at any distance, bends the picture behind it and wets the table it touches.
    Properties { _BaseColor("Water", Color) = (.10,.46,.60,1) }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="Transparent" "Queue"="Transparent+2" }
        Pass
        {
            Tags { "LightMode"="SRPDefaultUnlit" }
            Blend One OneMinusSrcAlpha
            ZWrite On
            Cull Front
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareOpaqueTexture.hlsl"
            #define DROPS 24
            half4 _BaseColor;
            float4 _Heads[DROPS], _Tails[DROPS];    // where a drop is and where its tail ends, with their radii
            float4 _Course;                         // where the water flies
            float4 _Flow;                           // drops, blending, ground height, how fast it flies
            float4 _OrderCandles[2];
            float _Moment;
            struct Input { float4 positionOS:POSITION; };
            struct Output { float4 positionCS:SV_POSITION; float3 world:TEXCOORD0; };
            Output Vert(Input v)
            {
                Output o;
                o.world=TransformObjectToWorld(v.positionOS.xyz);
                o.positionCS=TransformWorldToHClip(o.world);
                return o;
            }
            float Hash(float3 p){p=frac(p*.3183099+.1);p*=17;return frac(p.x*p.y*p.z*(p.x+p.y+p.z));}
            float Noise(float3 x)
            {
                float3 i=floor(x),f=frac(x);f=f*f*(3-2*f);
                return lerp(lerp(lerp(Hash(i),Hash(i+float3(1,0,0)),f.x),lerp(Hash(i+float3(0,1,0)),Hash(i+float3(1,1,0)),f.x),f.y),
                    lerp(lerp(Hash(i+float3(0,0,1)),Hash(i+float3(1,0,1)),f.x),lerp(Hash(i+float3(0,1,1)),Hash(i+1),f.x),f.y),f.z);
            }
            float Water(float3 p)
            {
                float k=_Flow.y,sum=0;
                int count=(int)_Flow.x;
                [loop] for(int i=0;i<count;i++)
                {
                    float3 to=p-_Heads[i].xyz,back=_Tails[i].xyz-_Heads[i].xyz;
                    float h=saturate(dot(to,back)/max(dot(back,back),1e-5));
                    sum+=exp(-k*(length(to-back*h)-lerp(_Heads[i].w,_Tails[i].w,h)));
                }
                // On the table the water spreads a little at its foot instead of standing on it like a ball.
                float2 over=max(abs(p.xz-float2(0,.6))-float2(7.98,2.98),0);
                sum+=exp(-k*max(p.y-_Flow.z+.035+(_Flow.z>-.4?length(over)*20:0),0));
                float wave=sin(p.x*13+_Moment*7.1+p.y*4)*sin(p.y*15-_Moment*6.3+p.z*5)*sin(p.z*14+_Moment*5.2);
                return -log(max(sum,1e-30))/k+wave*.010*saturate((p.y-_Flow.z)*9);
            }
            half4 Frag(Output i,out float depth:SV_Depth):SV_Target
            {
                bool ortho=unity_OrthoParams.w>.5;
                float3 way=ortho?-UNITY_MATRIX_V[2].xyz:normalize(i.world-GetCameraPositionWS());
                // The far side of the box is drawn; the ray starts where it enters the box.
                float3 size=float3(length(UNITY_MATRIX_M._m00_m10_m20),length(UNITY_MATRIX_M._m01_m11_m21),length(UNITY_MATRIX_M._m02_m12_m22));
                float3 middle=UNITY_MATRIX_M._m03_m13_m23,slope=1/(abs(way)+1e-5)*(way<0?-1:1);
                float3 a=(middle-size*.5-i.world)*slope,b=(middle+size*.5-i.world)*slope;
                float3 low=min(a,b);
                float enter=max(max(low.x,low.y),low.z);
                if(!ortho)enter=max(enter,-distance(i.world,GetCameraPositionWS())+.05);
                float3 from=i.world+way*enter;
                float reach=-enter,start=ortho?0:distance(from,GetCameraPositionWS());
                float perPixel=ortho?2*unity_OrthoParams.y/_ScaledScreenParams.y:2/(abs(UNITY_MATRIX_P._m11)*_ScaledScreenParams.y);
                float t=0,closest=1e3,at=0,pixel=perPixel;
                [loop] for(int go=0;go<44;go++)
                {
                    float d=Water(from+way*t);
                    pixel=ortho?perPixel:perPixel*(start+t);
                    if(d/pixel<closest){closest=d/pixel;at=t;}
                    if(d<pixel*.2||t>reach)break;
                    t+=d*.92;
                }
                clip(1-closest);
                float cover=saturate(1-closest);
                float3 p=from+way*at;
                clip(p.y-_Flow.z+.004);
                float2 e=float2(1,-1)*.010;
                float3 n=normalize(e.xyy*Water(p+e.xyy)+e.yyx*Water(p+e.yyx)+e.yxy*Water(p+e.yxy)+e.xxx*Water(p+e.xxx));
                // How much water the look goes through.
                float thick=0,stride=.055;
                float3 inside=normalize(lerp(way,-n,.28));
                [unroll] for(int q=1;q<=10;q++)
                {
                    float3 s=p+inside*(q*stride);
                    thick+=stride*saturate(.5-Water(s)/(2*stride))*step(_Flow.z,s.y);
                }
                // Finer ripples only catch the light.
                float2 r=float2(Noise(p*11+float3(0,-_Moment*1.7,_Moment)),Noise(p*11+float3(31,_Moment*1.3,-_Moment)))-.5;
                n=normalize(n+float3(r.x,0,r.y)*.20);
                float facing=saturate(-dot(n,way)),rim=pow(1-facing,4);
                float2 bend=mul((float3x3)UNITY_MATRIX_V,n).xy*thick*.55*float2(UNITY_MATRIX_P._m00,UNITY_MATRIX_P._m11)*(ortho?.5:.5/max(start+at,.5));
                #if UNITY_UV_STARTS_AT_TOP
                bend.y=-bend.y;
                #endif
                float2 screen=GetNormalizedScreenSpaceUV(i.positionCS);
                half3 behind=SampleSceneColor(clamp(screen-bend,.002,.998));
                half deepness=saturate(thick*4-.4);
                behind/=1+behind*.8*deepness;
                behind=lerp(behind,dot(behind,half3(.4,.4,.2))*half3(.42,.92,1.05),deepness*.65);                    // a fire behind the water must not turn it green
                half3 color=behind*exp(-thick*half3(4.2,.75,.36));
                half body=1-exp(-thick*1.55),lift=smoothstep(.004,.06,p.y-_Flow.z);      // the thin foot on the table stays quiet
                half above=.5+.5*n.y;
                half3 water=lerp(_BaseColor.rgb*half3(.16,.24,.30),_BaseColor.rgb*half3(.80,.92,1),above*above);
                color+=water*body*.72;
                // Threads of light wander inside, as on the bottom of a stream.
                float3 deep=p+inside*.10;
                float web=1-abs(Noise(deep*5.2+float3(_Moment*.5,_Moment*.9,0))+Noise(deep*9-float3(0,_Moment*.8,_Moment*.4))*.5-.75)*2.0;
                color+=half3(.16,.60,.66)*pow(saturate(web),3)*body*.20*facing*(1.25-above);
                half3 shine=0;
                [unroll] for(int l=0;l<2;l++)
                {
                    float3 light=normalize(_OrderCandles[l].xyz-p);
                    half glint=saturate(dot(n,normalize(light-way)));
                    shine+=half3(1,.88,.66)*(pow(glint,190)*1.5+pow(glint,26)*.13)*_OrderCandles[l].w;
                    // Light gathers on the far side of the drop.
                    half gather=pow(saturate(.55-.45*dot(n,light)),4)*facing;
                    color+=half3(.16,.66,.70)*gather*body*.62*_OrderCandles[l].w;
                }
                float3 mirror=reflect(way,n);
                half3 room=mirror.y<0?half3(.13,.06,.03):lerp(half3(.05,.045,.05),half3(.20,.17,.15),saturate(mirror.y));
                color=lerp(color,room+half3(.02,.10,.13),.03+.55*rim);
                color+=half3(.20,.52,.62)*pow(1-facing,2.4)*.42*(1-.5*rim)*saturate(thick*6)+shine*saturate(thick*7)*lift;
                // White water where it flies and tears.
                float3 along=p-_Course.xyz*dot(p,_Course.xyz)*.80;
                float foam=smoothstep(.50,.95,Noise(along*15+_Course.xyz*_Moment*2)*.55+Noise(along*33)*.45)*_Flow.w*(.30+.70*pow(1-facing,1.5))*lift;
                color=lerp(color,half3(.72,.88,.92),foam*.60);
                float4 clipped=TransformWorldToHClip(p);
                depth=clipped.z/clipped.w;
                #if !UNITY_REVERSED_Z
                depth=depth*.5+.5;
                #endif
                return half4(color*cover,cover);
            }
            ENDHLSL
        }
    }
}
