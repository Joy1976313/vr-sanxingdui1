using System.Collections;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

public sealed class CampaignReturn : MonoBehaviour
{
    public enum Artifact { Mask, Staff, Bird }

    private static bool returning;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetSession()
    {
        GameProgress.Reset();
        returning = false;
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void InstallTempleNotice()
    {
        SceneManager.sceneLoaded -= OnSceneLoaded;
        SceneManager.sceneLoaded += OnSceneLoaded;
        OnSceneLoaded(SceneManager.GetActiveScene(), LoadSceneMode.Single);
    }

    private static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        if (scene.name != "Temple_XR") return;
        var watcher = new GameObject("太阳神庙入口提示").AddComponent<CampaignReturn>();
        SceneManager.MoveGameObjectToScene(watcher.gameObject, scene);
        watcher.StartCoroutine(watcher.WatchTempleEntrance());
    }

    public static bool Begin(Artifact artifact)
    {
        if (returning) return false;
        returning = true;
        var runner = new GameObject("文物回收").AddComponent<CampaignReturn>();
        DontDestroyOnLoad(runner.gameObject);
        runner.StartCoroutine(runner.ReturnToTree(artifact));
        return true;
    }

    private IEnumerator WatchTempleEntrance()
    {
        while (true)
        {
            var eye = Camera.main;
            if (eye && Mathf.Abs(eye.transform.position.x) < 3.8f &&
                eye.transform.position.z < -15.7f && eye.transform.position.z > -21.7f)
                break;
            yield return null;
        }

        yield return Show("第二大关 · 太阳神庙\n先抓起右手边的金杖（桌面 E）。用杖尖瞄准，扣扳机或按 F 取放碎片。", 4.5f);
        Destroy(gameObject);
    }

    private IEnumerator ReturnToTree(Artifact artifact)
    {
        string artifactName;
        switch (artifact)
        {
            case Artifact.Mask: GameProgress.MaskReturned = true; artifactName = "纵目面具"; break;
            case Artifact.Staff: GameProgress.RodReturned = true; artifactName = "黄金权杖"; break;
            default: GameProgress.BirdReturned = true; artifactName = "金色神鸟"; break;
        }

        yield return Show($"已带回{artifactName} · {GameProgress.ArtifactsReturned}/3\n正在返回神树大厅", 2.4f);
        var operation = SceneManager.LoadSceneAsync("Temple_XR", LoadSceneMode.Single);
        yield return operation;
        returning = false;
        Destroy(gameObject);
    }

    public static IEnumerator Show(string message, float seconds)
    {
        var eye = Camera.main;
        if (!eye)
        {
            yield return new WaitForSecondsRealtime(seconds);
            yield break;
        }
        var panel = new GameObject("关卡提示", typeof(Canvas));
        panel.transform.SetParent(eye.transform, false);
        panel.transform.localPosition = new Vector3(0, .33f, 1.75f);
        panel.transform.localScale = Vector3.one * .0018f;
        panel.GetComponent<Canvas>().renderMode = RenderMode.WorldSpace;
        panel.GetComponent<RectTransform>().sizeDelta = new Vector2(660, 96);
        var background = panel.AddComponent<Image>();
        background.color = new Color(.035f,.036f,.046f,.88f);
        background.raycastTarget = false;

        var label = new GameObject("文字", typeof(Text)).GetComponent<Text>();
        label.transform.SetParent(panel.transform, false);
        label.rectTransform.anchorMin = Vector2.zero;
        label.rectTransform.anchorMax = Vector2.one;
        label.rectTransform.offsetMin = new Vector2(12f, 5f);
        label.rectTransform.offsetMax = new Vector2(-12f, -5f);
        var font = Font.CreateDynamicFontFromOSFont(new[] { "Microsoft YaHei UI", "Microsoft YaHei", "SimHei" }, 29);
        label.font = font ? font : Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        label.fontSize = 29;
        label.alignment = TextAnchor.MiddleCenter;
        label.color = new Color(1f,.91f,.72f);
        label.raycastTarget = false;
        label.text = message;
        yield return new WaitForSecondsRealtime(seconds);
        if (panel) Destroy(panel);
        if (font) Destroy(font);
    }
}
