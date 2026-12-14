using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;

// Builds a private navigation mesh from marked road/paving meshes only.  It is
// intentionally independent from the player's walkable ground: lawns remain
// physically safe for the player, while NPC patrol planning cannot use them.
public static class CampusRoadNavigation
{
    private static NavMeshData roadData;
    private static NavMeshDataInstance roadInstance;
    private static bool buildAttempted;

    public static bool TryBuildPatrol(Vector3[] authoredAnchors, out Vector3[] patrol)
    {
        patrol = null;
        if (authoredAnchors == null || authoredAnchors.Length < 2 || !EnsureBuilt()) return false;

        var sampled = new List<Vector3>(authoredAnchors.Length);
        for (int i = 0; i < authoredAnchors.Length; i++)
        {
            if (!NavMesh.SamplePosition(authoredAnchors[i], out NavMeshHit hit, 48f,
                NavMesh.AllAreas)) continue;
            // The player's approved area includes short exterior stubs beyond
            // both gates.  NPCs must never inherit those extra rectangles when
            // their authored anchors are projected onto the road NavMesh.
            if (!CampusPlayableArea.IsNpcAllowed(hit.position, -1.2f)) continue;
            bool duplicate = false;
            for (int existing = 0; existing < sampled.Count; existing++)
                if (Vector3.ProjectOnPlane(sampled[existing] - hit.position, Vector3.up)
                    .sqrMagnitude < 1f) { duplicate = true; break; }
            if (!duplicate) sampled.Add(hit.position);
        }
        if (sampled.Count < 2) return false;

        // A guaranteed reversible out-and-back patrol is more robust than
        // joining four independent anchors that may lie on disconnected paving
        // islands.  Pick the longest connected pair so each NPC still covers a
        // useful section of its assigned district.
        Vector3[] longestCorners = null;
        float longestLength = 0f;
        for (int from = 0; from < sampled.Count; from++)
        for (int to = from + 1; to < sampled.Count; to++)
        {
            var path = new NavMeshPath();
            if (!NavMesh.CalculatePath(sampled[from], sampled[to], NavMesh.AllAreas, path)
                || path.status != NavMeshPathStatus.PathComplete || path.corners.Length < 2
                || !PathStaysInsideCampus(path.corners))
                continue;
            float length = 0f;
            for (int corner = 1; corner < path.corners.Length; corner++)
                length += Vector3.Distance(path.corners[corner - 1], path.corners[corner]);
            if (length <= longestLength) continue;
            longestLength = length;
            longestCorners = path.corners;
        }
        if (longestCorners == null || longestLength < 3f) return false;

        var forward = new List<Vector3>(Mathf.CeilToInt(longestLength) + 4);
        for (int corner = 0; corner < longestCorners.Length - 1; corner++)
            AppendRoadSegment(forward, longestCorners[corner], longestCorners[corner + 1]);
        AppendRoadPoint(forward, longestCorners[longestCorners.Length - 1]);
        if (forward.Count < 3) return false;

        var loop = new List<Vector3>(forward.Count * 2 - 2);
        loop.AddRange(forward);
        for (int i = forward.Count - 2; i > 0; i--) loop.Add(forward[i]);
        patrol = loop.ToArray();
        return patrol.Length >= 3;
    }

    private static bool PathStaysInsideCampus(Vector3[] corners)
    {
        for (int corner = 0; corner < corners.Length - 1; corner++)
        {
            float distance = Vector3.Distance(corners[corner], corners[corner + 1]);
            int steps = Mathf.Max(1, Mathf.CeilToInt(distance / 0.75f));
            for (int step = 0; step <= steps; step++)
                if (!CampusPlayableArea.IsNpcAllowed(Vector3.Lerp(corners[corner],
                    corners[corner + 1], step / (float)steps), -1.2f)) return false;
        }
        return true;
    }

    private static bool EnsureBuilt()
    {
        if (roadInstance.valid && roadData != null) return true;
        if (buildAttempted) return false;
        buildAttempted = true;

        CampusRoadSurface[] roads = Object.FindObjectsByType<CampusRoadSurface>(
            FindObjectsInactive.Include);
        var sources = new List<NavMeshBuildSource>(roads.Length);
        for (int i = 0; i < roads.Length; i++)
        {
            MeshCollider collider = roads[i].GetComponent<MeshCollider>();
            if (collider == null || collider.sharedMesh == null || !collider.enabled) continue;
            sources.Add(new NavMeshBuildSource
            {
                shape = NavMeshBuildSourceShape.Mesh,
                sourceObject = collider.sharedMesh,
                transform = collider.transform.localToWorldMatrix,
                area = 0,
                component = collider
            });
        }
        if (sources.Count == 0) return false;

        NavMeshBuildSettings settings = NavMesh.GetSettingsCount() > 0
            ? NavMesh.GetSettingsByIndex(0) : NavMesh.CreateSettings();
        settings.agentRadius = 0.44f;
        settings.agentHeight = 1.72f;
        settings.agentSlope = 45f;
        settings.agentClimb = 0.30f;
        settings.minRegionArea = 0.25f;
        settings.overrideVoxelSize = true;
        settings.voxelSize = 0.16f;
        settings.overrideTileSize = true;
        settings.tileSize = 128;

        // Covers exactly the approved union plus a small rasterization margin.
        var bounds = new Bounds(new Vector3(-127.5f, 10f, 365f),
            new Vector3(1045f, 120f, 1130f));
        roadData = NavMeshBuilder.BuildNavMeshData(settings, sources, bounds,
            Vector3.zero, Quaternion.identity);
        if (roadData == null) return false;
        roadData.name = "Campus NPC Road Navigation";
        roadInstance = NavMesh.AddNavMeshData(roadData);
        Debug.Log("CAMPUS_ROAD_NAVMESH BUILT sources=" + sources.Count);
        return roadInstance.valid;
    }

    private static void AppendRoadSegment(List<Vector3> output, Vector3 start, Vector3 end)
    {
        float distance = Vector3.Distance(start, end);
        int steps = Mathf.Max(1, Mathf.CeilToInt(distance / 0.72f));
        for (int step = 0; step < steps; step++)
            AppendRoadPoint(output, Vector3.Lerp(start, end, step / (float)steps));
    }

    private static void AppendRoadPoint(List<Vector3> output, Vector3 point)
    {
        if (CampusRoadSurface.TryFindRoad(point, 6f, 12f, 12f, out RaycastHit road))
        {
            // The NavMesh X/Z already lies on a road source.  Preserve it and
            // use the ray only for height; a seam-neighbour ray can otherwise
            // shift a boundary route outside the campus by up to 1.1 metres.
            point.y = road.point.y + 0.015f;
        }
        else if (CampusRoadSurface.TryFindNearestRoad(point, 3f, out road))
            point = road.point + Vector3.up * 0.015f;
        else return;
        // Road search can select the opposite side of a campus gate.  Reject
        // that hit after projection as well as validating the NavMesh path.
        if (!CampusPlayableArea.IsNpcAllowed(point, -1.2f)) return;
        if (output.Count > 0
            && Vector3.ProjectOnPlane(point - output[output.Count - 1], Vector3.up)
                .sqrMagnitude < 0.04f) return;
        output.Add(point);
    }
}
