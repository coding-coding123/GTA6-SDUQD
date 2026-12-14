using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;

// Physical campus pedestrian. A CharacterController supplies solid contact
// with the player, other pedestrians, buildings and generated tree trunks;
// authored Humanoid clips remain presentation-only and never drive the root.
[RequireComponent(typeof(CharacterController))]
[DisallowMultipleComponent]
public sealed class CampusPedestrian : MonoBehaviour
{
    private static readonly float[] AvoidanceOffsets =
    {
        -25f, 25f, -50f, 50f, -75f, 75f, -100f, 100f,
        -125f, 125f, -150f, 150f, 180f
    };

    [SerializeField] private Vector3 roadStart, roadEnd;
    [SerializeField] private Vector3[] routePoints;
    [SerializeField] private string characterModel = "WestGateWalker";
    [SerializeField] private float modelYawOffset;
    [SerializeField, Range(0, 11)] private int appearanceGroup;
    [SerializeField] private bool running;
    [Range(0f, 1f)] public float startFraction = 0.5f;
    [Min(0.1f)] public float walkSpeed = 1.25f;
    [Min(30f)] public float maximumTurnSpeed = 180f;
    [Range(0.05f, 0.8f)] public float turnSmoothTime = 0.16f;
    [Min(0.4f)] public float animationReferenceSpeed = 1.0f;

    private Vector3[] route;
    private int targetIndex;
    private float currentSpeed;
    private float turnVelocity;
    private float clipLength;
    private float verticalSpeed;
    private float avoidUntil;
    private float stuckTime;
    private float jumpCooldownUntil;
    private int avoidSide;
    private Vector3 externalVelocity;
    private Transform combatTarget;
    private bool defeated;
    private Vector3 birthPosition;
    private Quaternion birthRotation;
    private int birthTargetIndex;
    private bool hasBirthPoint;

    private PlayableGraph graph;
    private AnimationClipPlayable stride;
    private AnimationLayerMixerPlayable animationMixer;
    private AnimationClipPlayable actionPlayable;
    private AnimationClip jumpClip;
    private float actionEndTime;
    private float actionLockUntil;
    private double actionHoldSampleTime;
    private bool holdAction;
    private Quaternion standingVisualRotation = Quaternion.identity;
    private bool proceduralFallActive;

    private bool initialized;
    private Transform visualRoot;
    private GameObject model;
    private CharacterController controller;
    private Animator animator;
    private CampusVerticalFootGrounding grounding;
    private bool vehicleRagdoll;
    private readonly List<Rigidbody> ragdollBodies = new List<Rigidbody>(13);
    private readonly List<Collider> ragdollColliders = new List<Collider>(13);
    private readonly List<Joint> ragdollJoints = new List<Joint>(12);
    private readonly RaycastHit[] obstacleHits = new RaycastHit[24];

    public int AppearanceGroup => appearanceGroup;
    public bool IsRunning => running;
    public bool IsInitialized => initialized;
    public bool VisualIsVisible => visualRoot != null && visualRoot.gameObject.activeSelf;
    public string CharacterResource => characterModel;
    internal bool UsesFemaleRig => characterModel.Contains("01f_") || characterModel.Contains("02f_");
    public Vector3[] RoutePoints => route ?? routePoints;
    public CharacterController Controller => controller;
    public Transform CombatTarget => combatTarget;
    public bool IsMovementLocked => defeated || Time.time < actionLockUntil;
    public bool IsDefeated => defeated;
    public bool IsVehicleRagdoll => vehicleRagdoll;
    public float DebugCurrentSpeed => currentSpeed;
    public float DebugStuckTime => stuckTime;
    public int DebugTargetIndex => targetIndex;
    public Vector3 DebugTargetPoint => route != null && route.Length > 0
        ? route[Mathf.Clamp(targetIndex, 0, route.Length - 1)] : transform.position;
    public bool IsOnRoad => initialized && CampusRoadSurface.TryFindRoad(transform.position,
        1.8f, 3.2f, 2.2f, out _);
    public int AutomaticJumpCount { get; private set; }
    public bool HasBirthPoint => hasBirthPoint;
    public Vector3 BirthPosition => birthPosition;
    public Quaternion BirthRotation => birthRotation;

    public void Configure(string modelResource, Vector3[] points, float speed, float phase,
        int group, bool shouldRun)
    {
        characterModel = modelResource;
        routePoints = points;
        walkSpeed = speed;
        startFraction = Mathf.Repeat(phase, 1f);
        appearanceGroup = Mathf.Clamp(group, 0, 11);
        running = shouldRun;
    }

    public void SetVisualVisible(bool visible)
    {
        if (visualRoot != null && visualRoot.gameObject.activeSelf != visible)
            visualRoot.gameObject.SetActive(visible);
    }

    public void SetCombatTarget(Transform target) => combatTarget = target;
    public void ClearCombatTarget() => combatTarget = null;
    public void SetDefeated(bool value)
    {
        defeated = value;
        if (value)
        {
            currentSpeed = 0f;
            turnVelocity = 0f;
            externalVelocity = Vector3.zero;
            stuckTime = 0f;
            combatTarget = null;
        }
        else CancelCombatAction();
    }

