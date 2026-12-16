using System;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

// Runtime visual for the GTA-style third-person view. The movement object and
// its 1.8 metre CharacterController stay unchanged; selectable CC0 humanoids
// are presentation-only and are normalized to real-world human heights.
public sealed class CampusPlayerAvatar : MonoBehaviour
{
    private readonly struct RoleDefinition
    {
        public readonly string label;
        public readonly string modelResource;
        public readonly string skinResource;
        public readonly float heightMetres;

        public RoleDefinition(string label, string modelResource, string skinResource,
            float heightMetres)
        {
            this.label = label;
            this.modelResource = modelResource;
            this.skinResource = skinResource;
            this.heightMetres = heightMetres;
        }
    }

    private static readonly RoleDefinition[] Roles =
    {
        // KenneyHero is not compatible with the approved humanoid run clip:
        // its retargeted feet can move several metres away from the body.  A
        // whole-character grounding correction then turns that bad bone pose
        // into the very visible up/down bounce reported by the player.  The
        // Vanguard rig is a validated Humanoid and keeps the selectable
        // roles while using the same locomotion controller as the other two.
        new("Campus Vanguard", "GateVanguard", null, 1.78f),
        new("Cyborg", "Player/HeroFeminine", "Player/HeroCyborg", 1.75f),
        new("Street Skater", "Player/HeroLarge", "Player/HeroSkater", 1.80f),
        new("Naiwa", "Player/HeroLarge", null, 1.60f)
    };

    private const string SelectedRolePreference = "SDUQD.SelectedPlayerRole";

    [SerializeField, Range(0, 3)] private int startRoleIndex;
    [SerializeField] private bool rememberRoleSelection = true;
    [SerializeField] private float walkReferenceSpeed = 1.85f;
    [SerializeField] private float runReferenceSpeed = 5.2f;
    [SerializeField] private float walkCadenceMultiplier = 1.18f;
    [SerializeField] private float runCadenceMultiplier = 1.12f;

    private GameObject model;
    private Renderer[] renderers;
    private PlayableGraph graph;
    private AnimationMixerPlayable mixer;
    private AnimationClipPlayable idlePlayable;
    private AnimationClipPlayable walkPlayable;
    private AnimationClipPlayable runPlayable;
    private AnimatorControllerPlayable controllerPlayable;
    private AnimationLayerMixerPlayable combatMixer;
    private AnimationClipPlayable combatPlayable;
    private float combatEndTime;
    private double combatHoldSampleTime;
    private bool holdCombatPose;
    private Quaternion standingVisualRotation = Quaternion.identity;
    private bool proceduralFallActive;
    private Animator animator;
    private bool controllerDriven;
    private float requestedSpeed;
    private float smoothedSpeed;
    private bool grounded = true;
    private float verticalSpeed;
    private float airborneTime;
    private bool visible;
    private Transform visualRoot;
    private CampusVerticalFootGrounding verticalGrounding;
    private int currentRoleIndex = -1;

    public int CurrentRoleIndex => currentRoleIndex;
    public string CurrentRoleName => currentRoleIndex >= 0 && currentRoleIndex < Roles.Length
        ? Roles[currentRoleIndex].label : "Loading";
    public float CurrentRoleHeight => currentRoleIndex >= 0 && currentRoleIndex < Roles.Length
        ? Roles[currentRoleIndex].heightMetres : 0f;
    public Animator Animator => animator;

    private void Start()
    {
        int requestedRole = rememberRoleSelection
            ? PlayerPrefs.GetInt(SelectedRolePreference, startRoleIndex) : startRoleIndex;
        SelectRole(requestedRole, true);
    }

    public void SetMotion(float metresPerSecond, bool isGrounded,
        float verticalMetresPerSecond = 0f)
    {
        requestedSpeed = Mathf.Max(0f, metresPerSecond);
        grounded = isGrounded;
        verticalSpeed = verticalMetresPerSecond;
    }

    public void SetThirdPersonVisible(bool value)
    {
        visible = value;
        SetRenderersEnabled(value);
    }

    public void SelectRole(int roleIndex) => SelectRole(roleIndex, false);

    public void CycleRole()
    {
        int next = currentRoleIndex < 0 ? 0 : (currentRoleIndex + 1) % Roles.Length;
        SelectRole(next, false);
    }

