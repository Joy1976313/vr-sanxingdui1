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
    Light lamp;
    GameObject[] rings;      // 纵目符环：悬浮在铜像印记上方（当前目标脉动）
    GameObject[] fills;      // 符环内的凝视进度盘（0→满）
    GameObject[] glyphs;     // 地面符印：必须站进符印才计数（加入走位要素）
    Vector3[] spots;
    LineRenderer beam;       // 纵目连线：凝视中从铜像"眼睛"连到玩家面具的光束

    void Start()
    {
        route=FindFirstObjectByType<MaskRouteManager>();
        mask=FindFirstObjectByType<GoldenMaskWearable>();
        var statues=FindObjectsByType<Transform>(FindObjectsSortMode.None)
            .Where(t=>t.name=="Offering | kneeling bronze").OrderByDescending(t=>t.position.z).ToArray();
        if(statues.Length!=3){Debug.LogError("Missing gallery bronzes");return;}
        rings=new GameObject[3];fills=new GameObject[3];glyphs=new GameObject[3];spots=new Vector3[3];
        for(int i=0;i<3;i++){
            var rs=statues[i].GetComponentsInChildren<Renderer>();
            var bounds=rs[0].bounds;
            foreach(var r in rs)bounds.Encapsulate(r.bounds);
            marks[i]=new GameObject("纵目印记 "+(i+1)).transform;
            marks[i].SetParent(statues[i],true);
            marks[i].position=bounds.center+Vector3.up*.28f;
            // 纵目符环 + 进度盘：悬浮在印记上方，远看可见（暗厅里的实体提示，替代纯点光）
            rings[i]=Disc(bounds.center+Vector3.up*.62f,.42f,new Color(1f,.62f,.16f));
            rings[i].name="纵目符环 "+(i+1);
            fills[i]=Disc(bounds.center+Vector3.up*.62f,.30f,new Color(1f,.85f,.4f));
            fills[i].transform.SetParent(rings[i].transform,false);
            fills[i].transform.localScale=new Vector3(.02f,.02f,.02f);
            // 地面符印：拉向大厅中轴保证落在可行走石面上
            var spot=new Vector3(statues[i].position.x,.08f,
                statues[i].position.z+(statues[i].position.z>=0?-2.4f:2.4f));
            spots[i]=spot;
            glyphs[i]=Disc(spot,.5f,new Color(1f,.62f,.16f));
            glyphs[i].name="纵目符印 "+(i+1);
        }
        lamp=new GameObject("纵目引光").AddComponent<Light>();
        lamp.range=2.8f;lamp.intensity=6;lamp.color=new Color(1,.56f,.16f);lamp.enabled=false;
        seal=new GameObject("三印封门");
        seal.transform.position=new Vector3(45.87f,1.64f,0);
        seal.AddComponent<BoxCollider>().size=new Vector3(.34f,3.36f,3.35f);
        var bronze=statues[0].GetComponentInChildren<Renderer>().sharedMaterial;
        for(int i=-6;i<=6;i++)Bar(i*.23f,0,.095f,3.35f,bronze);
        foreach(float y in new[]{-1.4f,-.24f,.24f,1.4f})Bar(0,y,3.1f,.12f,bronze);
        beam=new GameObject("纵目连线").AddComponent<LineRenderer>();
        beam.positionCount=2;beam.startWidth=.025f;beam.endWidth=.004f;
        beam.material=new Material(Shader.Find("Universal Render Pipeline/Unlit"));
        beam.material.color=new Color(1f,.62f,.16f);
        beam.enabled=false;
    }

    // 发光圆盘（基本几何体，无新模型）：纵目符环/进度盘/地面符印共用
    GameObject Disc(Vector3 pos,float radius,Color color){
        var g=GameObject.CreatePrimitive(PrimitiveType.Cylinder);
        g.transform.position=pos;
        g.transform.localScale=new Vector3(radius*2f,.015f,radius*2f);
        g.GetComponent<Collider>().enabled=false;
        var r=g.GetComponent<Renderer>();
        r.sharedMaterial=new Material(Shader.Find("Universal Render Pipeline/Unlit"));
        r.sharedMaterial.color=color;
        return g;
    }

    void Bar(float z,float y,float width,float height,Material material){
        var g=GameObject.CreatePrimitive(PrimitiveType.Cube);
        g.transform.SetParent(seal.transform,false);
        g.transform.localPosition=new Vector3(0,y,z);
        g.transform.localScale=new Vector3(.13f,height,width);
        g.GetComponent<Collider>().enabled=false;
        g.GetComponent<Renderer>().sharedMaterial=material;
    }

    void Update(){
        var eye=Camera.main;
        if(!eye||!seal||Solved)return;
        var p=eye.transform.position;
        bool ready=mask&&mask.IsEquipped&&route&&route.Completed;
        lamp.enabled=ready&&p.x>20&&p.x<46;
        if(!lamp.enabled){focus=0;return;}
        if(!intro){intro=true;Hint("纵目 · 三印共鸣\n站上地面符印，凝视铜像一秒，逐一唤醒。",4);}
        // 当前目标符环脉动，已完成/未轮到的暗淡
        for(int i=0;i<3;i++){
            bool active=i==count;
            if(rings[i]==null)continue;
            if(i<count)rings[i].SetActive(false);
            else{
                rings[i].SetActive(true);
                float pulse=1f+.08f*Mathf.Sin(Time.time*4f);
                if(i==count)rings[i].transform.localScale=new Vector3(.84f*pulse,.015f,.84f*pulse);
            }
        }
        var mark=marks[count].position;
        var delta=mark-p;
        var flat=new Vector3(p.x-spots[count].x,0,p.z-spots[count].z);
        bool onSpot=flat.sqrMagnitude<1.3f*1.3f;
        if(p.x>42&&Time.time>nextHint)Hint($"铜门尚未开启 · {count}/3\n回身看向展台，站上发光的符印。",3);
        if(!onSpot||delta.magnitude>6.5f||Vector3.Angle(eye.transform.forward,delta)>14){
            focus=0;beam.enabled=false;lamp.intensity=6;
            if(fills[count]!=null)fills[count].transform.localScale=new Vector3(.02f,.02f,.02f);
            return;
        }
        focus+=Time.deltaTime;lamp.intensity=6+focus*7;
        // 凝视反馈：纵目连线（铜像"眼睛"→玩家面具）+ 符环进度盘充能
        beam.enabled=true;
        beam.SetPosition(0,mark);
        beam.SetPosition(1,p+eye.transform.forward*.12f);
        float k=Mathf.Clamp01(focus/1.05f);
        if(fills[count]!=null)fills[count].transform.localScale=new Vector3(.02f+.62f*k,.02f,.02f+.62f*k);
        if(focus<1.05f)return;
        focus=-.55f;count++;
        beam.enabled=false;
        Debug.Log("BRONZE GAZE "+count);
        if(Solved){
            lamp.enabled=false;seal.SetActive(false);
            for(int i=0;i<3;i++){
                if(rings[i]!=null)rings[i].SetActive(false);
                if(fills[i]!=null)fills[i].SetActive(false);
                if(glyphs[i]!=null)glyphs[i].SetActive(false);
            }
            CampaignReturn.PrepareMaskReturn();Hint("三像共鸣 · 铜门已开\n穿过前方石廊，避开守卫。",3);
        }
        else Hint($"铜像已唤醒 · {count}/3\n寻找下一束金光。",1.4f);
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
        if(lamp!=null)lamp.enabled=false;
        if(beam!=null)beam.enabled=false;
        for(int i=0;i<3;i++){
            if(rings!=null&&rings[i]!=null)rings[i].SetActive(false);
            if(fills!=null&&fills[i]!=null)fills[i].SetActive(false);
            if(glyphs!=null&&glyphs[i]!=null)glyphs[i].SetActive(false);
        }
    }
}