    // Restores this particular pedestrian to the obstacle-free road sample at
    // which it first entered the world.  This is deliberately separate from
    // SetDefeated(false), so the corpse remains at the death location until the
    // combat system's full fall-and-hold interval has elapsed.
    public bool RespawnAtBirthPoint()
    {
        if (!initialized || !hasBirthPoint || controller == null) return false;

        EndVehicleRagdoll();
        controller.enabled = false;
        transform.SetPositionAndRotation(birthPosition, birthRotation);
        targetIndex = birthTargetIndex;
        currentSpeed = 0f;
        turnVelocity = 0f;
        verticalSpeed = -2f;
        externalVelocity = Vector3.zero;
        combatTarget = null;
        avoidUntil = 0f;
        stuckTime = 0f;
        jumpCooldownUntil = Time.time + 0.35f;
        controller.enabled = true;
        Physics.SyncTransforms();
        return true;
    }

    public void ApplyImpulse(Vector3 velocity)
    {
        externalVelocity += Vector3.ProjectOnPlane(velocity, Vector3.up);
    }

    // Builds a lightweight physical humanoid only for the impact/death
    // interval.  This gives car hits articulated limbs and a believable
    // airborne/fall pose without paying the cost of 60 always-active ragdolls.
    public bool BeginVehicleRagdoll(Vector3 vehicleVelocity, Vector3 contactPoint)
    {
        if (!initialized || vehicleRagdoll || animator == null || !animator.isHuman)
            return false;

        Transform hipsTransform = animator.GetBoneTransform(HumanBodyBones.Hips);
        if (hipsTransform == null) return false;

        defeated = true;
        vehicleRagdoll = true;
        currentSpeed = 0f;
        verticalSpeed = 0f;
        externalVelocity = Vector3.zero;
        combatTarget = null;
        if (controller != null) controller.enabled = false;
        if (grounding != null) grounding.enabled = false;
        if (graph.IsValid()) graph.Stop();
        animator.enabled = false;
        Physics.SyncTransforms();

        Rigidbody hips = AddRagdollPart(HumanBodyBones.Hips, HumanBodyBones.Spine,
            0.13f, 8.5f, null, false);
        Rigidbody spine = AddRagdollPart(HumanBodyBones.Spine, HumanBodyBones.Chest,
            0.12f, 7.0f, hips, false);
        Rigidbody chest = AddRagdollPart(HumanBodyBones.Chest, HumanBodyBones.Neck,
            0.15f, 10.0f, spine != null ? spine : hips, false);
        if (chest == null)
            chest = AddRagdollPart(HumanBodyBones.UpperChest, HumanBodyBones.Neck,
                0.15f, 10.0f, spine != null ? spine : hips, false);
        AddRagdollPart(HumanBodyBones.Head, HumanBodyBones.LastBone,
            0.115f, 4.0f, chest != null ? chest : spine, true);

        Rigidbody leftUpperLeg = AddRagdollPart(HumanBodyBones.LeftUpperLeg,
            HumanBodyBones.LeftLowerLeg, 0.095f, 5.5f, hips, false);
        AddRagdollPart(HumanBodyBones.LeftLowerLeg, HumanBodyBones.LeftFoot,
            0.075f, 3.5f, leftUpperLeg, false);
        Rigidbody rightUpperLeg = AddRagdollPart(HumanBodyBones.RightUpperLeg,
            HumanBodyBones.RightLowerLeg, 0.095f, 5.5f, hips, false);
        AddRagdollPart(HumanBodyBones.RightLowerLeg, HumanBodyBones.RightFoot,
            0.075f, 3.5f, rightUpperLeg, false);

        Rigidbody leftUpperArm = AddRagdollPart(HumanBodyBones.LeftUpperArm,
            HumanBodyBones.LeftLowerArm, 0.065f, 2.4f, chest, false);
        AddRagdollPart(HumanBodyBones.LeftLowerArm, HumanBodyBones.LeftHand,
            0.052f, 1.5f, leftUpperArm, false);
        Rigidbody rightUpperArm = AddRagdollPart(HumanBodyBones.RightUpperArm,
            HumanBodyBones.RightLowerArm, 0.065f, 2.4f, chest, false);
        AddRagdollPart(HumanBodyBones.RightLowerArm, HumanBodyBones.RightHand,
            0.052f, 1.5f, rightUpperArm, false);

        for (int first = 0; first < ragdollColliders.Count; first++)
        for (int second = first + 1; second < ragdollColliders.Count; second++)
            Physics.IgnoreCollision(ragdollColliders[first], ragdollColliders[second], true);

        if (hips == null || ragdollBodies.Count < 8)
        {
            EndVehicleRagdoll();
            return false;
        }

        Vector3 planar = Vector3.ProjectOnPlane(vehicleVelocity, Vector3.up);
        float launchSpeed = Mathf.Clamp(planar.magnitude * 0.58f, 4.2f, 16f);
        Vector3 launch = (planar.sqrMagnitude > 0.01f ? planar.normalized : transform.forward)
            * launchSpeed + Vector3.up * Mathf.Lerp(1.8f, 3.4f,
                Mathf.InverseLerp(3.35f, 24f, vehicleVelocity.magnitude));
        for (int i = 0; i < ragdollBodies.Count; i++)
        {
            ragdollBodies[i].linearVelocity = launch;
            float sign = (i & 1) == 0 ? -1f : 1f;
            ragdollBodies[i].angularVelocity = new Vector3(0.35f * sign,
                0.18f * (i % 3 - 1), 0.55f * -sign);
        }
        hips.AddForceAtPosition(launch * 0.42f, contactPoint, ForceMode.VelocityChange);
        return true;
    }

