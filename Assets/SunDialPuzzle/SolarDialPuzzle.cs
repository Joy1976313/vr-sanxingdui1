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

    private Font labelFont;
    public bool IsComplete { get; private set; }

    private void Start()
    {
        labelFont = Font.CreateDynamicFontFromOSFont(new[] { "Microsoft YaHei UI", "Microsoft YaHei", "PingFang SC", "Noto Sans CJK SC" }, 35);
        if (labelFont) progress.font = labelFont;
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

        bool complete = count == fragments.Length;
        IsComplete = complete;
        if (complete)
        {
            foreach (var piece in fragments)
                piece.gameObject.SetActive(false);
        }
        barrier.SetActive(!complete);
        progress.text = complete ? "太阳盘已复原 · 出口已开启" :
            $"用金杖复原太阳盘\n{count} / {fragments.Length}  ·  抬头找找悬空的碎片";
    }
}