    private void SelectRole(int roleIndex, bool force)
    {
        roleIndex = (roleIndex % Roles.Length + Roles.Length) % Roles.Length;
        if (!force && roleIndex == currentRoleIndex) return;

        ClearCurrentRole();
        currentRoleIndex = roleIndex;
        if (rememberRoleSelection)
        {
            PlayerPrefs.SetInt(SelectedRolePreference, currentRoleIndex);
            PlayerPrefs.Save();
        }

        var role = Roles[currentRoleIndex];
        var prefab = Resources.Load<GameObject>(role.modelResource);
        if (prefab == null)
        {
            Debug.LogError("Selectable player model is missing: " + role.modelResource, this);
            return;
        }

        visualRoot = new GameObject("Player Visual Forward Axis - " + role.label).transform;
        visualRoot.SetParent(transform, false);
        visualRoot.localPosition = Vector3.zero;
        visualRoot.localRotation = Quaternion.identity;
        standingVisualRotation = visualRoot.localRotation;
        visualRoot.localScale = Vector3.one;

        model = Instantiate(prefab, visualRoot, false);
        model.name = role.label + " Player";
        model.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
        CampusCharacterPresentation.ScaleToHeight(visualRoot, model, role.heightMetres);

        animator = model.GetComponentInChildren<Animator>();
        if (animator == null || !animator.isHuman)
        {
            Debug.LogError(role.modelResource + " must import as a Humanoid avatar.", this);
            ClearCurrentRole();
            return;
        }

        animator.applyRootMotion = false;
        animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
        ApplySkin(role.skinResource);
        renderers = model.GetComponentsInChildren<Renderer>(true);

        verticalGrounding = visualRoot.gameObject.AddComponent<CampusVerticalFootGrounding>();
        verticalGrounding.Initialize(transform, model);
        if (currentRoleIndex == 3)
        {
            foreach (var r in renderers) r.forceRenderingOff = true;
            var frog = new GameObject("Naiwa").AddComponent<CampusMilkFrog>();
            frog.transform.SetParent(visualRoot, false);
            frog.transform.localScale = Vector3.one / visualRoot.localScale.y;
            frog.Build(animator, verticalGrounding);
            renderers = frog.GetComponentsInChildren<Renderer>();
        }
        ConfigureAnimation();
        SetRenderersEnabled(visible);
        Debug.Log($"Selected player: {role.label}, target height {role.heightMetres:0.00} m", this);
    }

    private void ConfigureAnimation()
    {
        var controller = Resources.Load<RuntimeAnimatorController>("Player/CampusPlayer");
        graph = PlayableGraph.Create("Campus Player Animation");
        graph.SetTimeUpdateMode(DirectorUpdateMode.GameTime);
        combatMixer = AnimationLayerMixerPlayable.Create(graph, 2);
        if (controller != null)
        {
            controllerPlayable = AnimatorControllerPlayable.Create(graph, controller);
            graph.Connect(controllerPlayable, 0, combatMixer, 0);
            combatMixer.SetInputWeight(0, 1f);
            AnimationPlayableOutput.Create(graph, "CC0 Player", animator)
                .SetSourcePlayable(combatMixer);
            controllerDriven = true;
            controllerPlayable.SetFloat("Speed", smoothedSpeed);
            controllerPlayable.SetBool("Grounded", true);
            graph.Play();
            return;
        }

        var idle = FindClip("Player/HeroIdle", "Idle");
        var walk = FindClip("Player/HeroWalk", "Walk");
        var run = FindClip("Player/HeroRun", "Run");
        if (idle == null || walk == null || run == null)
        {
            Debug.LogError("Approved CC0 player locomotion clips are missing.", this);
            return;
        }

        mixer = AnimationMixerPlayable.Create(graph, 3);
        idlePlayable = CreateClip(graph, idle);
        walkPlayable = CreateClip(graph, walk);
        runPlayable = CreateClip(graph, run);
        graph.Connect(idlePlayable, 0, mixer, 0);
        graph.Connect(walkPlayable, 0, mixer, 1);
        graph.Connect(runPlayable, 0, mixer, 2);
        graph.Connect(mixer, 0, combatMixer, 0);
        combatMixer.SetInputWeight(0, 1f);
        AnimationPlayableOutput.Create(graph, "CC0 Player", animator).SetSourcePlayable(combatMixer);
        mixer.SetInputWeight(0, 1f);
        graph.Play();
    }

