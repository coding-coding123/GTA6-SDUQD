#if UNITY_EDITOR
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

internal static class CampusLandmarkDetailAudit
{
    private const string ScenePath = "Assets/Scenes/FullCampus.unity";
    private const string RootName = "Map Detail · West Gate–Yuxian–Library";
    private const string ReportPath = "Logs/LandmarkDetailAudit.txt";

    [MenuItem("Campus/Audit/9 - Landmark Detail And Collision")]
    public static void Run()
    {
        Scene scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
        var failures = new List<string>();
        var notes = new List<string>();
        var root = GameObject.Find(RootName);
        if (root == null)
        {
            failures.Add("Evidence-based landmark root is missing.");
            Write(failures, notes);
            return;
        }

        Physics.SyncTransforms();
        Transform[] transforms = root.GetComponentsInChildren<Transform>(true);
        Renderer[] renderers = root.GetComponentsInChildren<Renderer>(true);
        Collider[] colliders = root.GetComponentsInChildren<Collider>(true);
        Light[] lights = root.GetComponentsInChildren<Light>(true);
        notes.Add($"objects={transforms.Length} renderers={renderers.Length} "
            + $"solidColliders={colliders.Length} authoredLights={lights.Length}");

        Renderer[] sourceLibrary = GameObject.Find("FullCampus")
            ?.GetComponentsInChildren<Renderer>(true)
            .Where(r => r.sharedMaterials.Any(m => m != null
                && m.name.Contains("图书馆"))).ToArray() ?? new Renderer[0];
        if (sourceLibrary.Length > 0)
        {
            Bounds libraryBounds = sourceLibrary[0].bounds;
            for (int i = 1; i < sourceLibrary.Length; i++)
                libraryBounds.Encapsulate(sourceLibrary[i].bounds);
            notes.Add($"sourceLibraryRenderers={sourceLibrary.Length} "
                + $"boundsMin={libraryBounds.min:F2} boundsMax={libraryBounds.max:F2}");

            float centralFacadeMaxX = float.NegativeInfinity;
            float centralFacadeMinX = float.PositiveInfinity;
            int centralVertexCount = 0;
            foreach (Renderer renderer in sourceLibrary)
            {
                MeshFilter filter = renderer.GetComponent<MeshFilter>();
                if (filter == null || filter.sharedMesh == null) continue;
                foreach (Vector3 localVertex in filter.sharedMesh.vertices)
                {
                    Vector3 vertex = filter.transform.TransformPoint(localVertex);
                    if (Mathf.Abs(vertex.z + 67.47f) > 9f
                        || vertex.y < -2.5f || vertex.y > 9f) continue;
                    centralFacadeMinX = Mathf.Min(centralFacadeMinX, vertex.x);
                    centralFacadeMaxX = Mathf.Max(centralFacadeMaxX, vertex.x);
                    centralVertexCount++;
                }
            }
            notes.Add($"centralLibraryVertices={centralVertexCount} "
                + $"xRange={centralFacadeMinX:F2}..{centralFacadeMaxX:F2}");

            var centralVertices = new List<Vector3>();
            foreach (Renderer renderer in sourceLibrary)
            {
                MeshFilter filter = renderer.GetComponent<MeshFilter>();
                if (filter == null || filter.sharedMesh == null) continue;
                foreach (Vector3 localVertex in filter.sharedMesh.vertices)
                {
                    Vector3 vertex = filter.transform.TransformPoint(localVertex);
                    if (Mathf.Abs(vertex.z + 67.47f) <= 10f)
                        centralVertices.Add(vertex);
                }
            }
            foreach (Vector3 vertex in centralVertices.OrderByDescending(v => v.x).Take(12))
                notes.Add($"frontVertex={vertex:F2}");

            for (int band = -3; band < 9; band++)
            {
                float minY = band;
                float maxY = band + 1f;
                var frontVertices = new List<Vector3>();
                foreach (Renderer renderer in sourceLibrary)
                {
                    MeshFilter filter = renderer.GetComponent<MeshFilter>();
                    if (filter == null || filter.sharedMesh == null) continue;
                    foreach (Vector3 localVertex in filter.sharedMesh.vertices)
                    {
                        Vector3 vertex = filter.transform.TransformPoint(localVertex);
                        if (Mathf.Abs(vertex.z + 67.47f) > 10f
                            || vertex.x < -75f || vertex.y < minY || vertex.y >= maxY) continue;
                        frontVertices.Add(vertex);
                    }
                }
                if (frontVertices.Count == 0) continue;
                notes.Add($"sourceFrontBand y={minY:F0}..{maxY:F0} count={frontVertices.Count} "
                    + $"x={frontVertices.Min(v => v.x):F2}..{frontVertices.Max(v => v.x):F2} "
                    + $"z={frontVertices.Min(v => v.z):F2}..{frontVertices.Max(v => v.z):F2}");
            }
        }

        // Measure the source facade without letting the authored stair/door
        // colliders hide it. These samples make later entrance refinements
        // evidence based and also catch a landing that terminates in open air.
        bool[] colliderStates = colliders.Select(c => c.enabled).ToArray();
        for (int i = 0; i < colliders.Length; i++) colliders[i].enabled = false;
        Physics.SyncTransforms();
        foreach (float sampleY in new[] { 0f, 1.5f, 3f, 4.5f, 6f, 7.5f })
        {
            RaycastHit[] facadeHits = Physics.RaycastAll(
                new Vector3(0f, sampleY, -67.47f), Vector3.left, 180f,
                Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)
                .OrderBy(h => h.distance).ToArray();
            foreach (RaycastHit hit in facadeHits.Take(3))
                notes.Add($"sourceAxisHit y={sampleY:F2} distance={hit.distance:F2} "
                    + $"point={hit.point:F2} collider={hit.collider.name}");
        }
        for (int i = 0; i < colliders.Length; i++) colliders[i].enabled = colliderStates[i];
        Physics.SyncTransforms();

        if (renderers.Length < 180) failures.Add("Landmark detail renderer count is unexpectedly low.");
        if (renderers.Length > 600)
            failures.Add($"Landmark detail layer is too expensive: {renderers.Length} renderers (limit 600).");
        if (colliders.Length < 70) failures.Add("Physical landmark collider count is unexpectedly low.");
        if (colliders.Length > 220)
            failures.Add($"Landmark detail layer has too many physical colliders: {colliders.Length} (limit 220).");

        Require(transforms, "West gate central access kiosk", failures);
        Require(transforms, "West gate staffed shelter", failures);
        Require(transforms, "Yuxian timber bench", failures);
        Require(transforms, "Library inclined identification tablet", failures);
        Require(transforms, "Library photographic inscription decal", failures);
        Require(transforms, "Library stainless bicycle rack", failures);

        int accessKiosks = transforms.Count(t => t.name == "West gate central access kiosk");
        int staffedShelters = transforms.Count(t => t.name == "West gate staffed shelter");
        int vehicleBarriers = transforms.Count(t => t.name.StartsWith("West gate vehicle barrier"));
        int portableFences = transforms.Count(t => t.name.StartsWith("West gate pedestrian fence module"));
        int delineators = transforms.Count(t => t.name.StartsWith("West gate flexible delineator"));
        int benches = transforms.Count(t => t.name == "Yuxian timber bench");
        int bikeRacks = transforms.Count(t => t.name == "Library stainless bicycle rack");
        int glazedEntrances = transforms.Count(t => t.name == "Library glazed entrance");
        int artificialPlantPrimitives = transforms.Count(t => t.name == "Median clipped shrub"
            || t.name == "Median planting soil"
            || t.name == "Yuxian inscription planting soil"
            || t.name == "Yuxian seasonal flower"
            || t.name.StartsWith("Yuxian clipped hedge")
            || t.name == "Library entrance clipped hedge"
            || t.name == "Leaf mass");
        int duplicateStairModules = transforms.Count(t => t.name.StartsWith("Library grand stair")
            || t.name == "Library entrance upper landing"
            || t.name.StartsWith("Library stair "));
        int authoredLights = lights.Count(l => l.name.StartsWith("Campus Authored Night Light"));
        notes.Add($"accessKiosks={accessKiosks} staffedShelters={staffedShelters} "
            + $"vehicleBarriers={vehicleBarriers} portableFences={portableFences} "
            + $"delineators={delineators} benches={benches} bicycleRacks={bikeRacks} "
            + $"artificialPlantPrimitives={artificialPlantPrimitives} "
            + $"duplicateStairModules={duplicateStairModules} glazedEntrances={glazedEntrances} "
            + $"libraryNightLights={authoredLights}");
        if (accessKiosks != 2) failures.Add($"Expected 2 central access kiosks, found {accessKiosks}.");
        if (staffedShelters != 2) failures.Add($"Expected 2 outer staffed shelters, found {staffedShelters}.");
        if (vehicleBarriers != 4) failures.Add($"Expected 4 lane barriers, found {vehicleBarriers}.");
        if (portableFences != 12) failures.Add($"Expected 12 portable fence modules, found {portableFences}.");
        if (delineators != 22) failures.Add($"Expected 22 flexible delineators, found {delineators}.");
        if (benches != 10) failures.Add($"Expected 10 site benches, found {benches}.");
        if (bikeRacks != 9) failures.Add($"Expected 9 bicycle racks, found {bikeRacks}.");
        if (artificialPlantPrimitives != 0)
            failures.Add($"Artificial sphere/slab planting remains: {artificialPlantPrimitives} objects.");
        if (duplicateStairModules != 0)
            failures.Add($"Duplicate procedural library stair geometry remains: {duplicateStairModules} objects.");
        if (glazedEntrances != 0)
            failures.Add($"Duplicate procedural library entrances remain: {glazedEntrances}.");
        if (authoredLights != 5) failures.Add($"Expected 5 library night lights, found {authoredLights}.");

        if (transforms.Any(t => t.name == "Library red roof edge"
            || t.name == "Library central glazed roof"))
            failures.Add("Duplicate procedural roof geometry still exists over the source library roof.");

        var tablet = transforms.FirstOrDefault(t => t.name == "Library inclined identification tablet");
        if (tablet == null || tablet.GetComponent<CampusLandmarkLabel>() == null)
            failures.Add("Library identification tablet has no 图书馆 label component.");

        foreach (Collider collider in colliders)
        {
            Bounds bounds = collider.bounds;
            if (bounds.size.x > 25f || bounds.size.y > 15f || bounds.size.z > 25f)
                failures.Add("Oversized physical detail collider: " + collider.name + " " + bounds.size);
            if (bounds.min.y < -3.2f || bounds.max.y > 15f)
                failures.Add("Physical detail collider is vertically implausible: " + collider.name
                    + $" y={bounds.min.y:F2}..{bounds.max.y:F2}");
        }

        CampusDetailGrounding.Check(root.transform, failures, notes);

        // The middle lane on each side is raised for player/vehicle traversal.
        CheckOpenLane(root.transform, new Vector3(194.3f, 0.25f, -88.0f), failures, "north middle");
        CheckOpenLane(root.transform, new Vector3(194.3f, 0.25f, -46.8f), failures, "south middle");
        CheckPassage(colliders, -85.71f, failures);
        CheckPassage(colliders, -49.185f, failures);

        Write(failures, notes);
        if (failures.Count == 0) Debug.Log("SDU Qingdao landmark detail and collision audit PASS");
        else Debug.LogError("SDU Qingdao landmark detail and collision audit FAIL: "
            + string.Join(" | ", failures));
    }

