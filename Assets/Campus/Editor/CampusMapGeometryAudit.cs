#if UNITY_EDITOR
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

internal static class CampusMapGeometryAudit
{
    private const string ModelPath = "Assets/Campus/Models/FullCampus.fbx";
    private const string OutputPath = "Tools/campus-map-geometry-audit.tsv";

    [MenuItem("Campus/Map/Audit Imported Geometry")]
    public static void Audit()
    {
        var root = AssetDatabase.LoadAssetAtPath<GameObject>(ModelPath);
        if (root == null) throw new FileNotFoundException("Campus FBX is missing", ModelPath);

        var output = new StringBuilder(1024 * 1024);
        output.AppendLine("region\tpath\tmesh\tvertices\ttriangles\tmaterials\tminX\tminY\tminZ\tmaxX\tmaxY\tmaxZ");
        foreach (var renderer in root.GetComponentsInChildren<Renderer>(true))
        {
            Mesh mesh = null;
            if (renderer is SkinnedMeshRenderer skinned) mesh = skinned.sharedMesh;
            else
            {
                var filter = renderer.GetComponent<MeshFilter>();
                if (filter != null) mesh = filter.sharedMesh;
            }
            if (mesh == null) continue;

            string path = AnimationUtility.CalculateTransformPath(renderer.transform, root.transform);
            string region = Classify(path + "/" + renderer.name);
            Bounds bounds = renderer.bounds;
            int triangles = 0;
            for (int i = 0; i < mesh.subMeshCount; i++)
                triangles += (int)mesh.GetIndexCount(i) / 3;
            output.Append(region).Append('\t')
                .Append(path.Replace('\t', ' ')).Append('\t')
                .Append(mesh.name.Replace('\t', ' ')).Append('\t')
                .Append(mesh.vertexCount).Append('\t').Append(triangles).Append('\t')
                .Append(renderer.sharedMaterials.Length).Append('\t')
                .Append(bounds.min.x.ToString("F3")).Append('\t')
                .Append(bounds.min.y.ToString("F3")).Append('\t')
                .Append(bounds.min.z.ToString("F3")).Append('\t')
                .Append(bounds.max.x.ToString("F3")).Append('\t')
                .Append(bounds.max.y.ToString("F3")).Append('\t')
                .Append(bounds.max.z.ToString("F3")).AppendLine();
        }
        File.WriteAllText(OutputPath, output.ToString(), new UTF8Encoding(true));
        AssetDatabase.Refresh();
        Debug.Log("Campus geometry audit written to " + Path.GetFullPath(OutputPath));
    }

    private static string Classify(string name)
    {
        if (name.Contains("西门") || name.Contains("育贤") || name.Contains("图书馆")) return "01_西门-育贤-图书馆";
        if (name.Contains("淦昌") || name.Contains("会文")) return "02_会文-淦昌";
        if (name.Contains("华岗") || name.Contains("振声")) return "03_华岗-振声";
        if (name.Contains("第周")) return "04_第周苑";
        if (name.Contains("凤凰") || name.Contains("阅海") || name.Contains("晨园") || name.Contains("曦园")) return "05_生活区";
        if (name.Contains("体育") || name.Contains("田径") || name.Contains("篮球") || name.Contains("网球") || name.Contains("排球")) return "06_体育区";
        if (name.Contains("樱海湖") || name.Contains("北门")) return "07_樱海湖-北区";
        if (name.Contains("博物馆") || name.Contains("校友")) return "08_博物馆-校友广场";
        if (name.Contains("东门") || name.Contains("鳌山湾") || name.Contains("滨海") || name.Contains("观海")) return "09_东门-滨海";
        if (name.Contains("南门") || name.Contains("双创") || name.Contains("创新创业")) return "10_南门-双创";
        return "99_全校背景与其他";
    }
}
#endif
