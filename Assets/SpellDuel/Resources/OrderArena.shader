Shader "Order/URP Arena"
{
    Properties
    {
        _BaseColor ("Body color", Color) = (1, 1, 1, 1)
        _Metal ("Metal", Range(0, 1)) = 0.15
        _Glow ("Glow", Range(0, 1)) = 0
        _Deck ("Oak grain", Range(0, 1)) = 0
        _Stone ("Limestone grain", Range(0, 1)) = 0
        _Marble ("Matte veined stone", Range(0, 1)) = 0
        _WoodBlock ("Carved wooden piece", Range(0, 1)) = 0
        _WoodDimensions ("Wood grain physical dimensions", Vector) = (.84,.84,.84,0)
        _WoodSeed ("Wood piece variation", Float) = 0
        _TeamInk ("Team tint", Color) = (.4,.2,.1,1)
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="Opaque" "Queue"="Geometry" }
        Pass
        {
            Name "Arena"
            Tags { "LightMode"="UniversalForwardOnly" }
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_fragment _ _ADDITIONAL_LIGHTS
            #pragma multi_compile_fragment _ _CLUSTER_LIGHT_LOOP
            #pragma multi_compile_fragment _ _ADDITIONAL_LIGHT_SHADOWS
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            CBUFFER_START(UnityPerMaterial)
                half4 _BaseColor;
                half _Metal, _Glow, _Deck, _Marble, _Stone, _WoodBlock;
                half4 _TeamInk;
                float4 _WoodDimensions;
                float _WoodSeed;
            CBUFFER_END
            struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; };
            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                half3 normalWS : TEXCOORD1;
                float3 positionOS : TEXCOORD2;
                half3 normalOS : TEXCOORD3;
            };
            Varyings Vert(Attributes v)
            {
                Varyings o;
                o.positionWS = TransformObjectToWorld(v.positionOS.xyz);
                o.positionCS = TransformWorldToHClip(o.positionWS);
                o.normalWS = TransformObjectToWorldNormal(v.normalOS);
                o.positionOS = v.positionOS.xyz;
                o.normalOS=v.normalOS;
                return o;
            }
            float WoodHash(float3 p)
            {
                p=frac(p*.1031);p+=dot(p,p.yzx+33.33);
                return frac((p.x+p.y)*p.z);
            }
            float WoodNoise(float3 p)
            {
                float3 c=floor(p),f=frac(p);f=f*f*(3-2*f);
                float a=lerp(WoodHash(c),WoodHash(c+float3(1,0,0)),f.x);
                float b=lerp(WoodHash(c+float3(0,1,0)),WoodHash(c+float3(1,1,0)),f.x);
                float d=lerp(WoodHash(c+float3(0,0,1)),WoodHash(c+float3(1,0,1)),f.x);
                float e=lerp(WoodHash(c+float3(0,1,1)),WoodHash(c+1),f.x);
                return lerp(lerp(a,b,f.y),lerp(d,e,f.y),f.z);
            }
            half WoodGrain(float3 meters)
            {
                // Fibers follow local X. One solid, metric field spans every face:
                // compression changes the sample volume, not a separate UV stretch.
                float3 w=meters+float3(_WoodSeed*.19,_WoodSeed*.33,_WoodSeed*.11);
                float2 section=w.yz+float2(.65,.43);
                float radius=length(section);
                float bend=WoodNoise(w*float3(1.6,7,7))-.5;
                float band=radius*33+2.9*bend+WoodNoise(w*float3(.7,2.5,2.5))*2.1;
                float ring=frac(band);
                float latewood=smoothstep(.62,.92,ring)*(1-smoothstep(.94,1,ring));
                float fibers=WoodNoise(w*float3(3.2,102,102));
                float flecks=WoodNoise(w*float3(17,205,205));
                float pores=smoothstep(.72,.94,fibers)*(.35+.65*flecks);
                float baseTone=WoodNoise(w*float3(1.5,13,13));
                float antiAlias=1-smoothstep(.2,1.2,fwidth(band));
                return saturate(.92+.16*(baseTone-.5)-.105*latewood*antiAlias+.11*(fibers-.5)-.055*pores);
            }
            float _OrderAmbient;
            half4 Frag(Varyings i) : SV_Target
            {
                Light sun = GetMainLight();
                half3 n = normalize(i.normalWS);
                half3 view = GetWorldSpaceNormalizeViewDir(i.positionWS);
                half3 h = normalize(sun.direction + view);
                half diffuse = saturate(dot(n, sun.direction));
                half edge = pow(1 - saturate(dot(view, n)), 2.2h);
                half sheen = pow(saturate(dot(n, h)), lerp(16, 65, _Metal)) * _Metal;
                float2 position = i.positionWS.xz;
                float course = (position.y + 3.0) / .76;
                float plank = floor(course);
                float plankTint = frac(sin(plank * 37.41) * 114.31);
                float phase = position.y + sin(position.x * .91 + plank * 1.87) * .072 +
                    sin(position.x * 2.7 + position.y * 2.4) * .013;
                float fiber = sin(phase * 113 + sin(position.x * 2.1 + plank) * .91);
                float fine = sin(phase * 299 + sin(position.x * 4.7) * 2.0);
                float join = 1 - smoothstep(.015, .048, min(frac(course), 1 - frac(course)));
                float wood = (.74 + plankTint * .24 + fiber * .067 + fine * .025) * (1 - join * .56);
                half3 shaded = _BaseColor.rgb * (_OrderAmbient + .50h * sun.color * diffuse);
                shaded *= lerp(1, wood, _Deck);
                float2 gritPick = i.positionWS.xz + i.positionWS.y * float2(.63, .93);
                float grain = frac(sin(dot(floor(gritPick * 91 + .5), float2(87.3, 31.7))) * 43758.54);
                half mineral = .83h + .11h * grain + .075h * sin(gritPick.x * 6 + sin(gritPick.y * 4));
                shaded *= lerp(1, mineral, _Stone);
                float3 p = i.positionOS;
                // Three-dimensional, object-space veins: natural winding mineral seams
                // rather than a graphic stripe or spots. They remain attached during spin.
                float3 warp = float3(sin(p.y * 8.3 + p.z * 5.2),
                    sin(p.z * 9.1 + p.x * 4.7), sin(p.x * 7.2 - p.y * 6.1));
                float marbleField = dot(p + .075 * warp, float3(6.7, 4.1, -3.4)) +
                    .52 * sin(p.x * 16.7 + p.y * 9.3 + sin(p.z * 10.1));
                float pale = sin(marbleField * 1.65);
                float seam = 1 - smoothstep(.042, .17, abs(pale));
                float cloud = sin(p.x * 5.3 + p.y * 7.7 + sin(p.z * 6.2));
                half stoneFinish = .96h + .055h * cloud + .04h * pale - .16h * seam;
                // Natural irregular growth bands and pores in physical local space.
                half woodFinish=1;
                if(_WoodBlock>.5h)
                {
                    float3 m=p*_WoodDimensions.xyz;
                    float y=_WoodDimensions.y*.5;
                    // Artistic cut: every flat face looks like the preferred
                    // top grain; all sample in actual metres, never stretched UV.
                    // A soft triplanar weight only matters on bevels.
                    float3 w=pow(abs(normalize(i.normalOS)),4);
                    w/=max(.001,w.x+w.y+w.z);
                    if(w.y>.999)woodFinish=WoodGrain(float3(m.x,y,m.z));
                    else if(w.x>.999)woodFinish=WoodGrain(float3(m.z,y,m.y));
                    else if(w.z>.999)woodFinish=WoodGrain(float3(m.x,y,m.y));
                    else
                    {
                        woodFinish=0;
                        if(w.x>.001)woodFinish+=w.x*WoodGrain(float3(m.z,y,m.y));
                        if(w.y>.001)woodFinish+=w.y*WoodGrain(float3(m.x,y,m.z));
                        if(w.z>.001)woodFinish+=w.z*WoodGrain(float3(m.x,y,m.y));
                    }
                }
                shaded *= woodFinish;
                shaded = lerp(shaded, _TeamInk.rgb * .58h, _WoodBlock * edge * .19h);
                shaded *= lerp(1, stoneFinish, _Marble);
                shaded = lerp(shaded, _TeamInk.rgb * .62h, _Marble * edge * .12h);
                shaded += half3(.65h, .42h, .23h) * edge * .035h;
                #if defined(_ADDITIONAL_LIGHTS)
                InputData inputData = (InputData)0;
                inputData.positionWS = i.positionWS;
                inputData.normalizedScreenSpaceUV = GetNormalizedScreenSpaceUV(i.positionCS);
                uint lightCount = GetAdditionalLightsCount();
                LIGHT_LOOP_BEGIN(lightCount)
                    Light candle = GetAdditionalLight(lightIndex, i.positionWS, half4(1,1,1,1), true);
                    half lit = saturate(dot(n, candle.direction)) * candle.distanceAttenuation * candle.shadowAttenuation;
                    shaded += _BaseColor.rgb * candle.color * lit * .92h * woodFinish;
                LIGHT_LOOP_END
                #endif
                shaded += sheen * sun.color * .35h + _BaseColor.rgb * _Glow * 1.4h;
                return half4(shaded, 1);
            }
            ENDHLSL
        }
        // Opaque geometry casts only when a real candle light explicitly
        // enables shadows. No shadow pass is submitted for lights set to None.
        Pass
        {
            Name "ShadowCaster"
            Tags { "LightMode"="ShadowCaster" }
            ZWrite On
            ZTest LEqual
            ColorMask 0
            Cull Back
            HLSLPROGRAM
            #pragma vertex ShadowVert
            #pragma fragment ShadowFrag
            #pragma multi_compile_vertex _ _CASTING_PUNCTUAL_LIGHT_SHADOW
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Shadows.hlsl"
            float3 _LightDirection;
            float3 _LightPosition;
            struct ShadowInput { float4 positionOS:POSITION; float3 normalOS:NORMAL; };
            struct ShadowOutput { float4 positionCS:SV_POSITION; };
            ShadowOutput ShadowVert(ShadowInput input)
            {
                ShadowOutput output;
                float3 positionWS=TransformObjectToWorld(input.positionOS.xyz);
                float3 normalWS=TransformObjectToWorldNormal(input.normalOS);
                #if _CASTING_PUNCTUAL_LIGHT_SHADOW
                    float3 lightDirectionWS=normalize(_LightPosition-positionWS);
                #else
                    float3 lightDirectionWS=_LightDirection;
                #endif
                output.positionCS=ApplyShadowClamping(TransformWorldToHClip(ApplyShadowBias(positionWS,normalWS,lightDirectionWS)));
                return output;
            }
            half4 ShadowFrag(ShadowOutput input):SV_Target { return 0; }
            ENDHLSL
        }
    }
}
