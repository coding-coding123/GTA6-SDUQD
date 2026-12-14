#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

// End-to-end play-mode verification for both death flows.  The audit kills an
// NPC and the player away from their individual birth points, verifies that the
// complete fall and held ground pose remain at the death location, then checks
// health, collision, road contact and locomotion after the delayed respawn.
[InitializeOnLoad]
internal static class CampusDeathRespawnAudit
{
    private const string Marker = "Library/CampusDeathRespawnAudit.once";
    private static readonly StringBuilder Report = new StringBuilder();
    private static readonly List<string> Failures = new List<string>();
    private static readonly List<string> RuntimeErrors = new List<string>();

    private static int phase;
    private static double nextPhaseAt;
    private static FullCampusWalk player;
    private static CampusCombatant playerCombat;
    private static CampusPedestrian npc;
    private static CampusCombatant npcCombat;
    private static Vector3 npcDeathPosition;
    private static Vector3 playerDeathPosition;
    private static BonePose npcStartPose;
    private static BonePose npcGroundPose;
    private static BonePose playerStartPose;
    private static BonePose playerGroundPose;
    private static float npcMaximumPoseMotion;
    private static float playerMaximumPoseMotion;
    private static float npcDeathHoldSeconds;
    private static float playerDeathHoldSeconds;
    private static float npcStandingVerticalSpan;
    private static float npcFallenVerticalSpan;
    private static float playerStandingVerticalSpan;
    private static float playerFallenVerticalSpan;
    private static float deathClipLength;

    private readonly struct BonePose
    {
        public readonly bool valid;
        public readonly Vector3 hips;
        public readonly Vector3 chest;
        public readonly Vector3 leftHand;
        public readonly Vector3 rightFoot;
        public readonly Quaternion hipsRotation;

        public BonePose(bool isValid, Vector3 hipPosition, Vector3 chestPosition,
            Vector3 handPosition, Vector3 footPosition, Quaternion hipRotation)
        {
            valid = isValid;
            hips = hipPosition;
            chest = chestPosition;
            leftHand = handPosition;
            rightFoot = footPosition;
            hipsRotation = hipRotation;
        }
    }

    static CampusDeathRespawnAudit()
    {
        EditorApplication.playModeStateChanged -= OnPlayModeChanged;
        EditorApplication.playModeStateChanged += OnPlayModeChanged;
        Application.logMessageReceived -= OnLog;
        Application.logMessageReceived += OnLog;
    }

