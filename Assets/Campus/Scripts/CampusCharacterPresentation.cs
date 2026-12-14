using UnityEngine;

// One source of truth for model-space conventions.  FBX forward axes, native
// heights and stride scales are properties of an individual character, so
// they must never be corrected with one global 180-degree rotation.
public static class CampusCharacterPresentation
{
    public readonly struct Profile
    {
        public readonly float yawDegrees;
        public readonly float heightMetres;
        public readonly float walkingReferenceSpeed;

        public Profile(float yaw, float height, float referenceSpeed)
        {
            yawDegrees = yaw;
            heightMetres = height;
            walkingReferenceSpeed = referenceSpeed;
        }
    }

    public static Profile Resolve(string resourceName)
    {
        const string npc = "npc_casual_set_00/Prefabs/";
        switch (resourceName)
        {
            case npc + "npc_csl_00_character_01m_01": return new Profile(0f, 1.78f, 1.42f);
            case npc + "npc_csl_00_character_01m_02": return new Profile(0f, 1.76f, 1.42f);
            case npc + "npc_csl_00_character_01m_03": return new Profile(0f, 1.80f, 1.42f);
            case npc + "npc_csl_00_character_02m_01": return new Profile(0f, 1.77f, 1.42f);
            case npc + "npc_csl_00_character_02m_02": return new Profile(0f, 1.79f, 1.42f);
            case npc + "npc_csl_00_character_02m_03": return new Profile(0f, 1.75f, 1.42f);
            case npc + "npc_csl_00_character_01f_01": return new Profile(0f, 1.75f, 1.38f);
            case npc + "npc_csl_00_character_01f_02": return new Profile(0f, 1.77f, 1.38f);
            case npc + "npc_csl_00_character_01f_03": return new Profile(0f, 1.76f, 1.38f);
            case npc + "npc_csl_00_character_02f_01": return new Profile(0f, 1.78f, 1.38f);
            case npc + "npc_csl_00_character_02f_02": return new Profile(0f, 1.75f, 1.38f);
            case npc + "npc_csl_00_character_02f_03": return new Profile(0f, 1.79f, 1.38f);
            case "GateVanguard": return new Profile(0f, 1.82f, 1.02f);
            case "GateXbot": return new Profile(0f, 1.76f, 0.98f);
            case "CampusHumanoid": return new Profile(0f, 1.79f, 1.00f);
            case "JacketWalker": return new Profile(0f, 1.77f, 1.00f);
            case "PlaidWalker": return new Profile(0f, 1.72f, 0.96f);
            case "WestGateWalker": return new Profile(0f, 1.74f, 0.96f);
            default: return new Profile(0f, 1.76f, 1.00f);
        }
    }

    public static void ScaleToHeight(Transform visualRoot, GameObject model, float targetHeight)
    {
        if (!TryGetBounds(model, out var bounds) || bounds.size.y < 0.01f) return;
        float factor = Mathf.Clamp(targetHeight / bounds.size.y, 0.25f, 3f);
        visualRoot.localScale *= factor;
    }

    // The movement root is authored on the walkable surface.  Align the
    // lowest rendered point after the first evaluated pose so a differently
    // authored FBX origin cannot put shoes below or above that surface.
    public static void AlignFeetToMovementRoot(Transform visualRoot, GameObject model)
    {
        if (visualRoot.parent == null || !TryGetBounds(model, out var bounds)) return;
        float worldOffset = visualRoot.parent.position.y - bounds.min.y;
        Vector3 localOffset = visualRoot.parent.InverseTransformVector(Vector3.up * worldOffset);
        visualRoot.localPosition += Vector3.up * localOffset.y;
    }

    public static bool TryGetBounds(GameObject model, out Bounds bounds)
    {
        var renderers = model.GetComponentsInChildren<Renderer>(true);
        if (renderers.Length == 0)
        {
            bounds = default;
            return false;
        }
        bounds = renderers[0].bounds;
        for (int i = 1; i < renderers.Length; i++) bounds.Encapsulate(renderers[i].bounds);
        return true;
    }
}
