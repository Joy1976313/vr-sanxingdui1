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

    void Start()
    {
        route=FindFirstObjectByType<MaskRouteManager>();
        mask=FindFirstObjectByType<GoldenMaskWearable>();
        var statues=FindObjectsByType<Transform>(FindObjectsSortMode.None)
            .Where(t=>t.name=="Offering | kneeling bronze").OrderByDescending(t=>t.position.z).ToArray();
        if(statues.Length!=3){Debug.LogError("Missing gallery bronzes");return;}
        for(int i=0;i<3;i++){
            var rs=statues[i].GetComponentsInChildren<Renderer>();
            var bounds=rs[0].bounds;
            foreach(var r in rs)bounds.Encapsulate(r.bounds);
            marks[i]=new GameObject("纵目印记 "+(i+1)).transform;
            marks[i].SetParent(statues[i],true);
            marks[i].position=bounds.center+Vector3.up*.28f;
        }
        lamp=new GameObject("纵目引光").AddComponent<Light>();
        lamp.range=2.8f;lamp.intensity=6;lamp.color=new Color(1,.56f,.16f);lamp.enabled=false;
        seal=new GameObject("三印封门");
        seal.transform.position=new Vector3(45.87f,1.64f,0);
        seal.AddComponent<BoxCollider>().size=new Vector3(.34f,3.36f,3.35f);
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
    void Update(){
        var eye=Camera.main;
        if(!eye||!seal||Solved)return;
        var p=eye.transform.position;
        bool ready=mask&&mask.IsEquipped&&route&&route.Completed;
        lamp.enabled=ready&&p.x>20&&p.x<46;
        if(!lamp.enabled){focus=0;return;}
        if(!intro){intro=true;Hint("纵目 · 三像共鸣\n走近展台，依次凝视金光照亮的铜像一秒。",4);}
        var delta=marks[count].position-p;
        lamp.transform.position=marks[count].position+Vector3.up*.65f+delta.normalized*-.56f;
        if(p.x>42&&Time.time>nextHint)Hint($"铜门尚未开启 · {count}/3\n回身看向展台，靠近发光的铜像。",3);
        if(delta.magnitude>6.5f||Vector3.Angle(eye.transform.forward,delta)>14){focus=0;lamp.intensity=6;return;}
        focus+=Time.deltaTime;lamp.intensity=6+focus*7;
        if(focus<1.05f)return;
        focus=-.55f;count++;
        Debug.Log("BRONZE GAZE "+count);
        if(Solved){lamp.enabled=false;seal.SetActive(false);CampaignReturn.PrepareMaskReturn();Hint("三像共鸣 · 铜门已开\n穿过前方石廊，避开守卫。",3);}
        else Hint($"铜像已唤醒 · {count}/3\n寻找下一束金光。",1.4f);
    }
    void Hint(string s,float seconds){
        nextHint=Time.time+seconds+3;
        StartCoroutine(CampaignReturn.Show(s,seconds));
    }
}


