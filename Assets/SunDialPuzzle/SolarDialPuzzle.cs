using System.Collections;
using UnityEngine.UI;
using UnityEngine;

[DisallowMultipleComponent]
public sealed class SolarDialPuzzle : MonoBehaviour
{
    [SerializeField] private SolarDialPiece[] fragments;
    [SerializeField] private GameObject barrier;
    [SerializeField] private Text progress;

    public void Configure(SolarDialPiece[] pieces, GameObject exitBarrier, Text label)
    {
        fragments = pieces;
        barrier = exitBarrier;
        progress = label;
    }

    private const float SealTravel = 3.7f;
    private const float SealOpeningSeconds = 1.65f;

    private Canvas dialHint;
    private Vector3 hintLocation;
    private float hideAt = float.PositiveInfinity;

    private void LateUpdate()
    {
        var eye = Camera.main;
        CampaignReturn.CenterHint(dialHint, eye, eye && Time.time < hideAt &&
            Vector3.Distance(eye.transform.position, hintLocation) < 11f);
    }

    private Font labelFont;
    public bool IsComplete { get; private set; }
    public bool ExitIsOpen { get; private set; }

    private void Start()
    {
        labelFont = Font.CreateDynamicFontFromOSFont(new[] { "Microsoft YaHei UI", "Microsoft YaHei", "PingFang SC", "Noto Sans CJK SC" }, 35);
        if (labelFont) progress.font = labelFont;
        hintLocation = progress.transform.position;
        dialHint = CampaignReturn.SetupHint(progress);
        CampaignTool.AddTo(GameObject.Find("Gold staff · 1.42 m"),true);
        UpdateProgress();
    }

    private void OnDestroy()
    {
        if (labelFont) Destroy(labelFont);
    }

    internal void UpdateProgress()
    {
        int count = 0;
        foreach (var piece in fragments)
            if (piece.Installed) count++;

        if (IsComplete) return;
        if (count < fragments.Length)
        {
            progress.text = $"用金杖复原太阳盘\n{count} / {fragments.Length}  ·  抬头找找悬空的碎片";
            return;
        }

        IsComplete = true;
        foreach (var piece in fragments)
            piece.gameObject.SetActive(false);
        progress.text = "太阳盘已复原 · 铜门正在开启";
        StartCoroutine(RaiseSeal());
    }

    internal void ShowPlacementHint(bool ready)
    {
        if (IsComplete) return;
        string text = ready ? "可以归位\n扣扳机或按 F 吸附碎片" : "已拿起碎片\n把金杖光束对准对应的凹槽";
        if (progress.text != text) progress.text = text;
    }

    private IEnumerator RaiseSeal()
    {
        Transform seal = barrier.transform;
        Vector3 closedPosition = seal.localPosition;
        Vector3 raisedPosition = closedPosition + Vector3.up * SealTravel;
        var blocker = barrier.GetComponent<Collider>();

        for (float elapsed = 0f; elapsed < SealOpeningSeconds; elapsed += Time.deltaTime)
        {
            float progress = Mathf.SmoothStep(0f, 1f, elapsed / SealOpeningSeconds);
            seal.localPosition = Vector3.Lerp(closedPosition, raisedPosition, progress);
            yield return null;
        }

        seal.localPosition = raisedPosition;
        if (blocker) blocker.enabled = false;
        ExitIsOpen = true;
        hideAt = Time.time + 1.4f;
        progress.text = "太阳盘已复原 · 出口已开启";
    }
}