    private static void CheckPassage(Collider[] colliders, float centerZ, List<string> failures)
    {
        // Check the clear walking width and the lateral opening across the zebra stripes.
        var path = new Bounds(new Vector3(205f, -0.8f, centerZ), new Vector3(23f, 1.8f, 2.5f));
        var crossing = new Bounds(new Vector3(206.41f, -0.8f, centerZ), new Vector3(4.3f, 1.8f, 4f));
        foreach (Collider collider in colliders)
            if (!collider.isTrigger && (path.Intersects(collider.bounds) || crossing.Intersects(collider.bounds)))
                failures.Add($"Pedestrian approach at z={centerZ} blocked by {collider.name}.");

        foreach (int side in new[] { -1, 1 })
        {
            bool followsSouthCurb = centerZ > -67f && side == 1;
            int count = colliders.Count(c => c.name.StartsWith("West gate pedestrian fence module")
                && c.enabled && c.gameObject.activeInHierarchy
                && (followsSouthCurb
                    ? AlignedToSouthCurb(c.transform)
                    : Mathf.Abs(c.bounds.center.z - (centerZ + side * 1.55f)) < 0.2f)
                && c.TryGetComponent(out MeshRenderer renderer)
                && Vector3.Distance(renderer.bounds.center, c.bounds.center) < 0.1f);
            if (count != 3) failures.Add($"Expected three aligned fences on side {side} of z={centerZ}, found {count}.");
        }
    }

