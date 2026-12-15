using UnityEngine;

// Explicitly identifies real roads, lawns, plazas and the hidden emergency
// ground. Height queries must not mistake a roof, bench, tree canopy or other
// nearly-horizontal scenery for the surface beneath a character.
[DisallowMultipleComponent]
public sealed class CampusWalkableSurface : MonoBehaviour
{
    private static readonly RaycastHit[] GroundHits = new RaycastHit[64];

    public bool IsSafetyGround { get; set; }

    public bool FlagPlatformOnly { get; set; }

    // Measured world-space bounds of the deck and three front treads.
    // The actual height always comes from the imported mesh triangle.
    private bool Supports(Vector3 point)
    {
        if (!FlagPlatformOnly) return true;
        if (point.y < -1.57f || point.y > -1.16f) return false;
        float z = Mathf.Abs(point.z + 65.231f);
        return (point.x >= -64.62f && point.x <= -59.38f && z <= 7.02f)
            || (point.x >= -59.32f && point.x <= -57.95f && z <= 2.76f);
    }

    public static bool IsWalkable(Collider collider)
    {
        return collider != null && collider.TryGetComponent(out CampusWalkableSurface surface)
            && !surface.FlagPlatformOnly;
    }

    public static bool TryFindGround(Vector3 point, float upDistance, float downDistance,
        float maximumAltitudeError, out RaycastHit bestHit)
    {
        int hitCount = Physics.RaycastNonAlloc(point + Vector3.up * upDistance, Vector3.down,
            GroundHits, upDistance + downDistance, Physics.DefaultRaycastLayers,
            QueryTriggerInteraction.Ignore);
        bestHit = default;
        float bestError = float.PositiveInfinity;
        bool bestIsSafety = true;
        // Prefer visible paving within a step of the feet, even if an
        // underlying terrain triangle is closer. Keep distant decks separate.
        for (int i = 0; i < hitCount; i++)
        {
            RaycastHit hit = GroundHits[i];
            float dy = hit.point.y - point.y;
            if (hit.normal.y < 0.42f || Mathf.Abs(dy) > maximumAltitudeError
                || !hit.collider.TryGetComponent(out CampusWalkableSurface surface)
                || !surface.Supports(hit.point)) continue;
            if (surface.IsSafetyGround && !bestIsSafety) continue;
            float error = dy >= 0f && dy <= 0.3f ? -dy : Mathf.Abs(dy);
            if (surface.IsSafetyGround == bestIsSafety && error >= bestError) continue;
            bestIsSafety = surface.IsSafetyGround;
            bestError = error;
            bestHit = hit;
        }
        return bestHit.collider != null;
    }
}
