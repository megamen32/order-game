Shader "Order/Combat Effects"
{
    // Every quad carries its own centre, size, orientation and shape, so the whole battle is one draw call
    // and turning the camera never needs a new mesh.
    SubShader
    {
        Tags{"RenderPipeline"="UniversalPipeline" "RenderType"="Transparent" "Queue"="Transparent+8"}
        Pass
        {
            Tags{"LightMode"="SRPDefaultUnlit"}
            Blend One OneMinusSrcAlpha
            ZWrite Off
            Cull Off
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            struct Input
            {
                float4 centre:POSITION;
                half4 color:COLOR;
                float4 shape:TEXCOORD0;     // corner xy, shape, parameter
                float4 size:TEXCOORD1;      // half size xy, orientation, angle
                float4 axis:TEXCOORD2;      // direction xyz, additive share
            };
            struct Output
            {
                float4 positionCS:SV_POSITION;
                half4 color:COLOR;
                float4 shape:TEXCOORD0;
                float add:TEXCOORD1;
                float2 more:TEXCOORD3;      // extra parameters of a shape
                float4 table:TEXCOORD2;     // where the point is, and how softly it may touch the table
            };
            Output Vert(Input v)
            {
                Output o;
                float s=sin(v.size.w),c=cos(v.size.w);
                float2 corner=v.shape.xy*v.size.xy;
                float2 turned=float2(corner.x*c-corner.y*s,corner.x*s+corner.y*c);
                float3 world=TransformObjectToWorld(v.centre.xyz);
                float way=v.size.z,time=_Time.y,step=way<.5?v.axis.x:0;
                o.color=v.color;o.shape=v.shape;o.add=v.axis.w;o.more=way<.5?v.axis.yz:0;o.table=float4(0,9,0,0);
                // The fire and the candles are painted on the wall, and from behind the wall is not drawn.
                bool behind=way>3.5&&(unity_OrthoParams.w>.5?UNITY_MATRIX_V[2].z>=0:GetCameraPositionWS().z>=world.z);
                // Ways 3 to 5 belong to the hall: a drifting speck, a flame on the wall and a rising ember.
                if(way>4.5)
                {
                    float k=frac(time*(.14+.12*v.axis.y)+v.axis.x);
                    world+=float3(sin(k*7+v.axis.x*20)*.16,k*1.5,0);o.color.a*=sin(k*3.1416);way=0;
                }
                else if(way>2.5&&way<3.5)
                {
                    float s=v.axis.x*6.2832;
                    world+=float3(sin(time*.23+s)*.55,sin(time*.31+s*1.9)*.35,cos(time*.19+s*2.7)*.45);
                    o.color.a*=.60+.40*sin(time*.7+s*5);way=0;
                }
                if(way<.5)
                {
                    float3 view=TransformWorldToView(world);
                    view.xy+=turned;
                    // Large rings, stars and flashes step towards the eye, so the table does not cut them;
                    // whatever surrounds an object steps past it instead of running through it.
                    bool open=v.shape.z>.5&&v.shape.z<1.5||v.shape.z>2.5&&v.shape.z<3.5||v.shape.z>15.5;
                    float pull=max(step,max(0,v.size.y-(open?.5:1.2))*1.75);
                    float3 here=world+UNITY_MATRIX_V[0].xyz*turned.x+UNITY_MATRIX_V[1].xyz*turned.y+UNITY_MATRIX_V[2].xyz*pull;
                    // Smoke and glow melt into the table top instead of ending in a straight line.
                    o.table=float4(here,open||v.shape.z>7.5?0:clamp(v.size.y*.55,.03,.32));
                    if(unity_OrthoParams.w>.5)view.z+=pull;else view*=1-pull/max(-view.z,pull+.5);
                    o.positionCS=TransformWViewToHClip(view);
                }
                else if(way>3.5)
                {
                    o.positionCS=TransformWorldToHClip(world+float3(turned,0));o.shape.w+=time*v.axis.x;
                }
                else if(way<1.5)
                {
                    float3 here=world+float3(turned.x,0,turned.y);
                    o.positionCS=TransformWorldToHClip(here);
                    // A mark that lies on the table must not hang over its edge.
                    if((v.shape.z<.5||v.shape.z>16.5)&&world.y>-.1)o.table=float4(here,-1);
                }
                else
                {
                    float3 view=TransformWorldToView(world);
                    float2 along=mul((float3x3)UNITY_MATRIX_V,v.axis.xyz).xy;
                    float reach=length(along);
                    along=reach>1e-4?along/reach:float2(1,0);
                    view.xy+=along*corner.x*max(reach,.22)+float2(-along.y,along.x)*corner.y;
                    o.positionCS=TransformWViewToHClip(view);
                }
                if(behind)o.positionCS=float4(3,3,.5,1);
                return o;
            }
            float Hash(float2 p){p=frac(p*float2(127.13,311.71));p+=dot(p,p+34.53);return frac(p.x*p.y);}
            float Noise(float2 p)
            {
                float2 i=floor(p),f=frac(p);f=f*f*(3-2*f);
                return lerp(lerp(Hash(i),Hash(i+float2(1,0)),f.x),lerp(Hash(i+float2(0,1)),Hash(i+1),f.x),f.y);
            }
            half4 Frag(Output i):SV_Target
            {
                float2 p=i.shape.xy;float d=length(p),kind=i.shape.z,k=i.shape.w,a;
                if(kind<.5){a=saturate(1-d);a*=a;}
                else if(kind<1.5)
                {
                    // A pressure wave: an uneven bright front with torn light dragged behind it.
                    float2 dir=p/max(d,1e-3);
                    float n=Noise(dir*2.3+7.1)*.6+Noise(dir*6.1-i.color.a*2.5+3.7)*.4,torn=Noise(dir*13+1.3);
                    float w=max(k,.015)*(.45+1.1*n),front=1-max(k,.015)*2.4,e=(d-front)/w;
                    a=exp(-e*e)*(.30+1.05*n)+saturate((d-.35)/.6)*step(d,front)*(.05+.42*torn*torn*torn+.10*n)*saturate(1-(front-d)*1.5);
                }
                else if(kind<2.5)
                {
                    float t=saturate(p.x*.5+.5);
                    a=saturate(1-abs(p.y)/max(.04,t));a=a*a*t;
                }
                else if(kind<3.5)
                {
                    float rays=pow(abs(cos(atan2(p.y,p.x)*k*.5)),18);
                    a=saturate(1-d);a=a*a*(rays+saturate(1-d*2.6)*1.6);
                }
                else if(kind<4.5)
                {
                    float n=Noise(p*2.1+k)*.62+Noise(p*4.7+k*1.9)*.38;
                    a=smoothstep(1,.10,d+(n-.5)*.85);a*=.75+.25*n;
                    i.color.rgb*=.66+.55*saturate(n*.7+p.y*.38+.1);
                }
                else if(kind<5.5)
                {
                    float turn=atan2(p.y,p.x)*.1591549;
                    float cell=abs(frac(turn*10+k)-.5),cell2=abs(frac(turn*24-k*.7)-.5);
                    float outer=exp(-pow((d-.88)/.030,2)),inner=exp(-pow((d-.64)/.022,2));
                    float marks=smoothstep(.20,.13,cell)*smoothstep(.11,.03,abs(d-.76));
                    float teeth=smoothstep(.16,.08,cell2)*smoothstep(.03,.008,abs(d-.945));
                    a=max(max(outer,inner*.8),max(marks*.9,teeth*.7));
                }
                else if(kind<6.5)
                {
                    float angle=atan2(p.y,p.x);
                    float rim=smoothstep(.45,.93,d)*smoothstep(1,.955,d);
                    float sweep=.45+.55*pow(.5+.5*sin(angle*2+k),3);
                    a=rim*rim*sweep+.05*step(d,.96);
                }
                else if(kind<7.5)
                {
                    float up=p.y*.5+.5;
                    float bend=(Noise(float2(up*2.6-k*2.2,k*.31))-.5)*.9*up;
                    float width=lerp(.62,.05,up)*smoothstep(-.02,.16,up);
                    a=smoothstep(width,width*.25,abs(p.x-bend))*smoothstep(1,.55,up);
                }
                else if(kind<8.5)
                {
                    // A chip: an uneven splinter with a light and a dark half.
                    float2 q=abs(p);float bite=(Noise(p*3.1+k*7.3)-.5)*.42;
                    a=smoothstep(1,.90,max(q.x,q.y*1.05)+bite*step(.3,d)+.12);
                    i.color.rgb*=(p.x*.6+p.y>.12*sin(k*9)?1.25:.62);
                }
                else if(kind<9.5)
                {
                    // A blaze around an object of radius one: tongues tear off upwards, the hottest part stays at the surface.
                    float2 q=float2(p.x*1.75,p.y*2.55+.75);
                    q.x+=(Noise(float2(q.x*1.7+9,q.y*1.5-k*3.9))-.5)*.62*saturate(q.y*.6+.25);
                    float up=q.y,far=up<0?length(q):length(float2(q.x*(1+.20*up),up*.46));
                    float n=Noise(float2(q.x*1.5+k*.6,up*1.05-k*3.3))*.52+Noise(float2(q.x*3.4-k*.5,up*2.2-k*5.9)+17)*.31+Noise(float2(q.x*7.3,up*4.4-k*8.8)+5)*.17;
                    float heat=1.20-far+(n-.5)*2.15*saturate(.30+up*.55);
                    // Below, separate tongues lick around the object instead of a round pan of light.
                    heat-=smoothstep(.10,-.95,up)*(.20+1.9*Noise(float2(q.x*3.1,k*2.3+up)));
                    // In front of the object the fire only licks it, so the object stays readable.
                    heat-=i.more.x*smoothstep(1.05,.30,far)*smoothstep(-1.0,.35,up)*.95;
                    a=smoothstep(.04,.30,heat)*smoothstep(1,.80,abs(p.x))*smoothstep(1,.78,p.y);
                    // The tips are dark red, the heart yellow, and thin bright threads run up through the tongues.
                    float hot=heat-up*.13+.10*abs(Noise(float2(q.x*6.5,up*3.1-k*7.4))*2-1);
                    half3 fire=lerp(half3(.42,.030,.006),half3(1,.27,.030),smoothstep(.03,.34,hot));
                    fire=lerp(fire,half3(1,.63,.15),smoothstep(.32,.72,hot));
                    i.color.rgb*=lerp(fire,half3(1,.90,.58),smoothstep(.72,1.15,hot));
                }
                else if(kind>16.5)
                {
                    // Hoarfrost on the table: feathers of ice that grow outwards and thin out.
                    float turn=atan2(p.y,p.x),q=Noise(p*3.7+k*9)*.55+Noise(p*8.3+k*5)*.45;
                    float vein=1-abs(sin(turn*8+q*4.5+k*7))*1.0,twig=1-abs(sin(turn*21+d*13+q*6)),grain=Noise(p*26);
                    float grown=smoothstep(1,.25,d+(q-.5)*.75);
                    a=grown*(.14+.42*pow(saturate(vein),5)+.34*pow(saturate(twig),4)*smoothstep(.15,.6,d)+.20*grain*grain+step(.93,Hash(floor(p*40)+k))*.5*grain);
                    i.color.rgb=lerp(i.color.rgb,half3(1,1,1),saturate(vein*vein*.5+grain*.2));
                }
                else if(kind<10.5)
                {
                    // Ice on a ball: broken flat faces with white cracks.
                    float z=sqrt(saturate(1-d*d));
                    float2 q=p/(1+z)*5.2+k*7.13,cell=floor(q),f=frac(q),id=0;
                    float f1=9,f2=9;
                    [unroll] for(int y=-1;y<=1;y++)[unroll] for(int x=-1;x<=1;x++)
                    {
                        float2 g=float2(x,y),h=float2(Hash(cell+g),Hash(cell+g+37.7)),r=g+h-f;
                        float e=dot(r,r);
                        if(e<f1){f2=f1;f1=e;id=cell+g;}else f2=min(f2,e);
                    }
                    float face=Hash(id+3.3),gap=sqrt(f2)-sqrt(f1),crack=smoothstep(.10,.015,gap);
                    float edge=1,rim=smoothstep(.35,.95,d);
                    float flash=pow(.5+.5*sin(face*43+i.more.x*2.6),14);
                    a=((.05+.24*face)*(.30+.70*rim)+crack*(.12+.62*rim)+rim*rim*.30+flash*.28)*smoothstep(edge,edge-.03,d);
                    i.color.rgb=lerp(i.color.rgb*(.55+.75*face),half3(1,1,1),saturate(crack*.55+flash*.7));
                }
                else if(kind<11.5)
                {
                    // A shield of six-sided plates; a wave of light runs over it.
                    float z=sqrt(saturate(1-d*d));
                    float2 q=p/(1+z)*4.9,s=float2(1,1.7320508);
                    float4 c=floor(float4(q,q-float2(.5,1))/s.xyxy)+.5,h=float4(q-c.xy*s,q-(c.zw+.5)*s);
                    bool first=dot(h.xy,h.xy)<dot(h.zw,h.zw);
                    float2 g=abs(first?h.xy:h.zw),id=first?c.xy:c.zw+7.5;
                    float e=max(dot(g,s*.5),g.x),seam=smoothstep(.40,.485,e);
                    float2 spin=float2(cos(k*.9),sin(k*.9));
                    float wave=pow(saturate(.5+.5*sin(dot(p,spin)*3.4-k*3.1)),7),rim=smoothstep(.55,.97,d);
                    float lit=pow(Hash(id+floor(k*1.3)),9);
                    a=seam*(.09+.26*rim+.55*wave)+rim*rim*(.22+.30*wave)+(lit*.30+wave*.09)*(1-seam);
                    a*=smoothstep(1,.975,d);
                    i.color.rgb=lerp(i.color.rgb,half3(1,1,1),seam*wave*.6);
                }
                else if(kind<12.5)
                {
                    // An ice spike: three long faces, the light one to the left.
                    float w=p.y>.30?1-(p.y-.30)/.70:lerp(.70,1,(p.y+1)/1.30),x=(p.x+(k-.5)*.25*(p.y+1))/max(w,.001);
                    float soft=max(fwidth(x),.02),split=-.18+k*.40;
                    a=smoothstep(1,1-soft*1.6,abs(x))*smoothstep(1,.97,p.y);
                    float face=x<split?.98:.46,seam=smoothstep(.07,.01,abs(x-split));
                    i.color.rgb=i.color.rgb*(face+.22*p.y)+seam*.35+smoothstep(.80,.97,abs(x))*.22;
                    a*=.90;
                }
                else if(kind<13.5)
                {
                    // A drop of liquid: dark heart, bright rim, a spark of candle light.
                    a=smoothstep(1,.80,d);
                    float2 spot=p-float2(-.30,.36);
                    i.color.rgb=i.color.rgb*(.62+.55*smoothstep(.25,1,d))+exp(-dot(spot,spot)*16)*1.15;
                }
                else if(kind<14.5)
                {
                    // A whirl: arms of light wound around the point that pulls.
                    float turn=atan2(p.y,p.x),arms=sin(turn*3+log(d+.04)*5.2+k);
                    float n=Noise(p*3.1+k*.35);
                    a=smoothstep(.05,1,arms+(n-.5)*.9)*smoothstep(1,.35,d)*smoothstep(.02,.22,d)*.85+exp(-d*d*42);
                }
                else if(kind<15.5)
                {
                    // A chain along the quad: k links, every other one seen from its edge.
                    float u=(p.x*.5+.5)*max(k,1),odd=fmod(floor(u),2),f=frac(u)*2-1;
                    float loop=length(float2(f*.86,p.y*.92)),ring=smoothstep(.26,.16,abs(loop-.70)),bar=smoothstep(.30,.20,abs(p.y))*smoothstep(1.02,.94,abs(f));
                    a=odd>.5?bar:ring;
                    i.color.rgb*=.50+.75*saturate(p.y*.55+.5)+exp(-pow((p.y-.45)/.16,2))*.45;
                }
                else
                {
                    // A burst: uneven rays from a white heart.
                    float2 dir=p/max(d,1e-3);
                    float spike=pow(saturate(Noise(dir*4.3+k*3.1)*.62+Noise(dir*11.7+k)*.55),3.2);
                    a=saturate(1-d/(.16+1.05*spike));a=a*a*.85+exp(-d*d*60)*1.1;
                }
                if(abs(i.table.w)>.001)
                {
                    float2 over=float2(8,3)-abs(i.table.xz-float2(0,.6));
                    float inside=smoothstep(-.03,.06,min(over.x,over.y));
                    a*=i.table.w<0?inside:lerp(1,smoothstep(0,i.table.w,i.table.y),inside);
                }
                a=saturate(a)*i.color.a;
                return half4(i.color.rgb*a,a*(1-i.add));
            }
            ENDHLSL
        }
    }
}
