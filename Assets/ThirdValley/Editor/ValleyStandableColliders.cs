using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>
/// 第三山谷（Sanxingdui_360）"所有石头/台子都能站住"工具：
/// 给场景里所有可见的石头、台子、建筑构件补非凸 MeshCollider。
/// 场景原始只在 4 座圆台的铺地和部分桥板/山石上放了碰撞体，其余几千个石头/平台网格
/// （东侧祭台的 stone flags、chipped floor paver、桥面饰件、山崖、外围台地等）踩上去会穿模掉落。
/// 菜单：三星堆/第三山谷·补全石块台子碰撞体；也可由自动化调用 Run()。
/// 幂等：已有 Collider 的物体跳过；跳过松树/瀑布/光效/远景山脊/装饰背模/角色/神鸟。
/// </summary>
public static class ValleyStandableColliders
{
    // 需要补碰撞体的根节点前缀
    static readonly string[] IncludeRoots =
    {
        "01 ",   // Cliff meshes · crags and plateaus   山崖/岩台
        "03 ",   // Four islands · etched bronze discs  四座青铜圆盘岛
        "04 ",   // West bridge · Bird gate and cliff masks  西桥/鸟门/崖面
        "05 ",   // East sanctuary and foreground landing   东侧祭台与前景落点
        "11 ",   // Outer pines, waterfalls and terraces    外围台地（松树/瀑布除外）
        "12 ",   // Cast ornament · reverse and side faces  祭台/圆盘装饰件
        "15 ",   // Grounded details · anchors and structural returns 落地点构件
    };

    // 在 IncludeRoots 内仍需跳过的命名关键词（非"石头/台子"，或不该挡路）
    static readonly string[] ExcludeKeywords =
    {
        "pine", "trunk", "needle", "waterfall", "runoff", "forest shoulder",
    };

    [MenuItem("三星堆/第三山谷 · 补全石块台子碰撞体")]
    public static void Run()
    {
        var scene = EditorSceneManager.GetActiveScene();
        if (scene.name != "Sanxingdui_360")
        {
            var path = "Assets/ThirdValley/Sanxingdui/Scenes/Sanxingdui_360.unity";
            if (EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
                scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Single);
            else
                return;
        }

        // 沿用场景里既有 MeshCollider 的烘焙选项，保证一致
        MeshCollider template = null;
        foreach (var root in scene.GetRootGameObjects())
        {
            template = root.GetComponentInChildren<MeshCollider>(true);
            if (template) break;
        }
        var cooking = template ? template.cookingOptions : default;

        int added = 0, skippedHasCol = 0, skippedExcluded = 0, skippedNoMesh = 0;
        var done = new HashSet<Collider>();

        foreach (var root in scene.GetRootGameObjects())
        {
            bool include = false;
            foreach (var prefix in IncludeRoots)
                if (root.name.StartsWith(prefix)) { include = true; break; }
            if (!include) continue;

            foreach (var rd in root.GetComponentsInChildren<Renderer>(true))
            {
                if (!rd || rd is ParticleSystemRenderer || rd is LineRenderer || rd is TrailRenderer) continue;
                var mf = rd.GetComponent<MeshFilter>();
                var mesh = mf ? mf.sharedMesh : null;
                if (!mesh) { skippedNoMesh++; continue; }
                if (rd.GetComponent<Collider>() != null) { skippedHasCol++; continue; }

                bool excluded = false;
                foreach (var kw in ExcludeKeywords)
                    if (rd.name.IndexOf(kw, System.StringComparison.OrdinalIgnoreCase) >= 0) { excluded = true; break; }
                if (excluded) { skippedExcluded++; continue; }

                var mc = rd.gameObject.AddComponent<MeshCollider>();
                mc.sharedMesh = mesh;
                mc.convex = false;
                mc.isTrigger = false;
                if (template) mc.cookingOptions = cooking;
                added++;
            }
        }

        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene);
        Debug.Log($"[第三山谷碰撞体] 新增 {added} 个 MeshCollider（已有 {skippedHasCol}，排除松树/瀑布等 {skippedExcluded}，无网格 {skippedNoMesh}），场景已保存");
    }
}
