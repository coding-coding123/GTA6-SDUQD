using System.Collections.Generic;
using UnityEngine;

// Sample the imported surfaces before static batching. The play-mode
// colliders do not exist yet when the detail layer is authored.
internal static class CampusDetailGrounding
{
    internal static void Align(Transform root)
    {
        Visit(root, (item, delta) => item.position += Vector3.up * delta);
    }

    internal static void Check(Transform root, List<string> failures, List<string> notes)
    {
        int count = 0;
        Visit(root, (item, delta) =>
        {
            count++;
            if (Mathf.Abs(delta) > 0.025f)
                failures.Add($"{item.name} at {item.position} needs vertical adjustment {delta:F3} m");
        });
        notes.Add($"Grounded detail checks={count}");
    }

    internal static void Visit(Transform root, System.Action<Transform, float> process)
    {
        var campus = GameObject.Find("FullCampus");
        if (!campus) throw new System.InvalidOperationException("Missing FullCampus terrain");
        var probes = new List<MeshCollider>();
        try
        {
            foreach (var r in campus.GetComponentsInChildren<MeshRenderer>())
            {
                if (!FullCampusWalk.IsWalkableSurface(r.name, r.bounds)) continue;
                var obj = new GameObject("Ground probe") { hideFlags = HideFlags.HideAndDontSave };
                obj.transform.SetPositionAndRotation(r.transform.position, r.transform.rotation);
                obj.transform.localScale = r.transform.lossyScale;
                var probe = obj.AddComponent<MeshCollider>();
                probes.Add(probe);
                probe.sharedMesh = r.GetComponent<MeshFilter>().sharedMesh;
            }
            Physics.SyncTransforms();
            var poles = new List<(Vector3 position, float delta)>();
            foreach (Transform item in root)
            {
                string name = item.name;
                bool marking = name.Contains("lane dash") || name.Contains("lane arrow")
                    || name.Contains("stop line") || name.Contains("border course")
                    || name.Contains("expansion joint");
                bool pole = name.EndsWith("lamp pole");
                if (!marking && !pole && !name.Contains("timber bench")
                    && !name.Contains("bicycle rack") && !name.Contains("identification tablet")
                    && !name.Contains("vehicle barrier") && !name.Contains("access kiosk")
                    && !name.Contains("staffed shelter") && !name.Contains("flexible delineator")
                    && !name.Contains("equipment cabinet") && !name.Contains("passage sign")
                    && !name.Contains("fence module")) continue;

                Vector3 point = item.position;
                float bottom = float.PositiveInfinity;
                foreach (var r in item.GetComponentsInChildren<MeshRenderer>())
                    bottom = Mathf.Min(bottom, r.bounds.min.y);
                point.y = bottom;
                float floor = float.NegativeInfinity;
                var ray = new Ray(point + Vector3.up * 0.8f, Vector3.down);
                foreach (var probe in probes)
                    if (probe.Raycast(ray, out var hit, 2f) && hit.normal.y > 0.42f)
                        floor = Mathf.Max(floor, hit.point.y);
                if (!float.IsFinite(floor))
                    throw new System.InvalidOperationException($"Missing support for {name} at {point}");
                float delta = floor - bottom - (marking ? 0.009f : 0.004f);
                if (pole) poles.Add((point, delta));
                process(item, delta);
            }
            // Lamp arms and diffusers were authored as siblings of the pole.
            foreach (Transform item in root)
            {
                if (!item.name.StartsWith("Yuxian courtyard lamp ") || item.name.EndsWith("pole")) continue;
                foreach (var pole in poles)
                {
                    Vector3 offset = item.position - pole.position;
                    if (Mathf.Abs(offset.x) > 0.01f || Mathf.Abs(offset.z) > 0.8f) continue;
                    process(item, pole.delta);
                    break;
                }
            }
        }
        finally
        {
            foreach (var probe in probes) Object.DestroyImmediate(probe.gameObject);
        }
    }
}
