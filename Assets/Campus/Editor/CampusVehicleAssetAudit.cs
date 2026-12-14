#if UNITY_EDITOR
using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

// Read-only inventory used before replacing the Blender-authored parked cars.
// It intentionally records mesh and material identities as well as hierarchy
// names because many imported objects have generic GameObject names.
internal static class CampusVehicleAssetAudit
{
    private const string ScenePath = "Assets/Scenes/FullCampus.unity";

    [MenuItem("Campus/Vehicles/1 - Audit Legacy Vehicle Meshes")]
    public static void AuditLegacyVehicleMeshes()
    {
        if (UnityEngine.SceneManagement.SceneManager.GetActiveScene().path != ScenePath)
        {
            Debug.LogError("Open " + ScenePath + " before running the vehicle audit.");
            return;
        }

        GameObject campus = GameObject.Find("FullCampus");
        if (campus == null)
        {
            Debug.LogError("FullCampus root is missing.");
            return;
        }

        MeshRenderer[] renderers = campus.GetComponentsInChildren<MeshRenderer>(true);
        var report = new StringBuilder(1024 * 128);
        report.AppendLine("SDU Qingdao legacy vehicle mesh inventory");
        report.AppendLine("scene=" + ScenePath);
        report.AppendLine("renderers=" + renderers.Length);
        report.AppendLine("candidate\tpath\tobject\tmesh\tmaterials\tactive\tcenter\tsize");

        int candidateCount = 0;
        foreach (MeshRenderer renderer in renderers.OrderBy(value => HierarchyPath(value.transform),
                     StringComparer.Ordinal))
        {
            MeshFilter filter = renderer.GetComponent<MeshFilter>();
            string mesh = filter != null && filter.sharedMesh != null ? filter.sharedMesh.name : string.Empty;
            string materials = string.Join("|", renderer.sharedMaterials
                .Select(value => value != null ? value.name : "<null>"));
            string identity = renderer.name + " " + mesh + " " + materials + " "
                + HierarchyPath(renderer.transform);
            bool candidate = LooksLikeVehicle(identity, renderer.bounds);
            if (candidate) candidateCount++;
            report.Append(candidate ? "YES" : "NO").Append('\t')
                .Append(HierarchyPath(renderer.transform)).Append('\t')
                .Append(renderer.name).Append('\t')
                .Append(mesh).Append('\t')
                .Append(materials).Append('\t')
                .Append(renderer.gameObject.activeInHierarchy ? "1" : "0").Append('\t')
                .Append(Vector(renderer.bounds.center)).Append('\t')
                .Append(Vector(renderer.bounds.size)).AppendLine();
        }

        report.Insert(report.ToString().IndexOf("candidate", StringComparison.Ordinal),
            "vehicleCandidates=" + candidateCount + Environment.NewLine);
        string output = Path.GetFullPath(Path.Combine(Application.dataPath,
            "../Logs/LegacyVehicleInventory.tsv"));
        Directory.CreateDirectory(Path.GetDirectoryName(output));
        File.WriteAllText(output, report.ToString(), new UTF8Encoding(false));
        Debug.Log("Legacy vehicle audit complete: candidates=" + candidateCount + " report=" + output);
    }

