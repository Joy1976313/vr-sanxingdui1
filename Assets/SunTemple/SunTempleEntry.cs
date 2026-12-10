using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

public sealed class SunTempleEntry : MonoBehaviour
{
    PushGate gate;
    bool loading;
    void Awake()
    {
        gate = GetComponent<PushGate>();
    }
    void LateUpdate()
    {
        if (loading || gate.OpenAngle < 42 || !Camera.main) return;
        Vector3 eye = transform.InverseTransformPoint(Camera.main.transform.position);
        if (Mathf.Abs(eye.x) > 2 || eye.z < .35f || eye.z > 2) return;
        loading = true;
        SceneManager.LoadSceneAsync("Round_Chamber");
    }
}

