Shader "Order/Mana Surface"
{
    Properties
    {
        _Color ("Mana color", Color) = (0.25, 0.8, 1, 0.9)
        _Tilt ("Slope XZ", Vector) = (0, 0, 0, 0)
    }
    SubShader
    {
        Tags { "Queue"="Transparent-10" "RenderType"="Transparent" }
        Cull Off
        ZWrite Off
        Blend SrcAlpha OneMinusSrcAlpha
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"
            fixed4 _Color;
            float4 _Tilt;
            struct Varyings { float4 position : SV_POSITION; float2 planar : TEXCOORD0; };
            Varyings vert(appdata_base input)
            {
                Varyings result;
                input.vertex.y += dot(input.vertex.xz, _Tilt.xy) * 13.0;
                result.position = UnityObjectToClipPos(input.vertex);
                result.planar = input.vertex.xz;
                return result;
            }
            fixed4 frag(Varyings input) : SV_Target
            {
                float edge = smoothstep(0.35, 0.5, length(input.planar));
                return fixed4(saturate(_Color.rgb + edge * 0.4), _Color.a);
            }
            ENDCG
        }
    }
}
