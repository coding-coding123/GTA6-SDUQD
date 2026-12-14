using UnityEngine;

// Explicitly identifies real roads, lawns, plazas and the hidden emergency
// ground. Height queries must not mistake a roof, bench, tree canopy or other
// nearly-horizontal scenery for the surface beneath a character.
[DisallowMultipleComponent]
public sealed class CampusWalkableSurface : MonoBehaviour
{
    private static readonly RaycastHit[] GroundHits = new RaycastHit[64];

    public static bool IsWalkable(Collider collider)
    {
        return collider != null && collider.GetComponent<CampusWalkableSurface>() != null;
    }

    public static bool TryFindGround(Vector3 point, float upDistance, float downDistance,
        float maximumAltitudeError, out RaycastHit bestHit)
    {
        int hitCount = Physics.RaycastNonAlloc(point + Vector3.up * upDistance, Vector3.down,
            GroundHits, upDistance + downDistance, Physics.DefaultRaycastLayers,
            QueryTriggerInteraction.Ignore);
        bestHit = default;
        float bestError = float.PositiveInfinity;
        for (int i = 0; i < hitCount; i++)
        {
            RaycastHit hit = GroundHits[i];
            if (hit.normal.y < 0.42f || hit.collider is CharacterController) continue;
            if (!IsWalkable(hit.collider)) continue;
            float error = Mathf.Abs(hit.point.y - point.y);
            if (error >= bestError) continue;
            bestError = error;
            bestHit = hit;
        }
        return bestError <= maximumAltitudeError;
    }
}
