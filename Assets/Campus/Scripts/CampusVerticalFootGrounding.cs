using System;
using System.Collections.Generic;
using UnityEngine;

// Aligns a rendered humanoid to its physical movement root without editing
// hips, knees, ankles, foot yaw, or horizontal placement. Players are aligned
// once after their first evaluated pose and then remain rigidly attached to
// the CharacterController; NPCs retain per-frame sole contact correction.
[DisallowMultipleComponent]
[DefaultExecutionOrder(200)]
public sealed class CampusVerticalFootGrounding : MonoBehaviour
{
    private readonly struct SoleProbe
    {
        public readonly Transform bone;
        public readonly Vector3 localPoint;

        public SoleProbe(Transform sourceBone, Vector3 sourceLocalPoint)
        {
            bone = sourceBone;
            localPoint = sourceLocalPoint;
        }
    }

    [Min(0f)] public float soleClearance = 0.012f;
    [Min(0.05f)] public float maximumCorrectionPerFrame = 0.45f;

    private Transform movementRoot;
    private GameObject model;
    private Transform leftFoot;
    private Transform rightFoot;
    private CharacterController controller;
    private CampusCombatant combatant;
    private CampusPlayerAvatar playerAvatar;
    private Animator animator;
    private SoleProbe[] soleProbes = Array.Empty<SoleProbe>();
    private bool useRealtimeDeformedSole;
    private SkinnedMeshRenderer[] realtimeSkinned = Array.Empty<SkinnedMeshRenderer>();
    private Mesh[] realtimeBakedMeshes = Array.Empty<Mesh>();
    private List<Vector3>[] realtimeVertices = Array.Empty<List<Vector3>>();
    private int[][] realtimeSoleVertexIndices = Array.Empty<int[]>();
    private MeshFilter[] realtimeStaticMeshes = Array.Empty<MeshFilter>();
    private bool playerGroundingInitialized;
    private bool playerIdle;
    private bool playerMotionGrounded = true;
    private float playerRequiredPeakLocalY;
    private float playerInitializationEndsAt;
    private float playerBaseLocalY;
    private float playerReferenceRootGap;

    public bool HasSoleMeasurement { get; private set; }
    public float DebugSoleY { get; private set; }
    public float DebugGroundY { get; private set; }
    public float DebugSoleGap => HasSoleMeasurement ? DebugSoleY - DebugGroundY
        : float.PositiveInfinity;

    public void Initialize(Transform root, GameObject renderedModel)
    {
        movementRoot = root;
        controller = movementRoot != null ? movementRoot.GetComponent<CharacterController>() : null;
        combatant = movementRoot != null ? movementRoot.GetComponent<CampusCombatant>() : null;
        playerAvatar = movementRoot != null
            ? movementRoot.GetComponent<CampusPlayerAvatar>() : null;
        model = renderedModel;
        // Sample the actually deformed geometry for every active rendered
        // humanoid.  The NPC director disables distant visual roots, so this
        // work is paid only for characters that can be seen.  A calibrated
        // ankle/toe proxy is not sufficient for the imported run clips: at
        // some phases the visible shoe differs from that estimate by almost
        // forty centimetres.
        useRealtimeDeformedSole = movementRoot != null
            && (playerAvatar != null
                || movementRoot.GetComponent<CampusPedestrian>() != null);
        animator = model != null ? model.GetComponentInChildren<Animator>() : null;
        if (animator == null || !animator.isHuman) return;
        leftFoot = animator.GetBoneTransform(HumanBodyBones.LeftFoot);
        rightFoot = animator.GetBoneTransform(HumanBodyBones.RightFoot);
        Transform leftToes = animator.GetBoneTransform(HumanBodyBones.LeftToes);
        Transform rightToes = animator.GetBoneTransform(HumanBodyBones.RightToes);
        if (useRealtimeDeformedSole)
            InitializeRealtimeSampler(leftToes, rightToes);

        float exactSoleY;
        if (!TryGetDeformedSoleY(model, out exactSoleY)
            && CampusCharacterPresentation.TryGetBounds(model, out Bounds bounds))
            exactSoleY = bounds.min.y;
        if (!float.IsFinite(exactSoleY)) return;

        // The director may cull a distant NPC's visual before its first
        // LateUpdate.  Align the prefab pose immediately so an inactive visual
        // cannot retain a bad imported FBX origin while its movement root
        // continues along the road.  When it becomes visible, the per-frame
        // sampler below takes over before rendering.
        float initialCorrection = movementRoot.position.y + soleClearance - exactSoleY;
        if (float.IsFinite(initialCorrection))
            transform.position += Vector3.up * initialCorrection;
        // The playable avatar gets a short, one-time initialization window.
        // This lets a newly enabled CharacterController settle from its spawn
        // clearance and lets the animation graph evaluate one gait cycle. We
        // retain the highest safe visual-root position observed in that window
        // and then lock it permanently.
        playerGroundingInitialized = playerAvatar == null;
        // Do not seed the peak with the unevaluated FBX/default pose. Its shoe
        // height can differ from the real idle pose by several centimetres and
        // would permanently lock the character above the road.
        playerRequiredPeakLocalY = float.NegativeInfinity;
        playerInitializationEndsAt = Time.time + 0.72f;
        playerBaseLocalY = transform.localPosition.y;
        playerReferenceRootGap = float.NaN;

        var probes = new List<SoleProbe>(4);
        AddProbe(probes, leftFoot, exactSoleY);
        AddProbe(probes, leftToes, exactSoleY);
        AddProbe(probes, rightFoot, exactSoleY);
        AddProbe(probes, rightToes, exactSoleY);
        soleProbes = probes.ToArray();
    }

