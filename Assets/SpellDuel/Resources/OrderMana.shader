Shader "Order/URP Mana Volume"
{
    Properties
    {
        _BaseColor ("Mana color", Color) = (0.25, 0.8, 1, 0.9)
        _Tilt ("Slope XZ / speed tint", Vector) = (0, 0, 0, 0)
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "Queue"="Transparent-10" "RenderType"="Transparent" }
        Pass
        {
            Tags { "LightMode"="SRPDefaultUnlit" }
            Cull Back
            ZWrite Off
            Blend SrcAlpha OneMinusSrcAlpha
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            CBUFFER_START(UnityPerMaterial)
                half4 _BaseColor;
                float4 _Tilt;
            CBUFFER_END
            struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; float2 uv : TEXCOORD0; };
            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                half3 normalWS : TEXCOORD1;
                float2 uv : TEXCOORD2;
                float height : TEXCOORD3;
                float2 plan : TEXCOORD4;
            };
            float Hash(float2 p){p=frac(p*float2(127.1,311.7)*.017);p+=dot(p,p+34.45);return frac(p.x*p.y*19.17);}
            Varyings Vert(Attributes v)
            {
                Varyings o;
                o.positionWS = TransformObjectToWorld(v.positionOS.xyz);
                o.positionCS = TransformWorldToHClip(o.positionWS);
                o.normalWS = TransformObjectToWorldNormal(v.normalOS);
                o.uv = v.uv;
                o.height = v.positionOS.y;
                o.plan = v.positionOS.xz;
                return o;
            }
            half4 Frag(Varyings i) : SV_Target
            {
                // Fully continuous speed gradient: team color, yellow, then red.
                // Smooth interpolation makes very small movement nearly invisible.
                half speed = saturate(_Tilt.z);
                half3 yellow = half3(1.0h, .82h, .08h);
                half3 tint = lerp(_BaseColor.rgb, yellow, smoothstep(0.0h, .5h, speed));
                tint = lerp(tint, half3(.88h, .085h, .035h), smoothstep(.5h, 1.0h, speed));
                half3 n = normalize(i.normalWS);
                half rim = pow(1 - saturate(dot(n, GetWorldSpaceNormalizeViewDir(i.positionWS))), 2.0h);
                half top = step(.5h, i.uv.x);
                half edge = smoothstep(.72h, 1.0h, i.uv.y) * top;
                half depth = saturate((i.height + .32h) / .34h);
                // Deep liquid is darker, a bright line runs where it touches the glass.
                half3 side = tint * (.40h + .50h * depth * depth + .10h * depth) + rim * tint * .22h;
                side += (tint * .30h + .06h) * smoothstep(.86h, .99h, depth);
                // Slow bubbles rise along the glass; each column has its own pace.
                float2 cell = float2(atan2(i.normalWS.x, i.normalWS.z) * 4.5, i.height * 26);
                float column = floor(cell.x), pace = .45 + .7 * Hash(float2(column, 3.1));
                cell.y -= _Time.y * pace + Hash(float2(column, 8.7)) * 9;
                float2 id = float2(column, floor(cell.y)), spot = frac(cell) - .5;
                float size = .14 + .20 * Hash(id + 5.3), far = length(spot - (float2(Hash(id), Hash(id + 2.9)) - .5) * .5);
                float bubble = step(.66, Hash(id + 1.7)) * smoothstep(size, size * .72, far) * (.35 + .65 * smoothstep(size * .35, size, far));
                side += (tint * .40h + .10h) * bubble * smoothstep(.02h, .16h, depth) * smoothstep(1.0h, .90h, depth);
                // The top is a shallow bowl with a quiet ripple.
                float wide = length(i.plan);
                half ripple = sin(wide * 60 - _Time.y * 2.1) * .5 + .5;
                half3 surface = saturate(tint * (.90h + .10h * ripple) + edge * tint * .34h + edge * .12h);
                return half4(lerp(side, surface, top), lerp(.69h, _BaseColor.a, top));
            }
            ENDHLSL
        }
    }
}
