using UnityEngine;

/// <summary>
/// 玩家掉落保护：掉出地图（低于阈值）自动传送回出生点/最近安全点。
/// 挂在 XR Origin 上。防止"脚下无支撑时无限坠落"。
/// </summary>
[AddComponentMenu("三星堆/掉落保护")]
public class FallProtection : MonoBehaviour
{
    [SerializeField, Tooltip("低于此世界高度判定为掉出地图（按场景地面高度-30设定）")]
    private float killY = -20f;

    [SerializeField, Tooltip("回生点（留空则用本物体初始位置）")]
    private Vector3 respawnOffset = new Vector3(0f, 0.3f, 0f);

    private CharacterController _cc;
    private Vector3 _spawn;

    private void Awake()
    {
        _cc = GetComponent<CharacterController>();
        _spawn = transform.position;
    }

    private void LateUpdate()
    {
        if (transform.position.y < killY)
        {
            if (_cc != null) _cc.enabled = false;
            transform.position = _spawn + respawnOffset;
            if (_cc != null) _cc.enabled = true;
            Debug.Log("[掉落保护] 检测到坠落，已回到出生点");
        }
    }

    /// <summary>场景加载后由外部刷新出生点（如传送/存档点）</summary>
    public void SetSpawn(Vector3 pos) => _spawn = pos;
}
