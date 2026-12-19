using System;
using System.Net;
using System.Net.Sockets;
using System.Text;
using UnityEngine;
using UnityEngine.InputSystem;

public sealed class GazeRecordingOverlay : MonoBehaviour
{
    const int PreviewRequestPort = 9757;
    const int MaxPreviewBytes = 24000;
    const float PreviewTimeout = 1.5f;
    static readonly IPEndPoint Host = new(IPAddress.Loopback, PreviewRequestPort);
    static readonly byte[] Request = Encoding.ASCII.GetBytes("eye-preview");
    static readonly Color GazeRed = new(1f, .19f, .21f);
    static readonly Color PanelColor = new(.035f, .047f, .06f, .93f);

    public static bool Visible { get; private set; }

    GazeTracker tracker;
    Camera eye;
    BronzeGaze trial;
    UdpClient preview;
    Texture2D previewImage;
    Texture2D dot;
    GUIStyle title;
    GUIStyle detail;
    float nextRequest;
    float lastFrame = float.NegativeInfinity;

    void Awake()
    {
        tracker = GetComponent<GazeTracker>();
        eye = GetComponent<Camera>();
    }

    static void ToggleRecording() => Visible = !Visible;

    void Update()
    {
        if (GazeTracker.Instance != tracker) return;
        var keyboard = Keyboard.current;
        if (keyboard?.f11Key.wasPressedThisFrame == true &&
            !keyboard.leftShiftKey.isPressed && !keyboard.rightShiftKey.isPressed)
            ToggleRecording();

        if (!Visible)
        {
            if (preview != null) ClosePreview();
            return;
        }

        if (!trial) trial = FindFirstObjectByType<BronzeGaze>();
        float now = Time.unscaledTime;
        try
        {
            if (now >= nextRequest)
            {
                nextRequest = now + .5f;
                preview ??= new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
                preview.Send(Request, Request.Length, Host);
            }
            byte[] newest = null;
            IPEndPoint sender = null;
            // Only decode the newest response, with a bounded amount of work per frame.
            for (int i = 0; i < 12 && preview != null && preview.Available > 0; i++)
            {
                byte[] packet = preview.Receive(ref sender);
                if (sender.Equals(Host) && packet.Length is > 4 and <= MaxPreviewBytes &&
                    packet[0] == 0xff && packet[1] == 0xd8)
                    newest = packet;
            }
            if (newest == null) return;
            if (!previewImage) previewImage = new Texture2D(2, 2, TextureFormat.RGB24, false);
            if (ImageConversion.LoadImage(previewImage, newest)) lastFrame = now;
        }
        catch (SocketException)
        {
            ClosePreview();
            nextRequest = now + .5f;
        }
    }

    void OnDisable()
    {
        ClosePreview();
        if (previewImage) Destroy(previewImage);
        if (dot) Destroy(dot);
    }

    void ClosePreview()
    {
        preview?.Dispose();
        preview = null;
        lastFrame = float.NegativeInfinity;
        nextRequest = 0f;
    }

    void OnGUI()
    {
        if (!Visible || GazeTracker.Instance != tracker || tracker.IsCalibrating ||
            Event.current.type != EventType.Repaint) return;

        EnsureStyles();
        Color previous = GUI.color;
        if (tracker.IsTracked && eye)
        {
            Vector2 point = tracker.GazeViewport;
            GUI.color = Color.white;
            GUI.DrawTexture(new Rect(point.x * Screen.width - 10f, (1f - point.y) * Screen.height - 10f, 20f, 20f), dot);
        }

        float width = Mathf.Min(282f, Screen.width * .40f);
        var panel = new Rect(Screen.width - width - 14f, 14f, width, width * .57f + 62f);
        Fill(panel, PanelColor);
        var image = new Rect(panel.x + 8f, panel.y + 27f, panel.width - 16f, panel.width * .57f);
        GUI.color = Color.white;
        GUI.Label(new Rect(panel.x + 8f, panel.y + 3f, panel.width - 16f, 23f), "眼动追踪 · 眼部识别", title);
        if (previewImage && Time.unscaledTime - lastFrame < PreviewTimeout)
            GUI.DrawTexture(image, previewImage, ScaleMode.ScaleToFit);
        else
        {
            Fill(image, Color.black);
            GUI.color = Color.white;
            GUI.Label(new Rect(image.x + 8f, image.center.y - 10f, image.width - 16f, 22f), "等待眼部摄像头画面", detail);
        }

        GUI.color = tracker.HasDirection ? new Color(.52f, 1f, .72f) : new Color(1f, .73f, .5f);
        string status = tracker.HasDirection ? (tracker.IsCalibrated ? "实时视线" : "实时视线 · F3 标定") : "未检测到视线";
        GUI.Label(new Rect(panel.x + 8f, image.yMax + 5f, panel.width - 16f, 24f), status, detail);

        if (trial && (trial.FocusProgress > 0f || trial.Solved))
        {
            float progress = trial.Solved ? 1f : trial.FocusProgress;
            string message = trial.Solved ? "三座铜像已唤醒" : $"注视铜像 {trial.CompletedMarks + 1}/3  ·  {progress * BronzeGaze.FocusDuration:F1} / {BronzeGaze.FocusDuration:F0} 秒";
            var progressPanel = new Rect((Screen.width - 252f) * .5f, Screen.height * .83f, 252f, 50f);
            Fill(progressPanel, PanelColor);
            Fill(new Rect(progressPanel.x + 10f, progressPanel.y + 32f, 232f, 5f), new Color(.3f, .33f, .38f));
            Fill(new Rect(progressPanel.x + 10f, progressPanel.y + 32f, 232f * progress, 5f), GazeRed);
            GUI.color = Color.white;
            GUI.Label(new Rect(progressPanel.x + 10f, progressPanel.y + 5f, 232f, 24f), message, title);
        }
        GUI.color = previous;
    }

    void EnsureStyles()
    {
        if (title != null) return;
        title = new GUIStyle(GUI.skin.label) { fontSize = 14, fontStyle = FontStyle.Bold };
        detail = new GUIStyle(GUI.skin.label) { fontSize = 12 };
        dot = new Texture2D(24, 24, TextureFormat.RGBA32, false);
        var pixels = new Color[24 * 24];
        for (int y = 0; y < 24; y++)
        for (int x = 0; x < 24; x++)
        {
            float r = Vector2.Distance(new Vector2(x, y), new Vector2(11.5f, 11.5f));
            Color color = r < 7.5f ? GazeRed : Color.white;
            color.a = Mathf.Clamp01(10.5f - r);
            pixels[y * 24 + x] = color;
        }
        dot.SetPixels(pixels);
        dot.Apply();
    }

    static void Fill(Rect rect, Color color)
    {
        GUI.color = color;
        GUI.DrawTexture(rect, Texture2D.whiteTexture);
    }
}
