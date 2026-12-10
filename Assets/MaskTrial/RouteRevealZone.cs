using UnityEngine;

/// <summary>
/// 视路显形触发区：玩家戴着面具进入石板区入口时，路线亮起 revealSeconds 秒后熄灭。
/// 同一次尝试只触发一次（防止反复进出刷显形）；踩错失败重置后解锁可再触发。
/// 挂在石板区入口的隐形 BoxCollider(IsTrigger) 上。
/// </summary>
[AddComponentMenu("三星堆/视路显形触发区")]
public sealed class RouteRevealZone : MonoBehaviour
{
    [Tooltip("戴面具的玩家（黄金面具物体，挂 GoldenMaskWearable）")]
    [SerializeField] private GoldenMaskWearable mask;

    private bool fired;          // 本次尝试已触发过
    private bool playerInside;

    private void Reset()
    {
        var col = GetComponent<Collider>();
        if (col != null) col.isTrigger = true;
    }

    private void OnTriggerEnter(Collider other)
    {
        // 只响应玩家胶囊（CharacterController）
        if (!(other is CharacterController) || fired || mask == null) return;
        if (!mask.IsEquipped) return;
        playerInside = true;
        fired = true;               // 一次尝试只亮一次
        mask.RevealRouteBriefly();  // 亮 N 秒后自动熄灭
        Debug.Log("[视路] 路线显形一次——凭记忆行走！");
    }

    private void OnTriggerExit(Collider other)
    {
        if (other is CharacterController) playerInside = false;
    }

    /// <summary>失败重置时调用：解锁触发区，玩家回到起点可再次显形。</summary>
    public void ResetForRetry()
    {
        fired = false;
    }
}
