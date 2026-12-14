Shader "Campus/Coastal Water"
{
    Properties
    {
        [MainColor] _BaseColor("Water body", Color) = (0.26,0.44,0.51,1)
        _HorizonColor("Grazing reflection", Color) = (0.47,0.61,0.68,1)
        _FoamColor("Foam", Color) = (0.79,0.85,0.84,1)
        _UseVertexColor("Use surveyed vertex colour", Range(0,1)) = 0
        _Smoothness("Smoothness", Range(0,1)) = 0.72
        _Metallic("Metallic", Range(0,1)) = 0
        [Normal] _NormalMap("Wind ripple normal", 2D) = "bump" {}
        _NormalScale("Wind ripple strength", Range(0,2)) = 0.55
        _WorldTiling("World ripple tiling", Float) = 0.06
        _WindDirection("Wind XY / secondary XY", Vector) = (0.016,0.011,-0.009,0.013)
        _FoamEnabled("Animated shore foam", Range(0,1)) = 0
        _FoamAtlas("48-frame shore foam", 2D) = "black" {}
        _FoamCells("Foam cell lace", 2D) = "white" {}
        _FoamStrength("Foam strength", Range(0,2)) = 1
        _Period("Loop seconds", Float) = 11.2
        [HideInInspector] _BaseMap("Compatibility texture", 2D) = "white" {}
        [HideInInspector] _Cutoff("Cutoff", Float) = 0.5
        [HideInInspector] _Cull("Cull", Float) = 0
    }

    SubShader
    {
        Tags
        {
            "RenderPipeline"="UniversalPipeline"
            "RenderType"="Opaque"
            "Queue"="Geometry+8"
            "UniversalMaterialType"="Lit"
        }
        LOD 300
        Cull Off
        ZWrite On

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode"="UniversalForward" }

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex WaterVertex
            #pragma fragment WaterFragment
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #pragma multi_compile_fragment _ _SCREEN_SPACE_OCCLUSION
            #pragma multi_compile _ EVALUATE_SH_MIXED EVALUATE_SH_VERTEX
            #pragma multi_compile_fog
            #pragma multi_compile_instancing

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            TEXTURE2D(_NormalMap);      SAMPLER(sampler_NormalMap);
            TEXTURE2D(_FoamAtlas);      SAMPLER(sampler_FoamAtlas);
            TEXTURE2D(_FoamCells);      SAMPLER(sampler_FoamCells);

            CBUFFER_START(UnityPerMaterial)
                half4 _BaseColor;
                half4 _HorizonColor;
                half4 _FoamColor;
                half _UseVertexColor;
                half _Smoothness;
                half _Metallic;
                half _NormalScale;
                float _WorldTiling;
                float4 _WindDirection;
                half _FoamEnabled;
                half _FoamStrength;
                float _Period;
                float4 _NormalMap_ST;
                float4 _FoamAtlas_ST;
                float4 _FoamCells_ST;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                float4 color : COLOR;
                float2 uv : TEXCOORD0;
                float2 surfFactors : TEXCOORD1;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                half3 normalWS : TEXCOORD1;
                float2 uv : TEXCOORD2;
                float2 surfFactors : TEXCOORD3;
                half4 color : COLOR;
                half fogFactor : TEXCOORD4;
                float4 shadowCoord : TEXCOORD5;
                UNITY_VERTEX_INPUT_INSTANCE_ID
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings WaterVertex(Attributes input)
            {
                Varyings output = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_TRANSFER_INSTANCE_ID(input, output);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);
                VertexPositionInputs positionInputs = GetVertexPositionInputs(input.positionOS.xyz);
                VertexNormalInputs normalInputs = GetVertexNormalInputs(input.normalOS);
                output.positionCS = positionInputs.positionCS;
                output.positionWS = positionInputs.positionWS;
                output.normalWS = normalInputs.normalWS;
                output.uv = input.uv;
                output.surfFactors = input.surfFactors;
                output.color = input.color;
                output.fogFactor = ComputeFogFactor(positionInputs.positionCS.z);
                output.shadowCoord = GetShadowCoord(positionInputs);
                return output;
            }

            half SampleShoreFoam(float2 shoreUV, float2 factors, float seconds)
            {
                float period = max(_Period, 0.01);
                float frame = frac(seconds / period) * 48.0;
                float first = floor(frame);
                float next = fmod(first + 1.0, 48.0);
                float blend = frac(frame);
                float2 atlasUV = shoreUV;
                half a = SAMPLE_TEXTURE2D(_FoamAtlas, sampler_FoamAtlas,
                    atlasUV + float2(first / 48.0, 0)).a;
                half b = SAMPLE_TEXTURE2D(_FoamAtlas, sampler_FoamAtlas,
                    atlasUV + float2(next / 48.0, 0)).a;
                half body = lerp(a, b, blend);

                float t = seconds * 0.5609986881;
                float crossD = factors.y * 108.0;
                float alongS = shoreUV.y * 223.0;
                float2 cellUV = float2(
                    (crossD + 0.56 * sin(2.0 * t) + 0.23 * cos(3.0 * t)) / 3.7,
                    (alongS + 0.19 * cos(2.0 * t)) / 3.7);
                float2 warp = float2(
                    0.056 * sin(cellUV.y * 2.4 + 0.4 * cos(t)),
                    0.034 * cos(cellUV.x * 2.3 + 0.33 * sin(t)));
                half cell = SAMPLE_TEXTURE2D(_FoamCells, sampler_FoamCells, cellUV + warp).a;
                half torn = SAMPLE_TEXTURE2D(_FoamCells, sampler_FoamCells,
                    cellUV.yx * 0.46 + float2(0.21, 0.67) - warp).a;
                half web = smoothstep(0.028, 0.43, body) * (0.06 + 0.94 * cell)
                    * (0.59 + 0.41 * torn);
                half lip = smoothstep(0.49, 0.83, body) * (0.18 + 0.69 * cell + 0.13 * torn);
                return saturate((web * 0.95 + lip * 0.49) * factors.x * _FoamStrength);
            }

            half4 WaterFragment(Varyings input) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);

                float seconds = _Time.y;
                float2 worldUV = input.positionWS.xz * _WorldTiling;
                float2 uvA = worldUV + _WindDirection.xy * seconds;
                float2 uvB = worldUV * 1.73 + _WindDirection.zw * seconds + float2(0.37, 0.61);
                half3 nA = UnpackNormalScale(SAMPLE_TEXTURE2D(_NormalMap, sampler_NormalMap, uvA), _NormalScale);
                half3 nB = UnpackNormalScale(SAMPLE_TEXTURE2D(_NormalMap, sampler_NormalMap, uvB), _NormalScale * 0.55);
                half3 normalTS = normalize(half3(nA.xy + nB.xy, max(0.08h, nA.z * nB.z)));

                half3 baseNormal = normalize(input.normalWS);
                half3 tangentWS = normalize(cross(half3(0, 0, 1), baseNormal));
                if (dot(tangentWS, tangentWS) < 0.01h) tangentWS = half3(1, 0, 0);
                half3 bitangentWS = normalize(cross(baseNormal, tangentWS));
                half3x3 tangentToWorld = half3x3(tangentWS, bitangentWS, baseNormal);
                half3 normalWS = normalize(TransformTangentToWorld(normalTS, tangentToWorld));
                half3 viewDirectionWS = GetWorldSpaceNormalizeViewDir(input.positionWS);

                half3 vertexTint = lerp(half3(1, 1, 1), input.color.rgb, _UseVertexColor);
                half3 water = _BaseColor.rgb * vertexTint;
                half fresnel = pow(1.0h - saturate(dot(normalWS, viewDirectionWS)), 3.5h);
                water = lerp(water, _HorizonColor.rgb, fresnel * 0.52h);
                half foam = _FoamEnabled > 0.5h
                    ? SampleShoreFoam(input.uv, input.surfFactors, seconds) : 0.0h;

                SurfaceData surfaceData = (SurfaceData)0;
                surfaceData.albedo = lerp(water, _FoamColor.rgb, foam);
                surfaceData.metallic = _Metallic;
                surfaceData.specular = half3(0.02h, 0.02h, 0.02h);
                surfaceData.smoothness = lerp(_Smoothness, 0.38h, foam);
                surfaceData.normalTS = normalTS;
                surfaceData.emission = 0;
                surfaceData.occlusion = 1;
                surfaceData.alpha = 1;
                surfaceData.clearCoatMask = 0;
                surfaceData.clearCoatSmoothness = 0;

                InputData inputData = (InputData)0;
                inputData.positionWS = input.positionWS;
                inputData.normalWS = normalWS;
                inputData.viewDirectionWS = viewDirectionWS;
                inputData.shadowCoord = input.shadowCoord;
                inputData.fogCoord = input.fogFactor;
                inputData.vertexLighting = 0;
                inputData.bakedGI = SampleSH(normalWS);
                inputData.normalizedScreenSpaceUV = GetNormalizedScreenSpaceUV(input.positionCS);
                inputData.shadowMask = half4(1, 1, 1, 1);
                inputData.tangentToWorld = tangentToWorld;

                half4 color = UniversalFragmentPBR(inputData, surfaceData);
                color.rgb = MixFog(color.rgb, inputData.fogCoord);
                return half4(color.rgb, 1);
            }
            ENDHLSL
        }

        UsePass "Universal Render Pipeline/Lit/DepthOnly"
        UsePass "Universal Render Pipeline/Lit/DepthNormals"
    }
    FallBack Off
}
