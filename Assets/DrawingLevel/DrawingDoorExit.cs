using UnityEngine;
using UnityEngine.SceneManagement;

[RequireComponent(typeof(BoxCollider))]
public sealed class DrawingDoorExit : MonoBehaviour
{
    [SerializeField] private string targetScene;
    private BoxCollider doorway;
    private bool loading;

    private void Awake()
    {
        doorway = GetComponent<BoxCollider>();
    }

    private void OnTriggerStay(Collider other)
    {
        if (other is CharacterController)
            Enter();
    }

    private void LateUpdate()
    {
        // The desktop XR simulator can move the tracked head ahead of its capsule.
        var eye = Camera.main;
        if (!loading && eye && doorway.bounds.Contains(eye.transform.position))
            Enter();
    }

    private void Enter()
    {
        if (loading)
            return;
        loading = true;
        SceneManager.LoadSceneAsync(targetScene);
    }
}
