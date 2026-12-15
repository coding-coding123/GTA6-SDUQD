using System;
using System.Collections.Generic;
using UnityEngine;

// One authoritative definition of the part of the Qingdao campus that the
// player and pedestrians may enter.  Rendering is intentionally independent:
// scenery outside these rectangles stays visible while collision walls and
// route validation keep gameplay inside the approved area.
[DisallowMultipleComponent]
public sealed class CampusPlayableArea : MonoBehaviour
{
    public readonly struct AreaRect
    {
        public readonly string name;
        public readonly float minX, maxX, minZ, maxZ;

        public AreaRect(string name, float minX, float maxX, float minZ, float maxZ)
        {
            this.name = name;
            this.minX = minX;
            this.maxX = maxX;
            this.minZ = minZ;
            this.maxZ = maxZ;
        }

        public bool Contains(Vector3 point, float tolerance)
        {
            return point.x >= minX - tolerance && point.x <= maxX + tolerance
                && point.z >= minZ - tolerance && point.z <= maxZ + tolerance;
        }
    }

    // Main area: west/east gate exterior stubs, Chongshi Avenue to Dunpin
    // Avenue, and every open road/courtyard between Qiuxin and Gewu Roads.
    // The two southern rectangles are exactly the user-approved additions.
    public static readonly AreaRect MainCampus =
        new AreaRect("Main Campus", -640f, 240f, -190f, 410f);
    public static readonly AreaRect WestSports =
        new AreaRect("Blue Field And Song Junfu Gym", 40f, 385f, 410f, 920f);
    public static readonly AreaRect Museum =
        new AreaRect("Museum", -185f, 0f, 410f, 585f);

    public static readonly AreaRect[] Areas = { MainCampus, WestSports, Museum };

    // Players may walk a short distance outside both the west and east gates,
    // but pedestrians must remain on the campus side.  The main gameplay
    // rectangle deliberately includes those exterior stubs, so NPC routing
    // needs this separate, stricter authority.
    public static readonly AreaRect NpcMainCampus =
        new AreaRect("NPC Main Campus Interior", -598f, 184f, -187f, 410f);

    public const float MinglunNorthEdgeZ = 585f;
    public const float BoundaryHeight = 100f;
    // A local-minimum filter below keeps split-level interpolation from ever
    // bridging above a lower road. This small offset can therefore sit close
    // enough to a lawn that a character never sinks knee-deep at a mesh hole.
    public const float SafetyOffset = 0.14f;
    // Three-metre sampling follows lawn seams, kerbs and split-level road
    // terraces without bridging a high surface over its lower neighbour.
    // These are three static meshes, so the extra vertices do not add per-frame
    // scripting cost and materially improve no-fall/no-hover protection.
    public const float SafetyGridSize = 3f;
    public const string RuntimeRootName = "Campus Approved Gameplay Area";

    public Transform RuntimeRoot { get; private set; }
    public int SafetyVertexCount { get; private set; }
    public int SafetyTriangleCount { get; private set; }
    public int BoundaryWallCount { get; private set; }

    public static bool IsAllowed(Vector3 point, float tolerance = 0f)
    {
        for (int i = 0; i < Areas.Length; i++)
            if (Areas[i].Contains(point, tolerance)) return true;
        return false;
    }

    public static bool IsRouteAllowed(Vector3[] route, float inwardMargin = 0.75f)
    {
        if (route == null || route.Length < 3) return false;
        for (int i = 0; i < route.Length; i++)
        {
            Vector3 start = route[i];
            Vector3 end = route[(i + 1) % route.Length];
            float distance = Vector3.Distance(start, end);
            int samples = Mathf.Max(1, Mathf.CeilToInt(distance / 4f));
            for (int sample = 0; sample <= samples; sample++)
                if (!IsAllowed(Vector3.Lerp(start, end, sample / (float)samples), -inwardMargin))
                    return false;
        }
        return true;
    }

    public static bool IsNpcAllowed(Vector3 point, float tolerance = 0f)
    {
        return NpcMainCampus.Contains(point, tolerance)
            || WestSports.Contains(point, tolerance)
            || Museum.Contains(point, tolerance);
    }

    public static bool IsNpcRouteAllowed(Vector3[] route, float inwardMargin = 1.5f)
    {
        if (route == null || route.Length < 3) return false;
        for (int i = 0; i < route.Length; i++)
        {
            Vector3 start = route[i];
            Vector3 end = route[(i + 1) % route.Length];
            float distance = Vector3.Distance(start, end);
            int samples = Mathf.Max(1, Mathf.CeilToInt(distance / 2f));
            for (int sample = 0; sample <= samples; sample++)
            {
                Vector3 point = Vector3.Lerp(start, end, sample / (float)samples);
                bool inside = NpcMainCampus.Contains(point, -inwardMargin)
                    || WestSports.Contains(point, -inwardMargin)
                    || Museum.Contains(point, -inwardMargin);
                if (!inside)
                    return false;
            }
        }
        return true;
    }

