Shader "Order/Plate"
{
    // Forged plates, lacquered plates, coins, boards, brush strokes and candles of the interface.
    // Each one is painted once at its exact size into a small picture (UiPlates.cs), so nothing is stretched or repeated.
    Properties
    {
        _Box ("Width, height, margin, pixels per unit", Vector) = (120,36,8,2)
        _Look ("Kind, lit, seed, fittings", Vector) = (0,0,0,0)
        _Tint ("Colour of the body", Color) = (.17,.16,.155,1)
        _Edge ("Colour of the bare metal", Color) = (.55,.5,.44,1)
        _Flip ("Top of the picture", Float) = 1
    }
    SubShader
    {
        Tags{"RenderPipeline"="UniversalPipeline" "RenderType"="Transparent" "Queue"="Overlay"}
        Pass
        {
            Name "Plate"
            Blend One Zero
            ZWrite Off ZTest Always Cull Off
            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            CBUFFER_START(UnityPerMaterial)
                float4 _Box,_Look,_Tint,_Edge;
                float _Flip;
            CBUFFER_END
            #define IRON 0
            #define LACQUER 1
            #define COIN 2
            #define BOARD 3
            #define TRAY 4
            #define STROKE 5
            #define FIELD 6
            #define RULE 7
            #define CANDLE 8
            #define SNUFFED 9
            struct Input{float4 at:POSITION;};
            struct Output{float4 positionCS:SV_POSITION;float2 at:TEXCOORD0;};
            Output Vert(Input v)
            {
                Output o;
                o.positionCS=float4(v.at.x,v.at.y*_Flip,.5,1);
                o.at=float2(v.at.x*.5+.5,.5-.5*v.at.y)*(_Box.xy+2*_Box.z)-_Box.z;      // y runs down, like in the interface
                return o;
            }

            float Hash(float2 p){p=frac(p*float2(127.13,311.71));p+=dot(p,p+34.53);return frac(p.x*p.y);}
            float Noise(float2 p)
            {
                float2 i=floor(p),f=p-i;f=f*f*(3-2*f);
                return lerp(lerp(Hash(i),Hash(i+float2(1,0)),f.x),lerp(Hash(i+float2(0,1)),Hash(i+1),f.x),f.y);
            }
            float Fbm(float2 p)
            {
                float sum=0,part=.5;
                [unroll]for(int k=0;k<4;k++){sum+=part*Noise(p);p=float2(1.6*p.x+1.2*p.y,1.6*p.y-1.2*p.x)+7.3;part*=.5;}
                return sum;
            }
            float Line(float away,float wide){away/=wide;return exp(-away*away);}
            // Round marks of a hammer.
            float Hammer(float2 p)
            {
                float2 cell=floor(p),f=p-cell;float best=9;
                [unroll]for(int y=-1;y<=1;y++)
                [unroll]for(int x=-1;x<=1;x++)
                {
                    float2 g=float2(x,y),r=g+float2(Hash(cell+g),Hash(cell+g+17.7))-f;
                    best=min(best,dot(r,r));
                }
                return smoothstep(0,.75,sqrt(best));
            }

            float Shape(float2 p,int kind)
            {
                float2 b=_Box.xy*.5,q=p-b;float seed=_Look.z;
                float rough=kind==BOARD?1.7:kind==TRAY?1.3:kind==COIN?.45:kind==FIELD?.35:kind==LACQUER?.55:.42;
                float wave=(Fbm(p*.085+seed*13.7)-.47)*rough*2.4+(Noise(p*.52+seed*31)-.5)*rough*.7;
                float d;
                if(kind==COIN)
                {
                    float r=min(b.x,b.y);float2 e=abs(q)-(b-r);
                    d=length(max(e,0))+min(max(e.x,e.y),0)-r;
                }
                else if(kind==LACQUER)
                {
                    // Pointed ends, like a cut ribbon of tin.
                    float reach=min(b.y*.52,b.x*.34);
                    d=max((abs(q.x)-b.x+reach*abs(q.y)/b.y)*b.y/length(float2(b.y,reach)),abs(q.y)-b.y);
                }
                else
                {
                    float2 corner=sign(q);
                    float base=kind==BOARD?9:kind==TRAY?6:min(b.y*.42,7);
                    float cut=base*lerp(.55,1.25,Hash(corner*3.1+seed+.37));
                    float2 e=abs(q)-b;
                    d=max(max(e.x,e.y),(e.x+e.y+cut)*.7071);
                }
                return d+wave+rough*.5;
            }

            // The corner of a board, wrapped in a riveted piece of brass.
            float Fitting(float2 p)
            {
                float2 b=_Box.xy*.5,c=b-abs(p-b)+1.2;
                float low=min(c.x,c.y),high=max(c.x,c.y);
                float arm=max(low-6.2+.085*high,high-31);
                return min(arm,length(c-7.5)-10.5)+(Noise(p*.45)-.5)*.8;
            }

            float Height(float2 p,int kind)
            {
                float d=-Shape(p,kind),seed=_Look.z;
                if(kind==LACQUER)
                {
                    float chip=smoothstep(.66,.71,Fbm(p*.20+seed*9.1)+.27*smoothstep(4.5,0,d));
                    return 3.0*smoothstep(0,3.8,d)-1.0*Line(d-5.6,.75)-.55*chip+.10*Noise(p*float2(.35,2.6));
                }
                if(kind==COIN)
                    return 2.4*smoothstep(0,1.9,d)-1.7*smoothstep(2.7,4.6,d)+.35*Hammer(p*.19+seed*5)+.18*Noise(p*1.1);
                if(kind==FIELD) return -2.6*smoothstep(.6,3.4,d);
                if(kind==BOARD||kind==TRAY)
                {
                    float body=1.5*smoothstep(0,2.4,d)+.55*Fbm(p*.33+seed)+.22*Noise(p*1.7);
                    if(_Look.w<.5) return body;
                    float f=-Fitting(p);
                    float2 c=_Box.xy*.5-abs(p-_Box.xy*.5)+1.2;
                    return body+step(0,f)*(2.2*smoothstep(0,1.8,f)+.35*Hammer(p*.22)+2.0*smoothstep(2.9,1.2,length(c-7.5)));
                }
                return 2.7*smoothstep(0,3.0,d)+.95*Hammer(p*.105+seed*5)+.16*Fbm(p*.45+seed)+.07*Noise(p*float2(.4,3));
            }

            float3 Normal(float2 p,int kind,float power)
            {
                const float e=.4;
                float h=Height(p,kind);
                return normalize(float3((h-Height(p+float2(e,0),kind))/e*power,(h-Height(p+float2(0,e),kind))/e*power,1));
            }

            half4 Over(float3 rgb,float a,float under)
            {
                float all=a+under*(1-a);
                return half4(rgb*a/max(all,1e-4),all);
            }

            half4 Candle(float2 p,bool lit)
            {
                float k=36/_Box.y;float2 c=float2((p.x-_Box.x*.5)*k,p.y*k);float soft=.7*k/_Box.w;
                float3 rgb=0;float a=0;
                #define LAY(colour,mask) {float m=saturate(mask);rgb=lerp(rgb,colour,m/max(m+a*(1-m),1e-4));a=m+a*(1-m);}
                float glow=lit?exp(-dot((c-float2(0,9))*float2(1,.8),(c-float2(0,9))*float2(1,.8))/42)*.62:0;
                float dish=length((c-float2(0,31.2))/float2(10.5,3.1))-1;
                LAY(lerp(float3(.70,.50,.25),float3(.30,.20,.10),saturate((c.y-29)/5+.3*c.x/10)),smoothstep(soft*.35,-soft*.35,dish))
                float melt=17.2+1.2*sin(c.x*1.3+.6)+2.6*smoothstep(1.4,0,abs(c.x-3.1));
                float body=max(abs(c.x)-4.3,max(16.4+.35*abs(c.x)-c.y,c.y-31));
                float3 wax=lerp(float3(.93,.85,.70),float3(.50,.41,.32),saturate(c.x/8+.45+(c.y-17)*.018));
                if(lit) wax+=float3(.35,.17,.02)*saturate(1-(c.y-16)/8);else wax*=.62;
                LAY(wax,smoothstep(soft,-soft,body))
                LAY(float3(.10,.07,.06),smoothstep(soft,-soft,max(abs(c.x)-.45,max(13.4-c.y,c.y-17))))
                if(lit)
                {
                    float t=saturate((c.y-1.5)/13.2),wide=3.5*pow(t,.75)*sqrt(saturate(1-t*t*t))*1.35;
                    float flame=abs(c.x-.5*sin(t*4))-wide;
                    float inner=saturate(-flame/2.6);
                    LAY(lerp(float3(1,.42,.08),float3(1,.93,.62),inner),smoothstep(soft*1.6,-soft*1.2,flame)*step(1.2,c.y)*step(c.y,15.4))
                }
                else
                {
                    float way=abs(c.x-1.5*sin(c.y*.62+.8)*saturate((14-c.y)/8));
                    LAY(float3(.62,.60,.58),.34*smoothstep(1.3,0,way)*smoothstep(1,7,c.y)*smoothstep(13.6,11,c.y))
                }
                float all=a+glow*(1-a);
                return half4((rgb*a+float3(1,.56,.18)*glow*(1-a))/max(all,1e-4),all);
            }

            half4 Frag(Output i):SV_Target
            {
                int kind=(int)(_Look.x+.5);float2 p=i.at,size=_Box.xy;float seed=_Look.z,lit=_Look.y,sharp=_Box.w;
                if(kind==CANDLE||kind==SNUFFED) return Candle(p,kind==CANDLE);
                if(kind==STROKE)
                {
                    // One pull of a wide dry brush: a wet start, split bristles at the end.
                    float u=p.x/size.x,v=(p.y/size.y-.5)*2+(u-.5)*.10;
                    float hair=Fbm(float2(p.x*.016,p.y*.50)+seed*7.1),fine=Noise(float2(p.x*.05,p.y*1.7)+seed*3);
                    float side=.80+.26*(Noise(float2(p.x*.028,(v>0?3.3:9.1)+seed))-.5)-.16*smoothstep(.45,1,u);
                    float mask=smoothstep(side,side-.20,abs(v))*smoothstep(.012,.045,u-.022*fine-.012*v*v);
                    float dry=smoothstep(.30,1.02,u);
                    mask*=smoothstep(dry*.86-.16,dry*.86+.02,hair*.80+fine*.28);
                    return half4(saturate(.78+.44*hair-.10*fine).xxx,saturate(mask));
                }
                if(kind==RULE)
                {
                    float x=p.x-size.x*.5,y=p.y-size.y*.5+.5*(Noise(float2(p.x*.05,seed))-.5);
                    float along=saturate(1-pow(abs(x/(size.x*.5)),2.4));
                    float line0=smoothstep(.55/sharp+.75*along,.75*along-.55/sharp,abs(y))*along*step(7,abs(x))*(.65+.35*Noise(p*.4));
                    float stud=smoothstep(.7/sharp,-.7/sharp,abs(x)+abs(y)-3.3);
                    return half4(_Edge.rgb*(1+.35*stud*step(y,0)),saturate(line0*.75+stud)*_Edge.a);
                }

                float d=Shape(p,kind),a=saturate(.5-d*sharp);
                float cast=kind==FIELD?0:kind==BOARD?.62*smoothstep(9,-3,Shape(p-float2(0,3),kind)):.60*smoothstep(4.5,-1.5,Shape(p-float2(0,1.8),kind));
                if(kind==TRAY) cast*=.45;
                float3 lamp=normalize(float3(-.42,-.72,.62)),n=Normal(p,kind,kind==LACQUER?.55:kind==COIN?.70:.50);
                float light=saturate(dot(n,lamp)),shine=pow(saturate(dot(n,normalize(lamp+float3(0,0,1)))),30);
                float below=saturate(dot(n,normalize(float3(.25,.85,.35))))-.30;            // candle light from the table
                float down=p.y/size.y;
                float3 rgb;

                if(kind==BOARD||kind==TRAY)
                {
                    rgb=_Tint.rgb*(.74+.62*Fbm(p*.013+seed*3.1))*(.52+.78*light)*lerp(1.12,.90,down);
                    rgb+=(Noise(p*2.3)-.5)*.010;
                    rgb+=_Edge.rgb*.20*exp(d/1.1)*saturate(-n.y*2.2)*(.4+.6*Noise(p*.12+3));
                    a*=_Tint.a;
                    if(_Look.w>.5)
                    {
                        float f=Fitting(p),metal=saturate(.5-f*sharp);
                        float3 brass=_Edge.rgb*(.55+.45*Fbm(p*.4))*(.30+.95*light)+float3(1,.86,.62)*shine*.45;
                        rgb*=1-.55*smoothstep(3.5,0,f);
                        rgb=lerp(rgb,brass,metal);a=max(a,metal*saturate(.5-(d-1.6)*sharp));
                    }
                    return Over(saturate(rgb),a,cast*_Tint.a);
                }
                if(kind==FIELD)
                {
                    rgb=_Tint.rgb*(.80+.35*Fbm(p*.2+seed))*lerp(.55,1.1,smoothstep(0,7,p.y+d*0))+_Edge.rgb*.30*exp(d/.9)*saturate(n.y*3);
                    return Over(saturate(rgb+lit*float3(.05,.035,.02)),a*_Tint.a,0);
                }

                float bare=smoothstep(2.8,.2,-d)*smoothstep(.40,.74,Noise(p*.13+seed*5.3)+.26*step(n.y,-.1));
                if(kind==LACQUER)
                {
                    float chip=smoothstep(.66,.71,Fbm(p*.20+seed*9.1)+.27*smoothstep(4.5,0,-d));
                    float3 paint=_Tint.rgb*(.82+.36*Fbm(p*float2(.03,.22)+seed))*lerp(1.22,.78,down)*(.42+.78*light);
                    paint+=lerp(float3(1,.80,.62),_Tint.rgb*2,.35)*(shine*.42+.10*smoothstep(.5,.0,abs(down-.24)*3));
                    paint*=1+lit*.42;paint+=lit*float3(.10,.035,.01);
                    float gild=Line(-d-5.6,.85)*smoothstep(.30,.50,Noise(p*.17+seed*2.7));
                    paint=lerp(paint,_Edge.rgb*(.42+.75*light)+float3(1,.9,.7)*shine*.4,gild*.88);
                    float3 under=float3(.15,.12,.105)*(.5+.8*light);
                    rgb=lerp(paint,under,chip*.80);
                    rgb=lerp(rgb,_Edge.rgb*(.30+.80*light)+shine*.35,saturate(bare)*.85);
                }
                else
                {
                    float3 face=_Tint.rgb*(.76+.46*Fbm(p*.045+seed*2.2))*(.34+.98*light)*lerp(1.16,.80,down);
                    face+=float3(1,.88,.70)*shine*.16+float3(1,.50,.18)*saturate(below)*.10;
                    face+=lit*(_Tint.rgb*.55+float3(.075,.045,.018));
                    float3 metal=_Edge.rgb*(.34+.80*light)+float3(1,.92,.78)*shine*.40;
                    if(kind==COIN) bare=max(bare*.6,smoothstep(3.6,2.4,-d)*(.55+.45*Noise(p*.3+seed)));
                    rgb=lerp(face,metal*(1+lit*.45),saturate(bare)*.88);
                }
                return Over(saturate(rgb),a*_Tint.a,cast);
            }
            ENDHLSL
        }
    }
}
