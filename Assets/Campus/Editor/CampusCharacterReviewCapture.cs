#if UNITY_EDITOR
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

[InitializeOnLoad]
internal static class CampusCharacterReviewCapture
{
    private const string ScenePath = "Assets/Scenes/FullCampus.unity";
    private const string Marker = "Library/CampusCharacterReview.once";
    private static double nextCapture;
    private static int frame;
    private static Camera camera;
    private static CampusPedestrian subject;
    private static RenderTexture target;
    private static Texture2D texture;
    private static string output;

    static CampusCharacterReviewCapture()
    {
        EditorApplication.playModeStateChanged -= OnPlayModeChanged;
        EditorApplication.playModeStateChanged += OnPlayModeChanged;
    }

    public static void CaptureWalkCycle()
    {
        BeginCapture("Walk_Formal_Loop", "CharacterReview-Formal");
    }

    public static void CaptureCasualWalkCycle()
    {
        BeginCapture("Walk_Loop", "CharacterReview-Casual");
    }

    private static void BeginCapture(string clipName, string outputFolder)
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode || File.Exists(Marker)) return;
        File.WriteAllText(Marker, clipName + "\n" + outputFolder);
        EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
        var candidate = GameObject.Find("West Gate Pedestrian");
        var pedestrian = candidate != null ? candidate.GetComponent<CampusPedestrian>() : null;
        if (pedestrian == null) throw new System.InvalidOperationException("West Gate Pedestrian is missing.");
        var serialized = new SerializedObject(pedestrian);
        serialized.FindProperty("walkClipName").stringValue = clipName;
        serialized.FindProperty("modelYawOffset").floatValue = 0f;
        serialized.ApplyModifiedPropertiesWithoutUndo();
        EditorApplication.delayCall += EditorApplication.EnterPlaymode;
    }

    private static void OnPlayModeChanged(PlayModeStateChange state)
    {
        if (state != PlayModeStateChange.EnteredPlayMode || !File.Exists(Marker)) return;
        nextCapture = EditorApplication.timeSinceStartup + 2.5;
        frame = 0;
        EditorApplication.update -= Tick;
        EditorApplication.update += Tick;
    }

    private static void Tick()
    {
        if (!EditorApplication.isPlaying) { EditorApplication.update -= Tick; return; }
        if (EditorApplication.timeSinceStartup < nextCapture) return;
        if (subject == null)
        {
            var candidate = GameObject.Find("West Gate Pedestrian");
            subject = candidate ? candidate.GetComponent<CampusPedestrian>() : null;
            camera = Camera.main;
            if (subject == null || camera == null)
            {
                Debug.LogError("Character review subject or camera is missing.");
                Finish();
                return;
            }
            var walker = Object.FindAnyObjectByType<FullCampusWalk>();
            if (walker != null) walker.enabled = false;
            camera.transform.SetParent(null, true);
            string[] settings = File.ReadAllLines(Marker);
            string folder = settings.Length > 1 ? settings[1] : "CharacterReview";
            output = Path.GetFullPath(Path.Combine(Application.dataPath, "../Logs/" + folder));
            Directory.CreateDirectory(output);
            target = new RenderTexture(1280, 720, 24, RenderTextureFormat.ARGBHalf);
            texture = new Texture2D(1280, 720, TextureFormat.RGB24, false, false);
        }

        CaptureFrame();
        frame++;
        if (frame >= 10) Finish();
        else nextCapture = EditorApplication.timeSinceStartup + 0.16;
    }

    private static void CaptureFrame()
    {
        Transform root = subject.transform;
        bool frontView = frame >= 5;
        Vector3 eye = frontView
            ? root.position + root.forward * 3.8f + Vector3.up * 1.35f
            : root.position + root.right * 3.7f - root.forward * 0.7f + Vector3.up * 1.25f;
        Vector3 focus = root.position + Vector3.up * 0.9f;
        camera.transform.SetPositionAndRotation(eye, Quaternion.LookRotation(focus - eye, Vector3.up));
        camera.fieldOfView = 35f;
        camera.targetTexture = target;
        camera.Render();
        RenderTexture.active = target;
        texture.ReadPixels(new Rect(0, 0, target.width, target.height), 0, 0, false);
        texture.Apply(false, false);
        File.WriteAllBytes(Path.Combine(output, $"walk-{frame:00}.png"), texture.EncodeToPNG());
        camera.targetTexture = null;
        RenderTexture.active = null;
    }

    private static void Finish()
    {
        EditorApplication.update -= Tick;
        if (texture != null) Object.DestroyImmediate(texture);
        if (target != null) Object.DestroyImmediate(target);
        texture = null;
        target = null;
        File.Delete(Marker);
        Debug.Log("Natural walk-cycle frames captured to " + output);
        EditorApplication.ExitPlaymode();
        if (Application.isBatchMode) EditorApplication.delayCall += () => EditorApplication.Exit(0);
    }
}
#endif
