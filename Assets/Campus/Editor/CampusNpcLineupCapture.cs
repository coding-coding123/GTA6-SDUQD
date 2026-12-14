#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

// Deterministic visual regression capture for every authored pedestrian.  It
// temporarily tests a zero-degree model axis and never saves those temporary
// scene overrides.
[InitializeOnLoad]
internal static class CampusNpcLineupCapture
{
    private const string ScenePath = "Assets/Scenes/FullCampus.unity";
    private const string Marker = "Library/CampusNpcLineup.once";
    private static double nextCapture;
    private static Camera camera;
    private static CampusPedestrian[] subjects;
    private static int subjectIndex;
    private static RenderTexture target;
    private static Texture2D texture;
    private static string output;
    private static readonly List<string> Metrics = new List<string>();

    static CampusNpcLineupCapture()
    {
        EditorApplication.playModeStateChanged -= OnPlayModeStateChanged;
        EditorApplication.playModeStateChanged += OnPlayModeStateChanged;
    }

    public static void CaptureAll()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode || File.Exists(Marker)) return;
        File.WriteAllText(Marker, "capture");
        EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
        foreach (var pedestrian in UnityEngine.Object.FindObjectsByType<CampusPedestrian>(
            FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            var serialized = new SerializedObject(pedestrian);
            serialized.FindProperty("walkClipName").stringValue = "Walk_Formal_Loop";
            serialized.FindProperty("modelYawOffset").floatValue = 0f;
            serialized.ApplyModifiedPropertiesWithoutUndo();
        }
        EditorApplication.delayCall += EditorApplication.EnterPlaymode;
    }

    private static void OnPlayModeStateChanged(PlayModeStateChange state)
    {
        if (state != PlayModeStateChange.EnteredPlayMode || !File.Exists(Marker)) return;
        subjects = UnityEngine.Object.FindObjectsByType<CampusPedestrian>(
                FindObjectsInactive.Exclude, FindObjectsSortMode.None)
            .OrderBy(item => item.name, StringComparer.Ordinal).ToArray();
        camera = Camera.main;
        var walker = UnityEngine.Object.FindAnyObjectByType<FullCampusWalk>();
        if (walker != null) walker.enabled = false;
        if (camera == null || subjects.Length == 0)
        {
            Debug.LogError("NPC lineup requires a camera and at least one pedestrian.");
            Finish();
            return;
        }

        camera.transform.SetParent(null, true);
        output = Path.GetFullPath(Path.Combine(Application.dataPath, "../Logs/CharacterLineup"));
        Directory.CreateDirectory(output);
        target = new RenderTexture(1024, 1024, 24, RenderTextureFormat.ARGBHalf);
        texture = new Texture2D(1024, 1024, TextureFormat.RGB24, false, false);
        Metrics.Clear();
        Metrics.Add("object,model,height,boundsMinY,boundsMaxY,leftFootY,rightFootY,forwardDot");
        subjectIndex = 0;
        nextCapture = EditorApplication.timeSinceStartup + 2.5;
        EditorApplication.update -= Tick;
        EditorApplication.update += Tick;
    }

    private static void Tick()
    {
        if (!EditorApplication.isPlaying) { EditorApplication.update -= Tick; return; }
        if (EditorApplication.timeSinceStartup < nextCapture) return;
        if (subjectIndex >= subjects.Length) { Finish(); return; }

        CaptureSubject(subjects[subjectIndex]);
        subjectIndex++;
        nextCapture = EditorApplication.timeSinceStartup + 0.22;
    }

    private static void CaptureSubject(CampusPedestrian subject)
    {
        Transform root = subject.transform;
        CaptureView(subject, "front", root.position + root.forward * 4.1f + Vector3.up * 1.25f);
        CaptureView(subject, "side", root.position + root.right * 4.1f + Vector3.up * 1.25f);

        var animator = subject.GetComponentInChildren<Animator>();
        var renderers = subject.GetComponentsInChildren<Renderer>();
        Bounds bounds = renderers.Length > 0 ? renderers[0].bounds : new Bounds(root.position, Vector3.zero);
        for (int i = 1; i < renderers.Length; i++) bounds.Encapsulate(renderers[i].bounds);
        Transform left = animator != null && animator.isHuman
            ? animator.GetBoneTransform(HumanBodyBones.LeftFoot) : null;
        Transform right = animator != null && animator.isHuman
            ? animator.GetBoneTransform(HumanBodyBones.RightFoot) : null;
        float forwardDot = animator != null
            ? Vector3.Dot(root.forward, Vector3.ProjectOnPlane(animator.transform.forward, Vector3.up).normalized)
            : 0f;
        string model = animator != null ? animator.transform.root.name : "missing";
        Metrics.Add(string.Join(",", Csv(subject.name), Csv(model), F(bounds.size.y), F(bounds.min.y),
            F(bounds.max.y), F(left != null ? left.position.y : float.NaN),
            F(right != null ? right.position.y : float.NaN), F(forwardDot)));
    }

    private static void CaptureView(CampusPedestrian subject, string view, Vector3 eye)
    {
        Vector3 focus = subject.transform.position + Vector3.up * 0.92f;
        camera.transform.SetPositionAndRotation(eye, Quaternion.LookRotation(focus - eye, Vector3.up));
        camera.fieldOfView = 32f;
        camera.targetTexture = target;
        camera.Render();
        RenderTexture.active = target;
        texture.ReadPixels(new Rect(0, 0, target.width, target.height), 0, 0, false);
        texture.Apply(false, false);
        string safeName = string.Concat(subject.name.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c));
        File.WriteAllBytes(Path.Combine(output, safeName + "-" + view + ".png"), texture.EncodeToPNG());
        camera.targetTexture = null;
        RenderTexture.active = null;
    }

    private static string F(float value) => value.ToString("F4", CultureInfo.InvariantCulture);
    private static string Csv(string value) => "\"" + value.Replace("\"", "\"\"") + "\"";

    private static void Finish()
    {
        EditorApplication.update -= Tick;
        if (!string.IsNullOrEmpty(output)) File.WriteAllLines(Path.Combine(output, "metrics.csv"), Metrics);
        if (texture != null) UnityEngine.Object.DestroyImmediate(texture);
        if (target != null) UnityEngine.Object.DestroyImmediate(target);
        texture = null;
        target = null;
        File.Delete(Marker);
        Debug.Log("NPC lineup captured to " + output);
        if (EditorApplication.isPlaying) EditorApplication.ExitPlaymode();
        if (Application.isBatchMode) EditorApplication.delayCall += () => EditorApplication.Exit(0);
    }
}
#endif
