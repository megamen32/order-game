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
            static const half3 Brass = half3(.80h, .56h, .24h);
            static const half3 BlueSide = half3(.20h, .62h, .95h), AmberSide = half3(1.0h, .58h, .16h);
            half Cover(float d) { return saturate(.5 - d / max(fwidth(d), 1e-5)); }
            // The same corner plates, frame and rune as on the card picture, measured in metres,
            // so a compressed or grown cube keeps even plates.
            void CubeOrnament(float3 metres, float3 normalOS, inout half3 albedo, inout half finish, inout half polish)
            {
                float3 dims = _WoodDimensions.xyz, a = abs(normalOS);
                float size = min(dims.x, min(dims.y, dims.z));
                float2 uv, reach;
                if (a.x >= a.y && a.x >= a.z) { uv = metres.zy; reach = dims.zy; }
                else if (a.y >= a.z) { uv = metres.xz; reach = dims.xz; }
                else { uv = metres.xy; reach = dims.xy; }
                float2 gap = (reach * .5 - abs(uv)) / size, at = uv / size;
                float r = length(at);
                half frame = Cover(abs(min(gap.x, gap.y) - .085) - .008);
                half ring = Cover(abs(r - .245) - .014);
                float2 arm = float2(abs(at.x), at.y);
                half glyph = Cover(max(arm.x - .013, abs(at.y) - .165));
                glyph = max(glyph, Cover(max(abs(arm.x - (at.y - .01)) * .7071 - .013, max(-at.y + .01, at.y - .125))));
                finish *= 1 - .45h * frame;
                albedo = lerp(albedo, _TeamInk.rgb * 1.05h, max(ring, glyph) * .88h);
                finish = lerp(finish, 1.25h, max(ring, glyph));
                float corner = max(gap.x, gap.y);
                half plate = Cover(corner - .225), lip = Cover(.196 - corner) * plate;
                half rivet = Cover(length(gap - .105) - .036), seat = Cover(length(gap - .105) - .054);
                albedo = lerp(albedo, Brass * (1 - .50h * lip) * (1 - .42h * seat * (1 - rivet)) * (1 + .22h * rivet), plate);
                finish = lerp(finish, 1, plate);
                polish = max(polish, plate);
            }
            // A brass belt with four enamel seals in the colour of the owner.
            void SphereOrnament(float3 p, inout half3 albedo, inout half finish, inout half polish)
            {
                half outside = step(.46, length(p));
                float belt = abs(p.y);
                half band = Cover(belt - .046) * outside, lip = Cover(.034 - belt) * band;
                albedo = lerp(albedo, Brass * (1 - .45h * lip), band);
                finish = lerp(finish, 1, band); polish = max(polish, band);
                float2 seal = abs(p.z) > abs(p.x) ? p.xy : p.zy;
                float r = length(seal);
                half disc = Cover(r - .135) * outside, ink = Cover(r - .098) * outside;
                albedo = lerp(albedo, Brass, disc);
                albedo = lerp(albedo, _TeamInk.rgb * 1.1h, ink);
                finish = lerp(finish, 1, disc); polish = max(polish, disc * (1 - .5h * ink));
            }
            // Inlaid lines along the rim say whose half of the table it is.
            void TableInlay(float2 xz, half3 n, inout half3 shaded, half3 light)
            {
                float2 t = float2(abs(xz.x), abs(xz.y - .6));
                float rim = min(min(7.71 - t.x, 2.89 - t.y), (6.3975 - t.x * .45 - t.y * 1.2) / 1.2816);
                half lines = max(Cover(abs(rim - .235) - .021), .75h * Cover(abs(rim - .315) - .007));
                half middle = Cover(abs(xz.x) - .011) * step(.315, rim) * step(.93, length(xz - float2(0, .15)));
                half top = step(.9h, n.y);
                half3 owner = lerp(Brass, xz.x < 0 ? BlueSide : AmberSide, .72h);
                shaded = lerp(shaded, owner * (light + .10h), lines * top * .70h);
                shaded = lerp(shaded, Brass * (light + .05h), middle * top * .45h);
            }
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
                half3 fill = _OrderAmbient + .50h * sun.color * diffuse;
                half3 albedo = _BaseColor.rgb;
                half piece = saturate(_WoodBlock + _Marble), polish = 0;
                // Only the pieces themselves are lifted out of the dark; the table and the room are not.
                fill *= 1 + .75h * piece;
                half3 shaded = fill;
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
                if (_WoodBlock > .5h) CubeOrnament(p * _WoodDimensions.xyz, normalize(i.normalOS), albedo, woodFinish, polish);
                if (_Marble > .5h) SphereOrnament(p, albedo, stoneFinish, polish);
                shaded *= albedo * woodFinish;
                shaded = lerp(shaded, _TeamInk.rgb * .58h, _WoodBlock * edge * .19h);
                shaded *= lerp(1, stoneFinish, _Marble);
                shaded = lerp(shaded, _TeamInk.rgb * .62h, _Marble * edge * .12h);
                shaded += half3(.65h, .42h, .23h) * edge * .035h;
                shaded += piece * edge * lerp(_TeamInk.rgb, 1, .30h) * .20h;
                shaded += polish * pow(saturate(dot(n, h)), 26) * sun.color * .8h;
                half3 candles = 0;
                #if defined(_ADDITIONAL_LIGHTS)
                InputData inputData = (InputData)0;
                inputData.positionWS = i.positionWS;
                inputData.normalizedScreenSpaceUV = GetNormalizedScreenSpaceUV(i.positionCS);
                uint lightCount = GetAdditionalLightsCount();
                LIGHT_LOOP_BEGIN(lightCount)
                    Light candle = GetAdditionalLight(lightIndex, i.positionWS, half4(1,1,1,1), true);
                    half lit = saturate(dot(n, candle.direction)) * candle.distanceAttenuation * candle.shadowAttenuation;
                    shaded += albedo * candle.color * lit * .92h * woodFinish;
                    candles += candle.color * lit * .92h;
                    half glint = pow(saturate(dot(n, normalize(candle.direction + view))), 34);
                    shaded += polish * glint * candle.color * candle.distanceAttenuation * candle.shadowAttenuation * half3(1, .82h, .52h) * .55h;
                LIGHT_LOOP_END
                #endif
                if (_Deck > .5h) TableInlay(position, n, shaded, fill + candles);
                shaded += sheen * sun.color * .35h;
                if (piece > .5h && _Glow > .001h)
                {
                    // A heated piece chars and glows through its cracks instead of turning into a flat orange shape.
                    float3 q = p * 4.6 + .22 * sin(p.yzx * 9 + p.zxy * 5) + 3.7, cell = floor(q), f = frac(q);
                    float f1 = 9, f2 = 9, own = 0;
                    [unroll] for (int gz = -1; gz <= 1; gz++) [unroll] for (int gy = -1; gy <= 1; gy++) [unroll] for (int gx = -1; gx <= 1; gx++)
                    {
                        float3 g = float3(gx, gy, gz), c = cell + g;
                        float3 at = frac(sin(float3(dot(c, float3(12.7, 31.1, 7.4)), dot(c, float3(26.9, 18.3, 24.6)), dot(c, float3(11.3, 27.1, 12.4)))) * 4375.85);
                        float3 r = g + at - f;
                        float far = dot(r, r);
                        if (far < f1) { f2 = f1; f1 = far; own = at.x; } else f2 = min(f2, far);
                    }
                    float gap = sqrt(f2) - sqrt(f1);
                    half vein = smoothstep(.13h, .015h, gap) * (.45h + .55h * own), warm = exp(-gap * 5.5) * .9h + .22h * own;
                    shaded *= lerp(1, half3(.86h, .56h, .44h), _Glow);
                    shaded += _Glow * (half3(1, .24h, .035h) * (.16h + .30h * warm + .30h * edge) + half3(1, .60h, .18h) * vein * .95h);
                }
                else shaded += _BaseColor.rgb * _Glow * 1.4h;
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
