using System;
using UnityEngine;

// Kept as a compatibility entry point for older scenes.  The Asset Store lawn
// was rejected after an in-game review, so runtime setup must preserve the
// original Blender-authored campus grass materials.  Ground collision and the
// invisible safety mesh are independent from this visual choice.
public static class CampusLawnStyleUnifier
{
    public const string ApprovedResourcePath = "CampusGrass/StylizedCampusGrass";
    // The imported Asset Store material is the single approved broad-lawn
    // appearance. Selecting by its stable resource/material name is
    // deterministic and lets runtime styling and audits share one authority.
    public const string PreferredMaterialName = "StylizedCampusGrass";
    public static readonly Vector3 PreferredLawnPoint = new Vector3(126.5f, -1.64f, -57.1f);

    public static int Apply(MeshRenderer[] renderers)
    {
        Debug.Log("CAMPUS_ORIGINAL_LAWN_STYLE_PRESERVED renderers="
            + (renderers != null ? renderers.Length : 0));
        return 0;
    }

    private static Material FindPreferredMaterial(MeshRenderer[] renderers)
    {
        // The user-approved Asset Store texture is packaged as a Resources
        // material so the runtime FBX setup can consistently apply it to every
        // lawn without duplicating or mutating the imported source materials.
        Material approved = Resources.Load<Material>(ApprovedResourcePath);
        if (approved != null) return approved;

        for (int rendererIndex = 0; rendererIndex < renderers.Length; rendererIndex++)
        {
            Material[] materials = renderers[rendererIndex].sharedMaterials;
            for (int materialIndex = 0; materialIndex < materials.Length; materialIndex++)
            {
                Material material = materials[materialIndex];
                if (material != null && material.name.Contains(PreferredMaterialName,
                    StringComparison.OrdinalIgnoreCase)) return material;
            }
        }

        // Older imports may not contain the enhanced semantic material.  In
        // that case prefer a genuine grass material, never a coordinate hit on
        // adjacent paving.
        for (int i = 0; i < renderers.Length; i++)
        {
            Material[] materials = renderers[i].sharedMaterials;
            for (int materialIndex = 0; materialIndex < materials.Length; materialIndex++)
                if (IsGrassMaterial(materials[materialIndex])) return materials[materialIndex];
        }
        return null;
    }

    private static bool IsBroadLawnBase(MeshRenderer renderer)
    {
        Bounds bounds = renderer.bounds;
        float horizontal = Mathf.Max(bounds.size.x, bounds.size.z);
        if (horizontal < 8f || bounds.size.y > Mathf.Max(2.5f, horizontal * 0.18f))
            return false;
        string identity = Identity(renderer);
        string[] words =
        {
            "草地", "草土", "草皮", "绿地", "草坪", "混合草", "开敞草",
            "地表湿度", "grass", "lawn"
        };
        for (int i = 0; i < words.Length; i++)
            if (identity.Contains(words[i], StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    private static bool IsDecorativeVegetation(MeshRenderer renderer)
    {
        string identity = Identity(renderer);
        string[] words =
        {
            "草叶", "叶簇", "春草", "低草", "草丛", "花丛", "花海", "花坡",
            "地被", "乔木", "树", "灌木", "绿篱"
        };
        for (int i = 0; i < words.Length; i++)
            if (identity.Contains(words[i], StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    private static bool IsGrassMaterial(Material material)
    {
        if (material == null) return false;
        string name = material.name;
        return name.Contains("草地", StringComparison.OrdinalIgnoreCase)
            || name.Contains("草土", StringComparison.OrdinalIgnoreCase)
            || name.Contains("草皮", StringComparison.OrdinalIgnoreCase)
            || name.Contains("草坪", StringComparison.OrdinalIgnoreCase)
            || name.Contains("混合草", StringComparison.OrdinalIgnoreCase)
            || name.Contains("地表湿度", StringComparison.OrdinalIgnoreCase)
            || name.Contains("grass", StringComparison.OrdinalIgnoreCase)
            || name.Contains("lawn", StringComparison.OrdinalIgnoreCase);
    }

    private static string Identity(MeshRenderer renderer)
    {
        MeshFilter filter = renderer.GetComponent<MeshFilter>();
        return renderer.name + " " + (filter != null && filter.sharedMesh != null
            ? filter.sharedMesh.name : string.Empty);
    }
}
