using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;

public sealed class CampusPedestrian : MonoBehaviour
{
    [SerializeField] private Vector3 roadStart, roadEnd;
    [SerializeField] private string characterModel = "WestGateWalker";
    [SerializeField] private bool useModelWalk;
    [Range(0f, 1f)] public float startFraction = 0.5f;
    [Min(0.1f)] public float walkSpeed = 1.25f;
    private bool returning;
    private float pause, clipLength;
    private PlayableGraph graph;
    private AnimationClipPlayable stride;

    private void Start()
    {
        transform.position = Vector3.Lerp(roadStart, roadEnd, startFraction);
        transform.rotation = Quaternion.LookRotation(roadEnd - roadStart);
        // Retarget the walking clip to the clothed character.
        var model = Instantiate(Resources.Load<GameObject>(characterModel), transform, false);
        var animator = model.GetComponentInChildren<Animator>();
        var clip = System.Array.Find(Resources.LoadAll<AnimationClip>(useModelWalk ? characterModel : "CampusHumanoid"),
            c => (useModelWalk || c.isHumanMotion) && !c.name.StartsWith("__preview__"));
        if (!animator || (!useModelWalk && !animator.isHuman) || !clip)
        {
            Debug.LogError("The pedestrian needs an Animator and a compatible walking clip.", this);
            enabled = false;
            return;
        }
        animator.applyRootMotion = false;
        graph = PlayableGraph.Create("West Gate Walk");
        stride = AnimationClipPlayable.Create(graph, clip);
        clipLength = clip.length;
        AnimationPlayableOutput.Create(graph, "Humanoid", animator).SetSourcePlayable(stride);
        graph.Play();
    }

    private void Update()
    {
        if (pause > 0f) pause -= Time.deltaTime;
        else
        {
            var target = returning ? roadStart : roadEnd;
            transform.position = Vector3.MoveTowards(transform.position, target, walkSpeed * Time.deltaTime);
            if (transform.position == target) { returning = !returning; pause = 1f; }
        }
        stride.SetSpeed(pause > 0f ? 0f : walkSpeed / 1.25f);
        if (stride.GetTime() >= clipLength) stride.SetTime(stride.GetTime() % clipLength);
        var heading = returning ? roadStart - roadEnd : roadEnd - roadStart;
        transform.rotation = Quaternion.RotateTowards(transform.rotation,
            Quaternion.LookRotation(heading), 180f * Time.deltaTime);
    }

    private void OnDestroy()
    {
        if (graph.IsValid()) graph.Destroy();
    }
}