    private Rigidbody AddRagdollPart(HumanBodyBones bone, HumanBodyBones childBone,
        float worldRadius, float mass, Rigidbody connectedBody, bool sphere)
    {
        Transform boneTransform = animator.GetBoneTransform(bone);
        if (boneTransform == null) return null;
        if (boneTransform.GetComponent<Rigidbody>() != null) return null;

        Rigidbody part = boneTransform.gameObject.AddComponent<Rigidbody>();
        part.mass = mass;
        part.linearDamping = 0.08f;
        part.angularDamping = 0.22f;
        part.interpolation = RigidbodyInterpolation.Interpolate;
        part.collisionDetectionMode = CollisionDetectionMode.Continuous;
        part.maxAngularVelocity = 18f;
        ragdollBodies.Add(part);

        Vector3 scale = boneTransform.lossyScale;
        float averageScale = Mathf.Max(0.0001f,
            (Mathf.Abs(scale.x) + Mathf.Abs(scale.y) + Mathf.Abs(scale.z)) / 3f);
        Collider bodyCollider;
        if (sphere || childBone == HumanBodyBones.LastBone)
        {
            SphereCollider sphereCollider = boneTransform.gameObject.AddComponent<SphereCollider>();
            sphereCollider.radius = worldRadius / averageScale;
            bodyCollider = sphereCollider;
        }
        else
        {
            Transform child = animator.GetBoneTransform(childBone);
            Vector3 localEnd = child != null
                ? boneTransform.InverseTransformPoint(child.position) : Vector3.up * 0.2f;
            float length = Mathf.Max(0.08f, localEnd.magnitude);
            CapsuleCollider capsule = boneTransform.gameObject.AddComponent<CapsuleCollider>();
            capsule.center = localEnd * 0.5f;
            Vector3 absolute = new Vector3(Mathf.Abs(localEnd.x), Mathf.Abs(localEnd.y),
                Mathf.Abs(localEnd.z));
            capsule.direction = absolute.x > absolute.y && absolute.x > absolute.z ? 0
                : absolute.z > absolute.y ? 2 : 1;
            capsule.radius = Mathf.Min(worldRadius / averageScale, length * 0.42f);
            capsule.height = Mathf.Max(capsule.radius * 2f, length + capsule.radius * 1.5f);
            bodyCollider = capsule;
        }
        bodyCollider.material = null;
        ragdollColliders.Add(bodyCollider);

        if (connectedBody != null)
        {
            CharacterJoint joint = boneTransform.gameObject.AddComponent<CharacterJoint>();
            joint.connectedBody = connectedBody;
            joint.enableCollision = false;
            joint.enablePreprocessing = false;
            joint.lowTwistLimit = new SoftJointLimit { limit = -35f };
            joint.highTwistLimit = new SoftJointLimit { limit = 35f };
            joint.swing1Limit = new SoftJointLimit { limit = 48f };
            joint.swing2Limit = new SoftJointLimit { limit = 48f };
            ragdollJoints.Add(joint);
        }
        return part;
    }

    private void EndVehicleRagdoll()
    {
        if (!vehicleRagdoll) return;
        for (int i = 0; i < ragdollColliders.Count; i++)
            if (ragdollColliders[i] != null) ragdollColliders[i].enabled = false;
        for (int i = 0; i < ragdollBodies.Count; i++)
            if (ragdollBodies[i] != null)
            {
                ragdollBodies[i].linearVelocity = Vector3.zero;
                ragdollBodies[i].angularVelocity = Vector3.zero;
                ragdollBodies[i].isKinematic = true;
            }
        for (int i = 0; i < ragdollJoints.Count; i++)
            if (ragdollJoints[i] != null) Destroy(ragdollJoints[i]);
        for (int i = 0; i < ragdollColliders.Count; i++)
            if (ragdollColliders[i] != null) Destroy(ragdollColliders[i]);
        for (int i = 0; i < ragdollBodies.Count; i++)
            if (ragdollBodies[i] != null) Destroy(ragdollBodies[i]);
        ragdollJoints.Clear();
        ragdollColliders.Clear();
        ragdollBodies.Clear();
        animator.enabled = true;
        if (graph.IsValid())
        {
            graph.Play();
            graph.Evaluate(0f);
        }
        if (grounding != null) grounding.enabled = true;
        vehicleRagdoll = false;
    }