    private void Update()
    {
        if (!CampusIntro.Active) HandleRoleSelectionInput();
        UpdateCombatAnimation();
        airborneTime = grounded ? 0f : airborneTime + Time.deltaTime;
        // Ignore a few frames of lost contact on curbs or uneven mesh, while
        // a positive launch velocity starts the jump pose immediately.
        bool animationGrounded = grounded
            || (verticalSpeed <= 0.5f && airborneTime < 0.08f);
        smoothedSpeed = Mathf.MoveTowards(smoothedSpeed, grounded ? requestedSpeed : 0f,
            Time.deltaTime * 8f);
        if (verticalGrounding != null)
            verticalGrounding.SetPlayerMotion(smoothedSpeed, animationGrounded);

        float walkAmount = Mathf.Clamp01(smoothedSpeed / Mathf.Max(0.01f, walkReferenceSpeed));
        float runAmount = Mathf.Clamp01((smoothedSpeed - walkReferenceSpeed) /
            Mathf.Max(0.01f, runReferenceSpeed - walkReferenceSpeed));
        float cadence = smoothedSpeed < 0.05f ? 1f
            : (smoothedSpeed <= walkReferenceSpeed
                ? Mathf.Lerp(1f, walkCadenceMultiplier, walkAmount)
                : Mathf.Lerp(walkCadenceMultiplier, runCadenceMultiplier, runAmount));

        if (controllerDriven)
        {
            if (animator == null || !controllerPlayable.IsValid()) return;
            controllerPlayable.SetSpeed(animationGrounded ? cadence : 0.85f);
            controllerPlayable.SetFloat("Speed", smoothedSpeed);
            controllerPlayable.SetBool("Grounded", animationGrounded);
            return;
        }
        if (!graph.IsValid() || !mixer.IsValid() || !walkPlayable.IsValid()
            || !runPlayable.IsValid()) return;
        mixer.SetInputWeight(0, 1f - walkAmount);
        mixer.SetInputWeight(1, walkAmount * (1f - runAmount));
        mixer.SetInputWeight(2, runAmount);
        walkPlayable.SetSpeed(walkCadenceMultiplier);
        runPlayable.SetSpeed(runCadenceMultiplier);
    }

    public bool PlayCombatAction(AnimationClip clip, bool holdLast = false)
    {
        if (clip == null || !graph.IsValid() || !combatMixer.IsValid()) return false;
        if (combatPlayable.IsValid())
        {
            combatMixer.DisconnectInput(1);
            combatPlayable.Destroy();
        }
        combatPlayable = AnimationClipPlayable.Create(graph, clip);
        combatPlayable.SetApplyFootIK(false);
        combatPlayable.SetApplyPlayableIK(false);
        combatPlayable.SetTime(0d);
        combatPlayable.SetSpeed(1d);
        graph.Connect(combatPlayable, 0, combatMixer, 1);
        combatMixer.SetInputWeight(1, 1f);
        holdCombatPose = holdLast;
        proceduralFallActive = holdLast;
        if (holdLast && visualRoot != null)
            standingVisualRotation = visualRoot.localRotation;
        float finalFrameLead = Mathf.Max(0.04f, 1f / Mathf.Max(1f, clip.frameRate));
        combatHoldSampleTime = Math.Max(0d, clip.length - finalFrameLead);
        // A held action stops one complete source frame before the clip end.
        // This prevents even an incorrectly imported looping clip from briefly
        // wrapping back to its standing first frame before the corpse hold.
        combatEndTime = Time.time + Mathf.Max(0.05f,
            holdLast ? (float)combatHoldSampleTime : clip.length);
        return true;
    }

    public void CancelCombatAction()
    {
        holdCombatPose = false;
        ResetProceduralFall();
        combatEndTime = 0f;
        if (combatMixer.IsValid()) combatMixer.SetInputWeight(1, 0f);
    }

    private void UpdateCombatAnimation()
    {
        if (!combatPlayable.IsValid()) return;
        if (holdCombatPose) UpdateProceduralFall();
        if (holdCombatPose && Time.time >= combatEndTime)
        {
            combatPlayable.SetSpeed(0d);
            combatPlayable.SetTime(combatHoldSampleTime);
            combatMixer.SetInputWeight(1, 1f);
            return;
        }
        float remaining = combatEndTime - Time.time;
        if (remaining <= 0f) combatMixer.SetInputWeight(1, 0f);
        else if (remaining < 0.12f) combatMixer.SetInputWeight(1, remaining / 0.12f);
        else combatMixer.SetInputWeight(1, 1f);
    }