    // The player presentation owns the locomotion blend, so it tells the
    // grounding system whether the authored jump pose is airborne.  Gait
    // changes deliberately do not restart vertical calibration: re-aligning
    // the complete body to each walk/run phase is the source of visible bob.
    public void SetPlayerMotion(float metresPerSecond, bool isGrounded)
    {
        if (playerAvatar == null) return;
        playerMotionGrounded = isGrounded;
        playerIdle = Mathf.Abs(metresPerSecond) < 0.08f;
    }

    private void LateUpdate()
    {
        if (movementRoot == null || model == null || leftFoot == null || rightFoot == null) return;

        // Renderer.bounds is a conservative static box for a skinned mesh; its
        // bottom can sit far below the animated shoes and previously made a
        // hovering character look "correct" to the audit.  Local probes bound
        // to ankle/toe bones are calibrated from actual baked vertices once,
        // then follow foot pitch without a per-frame mesh bake.
        if (!TryMeasureSoleY(out float soleY)) return;
        // A prone defeated body may have a shoulder or hand below both shoes.
        // Baking is acceptable for the small number of corpses and preserves
        // the established fall-and-hold behaviour without taxing all walkers.
        if (combatant != null && combatant.IsDefeated
            && TryGetDeformedMinimumY(model, out float proneMinimum))
            soleY = proneMinimum;
        float targetSoleY = movementRoot.position.y + soleClearance;
        // A grounded CharacterController reports its lower hemisphere at the
        // movement root, but kerbs, imported lawn seams and safety-ground
        // fallback can leave a small offset. Resolve the real marked surface
        // directly so the shoes, rather than the invisible controller, are the
        // visual authority. In the air we retain the authored root-to-feet
        // relation and never pull a jump back to the floor.
        if (controller != null && controller.enabled && controller.isGrounded
            && CampusWalkableSurface.TryFindGround(movementRoot.position, 0.4f, 0.55f,
                0.55f, out RaycastHit ground))
            targetSoleY = ground.point.y + soleClearance;

        float error = targetSoleY - soleY;
        if (!float.IsFinite(error)) return;
        float correction;
        if (playerAvatar != null && playerMotionGrounded
            && controller != null && controller.enabled && controller.isGrounded)
            correction = ApplyStablePlayerCorrection(error, soleY,
                targetSoleY - soleClearance);
        else
        {
            // NPCs retain direct correction because their visual roots are
            // distance-culled and their clips do not exhibit the player's
            // malformed outlier vertex. Airborne players retain the authored
            // jump relationship and receive no floor pull.
            correction = playerAvatar != null ? 0f : useRealtimeDeformedSole ? error
                : Mathf.Clamp(error, -maximumCorrectionPerFrame,
                    maximumCorrectionPerFrame);
            transform.position += Vector3.up * correction;
        }
        DebugSoleY = soleY + correction;
        DebugGroundY = targetSoleY - soleClearance;
        HasSoleMeasurement = true;
    }

    public bool TryMeasureSoleY(out float soleY)
    {
        if (useRealtimeDeformedSole && TryGetRealtimeDeformedMinimumY(out soleY))
            return true;
        soleY = float.PositiveInfinity;
        for (int i = 0; i < soleProbes.Length; i++)
        {
            SoleProbe probe = soleProbes[i];
            if (probe.bone == null) continue;
            soleY = Mathf.Min(soleY, probe.bone.TransformPoint(probe.localPoint).y);
        }
        return float.IsFinite(soleY);
    }

