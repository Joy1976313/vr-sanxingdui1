using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit;

public sealed class PushGate : MonoBehaviour
{
    public Transform leftHinge;
    public Transform rightHinge;
    public GameObject completionMessage;
    public GameObject closedSeam;

    Transform hand;
    Vector3 start;
    float startingAngle;
    float angle;
    bool complete;
    float openTarget = 48f;
    public float OpenAngle => angle;
    public float OpenTarget => openTarget;
    public bool IsHeld => hand != null;
    public void SetHeavyDoorTravel(float degrees) => openTarget = degrees;

    public void OpenAutomatically(float targetAngle)
    {
        openTarget = Mathf.Max(angle, targetAngle);
        complete = true;
        hand = null;
        if (completionMessage) completionMessage.SetActive(true);
    }

    public void Begin(SelectEnterEventArgs args)
    {
        if (complete || hand) return;
        hand = args.interactorObject.GetAttachTransform(args.interactableObject);
        start = hand.position;
        startingAngle = angle;
    }

    public void End(SelectExitEventArgs args)
    {
        if (hand == args.interactorObject.GetAttachTransform(args.interactableObject)) hand = null;
    }

    void Update()
    {
        if (hand && !complete)
        {
            float push = Vector3.Dot(hand.position - start, transform.forward);
            float goal = Mathf.Clamp(startingAngle + push * (openTarget > 48f ? 102f : 120f), angle, openTarget);
            SetAngle(Mathf.MoveTowards(angle, goal, (openTarget > 48f ? 47f : 110f) * Time.deltaTime));
            if (angle >= (openTarget > 48f ? 53f : 42f))
            {
                complete = true;
                if (completionMessage) completionMessage.SetActive(true);
            }
        }
        if (complete && angle < openTarget)
        {
            float speed = openTarget > 48f ? Mathf.Lerp(17f, 49f,
                Mathf.Sin(Mathf.PI * angle / openTarget)) : 65f;
            SetAngle(Mathf.MoveTowards(angle, openTarget, speed * Time.deltaTime));
        }
    }

    public void SetAngle(float degrees)
    {
        angle = degrees;
        if (closedSeam) closedSeam.SetActive(angle < 7f);
        leftHinge.localRotation = Quaternion.Euler(0f, -angle, 0f);
        rightHinge.localRotation = Quaternion.Euler(0f, angle, 0f);
    }
}

