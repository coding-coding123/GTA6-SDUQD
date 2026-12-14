#if UNITY_EDITOR
using System.Globalization;
using System.IO;
using System.Reflection;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

// Editor-only visual regression capture for the complete player jump path.
// It drives the same vertical-speed field used by Space, while normal runtime
// Update/CharacterController/Animator code performs the launch and landing.
[InitializeOnLoad]
internal static class CampusPlayerJumpReviewCapture
{
    private const string ScenePath = "Assets/Scenes/FullCampus.unity";
    private const string Marker = "Library/CampusPlayerJumpReview.once";
    private const int RoleCount = 3;
    private const int FramesPerRole = 14;
    private const double CaptureInterval = 0.055;

    private static FullCampusWalk player;
    private static CampusPlayerAvatar avatar;
    private static CharacterController controller;
    private static Animator animator;
    private static Camera camera;
    private static RenderTexture target;
    private static Texture2D texture;
    private static FieldInfo verticalSpeedField;
    private static string output;
    private static double nextStep;
    private static double launchTime;
    private static Vector3 takeoffPosition;
    private static int roleIndex;
    private static int frame;
    private static int phase;
    private static float maximumRise;
    private static float minimumKneeAngle;
    private static float maximumKneeAngle;
    private static int jumpStateFrames;

    static CampusPlayerJumpReviewCapture()
    {
        EditorApplication.playModeStateChanged -= OnPlayModeChanged;
        EditorApplication.playModeStateChanged += OnPlayModeChanged;
    }

