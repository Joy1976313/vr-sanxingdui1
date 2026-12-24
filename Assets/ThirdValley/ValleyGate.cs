using UnityEngine;
using UnityEngine.SceneManagement;

[RequireComponent(typeof(PushGate))]
public sealed class ValleyGate : MonoBehaviour
{
    public const string ScenePath = "Assets/ThirdValley/Sanxingdui/Scenes/Sanxingdui_360.unity";
    internal static bool IsPreloading { get; private set; }

    private PushGate gate;
    private AsyncOperation preload;
    private bool committed;
    private bool opening;
    private Renderer portal;
    private Material portalMaterial;
    private Texture2D portalGradient;
    private Light spill;

    private void Awake()
    {
        gate = GetComponent<PushGate>();
        BuildPortal();
    }

    private void LateUpdate()
    {
        if (gate.Locked || CampaignReturn.Offering) return;
        if (committed || !Camera.main) return;
        Vector3 eye = transform.InverseTransformPoint(Camera.main.transform.position);
        // Start preloading along this passage, beyond the main hall's entry bridge.
        if (preload == null && Mathf.Abs(eye.x) < 4.5f && eye.sqrMagnitude < 196f && eye.z < 1f)
            Preload();

        float amount = Mathf.InverseLerp(3f, 26f, gate.OpenAngle);
        portal.enabled = amount > 0f;
        portalMaterial.SetColor("_BaseColor", new Color(1f, .78f, .40f) * Mathf.Lerp(.28f, .66f, amount));
        spill.intensity = 1.7f * amount;

        if (Mathf.Abs(eye.x) < 1.8f && eye.z > -2.3f && eye.z < .7f && eye.y > .6f && eye.y < 2.9f)
        {
            if (eye.z > -.96f && eye.z < .05f && !gate.IsHeld && gate.OpenAngle < 40f)
                gate.OpenAutomatically(48);
            if (gate.OpenAngle >= 28f) opening = true;
        }

        if (opening && preload != null && preload.isDone)
            EnterValley();
    }

    private void Preload()
    {
        IsPreloading = true;
        preload = SceneManager.LoadSceneAsync(ScenePath, LoadSceneMode.Additive);
        preload.priority = 1;
        preload.completed += _ =>
        {
            IsPreloading = false;
            if (!this) UnloadDormantValley();
        };
    }

    private void EnterValley()
    {
        Scene destination = SceneManager.GetSceneByPath(ScenePath);
        ValleyFlight arrival = null;
        foreach (var root in destination.GetRootGameObjects())
            if (root.TryGetComponent(out arrival)) break;
        if (!arrival)
        {
            opening = false;
            Debug.LogError("The valley could not find its landing controller.");
            return;
        }

        committed = true;
        Scene previous = gameObject.scene;
        SceneManager.SetActiveScene(destination);
        foreach (var root in previous.GetRootGameObjects()) root.SetActive(false);
        arrival.ActivateValley();
        SceneManager.UnloadSceneAsync(previous);
    }

    private static void UnloadDormantValley()
    {
        var scene = SceneManager.GetSceneByPath(ScenePath);
        if (scene.IsValid() && scene.isLoaded && scene != SceneManager.GetActiveScene())
            SceneManager.UnloadSceneAsync(scene);
    }

    private void OnDestroy()
    {
        if (!committed && preload != null && preload.isDone) UnloadDormantValley();
        if (portalMaterial) Destroy(portalMaterial);
        if (portalGradient) Destroy(portalGradient);
    }

    private void BuildPortal()
    {
        var plane = GameObject.CreatePrimitive(PrimitiveType.Quad);
        plane.name = "Third gate gold portal";
        plane.transform.SetParent(transform, false);
        plane.transform.localPosition = new Vector3(0, 2.2f, 1.76f);
        plane.transform.localScale = new Vector3(4.55f, 4.45f, 1);
        var collider = plane.GetComponent<Collider>();
        collider.enabled = false;
        Destroy(collider);

        portalGradient = new Texture2D(32, 48, TextureFormat.RGB24, false);
        portalGradient.wrapMode = TextureWrapMode.Clamp;
        for (int y = 0; y < portalGradient.height; y++)
        for (int x = 0; x < portalGradient.width; x++)
        {
            float u = 2f * x / (portalGradient.width - 1) - 1f;
            float v = 2f * y / (portalGradient.height - 1) - 1f;
            float center = Mathf.Exp(-2.1f * (u*u + .48f*v*v));
            portalGradient.SetPixel(x, y, Color.Lerp(new Color(.36f,.16f,.045f), new Color(1,.91f,.72f), center));
        }
        portalGradient.Apply(false, true);
        portalMaterial = new Material(Shader.Find("Universal Render Pipeline/Unlit"));
        portalMaterial.SetTexture("_BaseMap", portalGradient);
        portalMaterial.SetFloat("_Cull",0);
        portal = plane.GetComponent<Renderer>();
        portal.sharedMaterial = portalMaterial;
        portal.enabled = false;

        spill = new GameObject("Third gate gold spill").AddComponent<Light>();
        spill.transform.SetParent(transform,false);
        spill.transform.localPosition = new Vector3(0,1.7f,-.4f);
        spill.type = LightType.Point;
        spill.color = new Color(1f,.68f,.26f);
        spill.range = 4;
        spill.intensity = 0;
    }
}
