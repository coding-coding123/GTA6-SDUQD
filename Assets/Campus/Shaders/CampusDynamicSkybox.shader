Shader "Campus/Dynamic Qingdao Sky"
{
    Properties
    {
        [NoScaleOffset] _SunnyTex ("Clear Sky HDR", 2D) = "grey" {}
        [NoScaleOffset] _CloudyTex ("Cloudy Sky HDR", 2D) = "grey" {}
        _SunnyTex_HDR ("Clear HDR Decode", Vector) = (1,1,0,0)
        _CloudyTex_HDR ("Cloudy HDR Decode", Vector) = (1,1,0,0)
        _Tint ("Tint", Color) = (0.5,0.5,0.5,1)
        _Exposure ("Exposure", Range(0,8)) = 1
        _Rotation ("Rotation", Range(0,360)) = 0
        _Cloudiness ("Weather Blend", Range(0,1)) = 0
        _CloudDrift ("Cloud Drift", Float) = 0
        _Night ("Night", Range(0,1)) = 0
        _SunDirection ("Sun Direction", Vector) = (0,1,0,0)
        _MoonDirection ("Moon Direction", Vector) = (0,-1,0,0)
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

            sampler2D _SunnyTex;
            sampler2D _CloudyTex;
            half4 _SunnyTex_HDR;
            half4 _CloudyTex_HDR;
            half4 _Tint;
            half _Exposure;
            half _Cloudiness;
            half _Night;
            float _Rotation;
            float _CloudDrift;
            float4 _SunDirection;
            float4 _MoonDirection;

            struct Attributes { float3 positionOS : POSITION; };
            struct Varyings { float4 positionCS : SV_POSITION; float3 direction : TEXCOORD0; };

            Varyings Vert(Attributes input)
            {
                Varyings output;
                output.positionCS = UnityObjectToClipPos(float4(input.positionOS, 1));
                output.direction = input.positionOS;
                return output;
            }

            float2 DirectionToLatLong(float3 direction, float rotation)
            {
                float angle = radians(rotation);
                float s = sin(angle), c = cos(angle);
                direction.xz = float2(c * direction.x - s * direction.z,
                                      s * direction.x + c * direction.z);
                return float2(atan2(direction.z, direction.x) / (2.0 * UNITY_PI) + 0.5,
                              asin(clamp(direction.y, -1.0, 1.0)) / UNITY_PI + 0.5);
            }

            float Hash31(float3 p)
            {
                p = frac(p * 0.1031);
                p += dot(p, p.yzx + 33.33);
                return frac((p.x + p.y) * p.z);
            }

            half4 Frag(Varyings input) : SV_Target
            {
                float3 direction = normalize(input.direction);
                float2 sunnyUV = DirectionToLatLong(direction, _Rotation);
                float2 cloudyUV = DirectionToLatLong(direction, _Rotation + _CloudDrift);
                half3 clearSky = DecodeHDR(tex2D(_SunnyTex, sunnyUV), _SunnyTex_HDR);
                half3 cloudSky = DecodeHDR(tex2D(_CloudyTex, cloudyUV), _CloudyTex_HDR);
                half weather = smoothstep(0.0, 1.0, _Cloudiness);
                half3 daySky = lerp(clearSky, cloudSky, weather);

                // The real HDR panoramas provide the cloud forms; the subtle
                // independent rotation above makes them visibly travel instead
                // of looking painted onto a fixed dome.
                half horizon = saturate(1.0 - abs(direction.y) * 2.2);
                daySky *= _Tint.rgb * 2.0;
                daySky += horizon * half3(0.025, 0.035, 0.045);

                float sunDot = saturate(dot(direction, normalize(_SunDirection.xyz)));
                half sunDisc = smoothstep(0.99955, 0.99988, sunDot) * (1.0 - weather * 0.8);
                float moonDot = saturate(dot(direction, normalize(_MoonDirection.xyz)));
                half moonDisc = smoothstep(0.99930, 0.99978, moonDot);
                half moonShade = smoothstep(-0.04, 0.10,
                    dot(direction, normalize(_MoonDirection.xyz + float3(0.08, 0.02, 0.0))));

                half3 nightSky = daySky * half3(0.035, 0.060, 0.115) + half3(0.008, 0.014, 0.032);
                half star = step(0.9986, Hash31(floor(direction * 760.0)))
                    * smoothstep(0.02, 0.25, direction.y) * (1.0 - weather);
                nightSky += star * half3(0.75, 0.82, 1.0);
                nightSky += moonDisc * moonShade * half3(0.65, 0.72, 0.82);

                half3 sky = lerp(daySky + sunDisc * half3(4.0, 3.3, 2.3), nightSky, _Night);
                return half4(sky * _Exposure, 1);
            }
            ENDHLSL
        }
    }
    FallBack Off
}
