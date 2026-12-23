Shader "Order/Parameter Gizmo"
{
    Properties
    {
        _BaseColor ("Axis", Color) = (1,1,1,1)
        _Glow ("Selected intensity", Range(0,1)) = .45
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="Transparent" "Queue"="Overlay+10" }
        Pass
        {
            Tags { "LightMode"="SRPDefaultUnlit" }
            ZWrite Off
            ZTest Always
            Cull Off
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            CBUFFER_START(UnityPerMaterial)
                half4 _BaseColor;
                half _Glow;
            CBUFFER_END
            struct Input { float4 positionOS : POSITION; };
            struct Output { float4 positionCS : SV_POSITION; };
            Output Vert(Input v) { Output o; o.positionCS=TransformObjectToHClip(v.positionOS.xyz); return o; }
            half4 Frag(Output i) : SV_Target { return half4(saturate(_BaseColor.rgb*(.85h+.3h*_Glow)),1); }
            ENDHLSL
        }
    }
}
