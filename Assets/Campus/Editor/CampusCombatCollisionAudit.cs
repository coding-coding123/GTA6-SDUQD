#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

[InitializeOnLoad]
internal static class CampusCombatCollisionAudit
{
    private const string Marker = "Library/CampusCombatCollisionAudit.once";
    private static readonly StringBuilder Report = new StringBuilder();
    private static readonly List<string> Failures = new List<string>();
    private static readonly List<string> RuntimeErrors = new List<string>();
    private static double nextPhaseAt;
    private static int phase;
    private static FullCampusWalk player;
    private static CampusCombatant playerCombat;
    private static CampusPedestrian subject;
    private static CampusCombatant subjectCombat;
    private static CapsuleCollider tree;
    private static float avoidanceMinimumDistance;
    private static float avoidanceStartDistance;
    private static float npcHealthBefore;
    private static float playerHealthBefore;
    private static Vector3 playerHandStart;
    private static float maximumPlayerHandMotion;
    private static Vector3 npcHandStart;
    private static float maximumNpcHandMotion;

    static CampusCombatCollisionAudit()
    {
        EditorApplication.playModeStateChanged -= OnPlayModeChanged;
        EditorApplication.playModeStateChanged += OnPlayModeChanged;
        Application.logMessageReceived -= OnLog;
        Application.logMessageReceived += OnLog;
    }

