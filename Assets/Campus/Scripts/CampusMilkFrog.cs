using UnityEngine;
using System.Collections.Generic;

// The hidden humanoid supplies the animation and foot-contact reference.
// Keep the mascot separate so its geometry never feeds back into the solver.
[DefaultExecutionOrder(220)]
public sealed class CampusMilkFrog : MonoBehaviour
{
    private readonly List<Material> palette = new();
    private readonly Transform[] hands = new Transform[2], feet = new Transform[2];
    private readonly Transform[] arms = new Transform[2], legs = new Transform[2], pads = new Transform[2];
    private readonly MeshRenderer[] soles = new MeshRenderer[2];
    private Transform torso, hips, chest;
    private Mesh shell, sphere;
    private CampusVerticalFootGrounding contact;

    Material Paint(Color color, float gloss = .26f)
    {
        var mat = new Material(Shader.Find("Universal Render Pipeline/Lit"));
        mat.color = color;
        mat.SetFloat("_Smoothness", gloss);
        palette.Add(mat);
        return mat;
    }

    Transform Part(Transform parent, string label, Material mat, Vector3 pos, Vector3 size, Mesh mesh = null)
    {
        var t = new GameObject(label).transform;
        t.SetParent(parent, false);
        t.localPosition = pos;
        t.localScale = size;
        t.gameObject.AddComponent<MeshFilter>().sharedMesh = mesh ? mesh : sphere;
        t.gameObject.AddComponent<MeshRenderer>().sharedMaterial = mat;
        return t;
    }

    public void Build(Animator rig, CampusVerticalFootGrounding ground)
    {
        contact = ground;
        sphere = Instantiate(Resources.GetBuiltinResource<Mesh>("Sphere.fbx"));
        // Part scales specify diameters, including nested toes and fingers.
        var unit = sphere.vertices;
        for (int i = 0; i < unit.Length; i++) unit[i] = unit[i].normalized * .5f;
        sphere.vertices = unit;
        sphere.RecalculateBounds();
        var gold = Paint(new Color(1f,.76f,.27f));
        var cream = Paint(new Color(1f,.9f,.61f));
        var amber = Paint(new Color(.71f,.44f,.17f));
        var olive = Paint(new Color(.56f,.56f,.32f));
        var ink = Paint(new Color(.06f,.04f,.025f),.84f);
        var white = Paint(Color.white);
        // Radii traced from the front silhouette, in metres from the soles.
        Vector2[] profile = {new(0,.39f),new(.16f,.40f),new(.27f,.45f),new(.35f,.54f),
            new(.386f,.64f),new(.39f,.74f),new(.37f,.85f),new(.32f,.98f),
            new(.27f,1.09f),new(.216f,1.2f),new(.19f,1.33f),new(.18f,1.45f),
            new(.155f,1.52f),new(.10f,1.575f),new(0,1.60f)};
        var vertices = new List<Vector3>();
        var indices = new List<int>();
        const int sides = 40;
        foreach (var p in profile)
        {
            int row = vertices.Count;
            for (int j=0; j<sides; j++)
            {
                float angle = j * 2f * Mathf.PI / sides;
                vertices.Add(new Vector3(p.x*Mathf.Sin(angle),p.y,p.x*.91f*Mathf.Cos(angle)));
                if (row == 0) continue;
                int a = row+j, b = row+(j+1)%sides;
                indices.AddRange(new[]{a-sides,b-sides,a,a,b-sides,b});
            }
        }
        shell = new Mesh {name="Milk Frog Body"};
        shell.SetVertices(vertices);
        shell.SetTriangles(indices,0);
        shell.RecalculateNormals();
        torso = Part(transform,"Milk Frog",gold,Vector3.zero,Vector3.one,shell);
        Part(torso,"Bib",cream,new(0,.84f,.18f),new(.674f,.58f,.44f));
        Part(torso,"Mouth",amber,new(0,1.431f,.165f),new(.14f,.015f,.018f));
        hips = rig.GetBoneTransform(HumanBodyBones.Hips);
        chest = rig.GetBoneTransform(HumanBodyBones.Chest) ?? hips;
        for (int i=0;i<2;i++)
        {
            int s = i*2-1;
            hands[i] = rig.GetBoneTransform(i==0?HumanBodyBones.LeftHand:HumanBodyBones.RightHand);
            feet[i] = rig.GetBoneTransform(i==0?HumanBodyBones.LeftFoot:HumanBodyBones.RightFoot);
            Part(torso,"Eye",olive,new(.099f*s,1.51f,.115f),Vector3.one*.101f);
            Part(torso,"Pupil",ink,new(.102f*s,1.51f,.154f),Vector3.one*.058f);
            Part(torso,"Glint",white,new(.102f*s-.008f,1.52f,.181f),Vector3.one*.011f);
            arms[i] = Part(transform,"Flipper",gold,Vector3.zero,Vector3.one);
            Part(arms[i],"Hand",amber,new(0,.47f,0),new(.77f,.27f,.55f));
            legs[i] = Part(transform,"Haunch",gold,Vector3.zero,Vector3.one);
            pads[i] = Part(transform,"Webbed foot",amber,Vector3.zero,new(.216f,.086f,.24f));
            soles[i] = pads[i].GetComponent<MeshRenderer>();
            for(int j=-1;j<=1;j++)
                Part(pads[i],"Toe",amber,new(j*.31f,0,.38f),new(.365f,1,.56f));
        }
    }

    static void Connect(Transform limb, Vector3 start, Vector3 end, float width)
    {
        limb.localPosition = (start+end)*.5f;
        limb.localRotation = Quaternion.FromToRotation(Vector3.up,end-start);
        limb.localScale = new Vector3(width,(end-start).magnitude+.11f,width);
    }

    private void LateUpdate()
    {
        if (!hips || !contact.HasSoleMeasurement) return;
        Vector3 pelvis = transform.InverseTransformPoint(hips.position);
        Vector3 lean = transform.InverseTransformDirection(chest.position-hips.position);
        torso.localPosition = new Vector3(pelvis.x*.5f,Mathf.Clamp((pelvis.y-.95f)*.33f,-.09f,.05f),pelvis.z*.55f);
        torso.localRotation = Quaternion.Euler(lean.z*20,0,-lean.x*20);
        float low = Mathf.Min(feet[0].position.y,feet[1].position.y);
        for(int i=0;i<2;i++)
        {
            int s = i*2-1;
            Vector3 hand = transform.InverseTransformPoint(hands[i].position);
            hand.x = s*Mathf.Max(.49f,Mathf.Abs(hand.x)+.13f);
            hand.y *= .88f;
            Connect(arms[i],torso.localPosition+new Vector3(.21f*s,1.08f,0),hand,.175f);
            Vector3 foot = transform.InverseTransformPoint(feet[i].position);
            foot.x = .15f*s + foot.x*.37f;
            foot.y = contact.DebugSoleY-transform.position.y+.043f+(feet[i].position.y-low)*.65f;
            foot.z *= .75f;
            pads[i].localPosition = foot + Vector3.forward*.046f;
            // Compensate for the imported rig scale using the visible pad.
            float target = contact.DebugSoleY + (feet[i].position.y-low)*.65f;
            float correction = target - soles[i].bounds.min.y;
            pads[i].position += Vector3.up * correction;
            foot.y += correction;
            Connect(legs[i],torso.localPosition+new Vector3(.175f*s,.56f,0),foot+Vector3.up*.034f,.246f);
        }
    }

    private void OnDestroy()
    {
        foreach(var mat in palette) Destroy(mat);
        if(shell) Destroy(shell);
        if(sphere) Destroy(sphere);
    }
}
