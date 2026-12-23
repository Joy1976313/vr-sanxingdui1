using UnityEngine;

public sealed class GateThresholdLight : MonoBehaviour
{
    [SerializeField] private Transform leftLeaf;
    [SerializeField] private Transform rightLeaf;
    [SerializeField] private Renderer threshold;
    [SerializeField] private Light spill;
    [SerializeField] private Renderer approachHaze;

    private static readonly int OpeningProperty = Shader.PropertyToID("_Opening");
    private static readonly int DensityProperty = Shader.PropertyToID("_Density");
    private static readonly int TintProperty = Shader.PropertyToID("_Tint");
    private MaterialPropertyBlock properties;
    private MaterialPropertyBlock hazeProperties;
    private Quaternion leftClosed;
    private Quaternion rightClosed;
    private float opening;
    private float closedSpill;
    private float closedHazeDensity;
    private Color closedHazeTint;
    private Light reflectedLight;

    private void Awake()
    {
        properties = new MaterialPropertyBlock();
        hazeProperties = new MaterialPropertyBlock();
        leftClosed = leftLeaf.rotation;
        rightClosed = rightLeaf.rotation;
        closedSpill = spill.intensity;
        closedHazeDensity = approachHaze.sharedMaterial.GetFloat(DensityProperty);
        closedHazeTint = approachHaze.sharedMaterial.GetColor(TintProperty);
        // Soft bounced light on the approach, driven by the physical door angle.
        var bounce = new GameObject("Golden threshold bounce");
        bounce.transform.SetParent(transform, false);
        bounce.transform.localPosition = new Vector3(0f, 2.15f, -1.25f);
        reflectedLight = bounce.AddComponent<Light>();
        reflectedLight.type = LightType.Point;
        reflectedLight.color = new Color(1f, .66f, .28f);
        reflectedLight.range = 8f;
        reflectedLight.intensity = 0f;
    }

    private void LateUpdate()
    {
        float angle = Mathf.Max(Quaternion.Angle(leftClosed, leftLeaf.rotation),
            Quaternion.Angle(rightClosed, rightLeaf.rotation));
        float target = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(3f, 34f, angle));
        opening = Mathf.MoveTowards(opening, target, Time.deltaTime * 2.5f);
        properties.SetFloat(OpeningProperty, opening);
        threshold.SetPropertyBlock(properties);
        spill.intensity = Mathf.Lerp(closedSpill, closedSpill + 9f, opening);
        reflectedLight.intensity = opening * 6f;
        hazeProperties.SetFloat(DensityProperty, Mathf.Lerp(closedHazeDensity, .065f, opening));
        hazeProperties.SetColor(TintProperty, Color.Lerp(closedHazeTint,
            new Color(.76f, .61f, .39f), opening));
        approachHaze.SetPropertyBlock(hazeProperties);
    }
}