    private float ApplyStablePlayerCorrection(float error, float soleY, float groundY)
    {
        float parentScaleY = transform.parent != null
            ? Mathf.Max(0.0001f, Mathf.Abs(transform.parent.lossyScale.y)) : 1f;
        // localY + error is independent of the correction applied last frame;
        // it is the visual-root height required by the current shoe pose.
        float requiredLocalY = transform.localPosition.y + error / parentScaleY;
        if (!float.IsFinite(requiredLocalY)) return 0f;
        float before = transform.localPosition.y;
        float currentRootGap = movementRoot.position.y - groundY;
        float after;
        if (!playerGroundingInitialized)
        {
            // During the one-time startup window, retain the highest safe pose
            // after the CharacterController and idle graph have both settled.
            // This calibration is per role and never restarts on gait changes.
            playerRequiredPeakLocalY = Mathf.Max(playerRequiredPeakLocalY, requiredLocalY);
            after = playerRequiredPeakLocalY;
            if (Time.time >= playerInitializationEndsAt)
            {
                playerGroundingInitialized = true;
                playerBaseLocalY = after;
                playerReferenceRootGap = currentRootGap;
            }
        }
        else
        {
            // CharacterController can temporarily ride several centimetres
            // above imported courtyards/steps, while teleporting or lawn seams
            // can leave its root lower than at calibration. Compensate only
            // that physical root-to-ground discrepancy. The gait's changing
            // foot height is not part of this equation, so it cannot bob the
            // complete rendered body once per step.
            float referenceGap = float.IsFinite(playerReferenceRootGap)
                ? playerReferenceRootGap : currentRootGap;
            after = playerBaseLocalY + (referenceGap - currentRootGap) / parentScaleY;

            // Imported surfaces may disagree slightly with the controller's
            // contact plane. Never allow the currently supporting shoe to
            // penetrate, but do not pull natural run-flight frames downward.
            float predictedSoleY = soleY + (after - before) * parentScaleY;
            // Leave a 4 mm geometric tolerance so a normal run contact frame
            // cannot trigger a whole-body correction. Real lawn penetration
            // (previously 38-40 mm) still exceeds this by an order of magnitude
            // and is corrected immediately.
            float minimumSoleY = groundY - 0.004f;
            // Idle clips may settle above the calibrated running pose.
            if (playerIdle && predictedSoleY > groundY + soleClearance + 0.008f)
                after = requiredLocalY;
            if (predictedSoleY < minimumSoleY)
                after += (minimumSoleY - predictedSoleY) / parentScaleY;
        }
        Vector3 local = transform.localPosition;
        local.y = after;
        transform.localPosition = local;
        return (after - before) * parentScaleY;
    }

    private void InitializeRealtimeSampler(Transform leftToes, Transform rightToes)
    {
        realtimeSkinned = model.GetComponentsInChildren<SkinnedMeshRenderer>(true);
        realtimeBakedMeshes = new Mesh[realtimeSkinned.Length];
        realtimeVertices = new List<Vector3>[realtimeSkinned.Length];
        realtimeSoleVertexIndices = new int[realtimeSkinned.Length][];
        for (int i = 0; i < realtimeSkinned.Length; i++)
        {
            realtimeBakedMeshes[i] = new Mesh { name = "Player Realtime Sole Mesh" };
            int capacity = realtimeSkinned[i].sharedMesh != null
                ? realtimeSkinned[i].sharedMesh.vertexCount : 0;
            realtimeVertices[i] = new List<Vector3>(capacity);
            realtimeSoleVertexIndices[i] = BuildSoleVertexIndices(realtimeSkinned[i],
                leftFoot, rightFoot, leftToes, rightToes);
        }
        MeshRenderer[] staticRenderers = model.GetComponentsInChildren<MeshRenderer>(true);
        var filters = new List<MeshFilter>(staticRenderers.Length);
        for (int i = 0; i < staticRenderers.Length; i++)
        {
            MeshFilter filter = staticRenderers[i].GetComponent<MeshFilter>();
            if (filter != null && filter.sharedMesh != null) filters.Add(filter);
        }
        realtimeStaticMeshes = filters.ToArray();
    }