    private void Start()
    {
        controller = GetComponent<CharacterController>();
        controller.height = 1.72f;
        controller.radius = 0.28f;
        controller.center = Vector3.up * 0.86f;
        controller.skinWidth = 0.03f;
        controller.stepOffset = 0.28f;
        controller.slopeLimit = 45f;
        controller.minMoveDistance = 0f;

        route = routePoints != null && routePoints.Length >= 3
            ? (Vector3[])routePoints.Clone() : BuildLegacyOval(roadStart, roadEnd);
        if (route.Length < 3)
        {
            Debug.LogError("Pedestrian route needs at least three points.", this);
            enabled = false;
            return;
        }
        if (!CampusPlayableArea.IsNpcRouteAllowed(route))
        {
            Debug.LogError("Pedestrian route leaves the campus interior: " + name, this);
            enabled = false;
            return;
        }

        SnapRouteToRoad();
        if (!CampusPlayableArea.IsNpcRouteAllowed(route, 1.0f))
        {
            Debug.LogError("Projected pedestrian route leaves the campus interior: "
                + name, this);
            enabled = false;
            return;
        }
        controller.enabled = false;
        PlaceAlongRoute(startFraction);
        if (CampusRoadSurface.TryFindNearestRoad(transform.position, 28f,
                out RaycastHit initialRoad)
            && CampusPlayableArea.IsNpcAllowed(initialRoad.point, -1.0f))
            transform.position = initialRoad.point + Vector3.up * 0.025f;
        else if (TryGround(transform.position, out RaycastHit initialGround))
            transform.position = initialGround.point + Vector3.up * 0.025f;
        EnsureClearRoutePlacement();
        birthPosition = transform.position;
        birthRotation = transform.rotation;
        birthTargetIndex = targetIndex;
        hasBirthPoint = true;
        controller.enabled = true;

        GameObject modelPrefab = Resources.Load<GameObject>(characterModel);
        if (modelPrefab == null)
        {
            Debug.LogError("Missing pedestrian model resource: " + characterModel, this);
            enabled = false;
            return;
        }

        CampusCharacterPresentation.Profile profile = CampusCharacterPresentation.Resolve(characterModel);
        modelYawOffset = profile.yawDegrees;
        animationReferenceSpeed = running ? 3.45f : profile.walkingReferenceSpeed;
        visualRoot = new GameObject("Visual Forward Axis").transform;
        visualRoot.SetParent(transform, false);
        visualRoot.localRotation = Quaternion.Euler(0f, modelYawOffset, 0f);
        standingVisualRotation = visualRoot.localRotation;
        model = Instantiate(modelPrefab, visualRoot, false);
        model.name = characterModel + " Humanoid";
        animator = model.GetComponentInChildren<Animator>();
        if (animator == null || animator.avatar == null || !animator.avatar.isValid || !animator.isHuman)
        {
            Debug.LogError("NPC prefab does not contain a valid Humanoid Avatar: "
                + characterModel, this);
            enabled = false;
            return;
        }
        CampusCharacterPresentation.ScaleToHeight(visualRoot, model, profile.heightMetres);
        grounding = visualRoot.gameObject.AddComponent<CampusVerticalFootGrounding>();
        grounding.Initialize(transform, model);

        bool female = UsesFemaleRig;
        string gender = female ? "Female" : "Male";
        string prefix = female ? "HumanF@" : "HumanM@";
        string motion = running ? "Run" : "Walk";
        string animationResource = "HumanAnimations/Animations/" + gender + "/Movement/"
            + motion + "/" + prefix + motion + "01_Forward";
        string clipName = prefix + motion + "01_Forward";
        AnimationClip clip = FindMotionClip(animationResource, clipName);
        jumpClip = FindMotionClip("HumanAnimations/Animations/" + gender
            + "/Movement/Jump/" + prefix + "Jump01", prefix + "Jump01");
        if (jumpClip == null) jumpClip = CampusCombatAnimationLibrary.Get("Jump_Start");
        if (clip == null)
        {
            Debug.LogError("Pedestrian requires a compatible Humanoid locomotion clip: "
                + characterModel, this);
            enabled = false;
            return;
        }

        animator.applyRootMotion = false;
        animator.cullingMode = AnimatorCullingMode.CullUpdateTransforms;
        foreach (SkinnedMeshRenderer skin in model.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            skin.updateWhenOffscreen = false;
        graph = PlayableGraph.Create(name + (running ? " Natural Run" : " Natural Walk"));
        graph.SetTimeUpdateMode(DirectorUpdateMode.GameTime);
        stride = AnimationClipPlayable.Create(graph, clip);
        stride.SetApplyFootIK(false);
        stride.SetApplyPlayableIK(false);
        clipLength = Mathf.Max(0.01f, clip.length);
        stride.SetTime(startFraction * clipLength);
        animationMixer = AnimationLayerMixerPlayable.Create(graph, 2);
        graph.Connect(stride, 0, animationMixer, 0);
        animationMixer.SetInputWeight(0, 1f);
        AnimationPlayableOutput.Create(graph, running ? "Humanoid Run" : "Humanoid Walk", animator)
            .SetSourcePlayable(animationMixer);
        graph.Play();
        currentSpeed = walkSpeed;
        initialized = true;
    }

    private void Update()
    {
        if (!initialized) return;
        if (vehicleRagdoll) return;
        // Playable handles are invalidated when Unity recompiles scripts while
        // already in Play Mode.  Never spam exceptions or move an actor with a
        // missing presentation graph during that editor-only transition.
        if (!graph.IsValid() || !stride.IsValid())
        {
            initialized = false;
            enabled = false;
            return;
        }
        UpdateCombatAnimation();

        Vector3 desiredDirection = DetermineDesiredDirection(out float requestedSpeed);
        if (desiredDirection.sqrMagnitude > 0.001f)
            desiredDirection = ChooseCollisionFreeDirection(desiredDirection.normalized,
                Mathf.Max(0.7f, requestedSpeed * 0.55f));

        if (IsMovementLocked || desiredDirection.sqrMagnitude < 0.001f) requestedSpeed = 0f;
        float desiredYaw = transform.eulerAngles.y;
        if (desiredDirection.sqrMagnitude > 0.001f)
            desiredYaw = Quaternion.LookRotation(desiredDirection, Vector3.up).eulerAngles.y;
        float turnAngle = Mathf.Abs(Mathf.DeltaAngle(transform.eulerAngles.y, desiredYaw));
        float cornerSpeed = requestedSpeed
            * Mathf.Lerp(1f, 0.52f, Mathf.InverseLerp(8f, 105f, turnAngle));
        currentSpeed = Mathf.MoveTowards(currentSpeed, cornerSpeed, Time.deltaTime * 4.2f);
        float smoothedYaw = Mathf.SmoothDampAngle(transform.eulerAngles.y, desiredYaw,
            ref turnVelocity, turnSmoothTime, maximumTurnSpeed, Time.deltaTime);
        transform.rotation = Quaternion.Euler(0f, smoothedYaw, 0f);

        TryAutomaticJump(desiredDirection, requestedSpeed);

        if (controller.isGrounded && verticalSpeed < 0f) verticalSpeed = -2f;
        verticalSpeed += Physics.gravity.y * Time.deltaTime;
        Vector3 oldPosition = transform.position;
        Vector3 velocity = transform.forward * currentSpeed + externalVelocity
            + Vector3.up * verticalSpeed;
        CollisionFlags flags = controller.Move(velocity * Time.deltaTime);
        if ((flags & CollisionFlags.Below) != 0 && verticalSpeed < 0f) verticalSpeed = -2f;
        externalVelocity = Vector3.MoveTowards(externalVelocity, Vector3.zero,
            6.5f * Time.deltaTime);

        float actualPlanarSpeed = Vector3.ProjectOnPlane(transform.position - oldPosition,
            Vector3.up).magnitude / Mathf.Max(0.0001f, Time.deltaTime);
        if (requestedSpeed > 0.5f && actualPlanarSpeed < 0.14f && controller.isGrounded
            && !IsMovementLocked) stuckTime += Time.deltaTime;
        else stuckTime = Mathf.MoveTowards(stuckTime, 0f, Time.deltaTime * 2f);

        bool onRoad = CampusRoadSurface.TryFindRoad(transform.position, 1.8f, 3.2f,
            2.2f, out RaycastHit supportingRoad);
        if (!CampusPlayableArea.IsNpcAllowed(transform.position, -0.5f) || !onRoad)
        {
            controller.enabled = false;
            transform.position = oldPosition;
            controller.enabled = true;
            avoidSide = avoidSide == 0 ? 1 : -avoidSide;
            avoidUntil = Time.time + 0.8f;
        }
        else if (controller.isGrounded && verticalSpeed <= 0f)
        {
            // Several imported parking/museum road meshes overlap a fallback
            // slab 0.16-0.22 m lower. A CharacterController that approaches
            // from that lower layer can remain grounded while its shins pass
            // through the visible paving. Lift only genuinely sunken roots to
            // the road hit already selected by the road-only query. Normal
            // steps, slopes and airborne jump arcs are left untouched.
            float roadGap = transform.position.y - supportingRoad.point.y;
            if (roadGap < -0.055f)
            {
                controller.enabled = false;
                Vector3 corrected = transform.position;
                corrected.y = supportingRoad.point.y + 0.03f;
                transform.position = corrected;
                controller.enabled = true;
                verticalSpeed = -2f;
                Physics.SyncTransforms();
            }
        }

        stride.SetSpeed(Mathf.Clamp(currentSpeed / animationReferenceSpeed, 0.25f, 1.35f));
        if (stride.GetTime() >= clipLength) stride.SetTime(stride.GetTime() % clipLength);
    }

    private Vector3 DetermineDesiredDirection(out float requestedSpeed)
    {
        if (combatTarget != null && !defeated)
        {
            // A player may legally walk beyond either gate, but an NPC must
            // end the pursuit at the campus boundary and resume its patrol.
            if (!CampusPlayableArea.IsNpcAllowed(combatTarget.position, -0.5f))
            {
                combatTarget = null;
                requestedSpeed = 0f;
                return Vector3.zero;
            }
            Vector3 toOpponent = Vector3.ProjectOnPlane(combatTarget.position - transform.position,
                Vector3.up);
            float distance = toOpponent.magnitude;
            requestedSpeed = distance > 1.18f ? Mathf.Max(3.25f, walkSpeed) : 0f;
            return distance > 0.02f ? toOpponent / distance : Vector3.zero;
        }

        Vector3 target = route[targetIndex];
        Vector3 toTarget = Vector3.ProjectOnPlane(target - transform.position, Vector3.up);
        float reachDistance = Mathf.Max(0.55f, Mathf.Max(currentSpeed, walkSpeed) * 0.45f);
        // Dense road paths use sub-metre samples.  A runner can cover more
        // than one sample per frame/reach radius, so advance past every point
        // already reached instead of turning back toward a stale waypoint.
        int advanced = 0;
        while (toTarget.sqrMagnitude <= reachDistance * reachDistance
            && advanced++ < Mathf.Min(12, route.Length))
        {
            targetIndex = (targetIndex + 1) % route.Length;
            target = route[targetIndex];
            toTarget = Vector3.ProjectOnPlane(target - transform.position, Vector3.up);
        }
        requestedSpeed = walkSpeed;
        return toTarget.sqrMagnitude > 0.001f ? toTarget.normalized : Vector3.zero;
    }

    private Vector3 ChooseCollisionFreeDirection(Vector3 desired, float lookAhead)
    {
        if (Time.time < avoidUntil)
        {
            Vector3 held = Quaternion.Euler(0f, avoidSide * 52f, 0f) * desired;
            if (DirectionIsAllowed(held, lookAhead) && !ObstacleInDirection(held, lookAhead))
                return held;
        }

        // The direct route is the overwhelmingly common case. Returning here
        // avoids thirteen extra road and capsule queries for every NPC frame,
        // while the full side search is still used whenever something blocks
        // the pavement ahead.
        if (DirectionIsAllowed(desired, lookAhead)
            && !ObstacleInDirection(desired, lookAhead)) return desired;

        Vector3 best = Vector3.zero;
        float bestScore = float.NegativeInfinity;
        for (int i = 0; i < AvoidanceOffsets.Length; i++)
        {
            float offset = AvoidanceOffsets[i];
            Vector3 candidate = Quaternion.Euler(0f, offset, 0f) * desired;
            if (!DirectionIsAllowed(candidate, lookAhead)
                || ObstacleInDirection(candidate, lookAhead)) continue;
            float score = Vector3.Dot(candidate, desired)
                + Vector3.Dot(candidate, transform.forward) * 0.14f;
            if (Time.time < avoidUntil && Mathf.Sign(offset) == avoidSide) score += 0.08f;
            if (score <= bestScore) continue;
            bestScore = score;
            best = candidate;
        }
        if (best.sqrMagnitude < 0.001f)
        {
            currentSpeed = Mathf.MoveTowards(currentSpeed, 0f, Time.deltaTime * 8f);
            return Vector3.zero;
        }
        float signed = Vector3.SignedAngle(desired, best, Vector3.up);
        avoidSide = Mathf.Abs(signed) < 1f ? avoidSide : (signed < 0f ? -1 : 1);
        avoidUntil = Time.time + 0.65f;
        return best;
    }

    private bool DirectionIsAllowed(Vector3 direction, float distance)
    {
        Vector3 candidate = transform.position + direction * distance;
        return CampusPlayableArea.IsNpcAllowed(candidate, -0.5f)
            && CampusRoadSurface.TryFindRoad(candidate, 1.8f, 3.2f, 2.2f, out _);
    }

    private void TryAutomaticJump(Vector3 desiredDirection, float requestedSpeed)
    {
        if (stuckTime < 0.48f || requestedSpeed < 0.5f || desiredDirection.sqrMagnitude < 0.01f
            || !controller.isGrounded || IsMovementLocked || Time.time < jumpCooldownUntil)
            return;
        Vector3 direction = desiredDirection.normalized;
        Vector3 lowOrigin = transform.position + Vector3.up * 0.18f;
        Vector3 highOrigin = transform.position + Vector3.up * 1.05f;
        bool lowBlocked = Physics.SphereCast(lowOrigin, 0.16f, direction, out RaycastHit lowHit,
            0.82f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
        bool highBlocked = Physics.SphereCast(highOrigin, 0.18f, direction, out _, 0.82f,
            Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
        if (!lowBlocked || highBlocked) return;
        if (lowHit.collider.GetComponentInParent<CampusCombatant>() != null
            || lowHit.collider.name.Contains("Tree Trunk Collision")) return;

        verticalSpeed = Mathf.Sqrt(2f * -Physics.gravity.y * 0.62f);
        jumpCooldownUntil = Time.time + 1.4f;
        stuckTime = 0f;
        AutomaticJumpCount++;
        PlayCombatAction(jumpClip, 0f);
    }

    private bool ObstacleInDirection(Vector3 direction, float distance)
    {
        Vector3 worldCenter = transform.TransformPoint(controller.center);
        float radius = controller.radius * 0.92f;
        float halfLine = Mathf.Max(0f, controller.height * 0.5f - radius - 0.04f);
        Vector3 bottom = worldCenter - Vector3.up * halfLine;
        Vector3 top = worldCenter + Vector3.up * halfLine;
        int hitCount = Physics.CapsuleCastNonAlloc(bottom, top, radius, direction,
            obstacleHits, distance, Physics.DefaultRaycastLayers,
            QueryTriggerInteraction.Ignore);
        for (int i = 0; i < hitCount; i++)
        {
            Collider collider = obstacleHits[i].collider;
            if (collider == null || collider == controller
                || collider.transform.IsChildOf(transform)) continue;
            CampusCombatant combatant = collider.GetComponentInParent<CampusCombatant>();
            if (combatTarget != null && combatant != null
                && combatant.transform == combatTarget) continue;
            if (combatant != null && !combatant.IsPlayer) continue;
            if (CampusWalkableSurface.IsWalkable(collider)) continue;
            return true;
        }
        return false;
    }

    public bool PlayCombatAction(AnimationClip clip, float movementLockSeconds, bool holdLast = false)
    {
        if (!initialized || clip == null || !graph.IsValid()) return false;
        if (actionPlayable.IsValid())
        {
            animationMixer.DisconnectInput(1);
            actionPlayable.Destroy();
        }
        actionPlayable = AnimationClipPlayable.Create(graph, clip);
        actionPlayable.SetApplyFootIK(false);
        actionPlayable.SetApplyPlayableIK(false);
        actionPlayable.SetTime(0d);
        actionPlayable.SetSpeed(1d);
        graph.Connect(actionPlayable, 0, animationMixer, 1);
        animationMixer.SetInputWeight(1, 1f);
        actionLockUntil = Time.time + Mathf.Max(0f, movementLockSeconds);
        holdAction = holdLast;
        proceduralFallActive = holdLast;
        if (holdLast && visualRoot != null)
            standingVisualRotation = visualRoot.localRotation;
        float finalFrameLead = Mathf.Max(0.04f, 1f / Mathf.Max(1f, clip.frameRate));
        actionHoldSampleTime = Math.Max(0d, clip.length - finalFrameLead);
        // Freeze before the playback cursor can reach a loop boundary. Death
        // poses must remain prone for the whole respawn delay, never flash back
        // to the locomotion/standing pose at the original location.
        actionEndTime = Time.time + Mathf.Max(0.05f,
            holdLast ? (float)actionHoldSampleTime : clip.length);
        return true;
    }

    public void CancelCombatAction()
    {
        holdAction = false;
        ResetProceduralFall();
        actionEndTime = 0f;
        actionLockUntil = 0f;
        if (!animationMixer.IsValid()) return;
        animationMixer.SetInputWeight(1, 0f);
    }

    private void UpdateCombatAnimation()
    {
        if (!actionPlayable.IsValid()) return;
        if (holdAction) UpdateProceduralFall();
        if (holdAction && Time.time >= actionEndTime)
        {
            actionPlayable.SetSpeed(0d);
            actionPlayable.SetTime(actionHoldSampleTime);
            animationMixer.SetInputWeight(1, 1f);
            return;
        }
        float remaining = actionEndTime - Time.time;
        if (remaining <= 0f) animationMixer.SetInputWeight(1, 0f);
        else if (remaining < 0.12f) animationMixer.SetInputWeight(1, remaining / 0.12f);
        else animationMixer.SetInputWeight(1, 1f);
    }

    private void UpdateProceduralFall()
    {
        if (!proceduralFallActive || visualRoot == null) return;
        float duration = Mathf.Max(0.05f, (float)actionHoldSampleTime);
        float elapsed = duration - Mathf.Max(0f, actionEndTime - Time.time);
        float normalized = Mathf.Clamp01(elapsed / duration);
        float fall = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.20f, 0.88f,
            normalized));
        visualRoot.localRotation = standingVisualRotation
            * Quaternion.Euler(-88f * fall, 0f, 0f);
    }

    private void ResetProceduralFall()
    {
        if (proceduralFallActive && visualRoot != null)
            visualRoot.localRotation = standingVisualRotation;
        proceduralFallActive = false;
    }

    private void PlaceAlongRoute(float fraction)
    {
        float total = 0f;
        for (int i = 0; i < route.Length; i++) total += SegmentLength(i);
        float distance = Mathf.Repeat(fraction, 1f) * total;
        for (int i = 0; i < route.Length; i++)
        {
            float segment = SegmentLength(i);
            if (distance > segment) { distance -= segment; continue; }
            int next = (i + 1) % route.Length;
            float t = segment > 0.001f ? distance / segment : 0f;
            transform.position = Vector3.Lerp(route[i], route[next], t);
            Vector3 forward = Vector3.ProjectOnPlane(route[next] - route[i], Vector3.up);
            if (forward.sqrMagnitude > 0.001f) transform.rotation = Quaternion.LookRotation(forward);
            targetIndex = next;
            return;
        }
    }

    private void EnsureClearRoutePlacement()
    {
        // A fractional spawn can land exactly where an imported tree trunk or
        // kerb crosses the road.  Start at the next clear road sample instead
        // of creating a permanently overlapping controller that cannot steer
        // out of the obstacle.
        int start = targetIndex;
        for (int offset = 0; offset < route.Length; offset++)
        {
            int index = (start + offset) % route.Length;
            Vector3 point = route[index];
            Vector3 center = point + Vector3.up * 0.86f;
            Vector3 bottom = center - Vector3.up * 0.56f;
            Vector3 top = center + Vector3.up * 0.56f;
            Collider[] overlaps = Physics.OverlapCapsule(bottom, top, 0.27f,
                Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            bool blocked = false;
            for (int hit = 0; hit < overlaps.Length; hit++)
            {
                Collider collider = overlaps[hit];
                if (collider == null || collider == controller
                    || collider.transform.IsChildOf(transform)
                    || CampusWalkableSurface.IsWalkable(collider)) continue;
                CampusCombatant combatant = collider.GetComponentInParent<CampusCombatant>();
                if (combatant != null && !combatant.IsPlayer) continue;
                blocked = true;
                break;
            }
            if (blocked) continue;

            transform.position = point;
            targetIndex = (index + 1) % route.Length;
            Vector3 forward = Vector3.ProjectOnPlane(route[targetIndex] - point, Vector3.up);
            if (forward.sqrMagnitude > 0.001f)
                transform.rotation = Quaternion.LookRotation(forward, Vector3.up);
            return;
        }
        Debug.LogWarning("No obstacle-free road spawn was found: " + name, this);
    }

    private float SegmentLength(int index)
    {
        return Vector3.Distance(route[index], route[(index + 1) % route.Length]);
    }

    private void SnapRouteToRoad()
    {
        if (CampusRoadNavigation.TryBuildPatrol(route, out Vector3[] constrained))
        {
            route = constrained;
            return;
        }

        // Project the complete patrol polyline, not only its four corners.
        // Corner-only projection still left a straight chord between corners,
        // so an NPC could try to cut across a lawn before the runtime guard
        // pushed it back.  Dense road points make the intended path itself
        // follow the authored paving.
        Vector3[] authored = route;
        var chunks = new List<List<Vector3>>();
        List<Vector3> chunk = null;
        int missingSamples = 0;
        const float spacing = 1.25f;
        for (int segmentIndex = 0; segmentIndex < authored.Length; segmentIndex++)
        {
            Vector3 start = authored[segmentIndex];
            Vector3 end = authored[(segmentIndex + 1) % authored.Length];
            int steps = Mathf.Max(1, Mathf.CeilToInt(Vector3.Distance(start, end) / spacing));
            for (int step = 0; step < steps; step++)
            {
                Vector3 sample = Vector3.Lerp(start, end, step / (float)steps);
                // Authored anchors already follow the intended district. A
                // road farther than 18 m is more likely the wrong parallel
                // avenue and made startup spend hundreds of rays per sample.
                if (!CampusRoadSurface.TryFindNearestRoad(sample, 18f, out RaycastHit road))
                {
                    missingSamples++;
                    chunk = null;
                    continue;
                }
                Vector3 point = road.point + Vector3.up * 0.015f;
                if (!CampusPlayableArea.IsNpcAllowed(point, -1.0f))
                {
                    missingSamples++;
                    chunk = null;
                    continue;
                }
                if (chunk == null || (chunk.Count > 0
                    && Vector3.ProjectOnPlane(point - chunk[chunk.Count - 1], Vector3.up)
                        .sqrMagnitude > 9f))
                {
                    if (chunk != null) missingSamples++;
                    chunk = new List<Vector3>();
                    chunks.Add(chunk);
                }
                if (chunk.Count == 0
                    || Vector3.ProjectOnPlane(point - chunk[chunk.Count - 1], Vector3.up)
                        .sqrMagnitude > 0.16f)
                    chunk.Add(point);
            }
        }
        // Never connect two separated road fragments with a straight chord.
        // Use the longest continuous fragment as a reversible patrol instead;
        // this is what prevents a sparse imported road seam from sending an
        // NPC across lawn or leaving it pushing forever at that seam.
        List<Vector3> longest = null;
        float longestDistance = 0f;
        for (int chunkIndex = 0; chunkIndex < chunks.Count; chunkIndex++)
        {
            List<Vector3> candidate = chunks[chunkIndex];
            float distance = 0f;
            for (int pointIndex = 1; pointIndex < candidate.Count; pointIndex++)
                distance += Vector3.Distance(candidate[pointIndex - 1], candidate[pointIndex]);
            if (candidate.Count < 3 || distance <= longestDistance) continue;
            longest = candidate;
            longestDistance = distance;
        }
        if (longest != null)
        {
            var reversible = new List<Vector3>(longest.Count * 2 - 2);
            reversible.AddRange(longest);
            for (int pointIndex = longest.Count - 2; pointIndex > 0; pointIndex--)
                reversible.Add(longest[pointIndex]);
            route = reversible.ToArray();
        }
        if (missingSamples > 0)
            Debug.LogWarning("NPC road projection skipped " + missingSamples
                + " samples: " + name, this);
    }

    private static bool TryGround(Vector3 point, out RaycastHit bestHit)
    {
        return CampusWalkableSurface.TryFindGround(point, 5f, 16f, 8f, out bestHit);
    }

    private static AnimationClip FindMotionClip(string resource, string requestedName)
    {
        AnimationClip[] clips = Resources.LoadAll<AnimationClip>(resource);
        AnimationClip fallback = null;
        for (int i = 0; i < clips.Length; i++)
        {
            AnimationClip clip = clips[i];
            if (clip.name.StartsWith("__preview__", StringComparison.OrdinalIgnoreCase)) continue;
            if (!clip.isHumanMotion) continue;
            if (!string.IsNullOrWhiteSpace(requestedName)
                && (clip.name.EndsWith("|" + requestedName, StringComparison.OrdinalIgnoreCase)
                    || clip.name.Equals(requestedName, StringComparison.OrdinalIgnoreCase))) return clip;
            if (fallback == null) fallback = clip;
        }
        return fallback;
    }

    private static Vector3[] BuildLegacyOval(Vector3 start, Vector3 end)
    {
        Vector3 forward = Vector3.ProjectOnPlane(end - start, Vector3.up);
        if (forward.sqrMagnitude < 0.1f) forward = Vector3.forward * 8f;
        forward.Normalize();
        Vector3 right = Vector3.Cross(Vector3.up, forward) * 1.15f;
        float radius = 1.5f;
        return new[]
        {
            start + right, Vector3.Lerp(start, end, 0.5f) + right, end + right,
            end + forward * radius, end - right, Vector3.Lerp(start, end, 0.5f) - right,
            start - right, start - forward * radius
        };
    }

    private void OnDestroy()
    {
        if (graph.IsValid()) graph.Destroy();
    }

    private void OnDrawGizmosSelected()
    {
        Vector3[] points = routePoints != null && routePoints.Length >= 3
            ? routePoints : BuildLegacyOval(roadStart, roadEnd);
        Gizmos.color = new Color(0.15f, 0.75f, 1f, 0.85f);
        for (int i = 0; i < points.Length; i++)
            Gizmos.DrawLine(points[i], points[(i + 1) % points.Length]);
    }
}
