using UnityEngine;

// Marks actual vehicle roads, paved paths, plazas and pedestrian walkways.
// NPC navigation queries this component so a route can never cut across lawn.
[DisallowMultipleComponent]
public sealed class CampusRoadSurface : MonoBehaviour
{
    // Road tests run for every moving pedestrian. RaycastAll allocated a new
    // array for every probe (hundreds of probes per frame with 60 NPCs), which
    // produced periodic garbage-collection stalls while driving. Unity physics
    // queries execute on the main thread here, so one reusable buffer is enough.
    private static readonly RaycastHit[] RoadHits = new RaycastHit[64];

    public static bool IsRoad(Collider collider)
    {
        return collider != null && collider.GetComponent<CampusRoadSurface>() != null;
    }

    public static bool TryFindRoad(Vector3 point, float upDistance, float downDistance,
        float maximumAltitudeError, out RaycastHit bestHit)
    {
        if (TryFindRoadExact(point, upDistance, downDistance, maximumAltitudeError,
            out bestHit)) return true;

        // Blender exports adjacent road strips as separate meshes and leaves
        // occasional sub-half-metre seams.  A human-sized controller can cross
        // those seams without entering a lawn, so treat a very small horizontal
        // neighbourhood as continuous paving.
        const int directions = 8;
        for (float radius = 0.35f; radius <= 1.10f; radius += 0.35f)
        for (int direction = 0; direction < directions; direction++)
        {
            float angle = direction * Mathf.PI * 2f / directions;
            Vector3 sample = point + new Vector3(Mathf.Cos(angle), 0f,
                Mathf.Sin(angle)) * radius;
            if (TryFindRoadExact(sample, upDistance, downDistance,
                maximumAltitudeError, out bestHit)) return true;
        }
        bestHit = default;
        return false;
    }

    private static bool TryFindRoadExact(Vector3 point, float upDistance, float downDistance,
        float maximumAltitudeError, out RaycastHit bestHit)
    {
        int hitCount = Physics.RaycastNonAlloc(point + Vector3.up * upDistance, Vector3.down,
            RoadHits, upDistance + downDistance, Physics.DefaultRaycastLayers,
            QueryTriggerInteraction.Ignore);
        bestHit = default;
        float bestError = float.PositiveInfinity;
        for (int i = 0; i < hitCount; i++)
        {
            RaycastHit hit = RoadHits[i];
            if (hit.normal.y < 0.42f || hit.collider is CharacterController
                || !IsRoad(hit.collider)) continue;
            float error = Mathf.Abs(hit.point.y - point.y);
            if (error >= bestError) continue;
            bestError = error;
            bestHit = hit;
        }
        return bestError <= maximumAltitudeError;
    }

    public static bool TryFindNearestRoad(Vector3 point, float maximumRadius,
        out RaycastHit bestHit)
    {
        if (TryFindRoad(point, 6f, 16f, 10f, out bestHit)) return true;

        // The old implementation cast up to 27,000 rays for every off-road
        // sample because each point on this ring recursively repeated the
        // small seam-neighbourhood search.  One exact vertical query per ring
        // point preserves the search coverage while avoiding that 49x cost.
        // Do not use Collider.ClosestPoint here: the imported road meshes are
        // intentionally non-convex, which Unity does not support for that API.
        // A phase-shifted coarse ring finds normal 2-4 m campus paths without
        // the former 20 x 34 exhaustive ray grid. Callers use the result as a
        // nearby projection, not as a centimetre-accurate closest point.
        const int directions = 12;
        const float radiusStep = 2.5f;
        int ring = 0;
        for (float radius = radiusStep; radius <= maximumRadius; radius += radiusStep, ring++)
        for (int i = 0; i < directions; i++)
        {
            float angle = (i + (ring & 1) * 0.5f) * Mathf.PI * 2f / directions;
            Vector3 sample = point + new Vector3(Mathf.Cos(angle), 0f,
                Mathf.Sin(angle)) * radius;
            if (!CampusPlayableArea.IsAllowed(sample, -0.2f)) continue;
            if (TryFindRoadExact(sample, 8f, 18f, 12f, out bestHit)) return true;
        }
        bestHit = default;
        return false;
    }
}
