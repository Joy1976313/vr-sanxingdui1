using UnityEngine;

public sealed class WellWallTorch : MonoBehaviour
{
    [SerializeField] private Light flameLight;
    [SerializeField] private SpriteRenderer flame;
    [SerializeField] private Sprite[] frames;
    [SerializeField] private float phase;
    private float intensity;
    private Transform eye;

    private void Awake()
    {
        intensity = flameLight.intensity;
        if (Camera.main) eye = Camera.main.transform;
    }

    private void LateUpdate()
    {
        float time = Time.time;
        float flicker = Mathf.PerlinNoise(phase, time * 6.5f);
        flameLight.intensity = intensity * Mathf.Lerp(.83f, 1.14f, flicker);
        flame.sprite = frames[Mathf.FloorToInt(time * 22f + phase * 4f) % frames.Length];
        if (!eye && Camera.main) eye = Camera.main.transform;
        if (!eye) return;

        Vector3 forward = Vector3.ProjectOnPlane(flame.transform.position - eye.position, Vector3.up);
        if (forward.sqrMagnitude > .001f)
            flame.transform.rotation = Quaternion.LookRotation(forward);
    }
}