    private bool TryGetRealtimeDeformedMinimumY(out float minimumY)
    {
        minimumY = float.PositiveInfinity;
        for (int rendererIndex = 0; rendererIndex < realtimeSkinned.Length; rendererIndex++)
        {
            SkinnedMeshRenderer renderer = realtimeSkinned[rendererIndex];
            Mesh baked = realtimeBakedMeshes[rendererIndex];
            if (renderer == null || renderer.sharedMesh == null || baked == null) continue;
            renderer.BakeMesh(baked);
            List<Vector3> vertices = realtimeVertices[rendererIndex];
            vertices.Clear();
            baked.GetVertices(vertices);
            Matrix4x4 localToWorld = renderer.transform.localToWorldMatrix;
            int[] indices = realtimeSoleVertexIndices[rendererIndex];
            for (int selected = 0; selected < indices.Length; selected++)
            {
                int vertex = indices[selected];
                if ((uint)vertex >= (uint)vertices.Count) continue;
                minimumY = Mathf.Min(minimumY,
                    localToWorld.MultiplyPoint3x4(vertices[vertex]).y);
            }
        }
        return float.IsFinite(minimumY);
    }

    private static void AddProbe(List<SoleProbe> probes, Transform bone, float soleY)
    {
        if (bone == null) return;
        Vector3 worldPoint = bone.position;
        worldPoint.y = soleY;
        probes.Add(new SoleProbe(bone, bone.InverseTransformPoint(worldPoint)));
    }

    // Returns only vertices belonging to shoes/feet. A global mesh minimum is
    // unsafe for a retargeted humanoid: one malformed or accessory vertex in
    // the Adventurer rig moves several metres during the run clip even though
    // the visible legs and pelvis stay stable.
    public static bool TryGetDeformedSoleY(GameObject target, out float minimumY)
    {
        minimumY = float.PositiveInfinity;
        if (target == null) return false;
        Animator targetAnimator = target.GetComponentInChildren<Animator>(true);
        if (targetAnimator == null || !targetAnimator.isHuman) return false;
        Transform targetLeftFoot = targetAnimator.GetBoneTransform(HumanBodyBones.LeftFoot);
        Transform targetRightFoot = targetAnimator.GetBoneTransform(HumanBodyBones.RightFoot);
        Transform targetLeftToes = targetAnimator.GetBoneTransform(HumanBodyBones.LeftToes);
        Transform targetRightToes = targetAnimator.GetBoneTransform(HumanBodyBones.RightToes);

        SkinnedMeshRenderer[] skinned = target.GetComponentsInChildren<SkinnedMeshRenderer>(true);
        for (int rendererIndex = 0; rendererIndex < skinned.Length; rendererIndex++)
        {
            SkinnedMeshRenderer renderer = skinned[rendererIndex];
            if (renderer == null || renderer.sharedMesh == null) continue;
            int[] indices = BuildSoleVertexIndices(renderer, targetLeftFoot,
                targetRightFoot, targetLeftToes, targetRightToes);
            if (indices.Length == 0) continue;
            var baked = new Mesh { name = "Temporary Deformed Sole Mesh" };
            renderer.BakeMesh(baked);
            Vector3[] vertices = baked.vertices;
            Matrix4x4 localToWorld = renderer.transform.localToWorldMatrix;
            for (int selected = 0; selected < indices.Length; selected++)
            {
                int vertex = indices[selected];
                if ((uint)vertex >= (uint)vertices.Length) continue;
                minimumY = Mathf.Min(minimumY,
                    localToWorld.MultiplyPoint3x4(vertices[vertex]).y);
            }
            if (Application.isPlaying) Destroy(baked); else DestroyImmediate(baked);
        }
        return float.IsFinite(minimumY);
    }

