using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit.Inputs.Simulation;
#if UNITY_EDITOR
using UnityEngine.InputSystem;
#endif

public sealed class MaskTrialDesktopMovement : MonoBehaviour
{
#if UNITY_EDITOR
    private XRDeviceSimulator simulator;
    private CharacterController controller;
    private Camera playerCamera;

    [SerializeField] private bool waitForMovementReleaseOnStart;

    private bool ready;
    private bool waitingForMovementRelease;

    private System.Collections.IEnumerator Start()
    {
        simulator = FindFirstObjectByType<XRDeviceSimulator>();
        var origin = FindFirstObjectByType<Unity.XR.CoreUtils.XROrigin>();
        if (simulator == null || origin == null)
        {
            enabled = false;
            yield break;
        }

        playerCamera = origin.Camera;
        controller = origin.Origin.GetComponent<CharacterController>();
        // Windows 下禁用输入法(IME), 防止 Play 时按键弹出中文输入框
        Input.imeCompositionMode = IMECompositionMode.Off;
        simulator.cameraTransform = playerCamera.transform;
        // Keep mouse look and controller manipulation. Keyboard walking moves
        // the capsule, so the simulated headset cannot move through the walls.
        simulator.keyboardBodyTranslateMultiplier = 0f;
        if (controller == null)
        {
            enabled = false;
            yield break;
        }

        var root = controller.transform;
        Vector3 spawn = root.position;
        Vector3 heading = root.forward;
        // Wait for the new scene's simulated tracking pose before aligning yaw.
        yield return new WaitForSecondsRealtime(.2f);
        controller.enabled = false;
        origin.MatchOriginUpCameraForward(Vector3.up, heading);
        Vector3 trackedOffset = Vector3.ProjectOnPlane(playerCamera.transform.position - root.position, Vector3.up);
        root.position = spawn - trackedOffset;
        controller.enabled = true;
        waitingForMovementRelease = waitForMovementReleaseOnStart;
        ready = true;
    }

    private void LateUpdate()
    {
        var keys = Keyboard.current;
        if (!ready || !simulator.manipulatingFPS || keys == null || !controller.enabled || keys.leftShiftKey.isPressed || keys.rightShiftKey.isPressed)
            return;

        if (waitingForMovementRelease)
        {
            if (keys.wKey.isPressed || keys.aKey.isPressed || keys.sKey.isPressed || keys.dKey.isPressed)
                return;
            waitingForMovementRelease = false;
        }

        float x = (keys.dKey.isPressed ? 1 : 0) - (keys.aKey.isPressed ? 1 : 0);
        float z = (keys.wKey.isPressed ? 1 : 0) - (keys.sKey.isPressed ? 1 : 0);
        var input = Vector2.ClampMagnitude(new Vector2(x, z), 1f);
        if (input == Vector2.zero) return;

        var forward = Vector3.ProjectOnPlane(playerCamera.transform.forward, Vector3.up).normalized;
        if (forward.sqrMagnitude < .01f) forward = controller.transform.forward;
        var right = Vector3.Cross(Vector3.up, forward);
        controller.Move(((forward * input.y + right * input.x) * 2f + Vector3.down * .8f) * Time.deltaTime);
    }
#endif
}
