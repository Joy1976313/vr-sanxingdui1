using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

[DefaultExecutionOrder(-10000)]
public sealed class SolarWellArrival : MonoBehaviour
{
    private readonly List<GameObject> stagedRoots = new List<GameObject>();

    private void Awake()
    {
        if (!SolarWellExit.IsPreparing || SceneManager.GetActiveScene() == gameObject.scene)
            return;

        foreach (var root in gameObject.scene.GetRootGameObjects())
        {
            if (root == gameObject || !root.activeSelf) continue;
            stagedRoots.Add(root);
            root.SetActive(false);
        }
    }

    internal bool IsStaged => stagedRoots.Count > 0;

    internal void Enter()
    {
        foreach (var root in stagedRoots)
            if (root) root.SetActive(true);
        stagedRoots.Clear();

        ImuHeadTracking.Attach();
        GazeTracker.Attach();
#if UNITY_EDITOR
        DebugSkipTool.Attach();
#endif
    }
}
