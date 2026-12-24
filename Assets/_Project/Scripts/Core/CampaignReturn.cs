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
        // Recreate only visual nodes. No gameplay, rigid bodies or grab scripts follow the offering.
        var display = new GameObject(names[i]+" · 归还");
        display.SetActive(false);
        var pivot = new GameObject("Visual centre").transform;
        pivot.SetParent(display.transform,false);
        if(i==1) pivot.localScale=src.transform.lossyScale;
        void CopyPart(Transform original, Transform parent){
            if(original.TryGetComponent<MeshFilter>(out var filter) && filter.sharedMesh &&
               original.TryGetComponent<MeshRenderer>(out var renderer)){
                parent.gameObject.AddComponent<MeshFilter>().sharedMesh=filter.sharedMesh;
                parent.gameObject.AddComponent<MeshRenderer>().sharedMaterials=renderer.sharedMaterials;
            }
            if(i!=1)return;
            foreach(Transform child in original){
                // The engraved motifs are local-space lines. Never copy the world-space aiming beam.
                if(child.TryGetComponent<LineRenderer>(out var motif) && !motif.useWorldSpace &&
                   child.childCount==0 && child.GetComponents<Component>().Length==2){
                    Instantiate(motif.gameObject,parent,false);
                    continue;
                }
                if(!child.GetComponentInChildren<MeshFilter>(true)) continue;
                var node=new GameObject(child.name).transform;
                node.SetParent(parent,false);
                node.localPosition=child.localPosition;
                node.localRotation=child.localRotation;
                node.localScale=child.localScale;
                CopyPart(child,node);
            }
        }
        var first=System.Array.Find(src.GetComponentsInChildren<MeshFilter>(true),f=>f.sharedMesh&&f.GetComponent<MeshRenderer>());
        if(!first){Destroy(display);return;}
        CopyPart(i==1?src.transform:first.transform,pivot);
        var parts=display.GetComponentsInChildren<MeshRenderer>(true);
        var bounds=new Bounds(parts[0].transform.TransformPoint(parts[0].localBounds.center),Vector3.zero);
        foreach(var part in parts){
            var b=part.localBounds;
            for(int k=0;k<8;k++){
                var corner=new Vector3((k&1)==0?b.min.x:b.max.x,(k&2)==0?b.min.y:b.max.y,(k&4)==0?b.min.z:b.max.z);
                bounds.Encapsulate(part.transform.TransformPoint(corner));
            }
        }
        pivot.localPosition=-bounds.center;
        display.transform.localScale=Vector3.one*(.28f/Mathf.Max(.001f,bounds.size.magnitude));
        relic=display;
        DontDestroyOnLoad(relic);
    }
    // Launch once in world space. Only the relic and its wake enter slow motion.
    static IEnumerator ShowcaseRelic(Transform item, Vector3 start, Vector3 heart,
        Light key, ParticleSystem dust, ParticleSystem.Particle[] sparks)
    {
        var eye = Camera.main.transform;
        var initial = item.rotation;
        var size = item.localScale;
        var forward = eye.forward;
        var right = eye.right;
        var up = eye.up;
        var origin = eye.position;
        float depth = Mathf.Clamp(Vector3.Dot(heart-origin,forward)*.65f,1.14f,1.30f);
        Vector3 Path(float t)
        {
            float lift = 1-Mathf.Pow(1-Mathf.Clamp01(t/.44f),3);
            float glide = Mathf.SmoothStep(0,1,t);
            var end = origin+forward*(depth-.19f+.19f*glide)
                + right*(.105f-.23f*glide)+up*(.075f*Mathf.Sin(t*Mathf.PI)-.02f);
            return Vector3.Lerp(start,end,lift);
        }
        for(float s=0;s<3.8f;s+=Time.deltaTime){
            if(!item) yield break;
            float t=s/3.8f;
            float lift=1-Mathf.Pow(1-Mathf.Clamp01(t/.44f),3);
            float glide=Mathf.SmoothStep(0,1,t);
            float beat=Mathf.Sin(Mathf.PI*glide);
            float veil=lift*(1-Mathf.SmoothStep(0,1,(t-.78f)/.22f));
            var center=Path(t);
            var tilt=Quaternion.Euler(13*lift-29*beat, -34*lift+63*glide, -19*lift+36*beat+10*glide);
            item.rotation=initial*tilt;
            item.localScale=size*(1+1.48f*lift+.36f*beat);
            item.position=center;
            key.transform.position=center-forward*.48f+up*.22f+right*Mathf.Lerp(-.42f,.42f,glide);
            key.color=new Color(1,.81f,.5f);
            key.intensity=lift*(.22f+.18f*beat);
            for(int j=0;j<sparks.Length;j++){
                float f=j/97f;
                float a=j*2.4f+.48f*glide;
                float radius=.27f+.24f*Mathf.Repeat(j*.618f,1);
                var radial=right*Mathf.Cos(a)+up*Mathf.Sin(a);
                var past=Path(Mathf.Max(0,t-.16f*f));
                sparks[j].position=past+forward*(.18f+.2f*f)+radial*radius*lift+up*(.15f*glide);
                sparks[j].startSize=.028f+.048f*Mathf.Repeat(j*.37f,1);
                sparks[j].startColor=new Color(1,.74f,.35f,veil*(.48f+.31f*Mathf.Cos(5*a+s)));
            }
            dust.SetParticles(sparks,sparks.Length);
            yield return null;
        }
    }

    // Keep the mesh pivot independent of the visible centre during rotation.
    IEnumerator Ascend(int index, Vector3 trunk)
    {
        var obj = relic;
        var tr = obj ? obj.transform : null;
        var start = obj ? tr.position : Camera.main.transform.position + Camera.main.transform.forward;
        var scale = tr ? tr.localScale : Vector3.one;
        var rotation = tr ? tr.rotation : Quaternion.identity;
        var outward = Vector3.ProjectOnPlane(start - trunk, Vector3.up).normalized;
        var side = Vector3.Cross(Vector3.up, outward);
        var heart = trunk + Vector3.up * .87f;
        var fx = new GameObject("Offering | bronze fireflies");
        var light = fx.AddComponent<Light>();
        light.range = 2.3f;
        light.shadows = LightShadows.None;
        var gold = new Color(1f,.68f,.23f);
        var jade = new Color(.32f,1f,.78f);
        var shader = Resources.Load<Shader>("OfferingDust");
        var skin = shader ? new Material(shader) : null;
        var dust = fx.AddComponent<ParticleSystem>();
        dust.Stop(true,ParticleSystemStopBehavior.StopEmittingAndClear);
        var main = dust.main;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        var emission = dust.emission;
        emission.enabled = false;
        var view = dust.GetComponent<ParticleSystemRenderer>();
        view.enabled = skin != null;
        if(skin) view.sharedMaterial = skin;
        var sparks = new ParticleSystem.Particle[97];
        for(int j=0;j<sparks.Length;j++) sparks[j].startLifetime = sparks[j].remainingLifetime = 5;
        dust.Play();
        try {
            bool showcased = tr && Camera.main;
            if(showcased){
                yield return ShowcaseRelic(tr,start,heart,light,dust,sparks);
                if(!tr) yield break;
                start=tr.position;
                rotation=tr.rotation;
            }
            float duration=showcased ? 3.35f : 2.6f;
            for(float time=0;time<duration;time+=Time.deltaTime){
                float t=time/duration;
                float rise=showcased ? 1f : Mathf.SmoothStep(0,1,t/.29f);
                float fly=showcased ? Mathf.SmoothStep(0,1,t/.76f) : Mathf.SmoothStep(0,1,(t-.2f)/.56f);
                float merge=Mathf.SmoothStep(0,1,(t-.57f)/.19f);
                float wave=Mathf.SmoothStep(0,1,(t-.62f)/.38f);
                float arc=Mathf.Sin(fly*Mathf.PI);
                var center=Vector3.Lerp(start+Vector3.up*(showcased ? 0f : .34f*rise),heart,fly)
                    +arc*(Vector3.up*.24f+side*.22f);
                if(tr){
                    tr.rotation=showcased
                        ? rotation*Quaternion.Euler(-20*fly, -47*fly, 22*arc+10*fly)
                        : Quaternion.AngleAxis(65*fly-12*rise,Vector3.up)*rotation;
                    tr.localScale=scale*((showcased ? Mathf.Lerp(2.48f,1.55f,fly) : 1+rise*.55f)*(1-merge));
                    tr.position=center;
                    if(t>=.76f && obj.activeSelf) obj.SetActive(false);
                }
                float fade=(showcased ? Mathf.SmoothStep(0,1,t/.18f) : rise)*(1-wave*wave);
                light.transform.position=center+outward*(.26f+.36f*fly)+Vector3.up*wave;
                light.color=Color.Lerp(gold,jade,wave);
                light.intensity=(showcased ? .22f*(1-Mathf.SmoothStep(0,1,t/.18f)) : 0f)+fade*(.35f+1.8f*merge);
                for(int j=0;j<96;j++){
                    float f=j/96f;
                    float a=j*2.4f+time*(1.8f+f);
                    float phase=Mathf.Repeat(f*7+time*.55f,1);
                    var radial=side*Mathf.Cos(a)+outward*Mathf.Sin(a);
                    var mote=center+radial*(.08f+.22f*phase)+Vector3.up*(phase-.5f)*.61f;
                    var spiral=heart+radial*(.48f+.13f*Mathf.Sin(a*3))+Vector3.up*(wave*(.6f+f*1.75f));
                    sparks[j].position=Vector3.Lerp(mote,spiral,merge);
                    var tint=Color.Lerp(gold,jade,Mathf.Clamp01(.23f*Mathf.Sin(j)+wave+index*.06f));
                    tint.a=fade*Mathf.Sin(phase*Mathf.PI);
                    sparks[j].startColor=tint;
                    sparks[j].startSize=.034f+.062f*f;
                }
                sparks[96].position=center+outward*(.1f+.35f*merge);
                sparks[96].startSize=.52f+merge*.95f;
                sparks[96].startColor=new Color(1,.66f,.2f,fade*(.19f+.25f*merge));
                dust.SetParticles(sparks,sparks.Length);
                yield return null;
            }
        } finally {
            if(obj) Destroy(obj);
            if(skin) Destroy(skin);
            Destroy(fx);
        }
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
                relic.transform.rotation=eye.rotation*(i==1 ? Quaternion.Euler(0,0,-38) : i==2 ? Quaternion.Euler(0,-23,0) : Quaternion.Euler(0,180,0));
                relic.transform.position=eye.TransformPoint(new Vector3(.27f,-.19f,.86f));
            }
            var delta=target-eye.position;
            if(Time.time>=reminder){
                StartCoroutine(Show($"已收集{names[i]} · {GameProgress.ArtifactsReturned+1}/3\n靠近神树，凝视树干两秒，将文物归位。",3,()=>held>=2));
                reminder=Time.time+6;
            }
            held=delta.magnitude<=4.8f&&Vector3.Angle(eye.forward,delta)<35?held+Time.deltaTime:0;
            if(held>=2)break;
            yield return null;
        }
        yield return Ascend(i,target);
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
