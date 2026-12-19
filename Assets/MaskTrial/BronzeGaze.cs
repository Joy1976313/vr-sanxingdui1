using System.Linq;
using UnityEngine;

public sealed class BronzeGaze : MonoBehaviour
{
    public bool Solved => count == 3;
    public Transform[] marks = new Transform[3];
    GameObject seal;
    GoldenMaskWearable mask;
    MaskRouteManager route;
    int count;
    float focus;
    bool intro;
    float nextHint;
    LineRenderer beam;       // 纵目连线：凝视中从铜像"眼睛"连到玩家面具的光束（随凝视变粗）

    // —— 铜像唤醒金光（与下一关石像守卫"定身金光"同款：菲涅尔边缘光叠层） ——
    static Shader fresnelShader;
    const float RimPower = 3f;
    static readonly Color GlowColor = new Color(1f, 0.78f, 0.25f);
    Renderer[][] statueRenderers;
    bool[] statueGlowing;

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
        seal=new GameObject("三印封门");
        seal.transform.position=new Vector3(45.87f,1.64f,0);
        seal.AddComponent<BoxCollider>().size=new Vector3(.34f,3.36f,3.35f);
        var bronze=statues[0].GetComponentInChildren<Renderer>().sharedMaterial;
        for(int i=-6;i<=6;i++)Bar(i*.23f,0,.095f,3.35f,bronze);
        foreach(float y in new[]{-1.4f,-.24f,.24f,1.4f})Bar(0,y,3.1f,.12f,bronze);
        beam=new GameObject("纵目连线").AddComponent<LineRenderer>();
        beam.positionCount=2;beam.startWidth=.02f;beam.endWidth=.004f;
        beam.material=new Material(Shader.Find("Universal Render Pipeline/Unlit"));
        beam.material.color=new Color(1f,.62f,.16f);
        beam.enabled=false;
    }

    void Bar(float z,float y,float width,float height,Material material){
        var g=GameObject.CreatePrimitive(PrimitiveType.Cube);
        g.transform.SetParent(seal.transform,false);
        g.transform.localPosition=new Vector3(0,y,z);
        g.transform.localScale=new Vector3(.13f,height,width);
        g.GetComponent<Collider>().enabled=false;
        g.GetComponent<Renderer>().sharedMaterial=material;
    }

    // 铜像唤醒金光（与 GuardianCtrl 同款：叠加菲涅尔边缘光材质槽，只亮轮廓不亮整体）
    void SetStatueGlow(int i,bool on){
        if(statueGlowing[i]==on)return;
        statueGlowing[i]=on;
        if(fresnelShader==null)fresnelShader=Shader.Find("Shader Graphs/Unlit_Fresnel");
        foreach(var r in statueRenderers[i]){
            var mats=r.sharedMaterials;
            if(on){
                var fres=new Material(fresnelShader);
                fres.SetColor("_BaseColor",Color.clear);
                fres.SetColor("_RimColor",GlowColor);
                fres.SetFloat("_RimPower",RimPower);
                var withRim=new Material[mats.Length+1];
                for(int k=0;k<mats.Length;k++)withRim[k]=mats[k];
                withRim[mats.Length]=fres;
                r.sharedMaterials=withRim;
            }else{
                var trimmed=new System.Collections.Generic.List<Material>();
                foreach(var m in r.sharedMaterials)
                    if(!m.HasProperty("_RimColor"))trimmed.Add(m);
                r.sharedMaterials=trimmed.ToArray();
            }
        }
    }

    // 凝视射线：眼动追踪在线时用校准后的真实视线，否则回退视野中心（两者共用同一判定）
    Ray GazeRayFrom(Camera eye){
        var gt=GazeTracker.Instance;
        if(gt!=null&&gt.HasDirection)return gt.GazeRay;
        return new Ray(eye.transform.position,eye.transform.forward);
    }

    void Update(){
        var eye=Camera.main;
        if(!eye||!seal||Solved)return;
        var p=eye.transform.position;
        bool ready=mask&&mask.IsEquipped&&route&&route.Completed;
        bool inZone=p.x>18&&p.x<50;
        if(!ready||!inZone){
            beam.enabled=false;
            // 跳关/直达会跳过石路标记——在展廊区间给一条未就绪提示，避免"看着没反应"的静默
            if(inZone&&!ready&&Time.time>nextHint)
                Hint(!mask||!mask.IsEquipped
                    ?"先戴上纵目面具、走完石板路——三印才会苏醒"
                    :"先走完石板路——三印才会苏醒",3);
            return;
        }
        if(!intro){intro=true;Hint("纵目 · 三印共鸣\n靠近铜像，注视它一秒——新的道路将会开启。",4);}
        var ray=GazeRayFrom(eye);
        var mark=marks[count].position;
        var delta=mark-ray.origin;
        if(delta.magnitude>10f||Vector3.Angle(ray.direction,delta)>16){
            focus=0;beam.enabled=false;
            return;
        }
        focus+=Time.deltaTime;
        // 凝视反馈：纵目连线随凝视变粗
        beam.enabled=true;
        beam.SetPosition(0,mark);
        beam.SetPosition(1,ray.origin+ray.direction*.12f);
        beam.startWidth=.02f+Mathf.Clamp01(focus/1.05f)*.03f;
        if(focus<1.05f)return;
        focus=-.55f;count++;
        beam.enabled=false;
        SetStatueGlow(count-1,true);   // 唤醒的铜像定身金光（与下一关石像守卫同款）
        Debug.Log("BRONZE GAZE "+count);
        if(Solved){
            seal.SetActive(false);
            CampaignReturn.PrepareMaskReturn();Hint("三像共鸣 · 铜门已开\n穿过前方石廊，避开守卫。",3);
        }
        else Hint($"铜像已唤醒 · {count}/3\n靠近并注视下一座。",1.4f);
    }

    // 凝视落点十字：三印期间的瞄准辅助（眼动在线时跟随真实视线落点，离线=视野中心）
    void OnGUI(){
        if(Solved)return;
        var eye=Camera.main;
        if(eye==null||seal==null)return;
        if(!(mask&&mask.IsEquipped&&route&&route.Completed))return;
        if(eye.transform.position.x<18||eye.transform.position.x>50)return;
        var gt=GazeTracker.Instance;
        var vp=gt!=null?gt.GazeViewport:new Vector2(.5f,.5f);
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
        count=3;
        if(seal!=null)seal.SetActive(false);
        if(beam!=null)beam.enabled=false;
        for(int i=0;i<3;i++)SetStatueGlow(i,true);
    }
}
