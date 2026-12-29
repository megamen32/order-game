Shader "Order/URP Backdrop"
{
    Properties
    {
        _BaseColor ("Floor", Color) = (.025,.044,.081,1)
        _Picture ("Rug or wall", 2D) = "black" {}
        _Wall ("Painted wall", Range(0, 1)) = 0
        _HasPicture ("Picture is loaded", Range(0, 1)) = 0
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="Opaque" "Queue"="Geometry" }
        Pass
        {
            Tags { "LightMode"="SRPDefaultUnlit" }
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            CBUFFER_START(UnityPerMaterial)
                half4 _BaseColor;
                float4 _Picture_ST;
                half _Wall, _HasPicture;
            CBUFFER_END
            TEXTURE2D(_Picture); SAMPLER(sampler_Picture);
            struct Attributes { float4 positionOS : POSITION; };
            struct Varyings { float4 positionCS : SV_POSITION; float3 world : TEXCOORD0; };
            Varyings Vert(Attributes v)
            {
                Varyings o;
                float3 p = TransformObjectToWorld(v.positionOS.xyz);
                o.positionCS = TransformWorldToHClip(p);
                o.world = p;
                return o;
            }
            half4 Frag(Varyings i) : SV_Target
            {
                const float Ground = -.8, WallZ = 7.6;
                // The same darkness the camera clears to: the hall ends in it without an edge.
                const half3 Dark = half3(.012h, .008h, .006h);
                if (_Wall > .5h)
                {
                    // Sixteen painted metres, mirrored beyond them and sinking into the dark.
                    float2 uv = float2(i.world.x / 16 + .5, saturate((i.world.y - Ground) / 4));
                    half3 stone = SAMPLE_TEXTURE2D(_Picture, sampler_Picture, uv).rgb * _HasPicture;
                    half side = smoothstep(17, 5, abs(i.world.x)), high = i.world.y - Ground;
                    half up = smoothstep(4.0, 2.2, high), seen = side * smoothstep(4.15, 3.3, high);
                    return half4(lerp(Dark, stone * _BaseColor.rgb * lerp(.10h, 1, up), seen), 1);
                }
                float2 xy = i.world.xz;
                float2 ellipse = (xy - float2(.1,.45)) / float2(10.8,7.8);
                half wash = pow(saturate(1 - dot(ellipse, ellipse)), 1.95);
                float row = floor(xy.y / 1.22);
                float2 block = float2(xy.x / 1.77 + frac(row * .5), xy.y / 1.22);
                float2 f = frac(block);
                float2 edge = min(f, 1 - f);
                half mortar = 1 - smoothstep(.007, .023, min(edge.x, edge.y));
                half stone = .77h + .26h * frac(sin(dot(floor(block), float2(14.1, 93.7))) * 113.1);
                half textureGrain = .94h + .11h * frac(sin(dot(floor(xy * 49), float2(31.3, 57.19))) * 3951.4);
                half3 colour = _BaseColor.rgb * stone * textureGrain * (1 - mortar * .48h);
                // The rug, 19 x 9 metres under the 16 x 6 table.
                float2 rug = (xy - float2(0, .6)) / float2(19, 9);
                float2 inside = .5 - abs(rug);
                half on = step(0, min(inside.x, inside.y)) * _HasPicture;
                float outside = length(max(abs(xy - float2(0, .6)) - float2(9.5, 4.5), 0));
                colour *= lerp(1, .55h, (1 - on) * _HasPicture * saturate(1 - outside * 7));
                colour = lerp(colour, SAMPLE_TEXTURE2D(_Picture, sampler_Picture, rug + .5).rgb * .20h, on);
                // Soft darkness under the table and along the wall, a warm pool in front of the fire.
                float2 away = max(abs(xy - float2(.25, .35)) - float2(7.6, 2.6), 0);
                colour *= lerp(.26h, 1, smoothstep(-.1, 1.5, length(away)));
                float gap = WallZ - xy.y;
                colour *= 1 - .45h * exp(-max(gap, 0) * 1.6);
                half fire = exp(-(xy.x * xy.x * .16 + gap * gap * .13));
                half3 light = (.16h + .83h * wash) + half3(1.5h, .72h, .26h) * fire * .30h * (1.08h + .05h * sin(_Time.y * 1.7) + .03h * sin(_Time.y * 3.1));
                half near = smoothstep(21, 9, length((xy - float2(0, .6)) * float2(.8, 1)));
                return half4(gap < 0 ? Dark : lerp(Dark, colour * light, near), 1);
            }
            ENDHLSL
        }
    }
}
