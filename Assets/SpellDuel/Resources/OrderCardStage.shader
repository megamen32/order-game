Shader "Order/Card Stage"
{
    // A solid card that can be turned by hand: two printed faces, a gilded edge and a foil layer.
    // The foil depends only on the angle between the card, the eye and the lamp, so it plays when the card moves.
    Properties
    {
        _MainTex ("Face or finished stage", 2D) = "black" {}
        _Tint ("Colour of the card family", Color) = (1,.8,.5,1)
        _Metal ("Colour of the edge", Color) = (.8,.6,.3,1)
        _Eye ("Eye in card space", Vector) = (0,0,-3,0)
        _Lamp ("Lamp in card space", Vector) = (0,0,-1,0)
        _Look ("Clock, foil, side, seed", Vector) = (0,1,0,0)
        _Card ("Half size, half thickness, corner", Vector) = (.5,.632,.02,.07)
        _Stage ("Scale to clip space, eye distance, aura", Vector) = (1,1,3,1)
    }
    SubShader
    {
        Tags{"RenderPipeline"="UniversalPipeline" "RenderType"="Transparent" "Queue"="Overlay"}
        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        TEXTURE2D(_MainTex);SAMPLER(sampler_MainTex);
        CBUFFER_START(UnityPerMaterial)
            float4 _MainTex_ST,_Tint,_Metal,_Eye,_Lamp,_Look,_Card,_Stage;
            float4x4 _Turn;
        CBUFFER_END
        float Hash(float2 p){p=frac(p*float2(127.13,311.71));p+=dot(p,p+34.53);return frac(p.x*p.y);}
        float2 Hash2(float2 p){return float2(Hash(p),Hash(p+17.7));}
        float3 Rainbow(float h){return saturate(.52+.52*cos(6.28318*(h+float3(0,.33,.67))));}
        ENDHLSL

        Pass    // 0: the solid card, drawn into its own small picture
        {
            Name "Solid"
            Blend One OneMinusSrcAlpha
            ZWrite Off ZTest Always Cull Off
            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex Vert
            #pragma fragment Frag
            struct Input{float4 at:POSITION;float3 normal:NORMAL;float2 uv:TEXCOORD0;};
            struct Output{float4 positionCS:SV_POSITION;float3 at:TEXCOORD0;float3 normal:TEXCOORD1;float2 uv:TEXCOORD2;};
            Output Vert(Input v)
            {
                Output o;
                float3 world=mul((float3x3)_Turn,v.at.xyz);
                o.positionCS=float4(world.x*_Stage.x*_Stage.z,world.y*_Stage.y*_Stage.z,.5*(_Stage.z+world.z),_Stage.z+world.z);
                o.at=v.at.xyz;o.normal=v.normal;o.uv=v.uv;
                return o;
            }

            // Broken-ice foil: every facet has its own tilt, so facets light up one after another.
            float3 Ice(float2 p,float2 h)
            {
                float2 cell=floor(p),f=frac(p),away=0;float best=9,next=9;float2 id=0;
                [unroll]for(int y=-1;y<=1;y++)
                [unroll]for(int x=-1;x<=1;x++)
                {
                    float2 g=float2(x,y),o=Hash2(cell+g);float2 r=g+o-f;float d=dot(r,r);
                    if(d<best){next=best;best=d;id=cell+g;away=r;}else next=min(next,d);
                }
                float2 k=Hash2(id+3.1);float turn=k.x*6.28318;
                float glow=pow(.5+.5*cos(dot(h,float2(cos(turn),sin(turn)))*7.5+k.y*6.28318),5);
                float seam=smoothstep(.0,.10,sqrt(next)-sqrt(best));
                // A slope inside the facet: it shines at one side, like cut glass, instead of being one flat patch.
                float slope=saturate(.5+1.1*dot(away,float2(cos(turn),sin(turn))));
                return Rainbow(k.y+dot(h,float2(.9,.7))+slope*.12)*glow*slope*slope*(.7+.3*seam);
            }
            // Star-shaped glints; each one answers to its own direction of light.
            float3 Glints(float2 p,float2 h,float clock)
            {
                float3 sum=0;
                [unroll]for(int layer=0;layer<2;layer++)
                {
                    float2 q=p*(layer?17:10)+layer*7.3;float2 cell=floor(q),r=Hash2(cell+layer*31),r2=Hash2(cell+layer*57+9);
                    float2 d=frac(q)-(.25+.5*r);
                    float2 want=(r2-.5)*2.6+.16*float2(sin(clock*.9+r.x*40),cos(clock*.7+r.y*40));
                    float hit=exp(-dot(h-want,h-want)*9)*step(.45,Hash(cell+layer*5+77));
                    float star=max(exp(-dot(d,d)*260),.8*exp(-abs(d.x)*34)*exp(-d.y*d.y*3400)+.8*exp(-abs(d.y)*34)*exp(-d.x*d.x*3400));
                    sum+=lerp(1,Rainbow(r.x),.45)*star*hit*(layer?.7:1.25);
                }
                return sum;
            }
            half4 Frag(Output i):SV_Target
            {
                float3 eye=normalize(_Eye.xyz-i.at),lamp=normalize(_Lamp.xyz),n=normalize(i.normal);
                float3 halfway=normalize(eye+lamp);
                float side=_Look.z,foil=_Look.y,clock=_Look.x;
                if(side>1.5)
                {
                    clip(dot(n,eye));
                    float lit=.26+.74*saturate(dot(n,lamp)),shine=pow(saturate(dot(n,halfway)),26);
                    float across=i.at.z/_Card.z;
                    float layers=.86+.14*sin(across*5);
                    float bevel=smoothstep(1,.72,abs(across));
                    float3 metal=_Metal.rgb*lit*layers*(.55+.45*bevel);
                    float run=dot(n.xy,float2(.6,.8))+dot(eye.xy,float2(1.1,.8));
                    metal+=Rainbow(run*1.3+across*.12)*.14*foil*pow(.5+.5*sin(run*7),2);
                    return half4(saturate(metal+shine*lerp(_Metal.rgb,1,.45)*.42),1);
                }
                float3 face=SAMPLE_TEXTURE2D(_MainTex,sampler_MainTex,i.uv).rgb;
                float2 p=i.at.xy/(2*_Card.x);if(side>.5)p.x=-p.x;       // width 1, centre 0
                float2 h=eye.xy+lamp.xy;
                float luma=dot(face,float3(.30,.59,.11));
                float3 tone=face*(.80+.20*saturate(dot(n,lamp))/.72);
                float2 edge=_Card.xy-abs(i.at.xy);float rim=min(edge.x,edge.y);
                float frame=1-smoothstep(.034,.046,rim);
                float plate=1-smoothstep(-.335,-.316,p.y);                    // the strip with the name stays calm
                float3 light=0;
                if(side<.5)
                {
                    float phase=dot(p,float2(.95,.62))+dot(h,float2(1.05,.85));
                    float band=pow(.5+.5*sin(6.28318*phase*1.35),3);
                    float2 from=p-float2(0,.10);float far=length(from);
                    float2 dir=from/max(far,1e-3);float reach=length(h);
                    float ray=pow(abs(dot(dir,h/max(reach,1e-3))),20)*smoothstep(.02,.16,far)*smoothstep(.05,.30,reach);
                    float open=(1-frame)*(1-plate);
                    float keep=lerp(1,.42,smoothstep(.16,.55,luma));     // full on the background, light on the drawn object
                    light+=Rainbow(phase*1.15+p.y*.35)*band*.24*open*keep;
                    light+=Ice(p*8.5,h)*.27*open*keep;
                    light+=Rainbow(far*2.1-reach*1.3)*ray*.20*open*keep;
                    light+=Glints(p,h,clock)*open*.80;
                    light+=Rainbow(phase*.9)*band*.10*plate*(1-frame);
                }
                else light+=Rainbow(dot(p,float2(.7,.5))+dot(h,float2(-.8,.7)))*pow(.5+.5*sin(6.28318*(dot(p,float2(.7,.5))+dot(h,float2(-.8,.7)))),4)*.085*(1-frame);
                // The metal frame catches a travelling highlight, the lacquer a broad soft glare.
                float glint=pow(.5+.5*sin(6.28318*(dot(p,float2(.55,-.75))*.8+dot(h,float2(1.2,-1.0)))),8);
                light+=(.35+.65*Rainbow(dot(h,float2(.8,.9))+p.x*.4))*glint*frame*luma*1.05;
                light*=foil;
                float shine=saturate(dot(n,halfway));
                light+=float3(1,.97,.92)*(pow(shine,90)*.34+pow(shine,14)*.05);
                float3 seen=tone+light*(1-tone*.72);
                seen+=_Metal.rgb*smoothstep(.007,.001,rim)*.45;
                return half4(saturate(seen),1);
            }
            ENDHLSL
        }

        Pass    // 1: a dim aura and floating specks behind the card
        {
            Name "Aura"
            Blend One OneMinusSrcAlpha
            ZWrite Off ZTest Always Cull Off
            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex Vert
            #pragma fragment Frag
            struct Input{float4 at:POSITION;};
            struct Output{float4 positionCS:SV_POSITION;float2 at:TEXCOORD0;};
            Output Vert(Input v){Output o;o.positionCS=float4(v.at.xy,.5,1);o.at=v.at.xy;return o;}
            half4 Frag(Output i):SV_Target
            {
                float2 p=i.at;float clock=_Look.x;
                float inside=length(p*float2(1.06,.94));
                float turn=atan2(p.y,p.x);
                float soft=pow(saturate(1-inside),1.7);
                float wave=.80+.20*sin(turn*3+clock*.5+sin(turn*2-clock*.33)*1.4);
                float3 hue=lerp(_Tint.rgb,Rainbow(turn*.159+dot(_Lamp.xy,float2(.5,.5))+clock*.03),.22);
                float3 sum=hue*soft*wave*.44;
                [unroll]for(int k=0;k<16;k++)
                {
                    float2 r=Hash2(float2(k,3.7)),r2=Hash2(float2(k,9.1));
                    float life=frac(clock*(.05+.06*r2.x)+r.x);
                    float a=r.y*6.28318+clock*(.10+.12*r2.y)*(k%2?1:-1);
                    float2 at=float2(cos(a),sin(a))*float2(.52+.34*r2.x,.60+.30*r2.y);at.y+=(life-.5)*.42;
                    float2 d=p-at;float size=.0045+.0075*r2.y;
                    float dotted=exp(-dot(d,d)/(size*size)),halo=.16*exp(-dot(d,d)/(size*size*16));
                    sum+=lerp(_Tint.rgb,1,.55)*(dotted+halo)*sin(life*3.14159)*(.55+.45*sin(clock*1.6+k*1.7))*.70;
                }
                sum*=_Stage.w*smoothstep(1,.86,max(abs(p.x),abs(p.y)));
                float a=saturate(max(sum.r,max(sum.g,sum.b)));
                return half4(sum,a*.35);
            }
            ENDHLSL
        }

        Pass    // 2: the finished picture goes onto the interface
        {
            Name "Show"
            Blend One OneMinusSrcAlpha
            ZWrite Off ZTest Always Cull Off
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            struct Input{float4 at:POSITION;half4 color:COLOR;float2 uv:TEXCOORD0;};
            struct Output{float4 positionCS:SV_POSITION;half4 color:COLOR;float2 uv:TEXCOORD0;};
            Output Vert(Input v){Output o;o.positionCS=TransformObjectToHClip(v.at.xyz);o.color=v.color;o.uv=v.uv;return o;}
            half4 Frag(Output i):SV_Target{return SAMPLE_TEXTURE2D(_MainTex,sampler_MainTex,i.uv);}
            ENDHLSL
        }
    }
}