    // The imported Humanoid death clip stores most torso rotation in root
    // motion.  Locomotion deliberately disables root motion, otherwise a hit
    // could move the physical CharacterController through scenery.  Preserve
    // that safe physical root and reproduce only the visible fall on the
    // presentation pivot, then hold it until the actual respawn teleport.
    private void UpdateProceduralFall()
    {
        if (!proceduralFallActive || visualRoot == null) return;
        float duration = Mathf.Max(0.05f, (float)combatHoldSampleTime);
        float elapsed = duration - Mathf.Max(0f, combatEndTime - Time.time);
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

    private void HandleRoleSelectionInput()
    {
        int selection = -1;
        bool cycle = false;
#if ENABLE_LEGACY_INPUT_MANAGER
        if (Input.GetKeyDown(KeyCode.Alpha1)) selection = 0;
        else if (Input.GetKeyDown(KeyCode.Alpha2)) selection = 1;
        else if (Input.GetKeyDown(KeyCode.Alpha3)) selection = 2;
        else if (Input.GetKeyDown(KeyCode.Alpha4)) selection = 3;
        cycle = Input.GetKeyDown(KeyCode.C);
#elif ENABLE_INPUT_SYSTEM
        var keyboard = Keyboard.current;
        if (keyboard != null)
        {
            if (keyboard.digit1Key.wasPressedThisFrame) selection = 0;
            else if (keyboard.digit2Key.wasPressedThisFrame) selection = 1;
            else if (keyboard.digit3Key.wasPressedThisFrame) selection = 2;
            else if (keyboard.digit4Key.wasPressedThisFrame) selection = 3;
            cycle = keyboard.cKey.wasPressedThisFrame;
        }
#endif
#if ENABLE_LEGACY_INPUT_MANAGER
        if (Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift)) selection = -1;
#elif ENABLE_INPUT_SYSTEM
        if (keyboard != null && keyboard.shiftKey.isPressed) selection = -1;
#endif
        if (selection >= 0) SelectRole(selection, false);
        else if (cycle) CycleRole();
    }

    private void ApplySkin(string skinResource)
    {
        if (string.IsNullOrEmpty(skinResource) || model == null) return;
        var texture = Resources.Load<Texture2D>(skinResource);
        if (texture == null)
        {
            Debug.LogWarning("Player skin is missing: " + skinResource, this);
            return;
        }
        foreach (var renderer in model.GetComponentsInChildren<Renderer>(true))
        {
            var materials = renderer.materials;
            for (int i = 0; i < materials.Length; i++)
            {
                if (materials[i].HasProperty("_BaseMap")) materials[i].SetTexture("_BaseMap", texture);
                if (materials[i].HasProperty("_MainTex")) materials[i].SetTexture("_MainTex", texture);
                if (materials[i].HasProperty("_BaseColor")) materials[i].SetColor("_BaseColor", Color.white);
                if (materials[i].HasProperty("_Color")) materials[i].SetColor("_Color", Color.white);
            }
        }
    }

    private void SetRenderersEnabled(bool value)
    {
        if (renderers == null) return;
        for (int i = 0; i < renderers.Length; i++) renderers[i].enabled = value;
    }

    private void ClearCurrentRole()
    {
        SetRenderersEnabled(false);
        if (graph.IsValid()) graph.Destroy();
        controllerDriven = false;
        holdCombatPose = false;
        combatEndTime = 0f;
        animator = null;
        model = null;
        renderers = null;
        verticalGrounding = null;
        if (visualRoot != null) Destroy(visualRoot.gameObject);
        visualRoot = null;
    }

    private static AnimationClipPlayable CreateClip(PlayableGraph targetGraph, AnimationClip clip)
    {
        var playable = AnimationClipPlayable.Create(targetGraph, clip);
        playable.SetApplyFootIK(true);
        playable.SetApplyPlayableIK(false);
        return playable;
    }

    private static AnimationClip FindClip(string resource, string requiredName)
    {
        return Array.Find(Resources.LoadAll<AnimationClip>(resource),
            clip => !clip.name.StartsWith("__preview__", StringComparison.OrdinalIgnoreCase)
                && (clip.name.EndsWith("|" + requiredName, StringComparison.OrdinalIgnoreCase)
                    || clip.name.Equals(requiredName, StringComparison.OrdinalIgnoreCase)));
    }

    private void OnGUI()
    {
        if (currentRoleIndex < 0) return;
        using var hud = CampusHudLayout.Begin();
        GUI.Box(hud.Player,
            $"Player: {CurrentRoleName}  ({CurrentRoleHeight:0.00} m)\n1 / 2 / 3 / 4: Select character    C: Next character");
    }

    private void OnDestroy()
    {
        if (graph.IsValid()) graph.Destroy();
    }
}