    [MenuItem("Campus/Audit/Combat And Collision")]
    public static void RunAndExit()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode || File.Exists(Marker)) return;
        Failures.Clear();
        RuntimeErrors.Clear();
        Report.Clear();
        File.WriteAllText(Marker, "combat collision audit");
        CampusGameplayAreaSetup.Apply();
        EditorApplication.delayCall += EditorApplication.EnterPlaymode;
    }

    private static void OnLog(string message, string stackTrace, LogType type)
    {
        if (!File.Exists(Marker)) return;
        if (type == LogType.Exception || type == LogType.Error || type == LogType.Assert)
            RuntimeErrors.Add(message + " " + stackTrace);
    }

    private static void OnPlayModeChanged(PlayModeStateChange state)
    {
        if (state != PlayModeStateChange.EnteredPlayMode || !File.Exists(Marker)) return;
        phase = 0;
        nextPhaseAt = EditorApplication.timeSinceStartup + 3.0;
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
        double now = EditorApplication.timeSinceStartup;
        SamplePlayerHand();
        if (phase == 2 && subject != null && tree != null)
            avoidanceMinimumDistance = Mathf.Min(avoidanceMinimumDistance,
                Vector3.Distance(Planar(subject.transform.position),
                    Planar(tree.transform.position)));
        if (now < nextPhaseAt) return;

        try
        {
            switch (phase)
            {
                case 0: InspectStructureAndStaticCollisions(); break;
                case 1: BeginNpcTreeAvoidance(); break;
                case 2: FinishAvoidanceAndBeginCombat(); break;
                case 3: InspectPlayerHit(); break;
                case 4: InspectCounterAttackAndFinish(); break;
            }
        }
        catch (Exception exception)
        {
            Failures.Add("audit exception=" + exception);
            Finish();
        }
    }

    private static void InspectStructureAndStaticCollisions()
    {
        player = UnityEngine.Object.FindAnyObjectByType<FullCampusWalk>();
        CampusPedestrian[] pedestrians = UnityEngine.Object.FindObjectsByType<CampusPedestrian>(
            FindObjectsInactive.Include, FindObjectsSortMode.None);
        Check(player != null, "player exists", "player missing");
        Check(pedestrians.Length == 60, "60 physical NPCs exist", "NPC count=" + pedestrians.Length);
        if (player == null || pedestrians.Length == 0) { Finish(); return; }
        playerCombat = player.GetComponent<CampusCombatant>();
        Check(playerCombat != null && playerCombat.IsPlayer, "player combatant configured",
            "player combatant missing or misconfigured");

        int validControllers = 0;
        int groundedControllers = 0;
        for (int i = 0; i < pedestrians.Length; i++)
        {
            CharacterController controller = pedestrians[i].GetComponent<CharacterController>();
            if (controller != null && controller.enabled && controller.height >= 1.65f
                && controller.radius >= 0.25f) validControllers++;
            if (controller != null && controller.isGrounded) groundedControllers++;
            if (subject == null && pedestrians[i].IsInitialized && pedestrians[i].VisualIsVisible)
                subject = pedestrians[i];
        }
        if (subject == null) subject = pedestrians[0];
        subject.SetVisualVisible(true);
        subjectCombat = subject.GetComponent<CampusCombatant>();
        Check(validControllers == 60, "all NPCs use human-sized CharacterControllers",
            "valid NPC controllers=" + validControllers);
        Check(groundedControllers >= 55, "NPC population is physically grounded",
            "grounded NPC controllers=" + groundedControllers + "/60");
        Check(subjectCombat != null && !subjectCombat.IsPlayer, "NPC combatants configured",
            "NPC combatant missing or misconfigured");

        GameObject proxyRoot = GameObject.Find(CampusObstacleProxyNetwork.RuntimeRootName);
        CapsuleCollider[] trunks = proxyRoot != null
            ? proxyRoot.GetComponentsInChildren<CapsuleCollider>(true)
            : Array.Empty<CapsuleCollider>();
        Check(trunks.Length >= 100, "tree-trunk collision proxy coverage",
            "tree proxies=" + trunks.Length);
        tree = SelectOpenTree(trunks);
        Check(tree != null, "open tree selected for traversal test", "no testable tree proxy");

        AuditFootGrounding(player.gameObject, "player");
        AuditFootGrounding(subject.gameObject, "NPC");

        player.enabled = false;
        subject.enabled = false;
        bool blockedByNpc = TestControllerBlockedByNpc(player.GetComponent<CharacterController>(),
            subject.GetComponent<CharacterController>());
        Check(blockedByNpc, "player cannot pass through NPC", "player penetrated NPC capsule");
        bool blockedByTree = tree != null && TestControllerBlockedByTree(
            player.GetComponent<CharacterController>(), tree);
        Check(blockedByTree, "player cannot pass through tree trunk", "player penetrated tree trunk");

        phase = 1;
        nextPhaseAt = EditorApplication.timeSinceStartup + 0.1;
    }

    private static void BeginNpcTreeAvoidance()
    {
        if (tree == null) { phase = 2; nextPhaseAt = EditorApplication.timeSinceStartup; return; }
        Vector3 axis = Vector3.right;
        Vector3 treePoint = tree.transform.position;
        if (!CampusWalkableSurface.TryFindGround(treePoint, 8f, 16f, 8f, out RaycastHit ground))
        {
            Failures.Add("tree avoidance ground missing");
            phase = 2;
            nextPhaseAt = EditorApplication.timeSinceStartup;
            return;
        }

        CharacterController npcController = subject.GetComponent<CharacterController>();
        CharacterController playerController = player.GetComponent<CharacterController>();
        Teleport(npcController, ground.point - axis * 2.1f + Vector3.up * 0.03f);
        Teleport(playerController, ground.point + axis * 3.3f + Vector3.up * 0.03f);
        subject.transform.rotation = Quaternion.LookRotation(axis, Vector3.up);
        subject.enabled = true;
        subject.SetCombatTarget(player.transform);
        Physics.SyncTransforms();
        avoidanceStartDistance = Vector3.Distance(Planar(subject.transform.position), Planar(treePoint));
        avoidanceMinimumDistance = avoidanceStartDistance;
        phase = 2;
        nextPhaseAt = EditorApplication.timeSinceStartup + 1.8;
    }

    private static void FinishAvoidanceAndBeginCombat()
    {
        if (tree != null)
        {
            float distance = Vector3.Distance(Planar(subject.transform.position),
                Planar(tree.transform.position));
            avoidanceMinimumDistance = Mathf.Min(avoidanceMinimumDistance, distance);
            float required = tree.radius * Mathf.Max(tree.transform.lossyScale.x,
                tree.transform.lossyScale.z) + subject.GetComponent<CharacterController>().radius - 0.08f;
            Check(avoidanceMinimumDistance >= required,
                "NPC avoids tree instead of penetrating it",
                "NPC-tree distance=" + F(avoidanceMinimumDistance) + " required=" + F(required));
            Check(distance < avoidanceStartDistance + 1.5f,
                "NPC actively pursued around obstacle", "NPC did not advance toward avoidance test");
        }
        subject.ClearCombatTarget();

        CharacterController npcController = subject.GetComponent<CharacterController>();
        CharacterController playerController = player.GetComponent<CharacterController>();
        Vector3 basePoint = subject.transform.position;
        if (!CampusWalkableSurface.TryFindGround(basePoint, 8f, 16f, 8f, out RaycastHit ground))
            throw new InvalidOperationException("combat ground missing");
        Vector3 direction = Vector3.forward;
        Teleport(playerController, ground.point + Vector3.up * 0.03f);
        Teleport(npcController, ground.point + direction * 1.15f + Vector3.up * 0.03f);
        player.transform.rotation = Quaternion.LookRotation(direction, Vector3.up);
        subject.transform.rotation = Quaternion.LookRotation(-direction, Vector3.up);
        subject.enabled = true;
        subject.SetVisualVisible(true);
        Physics.SyncTransforms();

        npcHealthBefore = subjectCombat.Health;
        playerHealthBefore = playerCombat.Health;
        Animator playerAnimator = player.GetComponentInChildren<Animator>();
        Transform hand = playerAnimator != null && playerAnimator.isHuman
            ? playerAnimator.GetBoneTransform(HumanBodyBones.RightHand) : null;
        playerHandStart = hand != null ? player.transform.InverseTransformPoint(hand.position) : Vector3.zero;
        maximumPlayerHandMotion = 0f;
        Check(playerCombat.RequestAttack(), "player punch request accepted",
            "player punch request rejected");

        phase = 3;
        nextPhaseAt = EditorApplication.timeSinceStartup + 0.55;
    }

    private static void InspectPlayerHit()
    {
        float damage = npcHealthBefore - subjectCombat.Health;
        Check(Mathf.Abs(damage - playerCombat.AttackDamage) < 0.01f,
            "one player punch applies exactly one damage event",
            "NPC damage after one punch=" + F(damage));
        Check(subjectCombat.IsHostile, "struck NPC enters retaliation state",
            "NPC did not become hostile");
        Check(maximumPlayerHandMotion > 0.06f, "player attack visibly articulates the arm",
            "player hand motion=" + F(maximumPlayerHandMotion));
        Animator npcAnimator = subject.GetComponentInChildren<Animator>();
        Transform npcHand = npcAnimator != null && npcAnimator.isHuman
            ? npcAnimator.GetBoneTransform(HumanBodyBones.RightHand) : null;
        npcHandStart = npcHand != null
            ? subject.transform.InverseTransformPoint(npcHand.position) : Vector3.zero;
        maximumNpcHandMotion = 0f;
        phase = 4;
        nextPhaseAt = EditorApplication.timeSinceStartup + 1.7;
    }

    private static void InspectCounterAttackAndFinish()
    {
        float retaliationDamage = playerHealthBefore - playerCombat.Health;
        Check(retaliationDamage >= 11.9f, "NPC closes range and counter-attacks player",
            "player retaliation damage=" + F(retaliationDamage));
        Check(retaliationDamage <= 24.1f, "NPC counter-attack cadence is bounded",
            "excess retaliation damage=" + F(retaliationDamage));
        Check(maximumNpcHandMotion > 0.06f, "NPC counter-attack visibly articulates the arm",
            "NPC hand motion=" + F(maximumNpcHandMotion));
        Finish();
    }

    private static void SamplePlayerHand()
    {
        if (phase < 3 || player == null) return;
        Animator animator = player.GetComponentInChildren<Animator>();
        if (animator == null || !animator.isHuman) return;
        Transform hand = animator.GetBoneTransform(HumanBodyBones.RightHand);
        if (hand == null) return;
        float motion = Vector3.Distance(playerHandStart,
            player.transform.InverseTransformPoint(hand.position));
        maximumPlayerHandMotion = Mathf.Max(maximumPlayerHandMotion, motion);
        if (phase < 4 || subject == null) return;
        Animator npcAnimator = subject.GetComponentInChildren<Animator>();
        if (npcAnimator == null || !npcAnimator.isHuman) return;
        Transform npcHand = npcAnimator.GetBoneTransform(HumanBodyBones.RightHand);
        if (npcHand == null) return;
        maximumNpcHandMotion = Mathf.Max(maximumNpcHandMotion,
            Vector3.Distance(npcHandStart,
                subject.transform.InverseTransformPoint(npcHand.position)));
    }

    private static void AuditFootGrounding(GameObject character, string label)
    {
        if (!CampusWalkableSurface.TryFindGround(character.transform.position, 2f, 4f,
            2.5f, out RaycastHit ground))
        {
            Failures.Add(label + " has no marked ground below it");
            return;
        }
        // SkinnedMeshRenderer.bounds is a conservative import-time box and can
        // extend below the animated shoes.  Use the same baked, deformed
        // geometry that the runtime grounding system treats as visual truth.
        if (!CampusVerticalFootGrounding.TryGetDeformedSoleY(character,
            out float soleY))
        {
            Failures.Add(label + " deformed sole geometry missing");
            return;
        }
        float gap = soleY - ground.point.y;
        Check(gap > -0.08f && gap < 0.14f, label + " shoes are aligned to marked ground",
            label + " sole gap=" + F(gap));
        Report.AppendLine(label + "SoleGap=" + F(gap));
    }

    private static bool TestControllerBlockedByNpc(CharacterController mover,
        CharacterController obstacle)
    {
        Vector3 forward = Vector3.right;
        Vector3 location = obstacle.transform.position;
        if (CampusWalkableSurface.TryFindGround(location, 8f, 16f, 8f, out RaycastHit ground))
            location = ground.point + Vector3.up * 0.03f;
        Teleport(obstacle, location);
        Teleport(mover, location - forward * 1.5f);
        Physics.SyncTransforms();
        mover.Move(forward * 2.4f + Vector3.down * 0.1f);
        float distance = Vector3.Distance(Planar(mover.transform.position),
            Planar(obstacle.transform.position));
        return distance >= mover.radius + obstacle.radius - 0.07f;
    }

    private static bool TestControllerBlockedByTree(CharacterController mover,
        CapsuleCollider obstacle)
    {
        Vector3 forward = Vector3.right;
        Vector3 location = obstacle.transform.position;
        if (!CampusWalkableSurface.TryFindGround(location, 8f, 16f, 8f, out RaycastHit ground))
            return false;
        Teleport(mover, ground.point - forward * 1.6f + Vector3.up * 0.03f);
        Physics.SyncTransforms();
        mover.Move(forward * 2.8f + Vector3.down * 0.1f);
        float distance = Vector3.Distance(Planar(mover.transform.position), Planar(location));
        float treeRadius = obstacle.radius * Mathf.Max(obstacle.transform.lossyScale.x,
            obstacle.transform.lossyScale.z);
        return distance >= mover.radius + treeRadius - 0.07f;
    }

    private static CapsuleCollider SelectOpenTree(CapsuleCollider[] trunks)
    {
        for (int i = 0; i < trunks.Length; i++)
        {
            Vector3 point = trunks[i].transform.position;
            if (!CampusPlayableArea.IsAllowed(point + Vector3.right * 5f, -2f)
                || !CampusPlayableArea.IsAllowed(point - Vector3.right * 5f, -2f)) continue;
            if (!CampusWalkableSurface.TryFindGround(point, 8f, 16f, 8f, out _)) continue;
            return trunks[i];
        }
        return null;
    }

    private static void Teleport(CharacterController controller, Vector3 position)
    {
        controller.enabled = false;
        controller.transform.position = position;
        controller.enabled = true;
    }

    private static Vector3 Planar(Vector3 value) => new Vector3(value.x, 0f, value.z);
    private static string F(float value) => value.ToString("F4", CultureInfo.InvariantCulture);

    private static void Check(bool condition, string pass, string fail)
    {
        if (condition) Report.AppendLine("PASS " + pass);
        else Failures.Add(fail);
    }

    private static void Finish()
    {
        if (RuntimeErrors.Count > 0)
            Failures.Add("runtime errors=" + RuntimeErrors.Count + " first=" + RuntimeErrors[0]);
        Report.Insert(0, "SDU Qingdao combat and collision audit\n");
        Report.AppendLine("treeAvoidanceMinimumDistance=" + F(avoidanceMinimumDistance));
        Report.AppendLine("playerAttackHandMotion=" + F(maximumPlayerHandMotion));
        Report.AppendLine("npcAttackHandMotion=" + F(maximumNpcHandMotion));
        Report.AppendLine("runtimeErrors=" + RuntimeErrors.Count);
        Report.AppendLine("failures=" + Failures.Count);
        for (int i = 0; i < Failures.Count; i++) Report.AppendLine("FAIL " + Failures[i]);
        Report.AppendLine("result=" + (Failures.Count == 0 ? "PASS" : "FAIL"));

        string output = Path.GetFullPath(Path.Combine(Application.dataPath,
            "../Logs/CombatCollisionAudit.txt"));
        File.WriteAllText(output, Report.ToString());
        if (Failures.Count == 0) Debug.Log(Report.ToString()); else Debug.LogError(Report.ToString());
        File.Delete(Marker);
        EditorApplication.update -= Tick;
        if (EditorApplication.isPlaying) EditorApplication.ExitPlaymode();
        int exitCode = Failures.Count == 0 ? 0 : 2;
        if (Application.isBatchMode) EditorApplication.delayCall += () => EditorApplication.Exit(exitCode);
    }
}
#endif
