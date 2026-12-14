#if UNITY_EDITOR
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

// Evidence inventory for the west-gate spawn area.  The report deliberately
// separates the imported campus landmark from the small authored traffic layer
// so that a copied booth, invented planter or duplicate gate can be detected.
internal static class WestGateEvidenceAudit
{
    private const string ScenePath = "Assets/Scenes/FullCampus.unity";
    private const string DetailRootName = "Map Detail · West Gate–Yuxian–Library";
    private const string ReportPath = "Logs/WestGateEvidenceAudit.txt";

    [MenuItem("Campus/Audit/10 - West Gate Evidence Inventory")]
    public static void Run()
    {
        EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
        var report = new StringBuilder();
        var failures = new List<string>();
        GameObject campus = GameObject.Find("FullCampus");
        GameObject detail = GameObject.Find(DetailRootName);

        report.AppendLine("SDU Qingdao West Gate Evidence Audit");
        if (campus == null) failures.Add("FullCampus source model is missing.");
        if (detail == null) failures.Add("Evidence-authored west-gate detail root is missing.");

        if (campus != null)
        {
            Renderer[] gateRenderers = campus.GetComponentsInChildren<Renderer>(true)
                .Where(IsGateRenderer).ToArray();
            report.AppendLine("sourceGateRenderers=" + gateRenderers.Length);
            if (gateRenderers.Length == 0) failures.Add("No imported west-gate renderer was found.");
            foreach (Renderer renderer in gateRenderers.OrderBy(r => r.name))
            {
                string materials = string.Join(",", renderer.sharedMaterials
                    .Where(m => m != null).Select(m => m.name));
                report.AppendLine($"SOURCE name=\"{renderer.name}\" min={renderer.bounds.min:F2} "
                    + $"max={renderer.bounds.max:F2} materials=\"{materials}\"");
            }
        }

        if (detail != null)
        {
            Transform[] transforms = detail.GetComponentsInChildren<Transform>(true);
            Renderer[] renderers = detail.GetComponentsInChildren<Renderer>(true);
            Collider[] colliders = detail.GetComponentsInChildren<Collider>(true);
            report.AppendLine($"detailObjects={transforms.Length} renderers={renderers.Length} "
                + $"solidColliders={colliders.Length}");

            Count(report, transforms, "West gate central access kiosk", 2, failures);
            Count(report, transforms, "West gate staffed shelter", 2, failures);
            Count(report, transforms, "West gate vehicle barrier", 4, failures, true);
            Count(report, transforms, "West gate artificial-passage sign", 2, failures);
            Count(report, transforms, "West gate pedestrian fence module", 12, failures, true);
            Count(report, transforms, "West gate flexible delineator", 22, failures, true);
            Count(report, transforms, "West gate equipment cabinet", 2, failures, true);
            Count(report, transforms, "West gate campus information board", 0, failures);

            int copiedLegacyBooths = transforms.Count(t =>
                t.name.StartsWith("West gate security booth"));
            report.AppendLine("legacyCopiedBooths=" + copiedLegacyBooths);
            if (copiedLegacyBooths != 0)
                failures.Add("Four-copy legacy security booths are still present: "
                    + copiedLegacyBooths + ".");

            int inventedObjects = transforms.Count(t =>
                t.name.Contains("ornamental planter")
                || t.name.Contains("ellipse")
                || t.name.Contains("sphere shrub")
                || t.name.Contains("extra stair"));
            report.AppendLine("inventedForbiddenObjects=" + inventedObjects);
            if (inventedObjects != 0)
                failures.Add("Invented west-gate objects remain: " + inventedObjects + ".");

            if (renderers.Length > 420)
                failures.Add("West-gate/Yuxian/library authored layer exceeds 420 renderers: "
                    + renderers.Length + ".");
            if (colliders.Length > 180)
                failures.Add("Authored landmark layer exceeds 180 colliders: "
                    + colliders.Length + ".");
        }

        foreach (string failure in failures) report.AppendLine("FAIL " + failure);
        report.AppendLine("result=" + (failures.Count == 0 ? "PASS" : "FAIL"));
        Directory.CreateDirectory(Path.GetDirectoryName(ReportPath));
        File.WriteAllText(ReportPath, report.ToString());
        if (failures.Count == 0) Debug.Log("SDU Qingdao west-gate evidence audit PASS");
        else Debug.LogError("SDU Qingdao west-gate evidence audit FAIL: "
            + string.Join(" | ", failures));
    }

    private static bool IsGateRenderer(Renderer renderer)
    {
        return renderer.name == "西门（礼仪正门）";
    }

    private static void Count(StringBuilder report, Transform[] transforms, string name,
        int expected, List<string> failures, bool prefix = false)
    {
        int count = transforms.Count(t => prefix ? t.name.StartsWith(name) : t.name == name);
        report.AppendLine(name.Replace(' ', '_') + "=" + count);
        if (count != expected)
            failures.Add($"Expected {expected} objects named {name}, found {count}.");
    }
}
#endif
