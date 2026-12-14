#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

internal static class CampusVehicleMaterialRepair
{
    private const string PrefabRoot = "Assets/GeneratedVehicleShowcase/Prefabs";
    private const string OutputRoot = "Assets/GeneratedVehicleShowcase/Materials/URP";

    [MenuItem("Campus/Vehicles/5 - Repair All Vehicle Materials For URP")]
    public static void RepairAll()
    {
        EnsureFolder(OutputRoot);
        Shader urp = Shader.Find("Universal Render Pipeline/Lit");
        if (urp == null) throw new InvalidOperationException("URP/Lit shader is unavailable.");

        string[] prefabs = AssetDatabase.FindAssets("t:Prefab", new[] { PrefabRoot })
            .Select(AssetDatabase.GUIDToAssetPath)
            .OrderBy(path => path, StringComparer.Ordinal).ToArray();
        if (prefabs.Length != CampusVehicleDirector.DefinitionCount)
            throw new InvalidOperationException("Expected 19 vehicle prefabs, found "
                + prefabs.Length);

        var converted = new Dictionary<string, Material>(StringComparer.Ordinal);
        int rendererCount = 0;
        int replacedSlots = 0;
        foreach (string prefabPath in prefabs)
        {
            GameObject root = PrefabUtility.LoadPrefabContents(prefabPath);
            try
            {
                foreach (Renderer renderer in root.GetComponentsInChildren<Renderer>(true))
                {
                    rendererCount++;
                    Material[] materials = renderer.sharedMaterials;
                    bool changed = false;
                    for (int slot = 0; slot < materials.Length; slot++)
                    {
                        Material source = materials[slot];
                        if (source == null)
                            throw new InvalidOperationException(prefabPath + " has a null material on "
                                + renderer.name + " slot " + slot);
                        if (IsUrpMaterial(source)) continue;
                        string key = MaterialKey(source);
                        if (!converted.TryGetValue(key, out Material replacement))
                        {
                            replacement = Convert(source, urp, key);
                            converted.Add(key, replacement);
                        }
                        materials[slot] = replacement;
                        replacedSlots++;
                        changed = true;
                    }
                    if (changed) renderer.sharedMaterials = materials;
                }
                PrefabUtility.SaveAsPrefabAsset(root, prefabPath);
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
            }
        }

        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        WriteAudit(prefabs, rendererCount, replacedSlots, converted.Count);
        Debug.Log("CAMPUS_VEHICLE_URP_MATERIAL_REPAIR PASS prefabs=" + prefabs.Length
            + " convertedMaterials=" + converted.Count + " replacedSlots=" + replacedSlots);
    }

    public static bool IsUrpMaterial(Material material)
    {
        return material != null && material.shader != null && material.shader.isSupported
            && material.shader.name.StartsWith("Universal Render Pipeline/",
                StringComparison.Ordinal)
            && !material.shader.name.Contains("InternalError",
                StringComparison.OrdinalIgnoreCase);
    }

    private static Material Convert(Material source, Shader urp, string key)
    {
        string guid = key.Split(':')[0];
        string localId = key.Split(':')[1];
        string fileName = Sanitize(source.name) + "_" + guid.Substring(0, 8)
            + "_" + localId + ".mat";
        string path = OutputRoot + "/" + fileName;
        Material target = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (target == null)
        {
            target = new Material(urp);
            AssetDatabase.CreateAsset(target, path);
        }
        else target.shader = urp;
        target.name = "URP_" + source.name;

        string baseProperty = FirstTextureProperty(source, "_BaseMap", "_MainTex",
            "_BaseColorMap", "_AlbedoMap", "_Diffuse");
        Texture baseMap = baseProperty != null ? source.GetTexture(baseProperty)
            : source.mainTexture;
        Color color = FirstColor(source, Color.white, "_BaseColor", "_Color",
            "_TintColor");
        target.SetTexture("_BaseMap", baseMap);
        target.SetTexture("_MainTex", baseMap);
        target.SetColor("_BaseColor", color);
        target.SetColor("_Color", color);
        if (baseProperty != null)
        {
            target.SetTextureScale("_BaseMap", source.GetTextureScale(baseProperty));
            target.SetTextureOffset("_BaseMap", source.GetTextureOffset(baseProperty));
        }

        Texture normal = FirstTexture(source, "_BumpMap", "_NormalMap", "_NormalTex");
        target.SetTexture("_BumpMap", normal);
        target.SetFloat("_BumpScale", FirstFloat(source, 1f, "_BumpScale", "_NormalScale"));
        SetKeyword(target, "_NORMALMAP", normal != null);

        Texture metallic = FirstTexture(source, "_MetallicGlossMap", "_MetallicMap");
        target.SetTexture("_MetallicGlossMap", metallic);
        target.SetFloat("_Metallic", Mathf.Clamp01(FirstFloat(source, 0f, "_Metallic")));
        target.SetFloat("_Smoothness", Mathf.Clamp01(FirstFloat(source, 0.36f,
            "_Smoothness", "_Glossiness")));
        SetKeyword(target, "_METALLICSPECGLOSSMAP", metallic != null);

        Texture occlusion = FirstTexture(source, "_OcclusionMap", "_AOMap");
        target.SetTexture("_OcclusionMap", occlusion);
        target.SetFloat("_OcclusionStrength", Mathf.Clamp01(FirstFloat(source, 1f,
            "_OcclusionStrength")));
        SetKeyword(target, "_OCCLUSIONMAP", occlusion != null);

        Texture emission = FirstTexture(source, "_EmissionMap", "_EmissiveMap");
        Color emissionColor = FirstColor(source, Color.black, "_EmissionColor",
            "_EmissiveColor");
        target.SetTexture("_EmissionMap", emission);
        target.SetColor("_EmissionColor", emissionColor);
        SetKeyword(target, "_EMISSION", emission != null || emissionColor.maxColorComponent > 0.02f);

        bool transparent = IsTransparent(source, color);
        ConfigureSurface(target, transparent);
        target.doubleSidedGI = source.doubleSidedGI;
        target.enableInstancing = true;
        EditorUtility.SetDirty(target);
        return target;
    }

