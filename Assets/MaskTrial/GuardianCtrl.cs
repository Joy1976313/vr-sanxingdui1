using UnityEngine;

[AddComponentMenu("三星堆/石像守卫")]
public sealed class GuardianCtrl : MonoBehaviour
{
    [SerializeField] float wakeDistance = 9.5f;
    [SerializeField] float loseDistance = 14f;
    [SerializeField] float farSpeed = 1.05f;
    [SerializeField] float nearSpeed = 2.45f;
    [SerializeField] float stopDistance = .9f;
    [SerializeField] Color glowColor = new Color(1f,.78f,.25f);
    [SerializeField] float rimPower = 3f;

    enum State { Sleeping, Charging, Frozen, Sealed }
    State state;
    Vector3 sleepPos;
    Quaternion sleepRotation;
    Transform player;
    float sightGrace, wakeDelay;
    [SerializeField] float reactionSeconds = 1f;
    Renderer[] renderers;
    Material[][] normal, highlighted;
    Material rim;
    public bool IsThreatening => state == State.Charging;
    internal bool AwakeInHall => state == State.Charging || state == State.Frozen;

    void Awake()
    {
        sleepPos = transform.position;
        sleepRotation = transform.rotation;
        renderers = GetComponentsInChildren<Renderer>();
    }

    public void Init(Transform playerRoot) => player = playerRoot;

    internal float FocusAngle(Ray gaze)
    {
        if (state==State.Sealed || player.position.x<55f) return float.PositiveInfinity;
        var delta=transform.position-gaze.origin;
        float range=Vector3.ProjectOnPlane(delta,Vector3.up).magnitude;
        if(range>(state==State.Sleeping?wakeDistance:loseDistance))return float.PositiveInfinity;
        float depth=Vector3.Dot(delta,gaze.direction);
        if(depth<=0)return float.PositiveInfinity;
        // Score the full visible height, including the face overhead.
        var bounds=renderers.Length>0 ? renderers[0].bounds :
            new Bounds(transform.position+Vector3.up*2f,new Vector3(1,4,1));
        float y=Mathf.Clamp(gaze.GetPoint(depth).y,bounds.min.y,bounds.max.y);
        delta.y=y-gaze.origin.y;
        return Vector3.Angle(gaze.direction,delta);
    }

    internal float Speed(float distance)
    {
        float t = Mathf.InverseLerp(loseDistance, stopDistance, distance);
        return Mathf.Lerp(farSpeed, Mathf.Min(nearSpeed, DesktopControls.WalkSpeed * .95f), t*t*t);
    }

    // One manager ticks all six after player movement, with exit priority over a simultaneous hit.
    internal bool Advance(float dt, bool focused)
    {
        if (!player || state == State.Sealed) return false;
        var delta = Vector3.ProjectOnPlane(player.position-transform.position,Vector3.up);
        float distance = delta.magnitude;
        if (distance > loseDistance || player.position.x < 55f)
        {
            if (AwakeInHall) Sleep(false);
            return false;
        }
        if (state == State.Sleeping)
        {
            if (distance > wakeDistance) return false;
            state = State.Charging;
            wakeDelay=reactionSeconds;
        }
        // The imported figures face local -Z.
        if (distance > .001f) transform.rotation = Quaternion.LookRotation(-delta);
        wakeDelay=Mathf.Max(0,wakeDelay-dt);
        if (focused) sightGrace=.12f;
        else sightGrace=Mathf.Max(0,sightGrace-dt);
        if(focused || sightGrace>0)
        {
            if(state!=State.Frozen) SetGlow(true);
            state=State.Frozen;
            return false;
        }
        if(state==State.Frozen) SetGlow(false);
        state=State.Charging;
        if (distance <= stopDistance) return true;
        if(wakeDelay>0)return false;
        float step = Mathf.Min(distance-stopDistance, Speed(distance)*dt);
        var next = transform.position + delta.normalized*step;
        // Keep the giants inside the hall, out of the narrow entry and exit walls.
        next.x = Mathf.Clamp(next.x, 58f, 81.75f);
        transform.position = next;
        return Vector3.ProjectOnPlane(player.position-next,Vector3.up).sqrMagnitude <=
               (stopDistance+.001f)*(stopDistance+.001f);
    }

    void SetGlow(bool on)
    {
        if (!rim)
        {
            if (!on) return;
            var shader=Shader.Find("Shader Graphs/Unlit_Fresnel");
            if (!shader) return;
            rim=new Material(shader);
            rim.SetColor("_BaseColor",Color.clear);
            rim.SetColor("_RimColor",glowColor);
            rim.SetFloat("_RimPower",rimPower);
            normal=new Material[renderers.Length][];
            highlighted=new Material[renderers.Length][];
            for(int i=0;i<renderers.Length;i++)
            {
                var mats=normal[i]=renderers[i].sharedMaterials;
                var lit=highlighted[i]=new Material[mats.Length+1];
                mats.CopyTo(lit,0);
                lit[mats.Length]=rim;
            }
        }
        for(int i=0;i<renderers.Length;i++)
            if(renderers[i])renderers[i].sharedMaterials=on?highlighted[i]:normal[i];
    }

    void OnDestroy(){ if(rim) Destroy(rim); }

    void Sleep(bool seal)
    {
        if(state==State.Frozen) SetGlow(false);
        state=seal?State.Sealed:State.Sleeping;
        sightGrace=wakeDelay=0;
    }

    public void ResetGuardian(bool seal=false)
    {
        transform.SetPositionAndRotation(sleepPos,sleepRotation);
        Sleep(seal);
    }
}
