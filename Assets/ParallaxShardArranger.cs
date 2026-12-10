#if UNITY_EDITOR
using UnityEditor;
using UnityEngine;

// 把本文件放进 Unity 项目的 Assets/Editor/ 文件夹。
// 用法：
// 1. 场景里新建一个空物体，挂上本脚本。
// 2. 在 Inspector 的 Shards 数组里拖入 8 块碎片。
// 3. 点菜单 Tools > Parallax Puzzle > Arrange shards，或右键组件选 Arrange Shards。
// 4. 菜单 Preview from magic eye 可把 Scene 视角切到魔法站位检查。
public class ParallaxShardArranger : MonoBehaviour
{
    [Header("魔法站位")]
    public Vector3 magicEyePosition = new Vector3(0f, 1.6f, -6f);
    public Vector3 lookTarget = new Vector3(0f, 1.4f, 0f);

    [Header("碎片（建议 8 块）")]
    public GameObject[] shards = new GameObject[8];

    [Header("散射缩放：数值差异越大，视差越明显")]
    public float[] scales = { 0.55f, 0.7f, 0.85f, 1f, 1.2f, 1.45f, 1.7f, 2f };

    [Header("选项")]
    public bool createMagicSpotMarker = true;

    [Header("视角旋转（度，只影响预览）")]
    [Tooltip("0 = 看向 lookTarget；-90 = 左转90°；90 = 右转90°；180 = 转身")]
    public float viewYaw = 0f;

    [MenuItem("Tools/Parallax Puzzle/Arrange shards")]
    private static void ArrangeMenu()
    {
        var arranger = Object.FindObjectOfType<ParallaxShardArranger>();
        if (arranger == null)
        {
            Debug.LogWarning("先在场景里新建一个物体并挂上 ParallaxShardArranger。");
            return;
        }
        arranger.Arrange();
    }

    [MenuItem("Tools/Parallax Puzzle/Preview from magic eye")]
    private static void PreviewMenu()
    {
        var arranger = Object.FindObjectOfType<ParallaxShardArranger>();
        if (arranger == null) return;

        var view = SceneView.lastActiveSceneView;
        if (view == null) return;

        // 以魔法点为轴，按 viewYaw 旋转视线方向；不用改 lookTarget 的坐标。
        Vector3 dir = arranger.lookTarget - arranger.magicEyePosition;
        dir = Quaternion.Euler(0f, arranger.viewYaw, 0f) * dir;
        view.pivot = arranger.magicEyePosition + dir;
        view.rotation = Quaternion.LookRotation(dir);
        view.size = 3f;
        view.Repaint();
    }

    // 一键转向，不用自己算坐标。
    [MenuItem("Tools/Parallax Puzzle/Look/Forward (0°)")]
    private static void LookForward() => SetYaw(0f);

    [MenuItem("Tools/Parallax Puzzle/Look/Left 90°")]
    private static void LookLeft() => SetYaw(-90f);

    [MenuItem("Tools/Parallax Puzzle/Look/Right 90°")]
    private static void LookRight() => SetYaw(90f);

    [MenuItem("Tools/Parallax Puzzle/Look/Back 180°")]
    private static void LookBack() => SetYaw(180f);

    private static void SetYaw(float yaw)
    {
        var arranger = Object.FindObjectOfType<ParallaxShardArranger>();
        if (arranger == null) return;
        arranger.viewYaw = yaw;
        EditorUtility.SetDirty(arranger);
        PreviewMenu();
    }

    [ContextMenu("Arrange Shards")]
    private void ArrangeContext() => Arrange();

    public void Arrange()
    {
        int valid = 0;
        foreach (var s in shards) if (s != null) valid++;
        if (valid == 0)
        {
            Debug.LogError("Shards 数组是空的：请先把 8 块碎片拖进 Inspector 的 Shards 数组，再执行 Arrange。");
            return;
        }

        // 复用已有的 PuzzleRoot，避免每次点击都生成一个新的空根物体。
        var root = GameObject.Find("PuzzleRoot");
        if (root == null) root = new GameObject("PuzzleRoot");

        // 复用/创建魔法站位节点。
        var eyeTr = root.transform.Find("MagicEye");
        GameObject eye;
        if (eyeTr == null)
        {
            eye = new GameObject("MagicEye");
            eye.transform.SetParent(root.transform, false);
        }
        else
        {
            eye = eyeTr.gameObject;
        }
        eye.transform.position = magicEyePosition;

        // 地面站位圆圈。
        if (createMagicSpotMarker)
        {
            var markerTr = root.transform.Find("MagicSpot");
            GameObject marker;
            if (markerTr == null)
            {
                marker = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                marker.name = "MagicSpot";
                marker.transform.SetParent(root.transform, false);
            }
            else
            {
                marker = markerTr.gameObject;
            }
            marker.transform.position = new Vector3(magicEyePosition.x, 0.01f, magicEyePosition.z);
            marker.transform.localScale = new Vector3(0.6f, 0.01f, 0.6f);
            var collider = marker.GetComponent<Collider>();
            if (collider != null) DestroyImmediate(collider);
        }

        int count = Mathf.Min(shards.Length, scales.Length);
        for (int i = 0; i < count; i++)
        {
            var shard = shards[i];
            if (shard == null) continue;

            // 先脱离原父级并归一化，确保按模型自身局部空间计算。
            shard.transform.SetParent(null, true);
            shard.transform.localScale = Vector3.one;
            shard.transform.localRotation = Quaternion.identity;

            // 碎片网格顶点本身就是完整面具里的世界坐标，pivot 在原点。
            // scaler 位于 E、缩放 s；碎片 localPosition = -E：
            //   世界顶点 = E + s * (顶点 - E)
            // 从 E 看投影方向不变 —— 重合；离开 E 就产生视差。
            var scalerName = "Scaler_" + (i + 1).ToString("00");
            var scalerTr = eye.transform.Find(scalerName);
            GameObject scaler;
            if (scalerTr == null)
            {
                scaler = new GameObject(scalerName);
                scaler.transform.SetParent(eye.transform, false);
            }
            else
            {
                scaler = scalerTr.gameObject;
            }
            scaler.transform.localPosition = Vector3.zero;
            scaler.transform.localScale = Vector3.one * scales[i];

            shard.transform.SetParent(scaler.transform, false);
            shard.transform.localPosition = -magicEyePosition;
            shard.transform.localRotation = Quaternion.identity;
        }

        Selection.activeGameObject = root;
        Debug.Log("已摆放 " + valid + " 块碎片。站在 " + magicEyePosition + " 看向 " + lookTarget + " 即可看到拼合效果。");
    }
}
#endif
