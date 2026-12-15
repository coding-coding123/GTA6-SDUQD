Shader "Campus/Vehicle Particles"
{
    SubShader
    {
        Tags { "Queue"="Transparent" "RenderType"="Transparent" "RenderPipeline"="UniversalPipeline" }
        Pass
        {
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            Cull Off
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            struct Vertex { float3 positionOS : POSITION; half4 color : COLOR; float2 uv : TEXCOORD0; };
            struct Pixel { float4 positionCS : SV_POSITION; half4 color : COLOR; float2 uv : TEXCOORD0; };
            Pixel vert(Vertex v)
            {
                Pixel o;
                o.positionCS = TransformObjectToHClip(v.positionOS);
                o.color = v.color;
                o.uv = 2 * v.uv - 1;
                return o;
            }
            half4 frag(Pixel i) : SV_Target
            {
                float2 p = i.uv;
                float ripple = sin(11 * p.x + 3 * p.y) * cos(9 * p.y - 5 * p.x);
                half falloff = saturate(1 - dot(p,p) * (1.14 + 0.14 * ripple));
                return half4(i.color.rgb, i.color.a * falloff * falloff);
            }
            ENDHLSL
        }
    }
}
