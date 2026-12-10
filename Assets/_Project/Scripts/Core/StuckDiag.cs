using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 临时调试：逐帧记录玩家胶囊的物理状态（位置/速度/着地/阻挡物）。
/// 卡点诊断专用。
/// </summary>
public class StuckDiag : MonoBehaviour
{
    private CharacterController _cc;
    private Vector3 _lastPos;
    private float _stuckTime;
    private readonly Collider[] _hits = new Collider[16];

    private void Start()
    {
        _cc = GetComponent<CharacterController>();
        _lastPos = transform.position;
    }

    private void Update()
    {
        if (_cc == null) return;
        Vector3 pos = transform.position;
        float moved = Vector3.Distance(pos, _lastPos);
        _lastPos = pos;

        // 玩家几乎不动且不在地面 → 疑似卡住
        if (moved < 0.001f && !_cc.isGrounded)
            _stuckTime += Time.deltaTime;
        else
            _stuckTime = 0f;

        if (_stuckTime > 0.4f)
        {
            _stuckTime = 0f;
            string blockers = "";
            Vector3 c1 = pos + Vector3.up * 0.5f;
            Vector3 c2 = pos + Vector3.up * (_cc.height - 0.5f);
            int n = Physics.OverlapCapsuleNonAlloc(c1, c2, _cc.radius + 0.03f, _hits, ~0, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < n && i < 6; i++)
                if (_hits[i] != null && _hits[i] != _cc) blockers += _hits[i].name + " ";
            Debug.Log($"[卡点] pos={pos:F2} vel={_cc.velocity:F2} isGrounded={_cc.isGrounded} 触碰=[{blockers}]");
        }
    }
}
