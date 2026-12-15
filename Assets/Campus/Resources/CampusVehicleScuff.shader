Shader "Campus/Vehicle Scuff"
{
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "Queue"="Transparent-10" "RenderType"="Transparent" }
        Pass
        {
            Blend SrcAlpha OneMinusSrcAlpha
            Offset -1, -1
            ZWrite Off
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            float4x4 _WorldToMark;
            struct Pixel { float4 pos : SV_POSITION; float3 mark : TEXCOORD0; };
            Pixel vert(float3 positionOS : POSITION)
            {
                Pixel o;
                float3 world = TransformObjectToWorld(positionOS);
                o.pos = TransformWorldToHClip(world);
                o.mark = mul(_WorldToMark, float4(world, 1)).xyz;
                return o;
            }
            half4 frag(Pixel i) : SV_Target
            {
                float3 p = i.mark;
                float mask = 1 - dot(p * float3(1.7, 7, 1.6), p * float3(1.7, 7, 1.6));
                clip(mask);
                float stripe = p.y * 52 + p.x * 2 + 0.08 * sin(31 * p.x);
                float grain = frac(sin(floor(stripe) * 17.3 + 0.21) * 671.7);
                float edge = frac(stripe);
                clip(0.08 + 0.32 * grain - edge);
                half metal = edge < 0.11 ? 0.52 : 0.032;
                return half4(metal, metal, metal, saturate(mask * 2) * grain);
            }
            ENDHLSL
        }
    }
}