    public void BuildRuntimeProtection(Transform parent)
    {
        if (RuntimeRoot != null) return;
        var old = parent != null ? parent.Find(RuntimeRootName) : null;
        if (old != null) Destroy(old.gameObject);

        var root = new GameObject(RuntimeRootName);
        root.hideFlags = HideFlags.DontSave;
        if (parent != null) root.transform.SetParent(parent, false);
        RuntimeRoot = root.transform;

        BuildBoundaryWalls(RuntimeRoot);
        for (int i = 0; i < Areas.Length; i++) BuildSafetyMesh(RuntimeRoot, Areas[i]);
        Physics.SyncTransforms();
    }

    private void BuildBoundaryWalls(Transform root)
    {
        // Outer boundary of the union of the main rectangle and both approved
        // southern additions.  Open spans at z=410 connect the areas.  The
        // museum's southern wall is the north kerb of Minglun Avenue, so the
        // road and the crossed-out fields remain visible but unreachable.
        AddHorizontalWall(root, "Chongshi North Limit", -640f, 240f, -190f);
        AddVerticalWall(root, "East Exterior Limit", -640f, -190f, 410f);
        AddVerticalWall(root, "West Exterior Limit", 240f, -190f, 410f);

        AddHorizontalWall(root, "Dunpin East Closed Span", -640f, -185f, 410f);
        AddHorizontalWall(root, "Dunpin Between Additions", 0f, 40f, 410f);
        AddHorizontalWall(root, "Sports North West Return", 240f, 385f, 410f);

        AddVerticalWall(root, "Museum East Limit", -185f, 410f, MinglunNorthEdgeZ);
        AddVerticalWall(root, "Museum West Limit", 0f, 410f, MinglunNorthEdgeZ);
        AddHorizontalWall(root, "Minglun No Entry", -185f, 0f, MinglunNorthEdgeZ);

        AddVerticalWall(root, "Sports East Limit", 40f, 410f, 920f);
        AddVerticalWall(root, "Sports West Limit", 385f, 410f, 920f);
        AddHorizontalWall(root, "Sports South Limit", 40f, 385f, 920f);
    }

    private void AddHorizontalWall(Transform root, string name, float x0, float x1, float z)
    {
        float length = Mathf.Abs(x1 - x0);
        AddWall(root, name, new Vector3((x0 + x1) * 0.5f, 34f, z),
            new Vector3(length + 1f, BoundaryHeight, 1.5f));
    }

    private void AddVerticalWall(Transform root, string name, float x, float z0, float z1)
    {
        float length = Mathf.Abs(z1 - z0);
        AddWall(root, name, new Vector3(x, 34f, (z0 + z1) * 0.5f),
            new Vector3(1.5f, BoundaryHeight, length + 1f));
    }

    private void AddWall(Transform root, string name, Vector3 center, Vector3 size)
    {
        var wall = new GameObject(name);
        wall.transform.SetParent(root, false);
        wall.transform.position = center;
        wall.AddComponent<BoxCollider>().size = size;
        BoundaryWallCount++;
    }