    private static void ConfigureSurface(Material material, bool transparent)
    {
        material.SetFloat("_Surface", transparent ? 1f : 0f);
        material.SetFloat("_Blend", 0f);
        material.SetFloat("_AlphaClip", 0f);
        material.SetFloat("_ZWrite", transparent ? 0f : 1f);
        material.SetFloat("_SrcBlend", transparent
            ? (float)BlendMode.SrcAlpha : (float)BlendMode.One);
        material.SetFloat("_DstBlend", transparent
            ? (float)BlendMode.OneMinusSrcAlpha : (float)BlendMode.Zero);
        material.SetOverrideTag("RenderType", transparent ? "Transparent" : "Opaque");
        material.renderQueue = transparent ? (int)RenderQueue.Transparent : -1;
        SetKeyword(material, "_SURFACE_TYPE_TRANSPARENT", transparent);
        SetKeyword(material, "_ALPHAPREMULTIPLY_ON", false);
    }

    private static bool IsTransparent(Material source, Color color)
    {
        string name = source.name.ToLowerInvariant();
        if (name.Contains("glass") || name.Contains("window")
            || name.Contains("windshield") || name.Contains("transparent")
            || name.Contains("cristal") || name.Contains("玻璃")) return true;
        if (color.a < 0.985f) return true;
        return source.renderQueue >= (int)RenderQueue.Transparent
            || FirstFloat(source, 0f, "_Mode", "_Surface") >= 2.5f;
    }

    private static void WriteAudit(string[] prefabs, int rendererCount,
        int replacedSlots, int convertedCount)
    {
        var report = new StringBuilder();
        report.AppendLine("SDU Qingdao URP vehicle material audit");
        report.AppendLine("prefabs=" + prefabs.Length);
        report.AppendLine("renderers=" + rendererCount);
        report.AppendLine("convertedMaterials=" + convertedCount);
        report.AppendLine("replacedMaterialSlots=" + replacedSlots);
        int slots = 0, invalid = 0, textured = 0;
        foreach (string path in prefabs)
        {
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            int prefabSlots = 0, prefabInvalid = 0;
            foreach (Renderer renderer in prefab.GetComponentsInChildren<Renderer>(true))
            foreach (Material material in renderer.sharedMaterials)
            {
                slots++;
                prefabSlots++;
                if (!IsUrpMaterial(material)) { invalid++; prefabInvalid++; }
                if (material != null && material.GetTexture("_BaseMap") != null) textured++;
            }
            report.AppendLine(Path.GetFileNameWithoutExtension(path) + " slots="
                + prefabSlots + " invalid=" + prefabInvalid);
        }
        bool pass = prefabs.Length == 19 && rendererCount > 0 && slots > 0 && invalid == 0;
        report.AppendLine("materialSlots=" + slots);
        report.AppendLine("texturedSlots=" + textured);
        report.AppendLine("invalidOrNonUrpSlots=" + invalid);
        report.AppendLine("result=" + (pass ? "PASS" : "FAIL"));
        string output = Path.GetFullPath(Path.Combine(Application.dataPath,
            "../Logs/VehicleUrpMaterialAudit.txt"));
        Directory.CreateDirectory(Path.GetDirectoryName(output));
        File.WriteAllText(output, report.ToString(), new UTF8Encoding(false));
        if (!pass) throw new InvalidOperationException("Vehicle URP material audit failed: "
            + output);
    }

    private static string MaterialKey(Material material)
    {
        if (!AssetDatabase.TryGetGUIDAndLocalFileIdentifier(material, out string guid,
                out long localId))
            throw new InvalidOperationException("Material has no stable asset identity: "
                + material.name);
        return guid + ":" + localId.ToString(CultureInfo.InvariantCulture);
    }

    private static string FirstTextureProperty(Material material, params string[] names)
    {
        for (int i = 0; i < names.Length; i++)
            if (material.HasProperty(names[i]) && material.GetTexture(names[i]) != null)
                return names[i];
        return null;
    }

    private static Texture FirstTexture(Material material, params string[] names)
    {
        string property = FirstTextureProperty(material, names);
        return property != null ? material.GetTexture(property) : null;
    }

    private static float FirstFloat(Material material, float fallback, params string[] names)
    {
        for (int i = 0; i < names.Length; i++)
            if (material.HasProperty(names[i])) return material.GetFloat(names[i]);
        return fallback;
    }

    private static Color FirstColor(Material material, Color fallback, params string[] names)
    {
        for (int i = 0; i < names.Length; i++)
            if (material.HasProperty(names[i])) return material.GetColor(names[i]);
        return fallback;
    }

    private static void SetKeyword(Material material, string keyword, bool enabled)
    {
        if (enabled) material.EnableKeyword(keyword); else material.DisableKeyword(keyword);
    }

    private static string Sanitize(string name)
    {
        foreach (char invalid in Path.GetInvalidFileNameChars()) name = name.Replace(invalid, '_');
        return string.IsNullOrWhiteSpace(name) ? "VehicleMaterial" : name;
    }

    private static void EnsureFolder(string path)
    {
        string current = "Assets";
        string[] parts = path.Split('/');
        for (int i = 1; i < parts.Length; i++)
        {
            string next = current + "/" + parts[i];
            if (!AssetDatabase.IsValidFolder(next)) AssetDatabase.CreateFolder(current, parts[i]);
            current = next;
        }
    }
}
#endif
