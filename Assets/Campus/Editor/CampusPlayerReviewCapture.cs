#if UNITY_EDITOR
using System.Globalization;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

[InitializeOnLoad]
internal static class CampusPlayerReviewCapture
{
    private const string ScenePath = "Assets/Scenes/FullCampus.unity";
    private const string Marker = "Library/CampusPlayerReview.once";
    private static FullCampusWalk player;
    private static CampusPlayerAvatar avatar;
    private static CampusPedestrian referenceNpc;
    private static Camera camera;
    private static RenderTexture target;
    private static Texture2D texture;
    private static string output;
    private static double nextCapture;
    private static int frame;
    private static int roleIndex;
    private const int FramesPerRole = 6;
    private const int RoleCount = 3;

    static CampusPlayerReviewCapture()
    {
        EditorApplication.playModeStateChanged -= OnPlayModeChanged;
        EditorApplication.playModeStateChanged += OnPlayModeChanged;
    }

    [MenuItem("Campus/Player/Capture Three-Role Walk Review")]
    public static void CapturePlayerWalk()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode || File.Exists(Marker)) return;
        File.WriteAllText(Marker, "capture");
        EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
        EditorApplication.delayCall += EditorApplication.EnterPlaymode;
    }

    private static void OnPlayModeChanged(PlayModeStateChange state)
    {
        if (state != PlayModeStateChange.EnteredPlayMode || !File.Exists(Marker)) return;
        nextCapture = EditorApplication.timeSinceStartup + 3.0;
        frame = 0;
        roleIndex = 0;
        EditorApplication.update -= Tick;
        EditorApplication.update += Tick;
    }

    private static void Tick()
    {
        if (!EditorApplication.isPlaying) { EditorApplication.update -= Tick; return; }
        if (EditorApplication.timeSinceStartup < nextCapture) return;
        if (player == null)
        {
            player = Object.FindAnyObjectByType<FullCampusWalk>();
            avatar = player != null ? player.GetComponent<CampusPlayerAvatar>() : null;
            var npcObject = GameObject.Find("West Gate Pedestrian");
            referenceNpc = npcObject != null ? npcObject.GetComponent<CampusPedestrian>() : null;
            camera = Camera.main;
            if (player == null || avatar == null || referenceNpc == null || camera == null)
            {
                Debug.LogError("Player review requires player, avatar, West Gate Pedestrian and camera.");
                Finish();
                return;
            }

            var controller = player.GetComponent<CharacterController>();
            controller.enabled = false;
            player.transform.SetPositionAndRotation(referenceNpc.transform.position
                + referenceNpc.transform.right * 1.55f, referenceNpc.transform.rotation);
            controller.enabled = true;
            player.enabled = false;
            avatar.SetThirdPersonVisible(true);
            avatar.SelectRole(0);
            avatar.SetMotion(1.85f, true);
            camera.transform.SetParent(null, true);
            output = Path.GetFullPath(Path.Combine(Application.dataPath, "../Logs/PlayerReview"));
            Directory.CreateDirectory(output);
            target = new RenderTexture(1280, 720, 24, RenderTextureFormat.ARGBHalf);
            texture = new Texture2D(1280, 720, TextureFormat.RGB24, false, false);
            File.WriteAllText(Path.Combine(output, "metrics.txt"),
                "SDU Qingdao three-role player review\n");
            nextCapture = EditorApplication.timeSinceStartup + 0.5;
            return;
        }

        CaptureFrame();
        frame++;
        if (frame >= FramesPerRole * RoleCount) Finish();
        else if (frame % FramesPerRole == 0)
        {
            roleIndex++;
            avatar.SelectRole(roleIndex);
            avatar.SetThirdPersonVisible(true);
            avatar.SetMotion(1.85f, true);
            nextCapture = EditorApplication.timeSinceStartup + 0.55;
        }
        else nextCapture = EditorApplication.timeSinceStartup + 0.16;
    }

    private static void CaptureFrame()
    {
        Transform root = player.transform;
        int roleFrame = frame % FramesPerRole;
        bool front = roleFrame >= FramesPerRole / 2;
        Vector3 eye = front
            ? root.position + root.forward * 5.2f + Vector3.up * 1.25f
            : root.position + root.right * 5.1f + Vector3.up * 1.25f;
        Vector3 midpoint = (root.position + referenceNpc.transform.position) * 0.5f + Vector3.up * 0.9f;
        camera.transform.SetPositionAndRotation(eye, Quaternion.LookRotation(midpoint - eye, Vector3.up));
        camera.fieldOfView = 36f;
        camera.targetTexture = target;
        camera.Render();
        RenderTexture.active = target;
        texture.ReadPixels(new Rect(0, 0, target.width, target.height), 0, 0, false);
        texture.Apply(false, false);
        File.WriteAllBytes(Path.Combine(output,
            $"role-{roleIndex + 1}-{roleFrame:00}.png"), texture.EncodeToPNG());
        camera.targetTexture = null;
        RenderTexture.active = null;

        if (roleFrame == 0)
        {
            float playerHeight = Height(player.gameObject);
            float npcHeight = Height(referenceNpc.gameObject);
            float targetHeight = avatar.CurrentRoleHeight;
            File.AppendAllText(Path.Combine(output, "metrics.txt"),
                "\nrole=" + avatar.CurrentRoleName + "\n"
                + "targetHeight=" + targetHeight.ToString("F3", CultureInfo.InvariantCulture) + "\n"
                + "renderedHeight=" + playerHeight.ToString("F3", CultureInfo.InvariantCulture) + "\n"
                + "targetDifference=" + Mathf.Abs(playerHeight - targetHeight).ToString("F3", CultureInfo.InvariantCulture) + "\n"
                + "referenceNpcHeight=" + npcHeight.ToString("F3", CultureInfo.InvariantCulture) + "\n"
                + "npcDifference=" + Mathf.Abs(playerHeight - npcHeight).ToString("F3", CultureInfo.InvariantCulture) + "\n");
        }
    }

    private static float Height(GameObject root)
    {
        var renderers = root.GetComponentsInChildren<Renderer>(true);
        if (renderers.Length == 0) return 0f;
        Bounds bounds = renderers[0].bounds;
        for (int i = 1; i < renderers.Length; i++) bounds.Encapsulate(renderers[i].bounds);
        return bounds.size.y;
    }

    private static void Finish()
    {
        EditorApplication.update -= Tick;
        if (texture != null) Object.DestroyImmediate(texture);
        if (target != null) Object.DestroyImmediate(target);
        texture = null;
        target = null;
        File.Delete(Marker);
        Debug.Log("Player comparison captured to " + output);
        if (EditorApplication.isPlaying) EditorApplication.ExitPlaymode();
        if (Application.isBatchMode) EditorApplication.delayCall += () => EditorApplication.Exit(0);
    }
}
#endif