    private void BuildSafetyMesh(Transform root, AreaRect area)
    {
        int columns = Mathf.CeilToInt((area.maxX - area.minX) / SafetyGridSize) + 1;
        int rows = Mathf.CeilToInt((area.maxZ - area.minZ) / SafetyGridSize) + 1;
        var vertices = new Vector3[columns * rows];
        var sampled = new bool[vertices.Length];

        for (int z = 0; z < rows; z++)
        {
            float worldZ = Mathf.Lerp(area.minZ, area.maxZ, z / (float)(rows - 1));
            for (int x = 0; x < columns; x++)
            {
                float worldX = Mathf.Lerp(area.minX, area.maxX, x / (float)(columns - 1));
                int index = z * columns + x;
                float estimate = EstimateGroundHeight(worldX, worldZ);
                sampled[index] = TrySampleGround(worldX, worldZ, estimate, out float groundY);
                vertices[index] = new Vector3(worldX,
                    sampled[index] ? groundY : estimate, worldZ);
            }
        }

        // Imported lawn meshes contain isolated holes. Fill an unsampled grid
        // vertex from nearby valid terrain instead of letting the fallback
        // surface acquire a large discontinuity at that hole.
        for (int z = 0; z < rows; z++)
        for (int x = 0; x < columns; x++)
        {
            int index = z * columns + x;
            if (sampled[index]) continue;
            float sum = 0f;
            int count = 0;
            for (int radius = 1; radius <= 4 && count == 0; radius++)
            for (int dz = -radius; dz <= radius; dz++)
            for (int dx = -radius; dx <= radius; dx++)
            {
                int nx = x + dx, nz = z + dz;
                if (nx < 0 || nx >= columns || nz < 0 || nz >= rows) continue;
                int neighbour = nz * columns + nx;
                if (!sampled[neighbour]) continue;
                sum += vertices[neighbour].y;
                count++;
            }
            if (count > 0) vertices[index].y = sum / count;
        }

        // Erode every support vertex to the lowest height in its immediate
        // 3 m neighbourhood. At a kerb or split-level road this keeps the
        // hidden mesh below both sides instead of making a diagonal invisible
        // ramp through the character. On flat lawns it stays only 14 cm below
        // the rendered surface, eliminating the previous knee-deep sinking.
        var protectedHeights = new float[vertices.Length];
        for (int z = 0; z < rows; z++)
        for (int x = 0; x < columns; x++)
        {
            float minimum = vertices[z * columns + x].y;
            for (int dz = -1; dz <= 1; dz++)
            for (int dx = -1; dx <= 1; dx++)
            {
                int nx = x + dx, nz = z + dz;
                if (nx < 0 || nx >= columns || nz < 0 || nz >= rows) continue;
                minimum = Mathf.Min(minimum, vertices[nz * columns + nx].y);
            }
            protectedHeights[z * columns + x] = minimum - SafetyOffset;
        }
        for (int i = 0; i < vertices.Length; i++) vertices[i].y = protectedHeights[i];

        var triangles = new int[(columns - 1) * (rows - 1) * 6];
        int triangle = 0;
        for (int z = 0; z < rows - 1; z++)
        for (int x = 0; x < columns - 1; x++)
        {
            int a = z * columns + x;
            int b = a + 1;
            int c = a + columns;
            int d = c + 1;
            triangles[triangle++] = a;
            triangles[triangle++] = c;
            triangles[triangle++] = b;
            triangles[triangle++] = b;
            triangles[triangle++] = c;
            triangles[triangle++] = d;
        }

        var mesh = new Mesh { name = area.name + " Continuous Safety Ground" };
        mesh.indexFormat = vertices.Length > 65535
            ? UnityEngine.Rendering.IndexFormat.UInt32
            : UnityEngine.Rendering.IndexFormat.UInt16;
        mesh.vertices = vertices;
        mesh.triangles = triangles;
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();
        mesh.hideFlags = HideFlags.DontSave;

        var ground = new GameObject(area.name + " Continuous Safety Ground");
        ground.transform.SetParent(root, false);
        var collider = ground.AddComponent<MeshCollider>();
        collider.sharedMesh = mesh;
        collider.convex = false;
        ground.AddComponent<CampusWalkableSurface>().IsSafetyGround = true;
        SafetyVertexCount += vertices.Length;
        SafetyTriangleCount += triangles.Length / 3;
    }

    private static bool TrySampleGround(float x, float z, float estimate, out float height)
    {
        // Cast from just above the expected terrace, not from the sky. Some
        // imported courts combine their floor, hoops and stands in one
        // MeshCollider; a sky ray returns only the upper fixture of that
        // collider, while a terrace-local ray correctly reaches the floor.
        if (TrySampleGroundPass(x, z, estimate, estimate + 1.5f, 14f, out height))
            return true;
        // A raised road terrace can sit more than 1.5 m above the regional
        // estimate. Only retry from higher up when the low ray found no floor;
        // this preserves the court-floor result and avoids its hoops/stands.
        return TrySampleGroundPass(x, z, estimate, estimate + 6f, 22f, out height);
    }

    private static bool TrySampleGroundPass(float x, float z, float estimate,
        float originY, float distance, out float height)
    {
        var hits = Physics.RaycastAll(new Vector3(x, originY, z), Vector3.down, distance,
            Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
        float bestError = float.PositiveInfinity;
        height = estimate;
        for (int i = 0; i < hits.Length; i++)
        {
            RaycastHit hit = hits[i];
            if (hit.normal.y < 0.45f || hit.collider is CharacterController) continue;
            if (!CampusWalkableSurface.IsWalkable(hit.collider)) continue;
            if (hit.collider.name.Contains("Safety", StringComparison.OrdinalIgnoreCase)) continue;
            if (hit.point.y < -9f || hit.point.y > 34f) continue;
            float error = Mathf.Abs(hit.point.y - estimate);
            if (error >= bestError) continue;
            bestError = error;
            height = hit.point.y;
        }
        return bestError < 8f;
    }

    private static float EstimateGroundHeight(float x, float z)
    {
        // The three approved regions occupy different terraces. The sports
        // district remains near 5-7 m all the way to its southern boundary;
        // only the museum terrace climbs noticeably. A previous shared
        // southward formula reached 18 m over real 5 m lawns and could create
        // an invisible elevated platform when an imported mesh had a hole.
        if (z <= MainCampus.maxZ) return -2f + (z + 100f) * 0.013f;
        if (x >= WestSports.minX) return 4.6f + (z - WestSports.minZ) * 0.004f;
        return 5.2f + (z - Museum.minZ) * 0.030f;
    }

    private void OnDrawGizmosSelected()
    {
        Gizmos.color = new Color(0.05f, 0.8f, 0.35f, 0.45f);
        for (int i = 0; i < Areas.Length; i++)
        {
            AreaRect area = Areas[i];
            var center = new Vector3((area.minX + area.maxX) * 0.5f, 0f,
                (area.minZ + area.maxZ) * 0.5f);
            var size = new Vector3(area.maxX - area.minX, 0.2f, area.maxZ - area.minZ);
            Gizmos.DrawWireCube(center, size);
        }
    }
}
