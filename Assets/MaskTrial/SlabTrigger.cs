using UnityEngine;

/// <summary>
/// 石板踩踏判定：每块石板上方贴一块隐形 Trigger。
/// 玩家(戴面具尝试中)踩上 → isCorrect ? 记进度 : 触发失败。
/// isCorrect 由 MaskRouteManager 在生成路线时写入。
/// </summary>
[AddComponentMenu("三星堆/石板踩踏判定")]
public sealed class SlabTrigger : MonoBehaviour
{
    public bool isCorrect;
    public int slabIndex;                 // 生成器写入的序号，方便调试
    private MaskRouteManager manager;

    public void Init(MaskRouteManager m) => manager = m;

    private void OnTriggerEnter(Collider other)
    {
        if (!(other is CharacterController) || manager == null) return;
        if (isCorrect) manager.OnCorrectSlab(this);
        else manager.OnWrongSlab(this);
    }
}
