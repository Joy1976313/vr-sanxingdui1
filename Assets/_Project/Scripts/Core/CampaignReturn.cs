using System.Collections;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

public sealed class CampaignReturn : MonoBehaviour
{
    public enum Artifact { Mask, Staff, Bird }

    private static bool returning;
    private static AsyncOperation preparedHall;
    internal static void PrepareMaskReturn()
    {
        if (returning || Offering || preparedHall != null || SceneManager.GetActiveScene().name != "MaskTrial_L01") return;
        preparedHall = SceneManager.LoadSceneAsync("Temple_XR", LoadSceneMode.Single);
        if (preparedHall != null) preparedHall.allowSceneActivation = false;
    }
    static int pending;
    public static bool Offering => pending!=0;
    static readonly string[] names={"纵目面具","黄金权杖","金色神鸟"};
    static GameObject relic;
    public static bool Cleared(Artifact artifact) => pending == (int)artifact + 1 || Deposited((int)artifact);
    static bool Deposited(int i)=>i==0?GameProgress.MaskReturned:i==1?GameProgress.RodReturned:GameProgress.BirdReturned;
    static void CopyRelic(int i){
        Component src=i==0?(Component)FindFirstObjectByType<GoldenMaskWearable>():System.Array.Find(FindObjectsByType<CampaignTool>(FindObjectsSortMode.None),t=>t.IsStaff==(i==1));
        if(!src)return;
        var filter=System.Array.Find(src.GetComponentsInChildren<MeshFilter>(true),f=>f.sharedMesh&&f.GetComponent<MeshRenderer>());
        if(!filter)return;
        relic=new GameObject(names[i]+" · 归还");
        DontDestroyOnLoad(relic);
        var mesh=filter.sharedMesh;
        relic.AddComponent<MeshFilter>().sharedMesh=mesh;
        relic.AddComponent<MeshRenderer>().sharedMaterials=filter.GetComponent<MeshRenderer>().sharedMaterials;
        relic.transform.localScale=Vector3.one*(.28f/Mathf.Max(.001f,mesh.bounds.size.magnitude));
        relic.SetActive(false);
    }
    IEnumerator Offer(){
        int i=pending-1;
        yield return null;
        while(!Camera.main||!FindFirstObjectByType<TreeDialogue>()) yield return null;
        var tree=FindFirstObjectByType<TreeDialogue>().transform;
        var target=tree.position+Vector3.up*1.55f;
        float held=0, reminder=0;
        while(true){
            var cam=Camera.main;
            if(!cam){yield return null;continue;}
            var eye=cam.transform;
            if(relic){
                relic.SetActive(true);
                relic.transform.rotation=eye.rotation*Quaternion.Euler(0,180,0);
                relic.transform.position=eye.TransformPoint(new Vector3(.27f,-.19f,.86f))-relic.GetComponent<Renderer>().bounds.center+relic.transform.position;
            }
            var delta=target-eye.position;
            if(Time.time>=reminder){
                StartCoroutine(Show($"已收集{names[i]} · {GameProgress.ArtifactsReturned+1}/3\n靠近神树，凝视树干两秒，将文物归位。",3));
                reminder=Time.time+6;
            }
            held=delta.magnitude<=4.8f&&Vector3.Angle(eye.forward,delta)<35?held+Time.deltaTime:0;
            if(held>=2)break;
            yield return null;
        }
        if(relic){
            var start=relic.transform.position;
            var end=target+relic.transform.position-relic.GetComponent<Renderer>().bounds.center;
            for(float t=0;t<1;t+=Time.deltaTime/.85f){relic.transform.position=Vector3.Lerp(start,end,t)+Vector3.up*Mathf.Sin(t*Mathf.PI)*.35f;yield return null;}
            Destroy(relic);
        }
        if(i==0)GameProgress.MaskReturned=true;
        if(i==1)GameProgress.RodReturned=true;
        if(i==2)GameProgress.BirdReturned=true;
        GameProgress.TasksGiven=true;
        Debug.Log("TREE OFFERED "+i);
        if(GameProgress.ArtifactsReturned<3){
            var missing=new System.Collections.Generic.List<string>();
            for(int j=0;j<3;j++)if(!Deposited(j))missing.Add(names[j]);
            string path=!GameProgress.MaskReturned?"左门 · 纵目试炼":!GameProgress.RodReturned?"正门 · 太阳神庙，先取权杖":"右门 · 神鸟谷，先取神鸟";
            yield return Show($"神树：{names[i]}已归位，还差{string.Join("和",missing)}。\n请前往{path}。",6);
        }
        pending=0;
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetSession()
    {
        preparedHall=null; GameProgress.Reset(); pending=0; relic=null;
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
        if(Offering) watcher.StartCoroutine(watcher.Offer()); watcher.StartCoroutine(watcher.WatchTempleEntrance());
    }

    public static bool Begin(Artifact artifact)
    {
        if (returning||Offering) return false;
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

        var dial = FindFirstObjectByType<SolarDialPuzzle>();
        if (dial) dial.ShowStaffHint();
        while(Offering) yield return null; Destroy(gameObject);
    }

    private IEnumerator ReturnToTree(Artifact artifact)
    {
        int i=(int)artifact;
        if(!Deposited(i)){pending=i+1;CopyRelic(i);}
        if (artifact == Artifact.Mask)
        {
            var start = Time.realtimeSinceStartupAsDouble;
            var load = preparedHall ?? SceneManager.LoadSceneAsync("Temple_XR", LoadSceneMode.Single);
            preparedHall = null;
            Debug.Log($"Hall preload at exit {load.progress:F2}");
            load.allowSceneActivation = true;
            if (load.progress < .89f) StartCoroutine(Show("纵目试炼完成 · 正在返回神树大厅", 8f));
            yield return load;
            Debug.Log($"Hall active after {Time.realtimeSinceStartupAsDouble-start:F3}s");
        }
        else
        {
        StartCoroutine(Show($"试炼完成 · {names[i]}\n正在返回神树大厅", 3f));
        var operation = SceneManager.LoadSceneAsync("Temple_XR", LoadSceneMode.Single);
        yield return operation;
        }
        returning = false;
        Destroy(gameObject);
    }

    // Keep scene-specific instructions attached to the active eye, below the reticle.
    // The original Canvas remains in its scene and retains its own lifetime.
    static int lastHintFrame = -2;
    public static bool HasActiveHint => lastHintFrame >= Time.frameCount - 1;

    public static void CenterHint(Canvas panel, Camera eye, bool visible)
    {
        if (!panel) return;
        panel.enabled = visible && eye && !returning && !eye.transform.Find("关卡提示");
        if (!panel.enabled) return;
        lastHintFrame = Time.frameCount;
        var t = panel.transform;
        var view = eye.transform;
        t.SetPositionAndRotation(view.position + view.forward * 1.75f - view.up * .15f, view.rotation);
    }

    public static Canvas SetupHint(Text text)
    {
        if (!text) return null;
        var panel = text.GetComponentInParent<Canvas>(true);
        if (!panel) return null;
        var image = panel.GetComponentInChildren<Image>(true);
        if (!image)
        {
            image = panel.gameObject.AddComponent<Image>();
            image.color = new Color(.035f, .036f, .046f, .78f);
        }
        text.alignment = TextAnchor.MiddleCenter;
        Caption(panel, image, text);
        panel.enabled = false;
        return panel;
    }

    static Material caption;
    public static void Caption(Canvas canvas, Image background, Text label)
    {
        if(!caption) caption=new Material(Resources.Load<Shader>("ReadableCaptions")){hideFlags=HideFlags.HideAndDontSave};
        canvas.sortingOrder=31000;
        background.material=label.material=caption;
        background.raycastTarget=label.raycastTarget=false;
        label.resizeTextForBestFit=true;
        label.resizeTextMinSize=label.fontSize*2/3;
        label.resizeTextMaxSize=label.fontSize;
    }
    public static IEnumerator Show(string message, float seconds, System.Func<bool> dismiss = null)
    {
        var eye = Camera.main;
        if (!eye)
        {
            yield return new WaitForSeconds(seconds);
            yield break;
        }
        var old=eye.transform.Find("关卡提示");
        if(old){old.name="已关闭提示";old.gameObject.SetActive(false);Destroy(old.gameObject);}
        var panel = new GameObject("关卡提示", typeof(Canvas));
        panel.transform.SetParent(eye.transform, false);
        panel.transform.localPosition = new Vector3(0, -.135f, 1.75f);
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
        Caption(panel.GetComponent<Canvas>(),background,label);
        if (dismiss == null) yield return new WaitForSeconds(seconds);
        else
        {
            float until = Time.time + seconds;
            while (panel && Time.time < until && !dismiss()) yield return null;
        }
        if (panel) Destroy(panel);
        if (font) Destroy(font);
    }
}