    [MenuItem("Campus/Player/Capture Jump Review")]
    public static void CapturePlayerJump()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode || File.Exists(Marker)) return;
        File.WriteAllText(Marker, "capture");
        EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
        EditorApplication.delayCall += EditorApplication.EnterPlaymode;
    }

    private static void OnPlayModeChanged(PlayModeStateChange state)
    {
        if (state != PlayModeStateChange.EnteredPlayMode || !File.Exists(Marker)) return;
        player = null;
        avatar = null;
        controller = null;
        animator = null;
        roleIndex = 0;
        frame = 0;
        phase = 0;
        nextStep = EditorApplication.timeSinceStartup + 3.0;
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
        if (EditorApplication.timeSinceStartup < nextStep) return;

        if (player == null)
        {
            InitializeReview();
            return;
        }

        if (phase == 0)
        {
            PrepareRole();
            return;
        }

        if (phase == 1)
        {
            Launch();
            return;
        }

        CaptureFrame();
        frame++;
        if (frame < FramesPerRole)
        {
            nextStep = EditorApplication.timeSinceStartup + CaptureInterval;
            return;
        }

        AppendRoleSummary();
        roleIndex++;
        if (roleIndex >= RoleCount)
        {
            Finish();
            return;
        }

        phase = 0;
        nextStep = EditorApplication.timeSinceStartup + 0.45;
    }

    private static void InitializeReview()
    {
        player = Object.FindAnyObjectByType<FullCampusWalk>();
        avatar = player != null ? player.GetComponent<CampusPlayerAvatar>() : null;
        controller = player != null ? player.GetComponent<CharacterController>() : null;
        camera = Camera.main;
        verticalSpeedField = typeof(CampusFirstPerson).GetField("verticalSpeed",
            BindingFlags.Instance | BindingFlags.NonPublic);
        if (player == null || avatar == null || controller == null || camera == null
            || verticalSpeedField == null)
        {
            Debug.LogError("Jump review requires the player, avatar, CharacterController, camera and vertical speed field.");
            Finish();
            return;
        }

        avatar.SetThirdPersonVisible(true);
        camera.transform.SetParent(null, true);
        output = Path.GetFullPath(Path.Combine(Application.dataPath, "../Logs/PlayerJumpReview"));
        Directory.CreateDirectory(output);
        target = new RenderTexture(1280, 720, 24, RenderTextureFormat.ARGBHalf);
        texture = new Texture2D(1280, 720, TextureFormat.RGB24, false, false);
        File.WriteAllText(Path.Combine(output, "metrics.csv"),
            "role,frame,time,rootRise,grounded,verticalSpeed,jumpState,normalizedTime," +
            "leftKnee,rightKnee,leftElbow,rightElbow\n");
        File.WriteAllText(Path.Combine(output, "summary.txt"),
            "SDU Qingdao player jump review\n" +
            "Expected: visible articulated pose, about 0.65 m rise, and grounded landing.\n\n");
        phase = 0;
        nextStep = EditorApplication.timeSinceStartup + 0.25;
    }

    private static void PrepareRole()
    {
        if (!controller.isGrounded)
        {
            nextStep = EditorApplication.timeSinceStartup + 0.1;
            return;
        }

        avatar.SelectRole(roleIndex);
        avatar.SetThirdPersonVisible(true);
        avatar.SetMotion(0f, true, 0f);
        verticalSpeedField.SetValue(player, -2f);
        frame = 0;
        phase = 1;
        nextStep = EditorApplication.timeSinceStartup + 0.6;
    }

    private static void Launch()
    {
        animator = avatar.GetComponentInChildren<Animator>();
        if (animator == null)
        {
            Debug.LogError("Jump review could not find the selected role Animator.");
            Finish();
            return;
        }

        takeoffPosition = player.transform.position;
        maximumRise = 0f;
        minimumKneeAngle = 180f;
        maximumKneeAngle = 0f;
        jumpStateFrames = 0;
        float launchVelocity = Mathf.Sqrt(-2f * player.gravity * player.jumpHeight);
        verticalSpeedField.SetValue(player, launchVelocity);
        avatar.SetMotion(0f, false, launchVelocity);
        launchTime = EditorApplication.timeSinceStartup;
        frame = 0;
        phase = 2;
        nextStep = EditorApplication.timeSinceStartup + 0.01;
    }

    private static void CaptureFrame()
    {
        Vector3 eye = takeoffPosition + player.transform.right * 4.6f + Vector3.up * 1.30f;
        Vector3 lookAt = takeoffPosition + Vector3.up * 0.92f;
        camera.transform.SetPositionAndRotation(eye, Quaternion.LookRotation(lookAt - eye, Vector3.up));
        camera.fieldOfView = 32f;
        camera.targetTexture = target;
        camera.Render();
        RenderTexture.active = target;
        texture.ReadPixels(new Rect(0, 0, target.width, target.height), 0, 0, false);
        texture.Apply(false, false);
        File.WriteAllBytes(Path.Combine(output,
            $"role-{roleIndex + 1}-{frame:00}.png"), texture.EncodeToPNG());
        camera.targetTexture = null;
        RenderTexture.active = null;

        AnimatorStateInfo current = animator.GetCurrentAnimatorStateInfo(0);
        AnimatorStateInfo next = animator.IsInTransition(0)
            ? animator.GetNextAnimatorStateInfo(0) : current;
        bool jumpState = current.IsName("Jump") || next.IsName("Jump");
        float normalizedTime = next.IsName("Jump") ? next.normalizedTime : current.normalizedTime;
        float rootRise = player.transform.position.y - takeoffPosition.y;
        float verticalSpeed = (float)verticalSpeedField.GetValue(player);
        float leftKnee = JointAngle(HumanBodyBones.LeftUpperLeg,
            HumanBodyBones.LeftLowerLeg, HumanBodyBones.LeftFoot);
        float rightKnee = JointAngle(HumanBodyBones.RightUpperLeg,
            HumanBodyBones.RightLowerLeg, HumanBodyBones.RightFoot);
        float leftElbow = JointAngle(HumanBodyBones.LeftUpperArm,
            HumanBodyBones.LeftLowerArm, HumanBodyBones.LeftHand);
        float rightElbow = JointAngle(HumanBodyBones.RightUpperArm,
            HumanBodyBones.RightLowerArm, HumanBodyBones.RightHand);

        maximumRise = Mathf.Max(maximumRise, rootRise);
        minimumKneeAngle = Mathf.Min(minimumKneeAngle, leftKnee, rightKnee);
        maximumKneeAngle = Mathf.Max(maximumKneeAngle, leftKnee, rightKnee);
        if (jumpState) jumpStateFrames++;

        File.AppendAllText(Path.Combine(output, "metrics.csv"), string.Join(",",
            avatar.CurrentRoleName,
            frame.ToString(CultureInfo.InvariantCulture),
            (EditorApplication.timeSinceStartup - launchTime).ToString("F3", CultureInfo.InvariantCulture),
            rootRise.ToString("F3", CultureInfo.InvariantCulture),
            controller.isGrounded ? "1" : "0",
            verticalSpeed.ToString("F3", CultureInfo.InvariantCulture),
            jumpState ? "1" : "0",
            normalizedTime.ToString("F3", CultureInfo.InvariantCulture),
            leftKnee.ToString("F1", CultureInfo.InvariantCulture),
            rightKnee.ToString("F1", CultureInfo.InvariantCulture),
            leftElbow.ToString("F1", CultureInfo.InvariantCulture),
            rightElbow.ToString("F1", CultureInfo.InvariantCulture)) + "\n");
    }

    private static float JointAngle(HumanBodyBones upper, HumanBodyBones middle,
        HumanBodyBones lower)
    {
        Transform upperBone = animator.GetBoneTransform(upper);
        Transform middleBone = animator.GetBoneTransform(middle);
        Transform lowerBone = animator.GetBoneTransform(lower);
        if (upperBone == null || middleBone == null || lowerBone == null) return 180f;
        return Vector3.Angle(upperBone.position - middleBone.position,
            lowerBone.position - middleBone.position);
    }

    private static void AppendRoleSummary()
    {
        File.AppendAllText(Path.Combine(output, "summary.txt"),
            "role=" + avatar.CurrentRoleName + "\n" +
            "jumpStateFrames=" + jumpStateFrames + "/" + FramesPerRole + "\n" +
            "maximumRise=" + maximumRise.ToString("F3", CultureInfo.InvariantCulture) + " m\n" +
            "kneeAngleRange=" + minimumKneeAngle.ToString("F1", CultureInfo.InvariantCulture) +
            ".." + maximumKneeAngle.ToString("F1", CultureInfo.InvariantCulture) + " deg\n" +
            "landed=" + (controller.isGrounded ? "yes" : "no") + "\n\n");
    }

    private static void Finish()
    {
        EditorApplication.update -= Tick;
        if (texture != null) Object.DestroyImmediate(texture);
        if (target != null) Object.DestroyImmediate(target);
        texture = null;
        target = null;
        File.Delete(Marker);
        Debug.Log("Player jump review captured to " + output);
        if (EditorApplication.isPlaying) EditorApplication.ExitPlaymode();
        if (Application.isBatchMode) EditorApplication.delayCall += () => EditorApplication.Exit(0);
    }
}
#endif
