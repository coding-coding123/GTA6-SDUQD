#if UNITY_EDITOR
using System.IO;
using UnityEditor;
using UnityEditor.Animations;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

internal static class CampusMapRealismSetup
{
    private const string ScenePath = "Assets/Scenes/FullCampus.unity";
    private const string EnvironmentFolder = "Assets/Campus/Materials/Environment";
    private const string SkyboxPath = EnvironmentFolder + "/QingdaoNeutralDaylight.mat";
    private const string SkyTexturePath = "Assets/Campus/Textures/Sky/farm_field_puresky_2k.hdr";
    private const string CloudySkyTexturePath = "Assets/Campus/Textures/Sky/kloppenheim_03_puresky_2k.hdr";
    private const string NormalPath = "Assets/Campus/Textures/Original/t39_樱海湖 · 36米微风波纹法线_normal.png";
    private const string FoamAtlasPath = "Assets/Campus/Textures/Original/t04_鳌山湾 · 循环浪沫与潮痕_emission.png";
    private const string FoamCellsPath = "Assets/Campus/Textures/Original/t03_鳌山湾 · 泡孔细网_basecolor.png";

    [MenuItem("Campus/Map/Apply Evidence-Based Rendering")]
    public static void ApplyAndSave()
    {
        EnsureFolder("Assets/Campus/Materials", "Environment");
        ConfigureTexture(NormalPath, TextureWrapMode.Repeat, true, true);
        ConfigureTexture(FoamCellsPath, TextureWrapMode.Repeat, true, false);
        ConfigureTexture(FoamAtlasPath, TextureWrapMode.Clamp, false, false);
        ConfigureTexture(SkyTexturePath, TextureWrapMode.Clamp, true, false);
        ConfigureTexture(CloudySkyTexturePath, TextureWrapMode.Clamp, true, false);
        ConfigureHumanoidAssets();
        CreatePlayerAnimatorController();

        var skybox = CreateOrUpdateSkybox();
        ConfigureWaterMaterials();
        ConfigureArchitecturalMaterials();

        Scene scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
        var sunObject = GameObject.Find("Directional Light");
        if (sunObject == null) throw new System.InvalidOperationException("Directional Light is missing.");

        var sun = sunObject.GetComponent<Light>();
        sun.type = LightType.Directional;
        sun.color = new Color(1f, 0.997f, 0.985f, 1f);
        sun.intensity = 1.35f;
        sun.colorTemperature = 6500f;
        sun.useColorTemperature = true;
        sun.shadows = LightShadows.Soft;
        sun.shadowStrength = 0.56f;
        sun.shadowBias = 0.035f;
        sun.shadowNormalBias = 0.28f;
        sun.shadowNearPlane = 0.2f;
        sunObject.transform.rotation = Quaternion.Euler(48f, -32f, 0f);

        var environment = sunObject.GetComponent<CampusVisualEnvironment>();
        if (environment == null) environment = sunObject.AddComponent<CampusVisualEnvironment>();
        environment.daylightSkybox = skybox;
        environment.playerCamera = Camera.main;
        environment.sunlightColor = sun.color;
        environment.sunlightIntensity = sun.intensity;
        environment.shadowStrength = sun.shadowStrength;
        environment.reflectionIntensity = 0.82f;

        RenderSettings.skybox = skybox;
        RenderSettings.sun = sun;
        RenderSettings.ambientMode = AmbientMode.Flat;
        RenderSettings.ambientLight = new Color(0.52f, 0.55f, 0.58f);
        RenderSettings.ambientSkyColor = new Color(0.52f, 0.62f, 0.74f);
        RenderSettings.ambientEquatorColor = new Color(0.36f, 0.40f, 0.43f);
        RenderSettings.ambientGroundColor = new Color(0.17f, 0.16f, 0.14f);
        RenderSettings.ambientIntensity = 1.12f;
        RenderSettings.defaultReflectionMode = DefaultReflectionMode.Skybox;
        RenderSettings.reflectionIntensity = 0.82f;
        RenderSettings.reflectionBounces = 1;
        DynamicGI.UpdateEnvironment();

        WestGateRealismSetup.ApplyToScene(scene);

        var camera = Camera.main;
        if (camera != null)
        {
            camera.farClipPlane = 1100f;
            camera.allowHDR = true;
            camera.allowMSAA = false;
            var cameraData = camera.GetComponent<UniversalAdditionalCameraData>();
            if (cameraData != null)
            {
                cameraData.renderPostProcessing = true;
                cameraData.antialiasing = AntialiasingMode.SubpixelMorphologicalAntiAliasing;
                cameraData.antialiasingQuality = AntialiasingQuality.Low;
                cameraData.dithering = true;
                cameraData.stopNaN = true;
            }
        }

        var walker = Object.FindFirstObjectByType<FullCampusWalk>();
        if (walker != null)
        {
            walker.buildingViewDistance = 420f;
            walker.treeViewDistance = 125f;
            walker.detailViewDistance = 45f;
            walker.contextViewDistance = 1100f;
            walker.buildingShadowDistance = 70f;
            walker.foliageShadowDistance = 32f;
            walker.walkSpeed = 1.85f;
            walker.runSpeed = 5.2f;
            walker.allowThirdPerson = true;
            walker.startInThirdPerson = true;
        }

        var weather = sunObject.GetComponent<FullCampusWeather>();
        if (weather != null)
        {
            weather.automaticCycle = true;
            weather.secondsPerWeather = 55f;
            weather.transitionSeconds = 12f;
            weather.realSecondsPerDay = 480f;
            weather.timeOfDay = 8.5f;
        }

        EditorUtility.SetDirty(sun);
        EditorUtility.SetDirty(environment);
        if (camera != null) EditorUtility.SetDirty(camera);
        if (walker != null) EditorUtility.SetDirty(walker);
        if (weather != null) EditorUtility.SetDirty(weather);
        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene);
        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        Debug.Log("Applied SDU Qingdao neutral daylight, readable materials, shadows and animated water.");
    }

    [MenuItem("Campus/Player/Integrate Approved Characters")]
    public static void IntegrateApprovedPlayerCharacters()
    {
        ConfigureHumanoidAssets();
        CreatePlayerAnimatorController();
        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        Debug.Log("Integrated three approved 1.75-1.80 m player characters with Kenney natural locomotion.");
    }

    public static void AuditAnimationAssets()
    {
        string[] paths =
        {
            "Assets/Campus/Models/Resources/CampusHumanoid.fbx",
            "Assets/Campus/Models/Resources/Animations/QuaterniusUAL1.fbx",
            "Assets/Campus/Models/Resources/Player/KenneyHero.fbx",
            "Assets/Campus/Models/Resources/Player/HeroFeminine.fbx",
            "Assets/Campus/Models/Resources/Player/HeroLarge.fbx",
            "Assets/Campus/Models/Resources/Player/HeroIdle.fbx",
            "Assets/Campus/Models/Resources/Player/HeroWalk.fbx",
            "Assets/Campus/Models/Resources/Player/HeroRun.fbx"
        };
        foreach (string path in paths)
        {
            foreach (var asset in AssetDatabase.LoadAllAssetsAtPath(path))
            {
                if (asset is AnimationClip clip)
                    Debug.Log($"ANIMATION_AUDIT {path} | {clip.name} | length={clip.length:F3} "
                        + $"human={clip.isHumanMotion} legacy={clip.legacy} empty={clip.empty} "
                        + $"averageSpeed={clip.averageSpeed} apparentSpeed={clip.apparentSpeed:F3}");
                else if (asset is Avatar avatar)
                    Debug.Log($"ANIMATION_AUDIT {path} | avatar={avatar.name} valid={avatar.isValid} human={avatar.isHuman}");
            }
        }
    }

    private static Material CreateOrUpdateSkybox()
    {
        var material = AssetDatabase.LoadAssetAtPath<Material>(SkyboxPath);
        var shader = Shader.Find("Campus/Dynamic Qingdao Sky");
        if (shader == null) throw new System.InvalidOperationException("Dynamic Qingdao sky shader is unavailable.");
        var skyTexture = AssetDatabase.LoadAssetAtPath<Texture>(SkyTexturePath);
        var cloudyTexture = AssetDatabase.LoadAssetAtPath<Texture>(CloudySkyTexturePath);
        if (skyTexture == null) throw new FileNotFoundException("CC0 daytime HDR sky is missing", SkyTexturePath);
        if (cloudyTexture == null) throw new FileNotFoundException("CC0 cloudy HDR sky is missing", CloudySkyTexturePath);
        if (material == null)
        {
            material = new Material(shader) { name = "Qingdao Neutral Daylight" };
            AssetDatabase.CreateAsset(material, SkyboxPath);
        }
        else material.shader = shader;

        material.SetTexture("_SunnyTex", skyTexture);
        material.SetTexture("_CloudyTex", cloudyTexture);
        material.SetFloat("_Rotation", 110f);
        material.SetFloat("_Exposure", 0.92f);
        material.SetColor("_Tint", new Color(0.50f, 0.515f, 0.535f));
        material.SetFloat("_Cloudiness", 0f);
        material.SetFloat("_CloudDrift", 0f);
        material.SetFloat("_Night", 0f);
        EditorUtility.SetDirty(material);
        return material;
    }

    private static void ConfigureHumanoidAssets()
    {
        string[] characterModels =
        {
            "Assets/Campus/Models/Resources/CampusHumanoid.fbx",
            "Assets/Campus/Models/Resources/GateVanguard.fbx",
            "Assets/Campus/Models/Resources/GateXbot.fbx",
            "Assets/Campus/Models/Resources/WestGateWalker.fbx",
            "Assets/Campus/Models/Resources/Player/KenneyHero.fbx",
            "Assets/Campus/Models/Resources/Player/HeroFeminine.fbx",
            "Assets/Campus/Models/Resources/Player/HeroLarge.fbx"
        };
        foreach (string path in characterModels) ConfigureHumanoidImporter(path, false);
        ConfigureGenericImporter("Assets/Campus/Models/Resources/JacketWalker.fbx");
        ConfigureGenericImporter("Assets/Campus/Models/Resources/PlaidWalker.fbx");

        string[] locomotion =
        {
            "Assets/Campus/Models/Resources/Animations/QuaterniusUAL1.fbx",
            "Assets/Campus/Models/Resources/Player/HeroIdle.fbx",
            "Assets/Campus/Models/Resources/Player/HeroWalk.fbx",
            "Assets/Campus/Models/Resources/Player/HeroRun.fbx",
            "Assets/Campus/Models/Resources/Player/HeroJump.fbx"
        };
        foreach (string path in locomotion) ConfigureHumanoidImporter(path, true);
    }

    private static void ConfigureHumanoidImporter(string path, bool loop)
    {
        var importer = AssetImporter.GetAtPath(path) as ModelImporter;
        if (importer == null) return;
        bool changed = importer.animationType != ModelImporterAnimationType.Human
            || importer.avatarSetup != ModelImporterAvatarSetup.CreateFromThisModel;
        importer.animationType = ModelImporterAnimationType.Human;
        importer.avatarSetup = ModelImporterAvatarSetup.CreateFromThisModel;
        if (loop || path.EndsWith("CampusHumanoid.fbx"))
        {
            var clips = importer.defaultClipAnimations;
            for (int i = 0; i < clips.Length; i++)
            {
                clips[i].loopTime = !path.EndsWith("HeroJump.fbx");
                clips[i].loopPose = !path.EndsWith("HeroJump.fbx");
                clips[i].lockRootRotation = true;
                clips[i].lockRootPositionXZ = true;
                clips[i].lockRootHeightY = true;
            }
            importer.clipAnimations = clips;
            changed = true;
        }
        if (changed) importer.SaveAndReimport();
    }

    private static void ConfigureGenericImporter(string path)
    {
        var importer = AssetImporter.GetAtPath(path) as ModelImporter;
        if (importer == null || importer.animationType == ModelImporterAnimationType.Generic) return;
        importer.animationType = ModelImporterAnimationType.Generic;
        importer.SaveAndReimport();
    }

    private static void CreatePlayerAnimatorController()
    {
        const string controllerPath = "Assets/Campus/Models/Resources/Player/CampusPlayer.controller";
        var controller = AssetDatabase.LoadAssetAtPath<AnimatorController>(controllerPath);
        // This controller is generated exclusively by this setup tool. Rebuild
        // it so animation-source changes cannot leave stale blend-tree clips.
        if (controller != null)
        {
            AssetDatabase.DeleteAsset(controllerPath);
            controller = null;
        }

        controller = AnimatorController.CreateAnimatorControllerAtPath(controllerPath);
        controller.AddParameter("Speed", AnimatorControllerParameterType.Float);
        var groundedParameter = new AnimatorControllerParameter
        {
            name = "Grounded",
            type = AnimatorControllerParameterType.Bool,
            defaultBool = true
        };
        controller.AddParameter(groundedParameter);
        var layers = controller.layers;
        layers[0].iKPass = false;
        controller.layers = layers;

        const string playerFolder = "Assets/Campus/Models/Resources/Player/";
        var idle = LoadAnimationClip(playerFolder + "HeroIdle.fbx", "|Idle");
        var walk = LoadAnimationClip(playerFolder + "HeroWalk.fbx", "|Walk");
        var run = LoadAnimationClip(playerFolder + "HeroRun.fbx", "|Run");
        var jump = LoadAnimationClip(playerFolder + "HeroJump.fbx", "|Jump");
        if (idle == null || walk == null || run == null || jump == null)
            throw new System.InvalidOperationException("CC0 player animation clips failed to import.");

        var blend = new BlendTree
        {
            name = "Human Locomotion",
            blendType = BlendTreeType.Simple1D,
            blendParameter = "Speed",
            useAutomaticThresholds = false
        };
        AssetDatabase.AddObjectToAsset(blend, controller);
        blend.AddChild(idle, 0f);
        blend.AddChild(walk, 1.85f);
        blend.AddChild(run, 5.2f);
        var stateMachine = controller.layers[0].stateMachine;
        var locomotionState = stateMachine.AddState("Locomotion");
        locomotionState.motion = blend;
        locomotionState.iKOnFeet = true;
        locomotionState.writeDefaultValues = true;
        var jumpState = stateMachine.AddState("Jump");
        jumpState.motion = jump;
        jumpState.iKOnFeet = false;
        jumpState.writeDefaultValues = true;

        var takeOff = locomotionState.AddTransition(jumpState);
        takeOff.hasExitTime = false;
        takeOff.hasFixedDuration = true;
        takeOff.duration = 0.06f;
        takeOff.AddCondition(AnimatorConditionMode.IfNot, 0f, "Grounded");

        var land = jumpState.AddTransition(locomotionState);
        land.hasExitTime = false;
        land.hasFixedDuration = true;
        land.duration = 0.10f;
        land.AddCondition(AnimatorConditionMode.If, 0f, "Grounded");
        stateMachine.defaultState = locomotionState;
        EditorUtility.SetDirty(controller);
        EditorUtility.SetDirty(blend);
        AssetDatabase.SaveAssets();
    }

    private static AnimationClip LoadAnimationClip(string path, string requiredName)
    {
        foreach (var asset in AssetDatabase.LoadAllAssetsAtPath(path))
            if (asset is AnimationClip clip && !clip.name.StartsWith("__preview__")
                && clip.name.Contains(requiredName) && clip.length > 0.1f) return clip;
        return null;
    }

    private static void ConfigureArchitecturalMaterials()
    {
        // Granite and limestone in the source photographs are honed rather
        // than mirror-polished. Several imported materials inherited a
        // smoothness of 1, causing plastic highlights and crushed dark faces.
        string[] stone =
        {
            "Assets/Campus/Materials/Original/0060_校门·建筑石材·c7c1b4.mat",
            "Assets/Campus/Materials/Original/0061_校门·建筑石材·b4ada0.mat",
            "Assets/Campus/Materials/Original/0754_校门·建筑石材·e5decd.mat",
            "Assets/Campus/Materials/Original/0755_校门·建筑石材·d5cfbf.mat",
            "Assets/Campus/Materials/Original/0803_图书馆·建筑石材·d2b89b.mat",
            "Assets/Campus/Materials/Original/0804_图书馆·建筑石材·e6d2b5.mat",
            "Assets/Campus/Materials/Original/0805_图书馆·建筑石材·f0dec0.mat",
            "Assets/Campus/Materials/Original/0806_图书馆·建筑石材·ae937b.mat"
        };
        foreach (string path in stone) ConfigureLitMaterial(path, null, 0.24f, 0f);

        // The west-gate crest is a stone relief in the supplied close-ups, not
        // the saturated burgundy inherited from the source material.
        ConfigureLitMaterial("Assets/Campus/Materials/Original/0777_校门·哑光题字·8b2232.mat",
            new Color(0.31f, 0.30f, 0.28f), 0.08f, 0f);
        ConfigureLitMaterial("Assets/Campus/Materials/Original/0059_校门·金属·807f7e.mat",
            new Color(0.42f, 0.44f, 0.43f), 0.48f, 0.52f);
        ConfigureLitMaterial("Assets/Campus/Materials/Original/0759_校门·玻璃·38505b.mat",
            new Color(0.20f, 0.31f, 0.36f), 0.60f, 0.02f);

        ConfigureLitMaterial("Assets/Campus/Materials/Original/0807_建筑构件·窗玻璃·#384748.mat",
            new Color(0.34f, 0.43f, 0.44f), 0.64f, 0.02f);
        ConfigureLitMaterial("Assets/Campus/Materials/Original/0809_图书馆·玻璃·526d78.mat",
            new Color(0.36f, 0.47f, 0.49f), 0.66f, 0.02f);
        ConfigureLitMaterial("Assets/Campus/Materials/Original/0810_图书馆·玻璃·304852.mat",
            new Color(0.29f, 0.38f, 0.41f), 0.64f, 0.02f);
        ConfigureLitMaterial("Assets/Campus/Materials/Original/0826_图书馆·玻璃·30596c.mat",
            new Color(0.31f, 0.46f, 0.52f), 0.66f, 0.02f);
        ConfigureLitMaterial("Assets/Campus/Materials/Original/0827_图书馆·玻璃·274b61.mat",
            new Color(0.27f, 0.41f, 0.48f), 0.66f, 0.02f);
        ConfigureLitMaterial("Assets/Campus/Materials/Original/0828_图书馆·玻璃·244b60.mat",
            new Color(0.26f, 0.40f, 0.47f), 0.66f, 0.02f);
        ConfigureLitMaterial("Assets/Campus/Materials/Original/0829_图书馆·玻璃·39697d.mat",
            new Color(0.35f, 0.49f, 0.55f), 0.66f, 0.02f);
    }

    private static void ConfigureLitMaterial(string path, Color? baseColor, float smoothness, float metallic)
    {
        var material = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (material == null) return;
        if (baseColor.HasValue)
        {
            if (material.HasProperty("_BaseColor")) material.SetColor("_BaseColor", baseColor.Value);
            if (material.HasProperty("_Color")) material.SetColor("_Color", baseColor.Value);
        }
        if (material.HasProperty("_Smoothness")) material.SetFloat("_Smoothness", smoothness);
        if (material.HasProperty("_Metallic")) material.SetFloat("_Metallic", metallic);
        if (material.HasProperty("_EnvironmentReflections")) material.SetFloat("_EnvironmentReflections", 1f);
        if (material.HasProperty("_SpecularHighlights")) material.SetFloat("_SpecularHighlights", 1f);
        material.DisableKeyword("_ENVIRONMENTREFLECTIONS_OFF");
        material.DisableKeyword("_SPECULARHIGHLIGHTS_OFF");
        EditorUtility.SetDirty(material);
    }

    private static void ConfigureWaterMaterials()
    {
        var shader = AssetDatabase.LoadAssetAtPath<Shader>("Assets/Campus/Shaders/CampusCoastalWater.shader");
        if (shader == null) throw new System.InvalidOperationException("Campus water shader has not imported.");
        var normal = AssetDatabase.LoadAssetAtPath<Texture>(NormalPath);
        var foamAtlas = AssetDatabase.LoadAssetAtPath<Texture>(FoamAtlasPath);
        var foamCells = AssetDatabase.LoadAssetAtPath<Texture>(FoamCellsPath);

        ConfigureWater("Assets/Campus/Materials/Original/0633_樱海湖 · 浅岸与青碧湖心.mat",
            shader, Color.white, new Color(0.43f, 0.62f, 0.68f), 1f, 0f, 0.79f, 0.42f,
            normal, foamAtlas, foamCells);
        ConfigureWater("Assets/Campus/Materials/Original/0666_水体 · 海面与湖面.mat",
            shader, new Color(0.25f, 0.43f, 0.49f), new Color(0.45f, 0.60f, 0.66f),
            0f, 0f, 0.75f, 0.48f, normal, foamAtlas, foamCells);
        ConfigureWater("Assets/Campus/Materials/Original/0895_鳌山湾 · 春日浅海与碎浪.mat",
            shader, Color.white, new Color(0.43f, 0.58f, 0.65f), 1f, 1f, 0.73f, 0.58f,
            normal, foamAtlas, foamCells);
        ConfigureWater("Assets/Campus/Materials/Original/0897_鳌山湾 · 外海水色.mat",
            shader, new Color(0.263f, 0.443f, 0.514f), new Color(0.46f, 0.61f, 0.69f),
            0f, 0f, 0.77f, 0.43f, normal, foamAtlas, foamCells);
    }

    private static void ConfigureWater(string path, Shader shader, Color baseColor, Color horizon,
        float useVertexColor, float foam, float smoothness, float normalScale,
        Texture normal, Texture foamAtlas, Texture foamCells)
    {
        var material = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (material == null) throw new FileNotFoundException("Water material is missing", path);
        material.shader = shader;
        material.SetColor("_BaseColor", baseColor);
        material.SetColor("_HorizonColor", horizon);
        material.SetColor("_FoamColor", new Color(0.79f, 0.85f, 0.84f));
        material.SetFloat("_UseVertexColor", useVertexColor);
        material.SetFloat("_FoamEnabled", foam);
        material.SetFloat("_FoamStrength", 1f);
        material.SetFloat("_Smoothness", smoothness);
        material.SetFloat("_NormalScale", normalScale);
        material.SetFloat("_WorldTiling", foam > 0.5f ? 0.045f : 0.062f);
        material.SetVector("_WindDirection", new Vector4(0.016f, 0.011f, -0.009f, 0.013f));
        material.SetFloat("_Period", 11.2f);
        material.SetTexture("_NormalMap", normal);
        material.SetTexture("_FoamAtlas", foamAtlas);
        material.SetTexture("_FoamCells", foamCells);
        material.enableInstancing = true;
        material.doubleSidedGI = true;
        EditorUtility.SetDirty(material);
    }

    private static void ConfigureTexture(string path, TextureWrapMode wrap, bool mipmaps, bool normalMap)
    {
        var importer = AssetImporter.GetAtPath(path) as TextureImporter;
        if (importer == null) return;
        bool changed = importer.wrapMode != wrap || importer.mipmapEnabled != mipmaps
            || (normalMap && importer.textureType != TextureImporterType.NormalMap);
        importer.wrapMode = wrap;
        importer.mipmapEnabled = mipmaps;
        if (normalMap) importer.textureType = TextureImporterType.NormalMap;
        if (changed) importer.SaveAndReimport();
    }

    private static void EnsureFolder(string parent, string child)
    {
        string path = parent + "/" + child;
        if (!AssetDatabase.IsValidFolder(path)) AssetDatabase.CreateFolder(parent, child);
    }
}
#endif