    [MenuItem("Campus/Audit/Death And Birth-Point Respawn")]
    public static void RunAndExit()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode || File.Exists(Marker)) return;
        Report.Clear();
        Failures.Clear();
        RuntimeErrors.Clear();
        File.WriteAllText(Marker, "death respawn audit");
        CampusGameplayAreaSetup.Apply();
        EditorApplication.delayCall += EditorApplication.EnterPlaymode;
    }

    private static void OnLog(string message, string stackTrace, LogType type)
    {
        if (!File.Exists(Marker)) return;
        if (type == LogType.Error || type == LogType.Exception || type == LogType.Assert)
            RuntimeErrors.Add(message + " " + stackTrace);
    }

    private static void OnPlayModeChanged(PlayModeStateChange state)
    {
        if (state != PlayModeStateChange.EnteredPlayMode || !File.Exists(Marker)) return;
        phase = 0;
        nextPhaseAt = Time.time + 3.0;
        EditorApplication.update -= Tick;
        EditorApplication.update += Tick;
    }

    private static void Tick()
    {
        if (!EditorApplication.isPlaying)
        {
            EditorApplication.update -= Tick;
            return;
        }

        if (npcCombat != null && npcCombat.IsDefeated)
            npcMaximumPoseMotion = Mathf.Max(npcMaximumPoseMotion,
                PoseDistance(npcStartPose, SamplePose(npc.gameObject)));
        if (playerCombat != null && playerCombat.IsDefeated)
            playerMaximumPoseMotion = Mathf.Max(playerMaximumPoseMotion,
                PoseDistance(playerStartPose, SamplePose(player.gameObject)));
        if (Time.time < nextPhaseAt) return;

        try
        {
            switch (phase)
            {
                case 0: BeginNpcDeath(); break;
                case 1: InspectNpcFall(); break;
                case 2: InspectNpcHeldPose(); break;
                case 3: InspectNpcRespawn(); break;
                case 4: InspectNpcResumedPatrolAndBeginPlayerDeath(); break;
                case 5: InspectPlayerFall(); break;
                case 6: InspectPlayerHeldPose(); break;
                case 7: InspectPlayerRespawnAndFinish(); break;
            }
        }
        catch (Exception exception)
        {
            Failures.Add("audit exception=" + exception);
            Finish();
        }
    }

    private static void BeginNpcDeath()
    {
        player = UnityEngine.Object.FindAnyObjectByType<FullCampusWalk>();
        CampusPedestrianDirector director = UnityEngine.Object.FindAnyObjectByType<CampusPedestrianDirector>();
        CampusPedestrian[] pedestrians = UnityEngine.Object.FindObjectsByType<CampusPedestrian>(
            FindObjectsInactive.Include, FindObjectsSortMode.None);
        Check(player != null, "player exists", "player missing");
        Check(pedestrians.Length == CampusPedestrianDirector.PedestrianCount,
            "60 NPCs exist for respawn test", "NPC count=" + pedestrians.Length);
        if (player == null || pedestrians.Length == 0) { Finish(); return; }

        playerCombat = player.GetComponent<CampusCombatant>();
        npc = SelectTestNpc(pedestrians);
        npcCombat = npc != null ? npc.GetComponent<CampusCombatant>() : null;
        Check(playerCombat != null && playerCombat.IsPlayer,
            "player combat state exists", "player combat state missing");
        Check(npc != null && npcCombat != null && !npcCombat.IsPlayer,
            "NPC combat state exists", "NPC combat state missing");
        if (playerCombat == null || npc == null || npcCombat == null) { Finish(); return; }

        if (director != null) director.enabled = false;
        npc.SetVisualVisible(true);
        Check(npc.HasBirthPoint, "NPC recorded its finalized road birth point",
            "NPC birth point was not recorded");
        Check(CampusRoadSurface.TryFindRoad(npc.BirthPosition, 1.8f, 3.2f, 2.2f, out _),
            "NPC birth point is on an approved road", "NPC birth point is off road");

        Vector3 away = FindFarthestPoint(npc.RoutePoints, npc.BirthPosition);
        Check(PlanarDistance(away, npc.BirthPosition) > 8f,
            "NPC death test starts away from birth point",
            "NPC route too short for respawn test");
        Teleport(npc.Controller, away);
        Physics.SyncTransforms();
        npcDeathPosition = npc.transform.position;
        npcStartPose = SamplePose(npc.gameObject);
        npcStandingVerticalSpan = BodyVerticalSpan(npc.gameObject);
        npcMaximumPoseMotion = 0f;
        npcCombat.ReceiveDamage(npcCombat.MaximumHealth + 1f, null, Vector3.zero);
        npcDeathHoldSeconds = npcCombat.RecoveryTimeRemaining;
        AnimationClip deathClip = CampusCombatAnimationLibrary.Get("Death01");
        deathClipLength = deathClip != null ? deathClip.length : 2.4f;
        Check(npcCombat.IsDefeated && npc.IsDefeated,
            "NPC enters defeated state", "NPC did not enter defeated state");
        Check(npcDeathHoldSeconds >= 5.8f,
            "NPC fall and corpse hold lasts at least six seconds",
            "NPC defeated duration=" + F(npcDeathHoldSeconds));

        phase = 1;
        nextPhaseAt = Time.time
            + Mathf.Max(2.75f, deathClipLength + 0.12f);
    }

    private static void InspectNpcFall()
    {
        Check(npcCombat.IsDefeated, "NPC remains defeated through full fall animation",
            "NPC recovered before fall animation completed");
        Check(PlanarDistance(npc.transform.position, npcDeathPosition) < 0.35f,
            "NPC does not teleport during fall animation",
            "NPC moved during fall=" + F(PlanarDistance(npc.transform.position, npcDeathPosition)));
        Check(npcMaximumPoseMotion > 0.10f,
            "NPC death visibly articulates the humanoid skeleton",
            "NPC death pose motion=" + F(npcMaximumPoseMotion));
        npcGroundPose = SamplePose(npc.gameObject);
        npcFallenVerticalSpan = BodyVerticalSpan(npc.gameObject);
        Check(PoseDistance(npcStartPose, npcGroundPose) > 0.20f,
            "NPC held pose remains different from its standing pose",
            "NPC final pose returned to standing");
        // This is a six-bone span (head/hips/hands/feet), not renderer height.
        // The approved 1.75--1.79 m casual cast can legitimately measure just
        // under 1.20 m between those bone pivots.  The prone/standing ratio is
        // the actual regression guard against the old stand-before-despawn bug.
        Check(npcStandingVerticalSpan > 0.8f
            && npcFallenVerticalSpan < npcStandingVerticalSpan * 0.72f,
            "NPC is physically prone after the fall",
            "NPC vertical span standing/fallen=" + F(npcStandingVerticalSpan)
                + "/" + F(npcFallenVerticalSpan));

        phase = 2;
        nextPhaseAt = Time.time + 2.35;
    }

    private static void InspectNpcHeldPose()
    {
        Check(npcCombat.IsDefeated, "NPC holds the fallen pose before respawn",
            "NPC left fallen state too early");
        Check(PlanarDistance(npc.transform.position, npcDeathPosition) < 0.35f,
            "NPC corpse stays at death location",
            "NPC corpse moved=" + F(PlanarDistance(npc.transform.position, npcDeathPosition)));
        float holdDrift = PoseDistance(npcGroundPose, SamplePose(npc.gameObject));
        Check(holdDrift < 0.08f, "NPC final fallen pose is held without looping",
            "NPC held-pose drift=" + F(holdDrift));
        float heldVerticalSpan = BodyVerticalSpan(npc.gameObject);
        Check(heldVerticalSpan < npcStandingVerticalSpan * 0.72f,
            "NPC stays prone until it leaves the death location",
            "NPC stood up during corpse hold; vertical span=" + F(heldVerticalSpan));

        phase = 3;
        nextPhaseAt = Time.time
            + Math.Max(0.35, npcCombat.RecoveryTimeRemaining + 0.25f);
    }

    private static Vector3 npcRespawnSample;

    private static void InspectNpcRespawn()
    {
        float error = Vector3.Distance(npc.transform.position, npc.BirthPosition);
        Check(!npcCombat.IsDefeated && !npc.IsDefeated,
            "NPC exits defeated state after delay", "NPC still defeated after recovery deadline");
        Check(Mathf.Abs(npcCombat.Health - npcCombat.MaximumHealth) < 0.01f,
            "NPC health is fully restored", "NPC health=" + F(npcCombat.Health));
        Check(error < 0.75f, "NPC respawns at its own birth point",
            "NPC birth-point error=" + F(error));
        Check(npc.Controller != null && npc.Controller.enabled,
            "NPC CharacterController is restored", "NPC controller disabled after respawn");
        Check(npc.CombatTarget == null, "NPC hostility is cleared on respawn",
            "NPC retained a combat target after respawn");
        Check(npc.IsOnRoad, "NPC respawns on road", "NPC respawned off road");
        npcRespawnSample = npc.transform.position;

        phase = 4;
        nextPhaseAt = Time.time + 1.25;
    }

    private static void InspectNpcResumedPatrolAndBeginPlayerDeath()
    {
        float resumedDistance = PlanarDistance(npc.transform.position, npcRespawnSample);
        Check(resumedDistance > 0.35f, "NPC resumes its road patrol after respawn",
            "NPC post-respawn movement=" + F(resumedDistance));
        Check(npc.IsOnRoad, "NPC stays on road after resuming patrol",
            "NPC left road after respawn");

        Vector3 playerBirth = player.RespawnPosition;
        Vector3 away = FindFarthestNpcRoadPoint(playerBirth);
        Check(PlanarDistance(away, playerBirth) > 20f,
            "player death test starts away from west-gate spawn",
            "player test point too close to spawn");
        Teleport(player.GetComponent<CharacterController>(), away);
        Physics.SyncTransforms();
        playerDeathPosition = player.transform.position;
        playerStartPose = SamplePose(player.gameObject);
        playerStandingVerticalSpan = BodyVerticalSpan(player.gameObject);
        playerMaximumPoseMotion = 0f;
        playerCombat.ReceiveDamage(playerCombat.MaximumHealth + 1f, null, Vector3.zero);
        playerDeathHoldSeconds = playerCombat.RecoveryTimeRemaining;
        AnimationClip deathClip = CampusCombatAnimationLibrary.Get("Death01");
        deathClipLength = deathClip != null ? deathClip.length : 2.4f;
        Check(playerCombat.IsDefeated, "player enters defeated state",
            "player did not enter defeated state");
        Check(playerDeathHoldSeconds >= 3.4f,
            "player completes fall before respawn",
            "player defeated duration=" + F(playerDeathHoldSeconds));

        phase = 5;
        // Different Humanoid avatars can need the complete source clip before
        // reaching the same prone retargeted pose. Sample only after the
        // action has entered its held final frame, while retaining enough of
        // the configured corpse-hold window for a second stability sample.
        float finalPoseDelay = Mathf.Min(playerDeathHoldSeconds - 0.45f,
            Mathf.Max(2.75f, deathClipLength + 0.12f));
        nextPhaseAt = Time.time + Mathf.Max(2.75f, finalPoseDelay);
    }

    private static void InspectPlayerFall()
    {
        Check(playerCombat.IsDefeated, "player remains defeated through full fall animation",
            "player recovered before fall animation completed");
        Check(PlanarDistance(player.transform.position, playerDeathPosition) < 0.35f,
            "player does not teleport during fall animation",
            "player moved during fall=" + F(PlanarDistance(player.transform.position,
                playerDeathPosition)));
        Check(playerMaximumPoseMotion > 0.10f,
            "player death visibly articulates the humanoid skeleton",
            "player death pose motion=" + F(playerMaximumPoseMotion));
        playerGroundPose = SamplePose(player.gameObject);
        playerFallenVerticalSpan = BodyVerticalSpan(player.gameObject);
        Check(PoseDistance(playerStartPose, playerGroundPose) > 0.20f,
            "player held pose remains different from standing",
            "player final pose returned to standing");
        // Target renderer height is audited separately. Bone-to-bone span is
        // avatar-dependent (the Kenney hero head/feet bones sit well inside
        // its mesh), so physical prone-ness is the meaningful relative test.
        Check(playerStandingVerticalSpan > 0.8f
            && playerFallenVerticalSpan < playerStandingVerticalSpan * 0.72f,
            "player is physically prone after the fall",
            "player vertical span standing/fallen=" + F(playerStandingVerticalSpan)
                + "/" + F(playerFallenVerticalSpan));

        phase = 6;
        // The player's corpse hold is deliberately shorter than an NPC's.
        // Sample on the very next simulated frame after the fall, otherwise a
        // throttled editor can jump across the valid hold window and observe
        // the already-respawned player at the west gate.
        nextPhaseAt = Time.time + 0.05;
    }

    private static void InspectPlayerHeldPose()
    {
        Check(playerCombat.IsDefeated, "player briefly holds the fallen pose",
            "player recovered without holding fallen pose");
        Check(PlanarDistance(player.transform.position, playerDeathPosition) < 0.35f,
            "player corpse stays at death location",
            "player corpse moved=" + F(PlanarDistance(player.transform.position,
                playerDeathPosition)));
        float holdDrift = PoseDistance(playerGroundPose, SamplePose(player.gameObject));
        Check(holdDrift < 0.08f, "player final fallen pose is held without looping",
            "player held-pose drift=" + F(holdDrift));
        float heldVerticalSpan = BodyVerticalSpan(player.gameObject);
        Check(heldVerticalSpan < playerStandingVerticalSpan * 0.72f,
            "player stays prone until respawn",
            "player stood up during corpse hold; vertical span=" + F(heldVerticalSpan));

        phase = 7;
        nextPhaseAt = Time.time
            + Math.Max(0.3, playerCombat.RecoveryTimeRemaining + 0.2f);
    }

    private static void InspectPlayerRespawnAndFinish()
    {
        float error = Vector3.Distance(player.transform.position, player.RespawnPosition);
        CharacterController controller = player.GetComponent<CharacterController>();
        Check(!playerCombat.IsDefeated, "player exits defeated state after delay",
            "player still defeated after recovery deadline");
        Check(Mathf.Abs(playerCombat.Health - playerCombat.MaximumHealth) < 0.01f,
            "player health is fully restored", "player health=" + F(playerCombat.Health));
        Check(error < 0.25f, "player respawns at fixed west-gate spawn",
            "player west-gate respawn error=" + F(error));
        Check(controller != null && controller.enabled,
            "player CharacterController is restored", "player controller disabled after respawn");
        Check(CampusWalkableSurface.TryFindGround(player.transform.position, 1.5f, 3f,
            2f, out _), "player respawns over walkable ground",
            "player respawn has no walkable ground");

        Vector3 movementStart = player.transform.position;
        player.Move(Vector2.up, false, false, 0.18f);
        float movement = PlanarDistance(player.transform.position, movementStart);
        Check(movement > 0.12f, "player can move again after respawn",
            "player post-respawn movement=" + F(movement));
        player.Respawn();
        Finish();
    }

    private static CampusPedestrian SelectTestNpc(CampusPedestrian[] pedestrians)
    {
        CampusPedestrian best = null;
        float bestSpan = 0f;
        for (int i = 0; i < pedestrians.Length; i++)
        {
            CampusPedestrian candidate = pedestrians[i];
            if (candidate == null || !candidate.IsInitialized || !candidate.HasBirthPoint) continue;
            float span = PlanarDistance(FindFarthestPoint(candidate.RoutePoints,
                candidate.BirthPosition), candidate.BirthPosition);
            if (span <= bestSpan) continue;
            bestSpan = span;
            best = candidate;
        }
        return best;
    }

    private static Vector3 FindFarthestNpcRoadPoint(Vector3 origin)
    {
        Vector3 best = origin;
        float bestDistance = 0f;
        CampusPedestrian[] pedestrians = UnityEngine.Object.FindObjectsByType<CampusPedestrian>(
            FindObjectsInactive.Include, FindObjectsSortMode.None);
        for (int i = 0; i < pedestrians.Length; i++)
        {
            Vector3 candidate = FindFarthestPoint(pedestrians[i].RoutePoints, origin);
            float distance = PlanarDistance(candidate, origin);
            if (distance <= bestDistance) continue;
            bestDistance = distance;
            best = candidate;
        }
        return best;
    }

    private static Vector3 FindFarthestPoint(Vector3[] points, Vector3 origin)
    {
        Vector3 best = origin;
        float bestDistance = -1f;
        if (points == null) return best;
        for (int i = 0; i < points.Length; i++)
        {
            float distance = PlanarDistance(points[i], origin);
            if (distance <= bestDistance) continue;
            bestDistance = distance;
            best = points[i];
        }
        return best;
    }

    private static BonePose SamplePose(GameObject character)
    {
        if (character == null) return default;
        Animator animator = character.GetComponentInChildren<Animator>();
        if (animator == null || !animator.isHuman) return default;
        Transform hips = animator.GetBoneTransform(HumanBodyBones.Hips);
        Transform chest = animator.GetBoneTransform(HumanBodyBones.Chest);
        Transform leftHand = animator.GetBoneTransform(HumanBodyBones.LeftHand);
        Transform rightFoot = animator.GetBoneTransform(HumanBodyBones.RightFoot);
        if (hips == null || chest == null || leftHand == null || rightFoot == null) return default;
        Transform root = character.transform;
        return new BonePose(true,
            root.InverseTransformPoint(hips.position),
            root.InverseTransformPoint(chest.position),
            root.InverseTransformPoint(leftHand.position),
            root.InverseTransformPoint(rightFoot.position),
            Quaternion.Inverse(root.rotation) * hips.rotation);
    }

    private static float PoseDistance(BonePose first, BonePose second)
    {
        if (!first.valid || !second.valid) return 0f;
        float positional = Mathf.Max(
            Vector3.Distance(first.hips, second.hips),
            Vector3.Distance(first.chest, second.chest),
            Vector3.Distance(first.leftHand, second.leftHand),
            Vector3.Distance(first.rightFoot, second.rightFoot));
        float rotational = Quaternion.Angle(first.hipsRotation, second.hipsRotation) / 180f;
        return Mathf.Max(positional, rotational);
    }

    private static float BodyVerticalSpan(GameObject character)
    {
        if (character == null) return 0f;
        Animator animator = character.GetComponentInChildren<Animator>();
        if (animator == null || !animator.isHuman) return 0f;
        HumanBodyBones[] bones =
        {
            HumanBodyBones.Head, HumanBodyBones.Hips,
            HumanBodyBones.LeftHand, HumanBodyBones.RightHand,
            HumanBodyBones.LeftFoot, HumanBodyBones.RightFoot
        };
        float minimum = float.PositiveInfinity;
        float maximum = float.NegativeInfinity;
        for (int i = 0; i < bones.Length; i++)
        {
            Transform bone = animator.GetBoneTransform(bones[i]);
            if (bone == null) return 0f;
            minimum = Mathf.Min(minimum, bone.position.y);
            maximum = Mathf.Max(maximum, bone.position.y);
        }
        return maximum - minimum;
    }

    private static void Teleport(CharacterController controller, Vector3 position)
    {
        if (controller == null) throw new InvalidOperationException("teleport controller missing");
        controller.enabled = false;
        controller.transform.position = position;
        controller.enabled = true;
    }

    private static float PlanarDistance(Vector3 first, Vector3 second)
    {
        return Vector3.Distance(Vector3.ProjectOnPlane(first, Vector3.up),
            Vector3.ProjectOnPlane(second, Vector3.up));
    }

    private static void Check(bool condition, string pass, string fail)
    {
        if (condition) Report.AppendLine("PASS " + pass);
        else Failures.Add(fail);
    }

    private static string F(float value) => value.ToString("F4", CultureInfo.InvariantCulture);

    private static void Finish()
    {
        if (RuntimeErrors.Count > 0)
            Failures.Add("runtime errors=" + RuntimeErrors.Count + " first=" + RuntimeErrors[0]);
        Report.Insert(0, "SDU Qingdao death and birth-point respawn audit\n");
        Report.AppendLine("npcDefeatedDuration=" + F(npcDeathHoldSeconds));
        Report.AppendLine("npcDeathPoseMotion=" + F(npcMaximumPoseMotion));
        Report.AppendLine("npcStandingVerticalSpan=" + F(npcStandingVerticalSpan));
        Report.AppendLine("npcFallenVerticalSpan=" + F(npcFallenVerticalSpan));
        Report.AppendLine("playerDefeatedDuration=" + F(playerDeathHoldSeconds));
        Report.AppendLine("deathClipLength=" + F(deathClipLength));
        Report.AppendLine("playerDeathPoseMotion=" + F(playerMaximumPoseMotion));
        Report.AppendLine("playerStandingVerticalSpan=" + F(playerStandingVerticalSpan));
        Report.AppendLine("playerFallenVerticalSpan=" + F(playerFallenVerticalSpan));
        Report.AppendLine("runtimeErrors=" + RuntimeErrors.Count);
        Report.AppendLine("failures=" + Failures.Count);
        for (int i = 0; i < Failures.Count; i++) Report.AppendLine("FAIL " + Failures[i]);
        Report.AppendLine("result=" + (Failures.Count == 0 ? "PASS" : "FAIL"));

        string logDirectory = Path.GetFullPath(Path.Combine(Application.dataPath, "../Logs"));
        Directory.CreateDirectory(logDirectory);
        File.WriteAllText(Path.Combine(logDirectory, "DeathRespawnAudit.txt"), Report.ToString());
        if (Failures.Count == 0) Debug.Log(Report.ToString()); else Debug.LogError(Report.ToString());
        File.Delete(Marker);
        EditorApplication.update -= Tick;
        if (EditorApplication.isPlaying) EditorApplication.ExitPlaymode();
        int exitCode = Failures.Count == 0 ? 0 : 2;
        if (Application.isBatchMode)
            EditorApplication.delayCall += () => EditorApplication.Exit(exitCode);
    }
}
#endif
