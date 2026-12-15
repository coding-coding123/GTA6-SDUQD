using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

[InitializeOnLoad]
internal static class FlagPlatformAudit
{
    private const string Key = "FlagPlatformAudit.Active";
    private static CharacterController controller;
    private static CampusPlayerAvatar avatar;
    private static double start;
    private static int frame;
    private static Vector3[] initialFlags;

    static FlagPlatformAudit()
    {
        EditorApplication.playModeStateChanged += state =>
        {
            if (state != PlayModeStateChange.EnteredPlayMode || !SessionState.GetBool(Key, false)) return;
            start = EditorApplication.timeSinceStartup;
            EditorApplication.update += Tick;
        };
    }

    public static void Run()
    {
        EditorSceneManager.OpenScene("Assets/Scenes/FullCampus.unity");
        SessionState.SetBool(Key, true);
        EditorApplication.EnterPlaymode();
    }

    private static void Tick()
    {
        if (EditorApplication.timeSinceStartup - start > 45) { Finish(false); return; }
        if (Time.frameCount < 6 || frame == Time.frameCount) return;
        frame = Time.frameCount;
        if (!controller)
        {
            var player = Object.FindFirstObjectByType<FullCampusWalk>();
            player.enabled = false;
            controller = player.GetComponent<CharacterController>();
            avatar = player.GetComponent<CampusPlayerAvatar>();
            avatar.SelectRole(2);
            avatar.SetThirdPersonVisible(true);
            controller.enabled = false;
            player.transform.position = new Vector3(-57.4f, -1.6f, -67f);
            controller.enabled = true;
            controller.Move(Vector3.down * 0.2f);
            foreach (var point in new[] {new Vector3(-58.2f,-1.555f,-67), new Vector3(-58.6f,-1.44f,-67),
                new Vector3(-59.1f,-1.325f,-67), new Vector3(-61,-1.18f,-67), new Vector3(-64,-1.18f,-60)})
            {
                if (!CampusWalkableSurface.TryFindGround(point + Vector3.up * 0.03f, 0.4f, 0.55f, 0.55f, out var hit)
                    || Mathf.Abs(hit.point.y - point.y) > 0.01f)
                {
                    Debug.LogError($"Incorrect support at {point}: {hit.point}");
                    Finish(false);
                    return;
                }
            }
        }
        var flags = Object.FindFirstObjectByType<CampusFlagWind>();
        if (!flags) { Finish(false); return; }
        if (initialFlags == null)
        {
            initialFlags = flags.GetComponent<MeshFilter>().sharedMesh.vertices;
        }
        bool walking = controller.transform.position.x > -61f;
        controller.Move(new Vector3(walking ? -0.06f : 0f, -0.05f, 0f));
        avatar.SetMotion(walking ? 2f : 0f, controller.isGrounded);
        if (walking || frame < 110) return;
        var vertices = flags.GetComponent<MeshFilter>().sharedMesh.vertices;
        for (int i = 0; i < vertices.Length; i += 33)
        {
            if (vertices[i] != initialFlags[i]) { Finish(false); return; }
            if (i % 429 != 0) continue;
            float travel = Vector3.Distance(vertices[i + 32], initialFlags[i + 32]);
            Debug.Log("Flag tail travel " + travel);
            if (travel < 0.005f) { Finish(false); return; }
        }
        var feet = avatar.GetComponentInChildren<CampusVerticalFootGrounding>();
        if (!feet || !CampusVerticalFootGrounding.TryGetDeformedSoleY(feet.gameObject, out float y)) { Finish(false); return; }
        Debug.Log($"Flag platform position {controller.transform.position}, sole {y:F4}, gap {y+1.17973f:F4}");
        Finish(controller.isGrounded && Mathf.Abs(y + 1.17973f) < 0.035f);
    }

    private static void Finish(bool ok)
    {
        SessionState.EraseBool(Key);
        EditorApplication.update -= Tick;
        Debug.Log("Flag platform audit " + (ok ? "PASS" : "FAIL"));
        EditorApplication.ExitPlaymode();
        if (Application.isBatchMode) EditorApplication.delayCall += () => EditorApplication.Exit(ok ? 0 : 2);
    }
}
