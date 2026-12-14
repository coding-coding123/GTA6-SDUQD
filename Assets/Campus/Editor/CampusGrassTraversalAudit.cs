#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

[InitializeOnLoad]
internal static class CampusGrassTraversalAudit
{
    private const string ScenePath = "Assets/Scenes/FullCampus.unity";
    private const string Marker = "Library/CampusGrassTraversal.once";
    private static readonly StringBuilder Report = new StringBuilder();

    private readonly struct TestPoint
    {
        public readonly string name;
        public readonly Vector3 point;
        public TestPoint(string label, float x, float y, float z)
        {
            name = label;
            point = new Vector3(x, y, z);
        }
    }

    // Authored lawn bases from west/central, teaching, sports, residential,
    // northern and museum regions.  Expected Y disambiguates roofs from turf.
    private static readonly TestPoint[] Points =
    {
        new TestPoint("WestGateSouthLawn", 180f, -2.0f, 6f),
        new TestPoint("WestGateNorthLawn", 160f, -2.0f, -122f),
        new TestPoint("HuagangGrove", 156f, -2.2f, 85f),
        new TestPoint("SportsOrchard", 275f, 5.7f, 743f),
        new TestPoint("StudentFarm", 188f, -3.15f, -1035f),
        new TestPoint("NorthCherryLawn", -155f, -6.0f, -1164f),
        new TestPoint("MuseumAlumniLawn", -235f, 7.5f, 524f)
    };

    static CampusGrassTraversalAudit()
    {
        EditorApplication.playModeStateChanged -= OnPlayModeChanged;
        EditorApplication.playModeStateChanged += OnPlayModeChanged;
    }

    [MenuItem("Campus/Audit/Grass Traversal")]
    public static void Run()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode || File.Exists(Marker)) return;
        File.WriteAllText(Marker, "audit");
        EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
        EditorApplication.delayCall += EditorApplication.EnterPlaymode;
    }

    private static void OnPlayModeChanged(PlayModeStateChange state)
    {
        if (state != PlayModeStateChange.EnteredPlayMode || !File.Exists(Marker)) return;
        EditorApplication.delayCall += Execute;
    }

    private static void Execute()
    {
        Report.Clear();
        Report.AppendLine("SDU Qingdao grass traversal audit");
        var player = UnityEngine.Object.FindAnyObjectByType<FullCampusWalk>();
        if (player == null)
        {
            Report.AppendLine("FAIL player missing");
            Finish(false);
            return;
        }

        player.enabled = false;
        var controller = player.GetComponent<CharacterController>();
        int passed = 0;
        for (int i = 0; i < Points.Length; i++)
        {
            bool success = TestSurface(controller, Points[i], out string detail);
            if (success) passed++;
            Report.AppendLine((success ? "PASS " : "FAIL ") + Points[i].name + " " + detail);
        }

        var campus = GameObject.Find("FullCampus");
        int grassBases = 0;
        int enabledGrassColliders = 0;
        if (campus != null)
        {
            foreach (var renderer in campus.GetComponentsInChildren<MeshRenderer>(true))
            {
                string name = renderer.name;
                Bounds bounds = renderer.bounds;
                float horizontal = Mathf.Max(bounds.size.x, bounds.size.z);
                bool namedBase = !name.Contains("叶簇") && !name.Contains("草叶")
                    && !name.Contains("春草") && (name.Contains("草坪") || name.Contains("草土")
                    || name.Contains("草地") || name.Contains("草皮"))
                    && horizontal > 18f && bounds.size.y < Mathf.Max(1.2f, horizontal * 0.16f);
                if (!namedBase) continue;
                grassBases++;
                var collider = renderer.GetComponent<MeshCollider>();
                if (collider != null && collider.enabled && collider.sharedMesh != null)
                    enabledGrassColliders++;
            }
        }
        Report.AppendLine("namedGrassBases=" + grassBases);
        Report.AppendLine("enabledGrassMeshColliders=" + enabledGrassColliders);
        bool allPassed = passed == Points.Length && grassBases == enabledGrassColliders;
        Report.AppendLine("result=" + (allPassed ? "PASS" : "FAIL"));
        Finish(allPassed);
    }

    private static bool TestSurface(CharacterController controller, TestPoint test,
        out string detail)
    {
        if (!FindGround(test.point, out var ground))
        {
            detail = "no walkable hit near expected altitude";
            return false;
        }

        float startY = ground.point.y;
        Vector3[] directions = { Vector3.right, Vector3.forward, Vector3.left, Vector3.back };
        float worstDrop = 0f;
        bool remainedSupported = true;
        for (int directionIndex = 0; directionIndex < directions.Length; directionIndex++)
        {
            controller.enabled = false;
            controller.transform.position = ground.point + Vector3.up * 0.08f;
            controller.enabled = true;
            Physics.SyncTransforms();
            for (int step = 0; step < 44; step++)
            {
                CollisionFlags flags = controller.Move(directions[directionIndex] * 0.05f
                    + Vector3.down * 0.035f);
                worstDrop = Mathf.Max(worstDrop, startY - controller.transform.position.y);
                if (controller.transform.position.y < startY - 0.75f
                    || (step > 3 && (flags & CollisionFlags.Below) == 0))
                {
                    remainedSupported = false;
                    break;
                }
            }
            if (!remainedSupported) break;
        }

        detail = "surface=\"" + ground.collider.name + "\" y="
            + startY.ToString("F3", CultureInfo.InvariantCulture)
            + " worstDrop=" + worstDrop.ToString("F3", CultureInfo.InvariantCulture);
        return remainedSupported;
    }

    private static bool FindGround(Vector3 expected, out RaycastHit best)
    {
        var hits = Physics.RaycastAll(new Vector3(expected.x, expected.y + 80f, expected.z),
            Vector3.down, 160f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
        best = default;
        float bestError = float.PositiveInfinity;
        for (int i = 0; i < hits.Length; i++)
        {
            if (hits[i].normal.y < 0.5f || hits[i].collider is CharacterController) continue;
            string name = hits[i].collider.name;
            if (name.Contains("水体") || name.Contains("湖") || name.Contains("海")) continue;
            float error = Mathf.Abs(hits[i].point.y - expected.y);
            if (error >= bestError) continue;
            bestError = error;
            best = hits[i];
        }
        return bestError < 4.5f;
    }

    private static void Finish(bool success)
    {
        string output = Path.GetFullPath(Path.Combine(Application.dataPath, "../Logs/GrassTraversalAudit.txt"));
        File.WriteAllText(output, Report.ToString());
        if (success) Debug.Log(Report.ToString()); else Debug.LogError(Report.ToString());
        File.Delete(Marker);
        if (EditorApplication.isPlaying) EditorApplication.ExitPlaymode();
        if (Application.isBatchMode) EditorApplication.delayCall += () => EditorApplication.Exit(success ? 0 : 2);
    }
}
#endif
