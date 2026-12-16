using Unity.XR.CoreUtils;
using UnityEngine;
#if UNITY_EDITOR
using UnityEngine.InputSystem;
#endif

[DefaultExecutionOrder(9000)]
public sealed class WellPlayerView : MonoBehaviour
{
    [SerializeField] private Transform architecture;

    private XROrigin origin;
    private Transform eye;
    private Transform trackingSpace;
    private Vector3 lastEye;
    private Vector3 lastRoot;
    private bool initialized;
    private readonly RaycastHit[] hits = new RaycastHit[24];
#if UNITY_EDITOR
    private InputAction scroll;
    private InputAction left;
    private InputAction right;
    private float scrollDirection;
#endif

    private void OnEnable()
    {
        origin = GetComponent<XROrigin>();
        eye = origin.Camera.transform;
        trackingSpace = origin.CameraFloorOffsetObject.transform;
        initialized = false;
        Application.onBeforeRender += ConstrainHead;
#if UNITY_EDITOR
        scroll = new InputAction(binding: "<Mouse>/scroll/y", type: InputActionType.PassThrough);
        scroll.performed += ReadScroll;
        scroll.Enable();
        left = new InputAction(binding: "<Keyboard>/leftBracket", type: InputActionType.Button);
        right = new InputAction(binding: "<Keyboard>/rightBracket", type: InputActionType.Button);
        left.performed += _ => scrollDirection = -1f;
        right.performed += _ => scrollDirection = 1f;
        left.Enable();
        right.Enable();
#endif
    }

    private void OnDisable()
    {
        Application.onBeforeRender -= ConstrainHead;
#if UNITY_EDITOR
        scroll.Dispose();
        left.Dispose();
        right.Dispose();
        scrollDirection = 0;
#endif
    }

#if UNITY_EDITOR
    private void ReadScroll(InputAction.CallbackContext input)
    {
        float value = input.ReadValue<float>();
        if (!Mathf.Approximately(value,0)) scrollDirection = Mathf.Sign(value);
    }
#endif

    private void LateUpdate()
    {
        ConstrainHead();
#if UNITY_EDITOR
        if (scrollDirection == 0f) return;
        float step = scrollDirection * .08f;
        scrollDirection = 0f;
        AdjustViewedSlide(step);
#endif
    }

#if UNITY_EDITOR
    private WellSlide ViewedSlide()
    {
        return Physics.Raycast(eye.position, eye.forward, out var hit, 9f, Physics.DefaultRaycastLayers,
            QueryTriggerInteraction.Ignore) ? hit.collider.GetComponentInParent<WellSlide>() : null;
    }

    private void AdjustViewedSlide(float step)
    {
        if (FindFirstObjectByType<WellOptics>()) return;
        if (ViewedSlide() is WellSlide slide) slide.Adjust(step);
    }

    private void OnGUI()
    {
        if (!eye || FindFirstObjectByType<WellOptics>() || !ViewedSlide()) return;

        float x = Screen.width * .5f - 72f;
        float y = Screen.height * .76f;
        if (GUI.Button(new Rect(x, y, 66f, 34f), "←  [")) AdjustViewedSlide(-.08f);
        if (GUI.Button(new Rect(x+78f, y, 66f, 34f), "]  →")) AdjustViewedSlide(.08f);
    }
#endif

    [BeforeRenderOrder(9000)]
    private void ConstrainHead()
    {
        Vector3 current = eye.position;
        Vector3 root = origin.Origin.transform.position;
        if (!initialized || Mathf.Abs(root.y - lastRoot.y) > 1.5f)
        {
            initialized = true;
            lastRoot = root;
            lastEye = current;
            return;
        }

        Vector3 delta = current - lastEye;
        float length = delta.magnitude;
        if (length < .001f) return;

        int count = Physics.SphereCastNonAlloc(lastEye, .12f, delta / length, hits, length,
            Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
        float distance = length;
        for (int i = 0; i < count; i++)
        {
            if (hits[i].collider.transform.IsChildOf(architecture))
                distance = Mathf.Min(distance, Mathf.Max(0f, hits[i].distance - .012f));
        }

        if (distance < length)
            trackingSpace.position -= delta * (1f - distance / length);

        lastEye = eye.position;
        lastRoot = root;
    }
}

