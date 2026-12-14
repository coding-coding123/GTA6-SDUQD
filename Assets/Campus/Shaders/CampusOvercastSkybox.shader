Shader "Campus/Overcast Coastal Sky"
{
    Properties
    {
        _ZenithColor ("Zenith", Color) = (0.42, 0.57, 0.70, 1)
        _HorizonColor ("Horizon", Color) = (0.72, 0.79, 0.84, 1)
        _GroundColor ("Below Horizon", Color) = (0.46, 0.52, 0.55, 1)
        _CloudColor ("Cloud", Color) = (0.88, 0.90, 0.91, 1)
        _CloudCoverage ("Cloud Coverage", Range(0, 1)) = 0.56
        _CloudOpacity ("Cloud Opacity", Range(0, 1)) = 0.48
        _CloudScale ("Cloud Scale", Range(1, 20)) = 7
        _CloudSpeed ("Cloud Speed", Range(0, 0.02)) = 0.0015
        _Exposure ("Exposure", Range(0, 4)) = 1
    }

    SubShader
    {
        Tags { "Queue"="Background" "RenderType"="Background" "PreviewType"="Skybox" }
        Cull Off ZWrite Off

        Pass
        {
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma target 3.0

            #include "UnityCG.cginc"

            struct Attributes
            {
                float3 positionOS : POSITION;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 direction : TEXCOORD0;
            };

            CBUFFER_START(UnityPerMaterial)
                half4 _ZenithColor;
                half4 _HorizonColor;
                half4 _GroundColor;
                half4 _CloudColor;
                half _CloudCoverage;
                half _CloudOpacity;
                half _CloudScale;
                half _CloudSpeed;
                half _Exposure;
            CBUFFER_END

            Varyings Vert(Attributes input)
            {
                Varyings output;
                output.positionCS = UnityObjectToClipPos(float4(input.positionOS, 1.0));
                output.direction = input.positionOS;
                return output;
            }

            float Hash21(float2 p)
            {
                p = frac(p * float2(123.34, 456.21));
                p += dot(p, p + 45.32);
                return frac(p.x * p.y);
            }

            float ValueNoise(float2 p)
            {
                float2 i = floor(p);
                float2 f = frac(p);
                f = f * f * (3.0 - 2.0 * f);
                return lerp(lerp(Hash21(i), Hash21(i + float2(1, 0)), f.x),
                            lerp(Hash21(i + float2(0, 1)), Hash21(i + 1.0), f.x), f.y);
            }

            float Fbm(float2 p)
            {
                float value = 0.0;
                float amplitude = 0.52;
                [unroll] for (int octave = 0; octave < 5; octave++)
                {
                    value += ValueNoise(p) * amplitude;
                    p = p * 2.03 + float2(17.1, 9.2);
                    amplitude *= 0.5;
                }
                return value;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                float3 direction = normalize(input.direction);
                float above = saturate(direction.y);
                float horizonBlend = pow(above, 0.62);
                half3 sky = lerp(_HorizonColor.rgb, _ZenithColor.rgb, horizonBlend);

                // Spherical coordinates keep the cloud field stable as the
                // camera turns. Broad low-frequency bands resemble Qingdao's
                // frequent thin maritime cloud instead of a saturated blue dome.
                float2 sphereUV = float2(atan2(direction.z, direction.x) / 6.2831853 + 0.5,
                                         asin(clamp(direction.y, -1.0, 1.0)) / 3.1415926 + 0.5);
                float2 drift = float2(_Time.y * _CloudSpeed, _Time.y * _CloudSpeed * 0.31);
                float broad = Fbm(sphereUV * float2(_CloudScale, _CloudScale * 0.46) + drift);
                float streak = Fbm(sphereUV * float2(_CloudScale * 2.8, _CloudScale * 0.72) - drift * 0.4);
                float cloud = smoothstep(_CloudCoverage, min(0.99, _CloudCoverage + 0.24), broad * 0.82 + streak * 0.18);
                float wisps = 0.5 + 0.5 * sin((sphereUV.x * 17.0 + sphereUV.y * 5.0 +
                    Fbm(sphereUV * float2(13.0, 3.2)) * 1.7) * 6.2831853);
                cloud = max(cloud, smoothstep(0.64, 0.91, wisps + broad * 0.18) * 0.62);
                cloud *= smoothstep(-0.02, 0.20, direction.y) * _CloudOpacity;
                sky = lerp(sky, _CloudColor.rgb, cloud);

                float groundBlend = saturate(-direction.y * 8.0);
                sky = lerp(sky, _GroundColor.rgb, groundBlend);
                return half4(sky * _Exposure, 1.0);
            }
            ENDHLSL
        }
    }
    FallBack Off
}