    private static int[] BuildSoleVertexIndices(SkinnedMeshRenderer renderer,
        Transform targetLeftFoot, Transform targetRightFoot,
        Transform targetLeftToes, Transform targetRightToes)
    {
        if (renderer == null || renderer.sharedMesh == null) return Array.Empty<int>();
        Mesh mesh = renderer.sharedMesh;
        Transform[] bones = renderer.bones;
        BoneWeight[] weights = mesh.boneWeights;
        var selectedBones = new bool[bones.Length];
        int selectedBoneCount = 0;
        for (int boneIndex = 0; boneIndex < bones.Length; boneIndex++)
        {
            Transform bone = bones[boneIndex];
            bool selected = IsFootBone(bone, targetLeftFoot, targetLeftToes)
                || IsFootBone(bone, targetRightFoot, targetRightToes);
            selectedBones[boneIndex] = selected;
            if (selected) selectedBoneCount++;
        }

        var indices = new List<int>(Mathf.Max(16, mesh.vertexCount / 12));
        if (selectedBoneCount > 0 && weights.Length == mesh.vertexCount)
        {
            for (int vertex = 0; vertex < weights.Length; vertex++)
            {
                BoneWeight weight = weights[vertex];
                float footWeight = SelectedWeight(weight.boneIndex0, weight.weight0, selectedBones)
                    + SelectedWeight(weight.boneIndex1, weight.weight1, selectedBones)
                    + SelectedWeight(weight.boneIndex2, weight.weight2, selectedBones)
                    + SelectedWeight(weight.boneIndex3, weight.weight3, selectedBones);
                if (footWeight >= 0.28f) indices.Add(vertex);
            }
        }
        if (indices.Count >= 8) return indices.ToArray();

        // Some optimized meshes do not expose useful legacy BoneWeight data.
        // Fall back to a one-time geometric selection around the humanoid foot
        // pivots, never to the global minimum that caused the reported bounce.
        indices.Clear();
        var baked = new Mesh { name = "Temporary Sole Selection Mesh" };
        renderer.BakeMesh(baked);
        Vector3[] vertices = baked.vertices;
        Matrix4x4 localToWorld = renderer.transform.localToWorldMatrix;
        for (int vertex = 0; vertex < vertices.Length; vertex++)
        {
            Vector3 world = localToWorld.MultiplyPoint3x4(vertices[vertex]);
            if (NearFoot(world, targetLeftFoot) || NearFoot(world, targetRightFoot)
                || NearFoot(world, targetLeftToes) || NearFoot(world, targetRightToes))
                indices.Add(vertex);
        }
        if (Application.isPlaying) Destroy(baked); else DestroyImmediate(baked);
        return indices.ToArray();
    }

    private static bool IsFootBone(Transform bone, Transform foot, Transform toes)
    {
        if (bone == null) return false;
        return bone == foot || bone == toes
            || (foot != null && bone.IsChildOf(foot));
    }

    private static float SelectedWeight(int boneIndex, float weight, bool[] selectedBones)
    {
        return boneIndex >= 0 && boneIndex < selectedBones.Length
            && selectedBones[boneIndex] ? weight : 0f;
    }

    private static bool NearFoot(Vector3 vertex, Transform foot)
    {
        if (foot == null) return false;
        Vector2 delta = new Vector2(vertex.x - foot.position.x,
            vertex.z - foot.position.z);
        return delta.sqrMagnitude <= 0.38f * 0.38f
            && vertex.y >= foot.position.y - 0.30f
            && vertex.y <= foot.position.y + 0.32f;
    }

    // Exact deformed geometry is intentionally used for calibration and audit,
    // not every frame.  It catches the visible hover that Renderer.bounds hid.
    public static bool TryGetDeformedMinimumY(GameObject target, out float minimumY)
    {
        minimumY = float.PositiveInfinity;
        if (target == null) return false;

        SkinnedMeshRenderer[] skinned = target.GetComponentsInChildren<SkinnedMeshRenderer>(true);
        for (int rendererIndex = 0; rendererIndex < skinned.Length; rendererIndex++)
        {
            SkinnedMeshRenderer renderer = skinned[rendererIndex];
            if (renderer == null || renderer.sharedMesh == null) continue;
            var baked = new Mesh { name = "Temporary Sole Audit Mesh" };
            renderer.BakeMesh(baked);
            Vector3[] vertices = baked.vertices;
            Matrix4x4 localToWorld = renderer.transform.localToWorldMatrix;
            for (int vertex = 0; vertex < vertices.Length; vertex++)
                minimumY = Mathf.Min(minimumY,
                    localToWorld.MultiplyPoint3x4(vertices[vertex]).y);
            if (Application.isPlaying) Destroy(baked); else DestroyImmediate(baked);
        }

        MeshRenderer[] meshes = target.GetComponentsInChildren<MeshRenderer>(true);
        for (int rendererIndex = 0; rendererIndex < meshes.Length; rendererIndex++)
        {
            MeshFilter filter = meshes[rendererIndex].GetComponent<MeshFilter>();
            if (filter == null || filter.sharedMesh == null) continue;
            Vector3[] vertices = filter.sharedMesh.vertices;
            Matrix4x4 localToWorld = filter.transform.localToWorldMatrix;
            for (int vertex = 0; vertex < vertices.Length; vertex++)
                minimumY = Mathf.Min(minimumY,
                    localToWorld.MultiplyPoint3x4(vertices[vertex]).y);
        }
        return float.IsFinite(minimumY);
    }

    private void OnDestroy()
    {
        for (int i = 0; i < realtimeBakedMeshes.Length; i++)
            if (realtimeBakedMeshes[i] != null) Destroy(realtimeBakedMeshes[i]);
    }
}