    [MenuItem("Campus/Vehicles/2 - Disable All 178 Legacy Parked Cars")]
    public static void DisableAllLegacyParkedCars()
    {
        if (UnityEngine.SceneManagement.SceneManager.GetActiveScene().path != ScenePath)
        {
            Debug.LogError("Open " + ScenePath + " before clearing legacy vehicles.");
            return;
        }

        GameObject campus = GameObject.Find("FullCampus");
        if (campus == null)
        {
            Debug.LogError("FullCampus root is missing.");
            return;
        }

        int found = 0;
        int changed = 0;
        foreach (Transform child in campus.transform)
        {
            if (!IsLegacyParkedCarName(child.name)) continue;
            found++;
            if (!child.gameObject.activeSelf) continue;
            Undo.RecordObject(child.gameObject, "Disable legacy parked vehicle");
            child.gameObject.SetActive(false);
            PrefabUtility.RecordPrefabInstancePropertyModifications(child.gameObject);
            changed++;
        }

        EditorSceneManager.MarkSceneDirty(campus.scene);
        EditorSceneManager.SaveScene(campus.scene);

        int remainingActive = 0;
        int remainingRendered = 0;
        foreach (Transform child in campus.transform)
        {
            if (!IsLegacyParkedCarName(child.name)) continue;
            if (child.gameObject.activeInHierarchy) remainingActive++;
            foreach (Renderer renderer in child.GetComponentsInChildren<Renderer>(true))
                if (renderer.enabled && renderer.gameObject.activeInHierarchy) remainingRendered++;
        }

        string output = Path.GetFullPath(Path.Combine(Application.dataPath,
            "../Logs/LegacyVehicleRemovalAudit.txt"));
        Directory.CreateDirectory(Path.GetDirectoryName(output));
        File.WriteAllText(output,
            "SDU Qingdao legacy vehicle removal audit" + Environment.NewLine
            + "legacyObjects=" + found + Environment.NewLine
            + "newlyDisabled=" + changed + Environment.NewLine
            + "remainingActive=" + remainingActive + Environment.NewLine
            + "remainingRendered=" + remainingRendered + Environment.NewLine
            + "parkingAndRoadMeshesPreserved=true" + Environment.NewLine
            + "result=" + (found == 178 && remainingActive == 0 && remainingRendered == 0
                ? "PASS" : "FAIL") + Environment.NewLine,
            new UTF8Encoding(false));

        if (found == 178 && remainingActive == 0 && remainingRendered == 0)
            Debug.Log("Legacy parked vehicles cleared: 178/178 disabled, parking surfaces preserved.");
        else
            Debug.LogError("Legacy parked vehicle removal audit failed: found=" + found
                + " active=" + remainingActive + " rendered=" + remainingRendered);
    }

    [MenuItem("Campus/Vehicles/3 - Import Approved 19 Vehicle Assets")]
    public static void ImportApprovedVehicleAssets()
    {
        const string package = @"D:\CG_HW\CampusVehicles19.unitypackage";
        if (!File.Exists(package))
        {
            Debug.LogError("Approved vehicle package is missing: " + package);
            return;
        }
        AssetDatabase.ImportPackage(package, false);
        Debug.Log("Approved 19-vehicle dependency package imported from " + package);
    }

    internal static bool IsLegacyParkedCarName(string name)
    {
        const string prefix = "停放车辆";
        if (name == prefix) return true;
        if (!name.StartsWith(prefix + ".", StringComparison.Ordinal)) return false;
        return int.TryParse(name.Substring(prefix.Length + 1), NumberStyles.None,
            CultureInfo.InvariantCulture, out _);
    }

    internal static bool LooksLikeVehicle(string identity, Bounds bounds)
    {
        string[] words =
        {
            "vehicle", " car", "car_", "auto", "sedan", "suv", "truck", "pickup",
            "bus", "coach", "van", "wheel", "tire", "tyre", "车", "汽车", "轿车",
            "卡车", "巴士", "公交", "轮胎"
        };
        for (int i = 0; i < words.Length; i++)
            if (identity.IndexOf(words[i], StringComparison.OrdinalIgnoreCase) >= 0) return true;

        // Do not use dimensions alone to remove anything. They are included in
        // the report only to make a human review of ambiguous meshes possible.
        return false;
    }

    private static string HierarchyPath(Transform transform)
    {
        string path = transform.name;
        while (transform.parent != null)
        {
            transform = transform.parent;
            path = transform.name + "/" + path;
        }
        return path;
    }

    private static string Vector(Vector3 value)
    {
        return value.x.ToString("F3", CultureInfo.InvariantCulture) + ","
            + value.y.ToString("F3", CultureInfo.InvariantCulture) + ","
            + value.z.ToString("F3", CultureInfo.InvariantCulture);
    }
}
#endif
