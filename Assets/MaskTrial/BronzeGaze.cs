using System.Linq;
using UnityEngine;

public sealed class BronzeGaze : MonoBehaviour
{
    public const int Goal = 12, Combo = 5;
    public const float FocusDuration = 1f;
    const float Window = 3.5f, Grace = .22f;
    public bool Solved => count >= Goal && streak >= Combo;
    public int CompletedMarks => count;
    public float FocusProgress => Mathf.Clamp01(focus / FocusDuration);
    public string Score => $"命中 {count}/{Goal}   连中 {Mathf.Min(streak,Combo)}/{Combo}";
    public Transform[] marks = new Transform[3];
    GameObject seal;
    GoldenMaskWearable mask;
    MaskRouteManager route;
    int count, streak, target = -1, previous = -1;
    float focus, missed, remaining, feedback, nextHint, startAt, lastEye = -100f;
    bool intro, success;
    readonly System.Random rng = new System.Random();
    readonly Material[] rims = new Material[3];
    readonly Color gold = new Color(1.5f,.83f,.12f);
    static readonly Color green = new Color(.08f,1.45f,.32f);
    static readonly Color red = new Color(1.6f,.05f,.02f);
    Renderer[][] statueRenderers;
    Material[][][] originals;
    Material[][][] highlighted;
    bool[] statueGlowing = new bool[3];

    void Start()
    {
        route=FindFirstObjectByType<MaskRouteManager>();
        mask=FindFirstObjectByType<GoldenMaskWearable>();
        var statues=FindObjectsByType<Transform>(FindObjectsSortMode.None)
            .Where(t=>t.name=="Offering | kneeling bronze").OrderByDescending(t=>t.position.z).ToArray();
        if(statues.Length!=3){Debug.LogError("Missing gallery bronzes");return;}
        statueRenderers=new Renderer[3][];statueGlowing=new bool[3];
        for(int i=0;i<3;i++){
            statueRenderers[i]=statues[i].GetComponentsInChildren<Renderer>();
            var rs=statueRenderers[i];
            var bounds=rs[0].bounds;
            foreach(var r in rs)bounds.Encapsulate(r.bounds);
            marks[i]=new GameObject("纵目印记 "+(i+1)).transform;
            marks[i].SetParent(statues[i],true);
            marks[i].position=bounds.center+Vector3.up*.28f;
        }
        PrepareLights();
        seal=new GameObject("三印封门");
        seal.transform.position=new Vector3(45.87f,1.64f,0);
        seal.AddComponent<BoxCollider>().size=new Vector3(.34f,3.36f,3.35f);
        if(Solved)seal.SetActive(false);
        var bronze=statues[0].GetComponentInChildren<Renderer>().sharedMaterial;
        for(int i=-6;i<=6;i++)Bar(i*.23f,0,.095f,3.35f,bronze);
        foreach(float y in new[]{-1.4f,-.24f,.24f,1.4f})Bar(0,y,3.1f,.12f,bronze);
    }

    void Bar(float z,float y,float width,float height,Material material){
        var g=GameObject.CreatePrimitive(PrimitiveType.Cube);
        g.transform.SetParent(seal.transform,false);
        g.transform.localPosition=new Vector3(0,y,z);
        g.transform.localScale=new Vector3(.13f,height,width);
        g.GetComponent<Collider>().enabled=false;
        g.GetComponent<Renderer>().sharedMaterial=material;
    }

    void PrepareLights(){
        var shader=Shader.Find("Shader Graphs/Unlit_Fresnel");
        if(!shader) shader=Shader.Find("Universal Render Pipeline/Unlit");
        originals=new Material[3][][];
        highlighted=new Material[3][][];
        for(int i=0;i<3;i++){
            var rim=rims[i]=new Material(shader);
            if(rim.HasProperty("_RimColor")){
                rim.SetColor("_BaseColor",Color.clear);
                rim.SetFloat("_RimPower",1.65f);
            }
            originals[i]=statueRenderers[i].Select(r=>r.sharedMaterials).ToArray();
            highlighted[i]=originals[i].Select(a=>a.Concat(new[]{rim}).ToArray()).ToArray();
        }
    }

    void LightMark(int i,Color color){
        if(i<0 || !rims[i])return;
        bool on=color.a>0;
        if(on)rims[i].SetColor(rims[i].HasProperty("_RimColor")?"_RimColor":"_BaseColor",color);
        if(statueGlowing[i]==on)return;
        statueGlowing[i]=on;
        for(int j=0;j<statueRenderers[i].Length;j++)
            statueRenderers[i][j].sharedMaterials=on?highlighted[i][j]:originals[i][j];
    }

    void OnDestroy(){
        for(int i=0;i<3;i++){
            if(statueGlowing[i] && statueRenderers[i].All(r=>r))LightMark(i,Color.clear);
            if(rims[i])Destroy(rims[i]);
        }
    }

    void BeginRound(){
        target=previous<0?rng.Next(3):(previous+1+rng.Next(2))%3;
        previous=target;
        focus=missed=feedback=0;
        remaining=Window;
        LightMark(target,gold);
    }

    bool LookingAtTarget(Ray ray){
        var delta=marks[target].position-ray.origin;
        float angle=Vector3.Angle(ray.direction,delta);
        if(angle>Mathf.Clamp(42f/Mathf.Max(delta.magnitude,.1f),8f,21f))return false;
        for(int i=0;i<3;i++)
            if(i!=target && Vector3.Angle(ray.direction,marks[i].position-ray.origin)<angle)return false;
        return true;
    }

