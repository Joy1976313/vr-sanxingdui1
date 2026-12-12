using UnityEngine;

public sealed class SolarWellDoorContact : MonoBehaviour
{
    internal SolarWellExit Exit { get; set; }

    private void OnControllerColliderHit(ControllerColliderHit hit)
    {
        if (Exit)
            Exit.OnPlayerPush(hit);
    }
}