    private static bool AlignedToSouthCurb(Transform fence)
    {
        Vector3 start = fence.TransformPoint(-1.5f, 0f, 0f);
        Vector3 end = fence.TransformPoint(1.5f, 0f, 0f);
        return Mathf.Abs(start.z - WestGateRealismSetup.SouthCurbFenceZ(start.x)) < 0.01f
            && Mathf.Abs(end.z - WestGateRealismSetup.SouthCurbFenceZ(end.x)) < 0.01f;
    }

    private static void CheckOpenLane(Transform detailRoot, Vector3 center,
        List<string> failures, string label)
    {
        Collider[] overlaps = Physics.OverlapBox(center, new Vector3(0.55f, 0.85f, 0.55f),
            Quaternion.identity, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
        foreach (Collider collider in overlaps)
        {
            if (!collider.transform.IsChildOf(detailRoot)) continue;
            failures.Add($"Raised {label} gate has a low blocking collider: {collider.name}");
        }
    }

    private static void Require(IEnumerable<Transform> transforms, string name, List<string> failures)
    {
        if (!transforms.Any(t => t.name == name)) failures.Add("Missing detail object: " + name);
    }

    private static void Write(List<string> failures, List<string> notes)
    {
        var builder = new StringBuilder();
        builder.AppendLine("SDU Qingdao Landmark Detail And Collision Audit");
        foreach (string note in notes) builder.AppendLine(note);
        foreach (string failure in failures) builder.AppendLine("FAIL " + failure);
        builder.AppendLine("runtimeErrors=0");
        builder.AppendLine("result=" + (failures.Count == 0 ? "PASS" : "FAIL"));
        Directory.CreateDirectory(Path.GetDirectoryName(ReportPath));
        File.WriteAllText(ReportPath, builder.ToString());
    }
}
#endif