    void Tick(bool looking,float dt){
        if(feedback>0){
            feedback-=dt;
            if(feedback<=0){
                LightMark(target,Color.clear);
                BeginRound();
            }
            return;
        }
        remaining-=dt;
        if(looking){
            missed=0;
            focus+=dt;
        }else{
            missed+=dt;
            if(missed>Grace)focus=0;
        }
        success=focus>=FocusDuration;
        if(!success && remaining>0){
            float pulse=.74f+.26f*Mathf.Cos(2*Mathf.PI*remaining);
            LightMark(target,gold*(pulse+.45f*FocusProgress));
            return;
        }
        if(success){
            count=Mathf.Min(Goal,count+1);
            streak++;
        }else streak=0;
        feedback=.65f;
        LightMark(target,success?green:red);
        if(Solved){
            seal.SetActive(false);
            for(int i=0;i<3;i++)LightMark(i,green);
            CampaignReturn.PrepareMaskReturn();
            Hint("三像共鸣 · 铜门已开\n穿过前方石廊，避开守卫。",3);
        }
    }

    void Update(){
        var eye=Camera.main;
        if(!eye||!seal||Solved)return;
        var p=eye.transform.position;
        bool ready=mask&&mask.IsEquipped&&route&&route.Completed;
        bool inZone=p.x>18&&p.x<50;
        var center=(marks[0].position+marks[1].position+marks[2].position)/3f;
        if(!ready||!inZone||Vector3.Distance(p,center)>7f){
            if(target>=0){
                LightMark(target,Color.clear);
                target=-1;
                streak=0;
                focus=0;
            }
            intro=false;
            if(inZone&&!ready&&Time.time>nextHint)
                Hint(!mask||!mask.IsEquipped?"先戴上纵目面具、走完石板路":"先走完石板路",3);
            else if(ready && inZone && Time.time>nextHint)Hint("走近展厅中央的三座铜像",2);
            return;
        }
        if(!intro){
            intro=true;
            startAt=Time.time+3.5f;
            Hint($"注视金光铜像 1 秒 · 绿为命中，红为失误\n累计命中 {Goal} 次，最后连中 {Combo} 次",3.5f);
            return;
        }
        if(Time.time<startAt)return;
        if(target<0){BeginRound();StartCoroutine(ShowScore(eye));}
        var gt=GazeTracker.Instance;
        bool live=gt!=null&&gt.HasDirection;
        if(live)lastEye=Time.time;
        bool fallback=!live&&!GazeRecordingOverlay.Visible&&Time.time-lastEye>.5f;
        if(!live&&!fallback && feedback<=0){
            if(Time.time-lastEye>.5f)focus=0;
            return;
        }
        Ray ray=live?gt.GazeRay:new Ray(p,eye.transform.forward);
        Tick((!live||gt.IsTracked)&&LookingAtTarget(ray),Time.deltaTime);
    }

    System.Collections.IEnumerator ShowScore(Camera eye){
        UnityEngine.UI.Text label=null;
        bool Done(){
            if(!eye || target<0 || Solved)return true;
            if(label){
                var offset=eye.transform.InverseTransformPoint(marks[target].position);
                string arrow=Mathf.Abs(Mathf.Atan2(offset.x,offset.z))<.48f?"":offset.x<0?"← 左转":"右转 →";
                string state=feedback>0?(success?"命中":"失误"):remaining<=0?"":$"{arrow}  {remaining:F1}s  注视 {FocusProgress:F1}/1";
                label.text=Score+"   "+state;
                label.color=feedback>0?(success?Color.green:new Color(1,.38f,.3f)):new Color(1,.88f,.6f);
            }
            return false;
        }
        var show=CampaignReturn.Show("",3600f,Done);
        if(!show.MoveNext())yield break;
        var panel=eye.transform.Find("关卡提示");
        if(panel){
            panel.localPosition=new Vector3(0,-.42f,1.75f);
            label=panel.GetComponentInChildren<UnityEngine.UI.Text>();
            if(label)label.fontSize=24;
        }
        do{yield return show.Current;}while(show.MoveNext());
    }
    // 凝视落点十字：三印期间的瞄准辅助（眼动在线时跟随真实视线落点，离线=视野中心）
    void OnGUI(){
        if(Solved || GazeRecordingOverlay.Visible)return;
        var eye=Camera.main;
        if(eye==null||seal==null)return;
        if(!(mask&&mask.IsEquipped&&route&&route.Completed))return;
        if(eye.transform.position.x<18||eye.transform.position.x>50)return;
        var gt=GazeTracker.Instance;
        var vp=gt!=null&&gt.HasDirection?gt.GazeViewport:new Vector2(.5f,.5f);
        var sp=eye.ViewportToScreenPoint(new Vector3(vp.x,vp.y,1f));
        float cx=sp.x,cy=Screen.height-sp.y;
        GUI.color=new Color(1f,.62f,.16f,.9f);
        GUI.DrawTexture(new Rect(cx-9f,cy-.75f,18f,1.5f),Texture2D.whiteTexture);
        GUI.DrawTexture(new Rect(cx-.75f,cy-9f,1.5f,18f),Texture2D.whiteTexture);
        GUI.color=Color.white;
    }

    void Hint(string s,float seconds){
        nextHint=Time.time+seconds+3;
        StartCoroutine(CampaignReturn.Show(s,seconds));
    }

    /// <summary>调试跳关：直接标记三印共鸣完成（配合"设置已通关"测试传送链）。</summary>
    public void DebugSolve()
    {
        count=Goal;streak=Combo;
        if(seal!=null)seal.SetActive(false);
        for(int i=0;i<3;i++)LightMark(i,green);
    }
}
