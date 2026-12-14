#if UNITY_EDITOR
using System;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

internal static class CampusGrassIntegration
{
    private const string ScenePath = "Assets/Scenes/FullCampus.unity";
    private const string RejectedMaterialName = "StylizedCampusGrass";

    [MenuItem("Campus/Map/Restore Original Campus Grass")]
    public static void RestoreOriginalGrass()
    {
        if (UnityEngine.SceneManagement.SceneManager.GetActiveScene().path != ScenePath)
            throw new InvalidOperationException("Open " + ScenePath + " before restoring grass.");

        GameObject campus = GameObject.Find("FullCampus");
        if (campus == null) throw new InvalidOperationException("FullCampus root is missing.");

        int restoredRenderers = 0;
        int restoredSlots = 0;
        foreach (MeshRenderer renderer in campus.GetComponentsInChildren<MeshRenderer>(true))
        {
            Material[] current = renderer.sharedMaterials;
            bool containsRejected = false;
            for (int i = 0; i < current.Length; i++)
                containsRejected |= IsRejected(current[i]);
            if (!containsRejected) continue;

            MeshRenderer source = PrefabUtility.GetCorrespondingObjectFromSource(renderer)
                as MeshRenderer;
            if (source == null || source.sharedMaterials.Length == 0)
                throw new InvalidOperationException("Cannot find original material for "
                    + renderer.name);

            Material[] original = source.sharedMaterials;
            for (int i = 0; i < current.Length; i++)
            {
                if (!IsRejected(current[i])) continue;
                current[i] = original[Mathf.Min(i, original.Length - 1)];
                if (current[i] == null)
                    throw new InvalidOperationException("Original lawn material is null on "
                        + renderer.name + " slot " + i);
                restoredSlots++;
            }
            renderer.sharedMaterials = current;
            EditorUtility.SetDirty(renderer);
            restoredRenderers++;
        }

        EditorSceneManager.MarkSceneDirty(campus.scene);
        EditorSceneManager.SaveScene(campus.scene);
        AssetDatabase.SaveAssets();
        WriteAudit(campus, restoredRenderers, restoredSlots);
        Debug.Log("CAMPUS_ORIGINAL_GRASS_RESTORED PASS renderers=" + restoredRenderers
            + " slots=" + restoredSlots);
    }

    private static void WriteAudit(GameObject campus, int restoredRenderers,
        int restoredSlots)
    {
        int rejectedSlots = 0;
        int broadLawnRenderers = 0;
        int invalidLawnSlots = 0;
        foreach (MeshRenderer renderer in campus.GetComponentsInChildren<MeshRenderer>(true))
        {
            string identity = renderer.name + " "
                + (renderer.GetComponent<MeshFilter>()?.sharedMesh?.name ?? string.Empty);
            bool lawn = IsLawn(identity, renderer.bounds);
            if (lawn) broadLawnRenderers++;
            foreach (Material material in renderer.sharedMaterials)
            {
                if (IsRejected(material)) rejectedSlots++;
                if (lawn && (material == null || material.shader == null
                    || !material.shader.isSupported
                    || material.shader.name.Contains("InternalError",
                        StringComparison.OrdinalIgnoreCase))) invalidLawnSlots++;
            }
        }

        bool pass = rejectedSlots == 0 && broadLawnRenderers >= 8
            && invalidLawnSlots == 0;
        var report = new StringBuilder();
        report.AppendLine("SDU Qingdao original campus grass restoration audit");
        report.AppendLine("restoredRenderers=" + restoredRenderers);
        report.AppendLine("restoredMaterialSlots=" + restoredSlots);
        report.AppendLine("broadLawnRenderers=" + broadLawnRenderers);
        report.AppendLine("rejectedStylizedMaterialSlots=" + rejectedSlots);
        report.AppendLine("invalidOriginalLawnMaterialSlots=" + invalidLawnSlots);
        report.AppendLine("collisionProtection=unchanged");
        report.AppendLine("result=" + (pass ? "PASS" : "FAIL"));
        string output = Path.GetFullPath(Path.Combine(Application.dataPath,
            "../Logs/OriginalGrassRestorationAudit.txt"));
        Directory.CreateDirectory(Path.GetDirectoryName(output));
        File.WriteAllText(output, report.ToString(), new UTF8Encoding(false));
        if (!pass) throw new InvalidOperationException("Original grass audit failed: " + output);
    }

    private static bool IsRejected(Material material) => material != null
        && material.name.Contains(RejectedMaterialName, StringComparison.OrdinalIgnoreCase);

    private static bool IsLawn(string identity, Bounds bounds)
    {
        float horizontal = Mathf.Max(bounds.size.x, bounds.size.z);
        if (horizontal < 8f || bounds.size.y > Mathf.Max(2.5f, horizontal * 0.18f))
            return false;
        string[] words = { "草地", "草土", "草皮", "绿地", "草坪", "混合草",
            "地表湿度", "grass", "lawn" };
        for (int i = 0; i < words.Length; i++)
            if (identity.Contains(words[i], StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }
}
#endif
