using UnityEngine;
using UnityEngine.UI;
using UnityEngine.XR.Interaction.Toolkit;

public sealed class PushGate : MonoBehaviour
{
    public Transform leftHinge;
    public Transform rightHinge;
    public GameObject completionMessage;
    public GameObject closedSeam;

    CampaignReturn.Artifact? trial;
    GameObject seal;
    public bool Locked => trial.HasValue && CampaignReturn.Cleared(trial.Value);

    void Awake()
    {
        if (gameObject.scene.name != "Temple_XR") return;
        if (GetComponent<MaskGateEntrance>()) trial = CampaignReturn.Artifact.Mask;
        else if (GetComponent<ValleyGate>()) trial = CampaignReturn.Artifact.Bird;
        else if (name == "Sun Temple | front gate") trial = CampaignReturn.Artifact.Staff;
    }

    void RefreshSeal()
    {
        if (!trial.HasValue) return;
        if (!Locked)
        {
            if (seal && seal.activeSelf) seal.SetActive(false);
            return;
        }
        if (seal && seal.activeSelf) return;
        complete = false;
        hand = null;
        SetAngle(0);
        if (completionMessage) completionMessage.SetActive(false);
        if (seal) { seal.SetActive(true); return; }
        seal = new GameObject("Completed trial seal");
        seal.transform.SetParent(transform, false);
        var stop = seal.AddComponent<BoxCollider>();
        stop.center = new Vector3(0, 1.8f, 0);
        stop.size = new Vector3(4.4f, 4.5f, .22f);
        var panel = new GameObject("Jade plaque", typeof(RectTransform), typeof(Canvas), typeof(Image));
        panel.transform.SetParent(seal.transform,false);
        panel.transform.localPosition = new Vector3(0,1.85f,-.84f);
        panel.transform.localScale = Vector3.one * .005f;
        ((RectTransform)panel.transform).sizeDelta = new Vector2(520,114);
        panel.GetComponent<Canvas>().renderMode = RenderMode.WorldSpace;
        panel.GetComponent<Image>().color = new Color(.018f,.18f,.15f,.97f);
        var label = new GameObject("Completed",typeof(RectTransform),typeof(Text)).GetComponent<Text>();
        label.transform.SetParent(panel.transform,false);
        label.rectTransform.sizeDelta = new Vector2(510,110);
        label.font = Font.CreateDynamicFontFromOSFont(new[]{"Microsoft YaHei UI","SimHei"},46);
        label.fontSize = 46;
        label.alignment = TextAnchor.MiddleCenter;
        label.color = new Color(1f,.86f,.48f);
        label.text = (trial == CampaignReturn.Artifact.Mask ? "纵目试炼" : trial == CampaignReturn.Artifact.Staff ? "太阳神庙" : "神鸟谷") + " · 已完成";
    }

    Transform hand;
    Vector3 start;
    float startingAngle;
    float angle;
    bool complete;
    float openTarget = 48f;
    public float OpenAngle => angle;
    public float OpenTarget => openTarget;
    public bool IsHeld => hand != null;
    public void SetHeavyDoorTravel(float degrees) => openTarget = degrees;

    public void OpenAutomatically(float targetAngle)
    {
        if (Locked) return;
        openTarget = Mathf.Max(angle, targetAngle);
        complete = true;
        hand = null;
        if (completionMessage) completionMessage.SetActive(true);
    }

    public void Begin(SelectEnterEventArgs args)
    {
        if (Locked || complete || hand) return;
        hand = args.interactorObject.GetAttachTransform(args.interactableObject);
        start = hand.position;
        startingAngle = angle;
    }

    public void End(SelectExitEventArgs args)
    {
        if (hand == args.interactorObject.GetAttachTransform(args.interactableObject)) hand = null;
    }

    void Update()
    {
        RefreshSeal();
        if (Locked) return;
        if (hand && !complete)
        {
            float push = Vector3.Dot(hand.position - start, transform.forward);
            float goal = Mathf.Clamp(startingAngle + push * (openTarget > 48f ? 102f : 120f), angle, openTarget);
            SetAngle(Mathf.MoveTowards(angle, goal, (openTarget > 48f ? 47f : 110f) * Time.deltaTime));
            if (angle >= (openTarget > 48f ? 53f : 42f))
            {
                complete = true;
                if (completionMessage) completionMessage.SetActive(true);
            }
        }
        if (complete && angle < openTarget)
        {
            float speed = openTarget > 48f ? Mathf.Lerp(17f, 49f,
                Mathf.Sin(Mathf.PI * angle / openTarget)) : 65f;
            SetAngle(Mathf.MoveTowards(angle, openTarget, speed * Time.deltaTime));
        }
    }

    public void SetAngle(float degrees)
    {
        angle = Locked ? 0f : degrees;
        if (closedSeam) closedSeam.SetActive(angle < 7f);
        leftHinge.localRotation = Quaternion.Euler(0f, -angle, 0f);
        rightHinge.localRotation = Quaternion.Euler(0f, angle, 0f);
    }
}

