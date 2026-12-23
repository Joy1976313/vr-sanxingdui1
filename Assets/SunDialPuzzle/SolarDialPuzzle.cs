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

    private bool hintShown;

    internal void ShowStaffHint()
    {
        if (hintShown || IsComplete) return;
        hintShown = true;
        StartCoroutine(CampaignReturn.Show("按侧键 1 使用金杖", 3f));
    }

    public bool IsComplete { get; private set; }
    public bool ExitIsOpen { get; private set; }

    private void Start()
    {
        // Disable the old world-space counter, including its backdrop.
        if (progress && progress.canvas) progress.canvas.enabled = false;
        CampaignTool.AddTo(GameObject.Find("Gold staff · 1.42 m"),true);
        UpdateProgress();
    }

    internal void UpdateProgress()
    {
        int count = 0;
        foreach (var piece in fragments)
            if (piece.Installed) count++;

        if (IsComplete) return;
        if (count > 0 && SolarWellExit.ActiveDrawingDoor)
            SolarWellExit.ActiveDrawingDoor.WarmUp();
        if (count < fragments.Length) return;

        IsComplete = true;
        foreach (var piece in fragments)
            piece.gameObject.SetActive(false);
        StartCoroutine(RaiseSeal());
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
    }
}
