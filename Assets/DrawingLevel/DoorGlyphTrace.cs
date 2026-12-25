using System.Collections.Generic;
using UnityEngine;

/// <summary>Trace both the eye outline and pupil on the two plain door leaves.</summary>
internal sealed class DoorGlyphTrace
{
    const float Reach = 4f;
    const float Tolerance = .053f;
    const float SampleSpacing = .045f;

    // Door-local coordinates. Each curve ends at the seam so no ink bridges the opening.
    static readonly Vector2[] Left = {
        new(0,2.38f), new(-.11f,2.36f), new(-.215f,2.32f), new(-.31f,2.27f),
        new(-.39f,2.19f), new(-.46f,2.10f), new(-.52f,1.98f), new(-.57f,1.83f),
        new(-.57f,1.77f), new(-.49f,1.84f), new(-.40f,1.87f), new(-.34f,1.85f),
        new(-.27f,1.79f), new(-.20f,1.753f), new(-.09f,1.74f), new(0,1.746f)
    };
    static readonly Vector2[] Right = {
        new(0,2.38f), new(.08f,2.39f), new(.15f,2.37f), new(.23f,2.30f),
        new(.32f,2.205f), new(.40f,2.08f), new(.47f,1.96f), new(.545f,1.86f),
        new(.52f,1.75f), new(.44f,1.81f), new(.37f,1.85f), new(.30f,1.83f),
        new(.20f,1.78f), new(.11f,1.755f), new(0,1.746f)
    };
    static readonly Vector2[] PupilLeft = {
        new(0,2.19f), new(-.058f,2.17f), new(-.116f,2.11f), new(-.127f,2.065f),
        new(-.09f,2.008f), new(-.057f,1.95f), new(0,1.934f)
    };
    static readonly Vector2[] PupilRight = {
        new(0,2.19f), new(.043f,2.18f), new(.094f,2.105f), new(.12f,2.04f),
        new(.082f,1.984f), new(.042f,1.95f), new(0,1.934f)
    };

    sealed class Segment
    {
        public Vector2 Midpoint, Direction;
        public LineRenderer Ink;
    }
    readonly Transform door, leftLeaf, rightLeaf;
    readonly float depth;
    readonly List<Segment> remaining = new();
    Vector2? previous;
    public bool Complete => remaining.Count == 0;

    public DoorGlyphTrace(Transform door, Transform leftLeaf, Transform rightLeaf, float depth)
    {
        this.door = door;
        this.leftLeaf = leftLeaf;
        this.rightLeaf = rightLeaf;
        this.depth = depth;
        // During Play Mode reload the managed trace disappears but the ink survives.
        if (RestoreInk(leftLeaf) | RestoreInk(rightLeaf)) return;
        AddCurve(Left, leftLeaf);
        AddCurve(Right, rightLeaf);
        AddCurve(PupilLeft, leftLeaf);
        AddCurve(PupilRight, rightLeaf);
    }

    bool RestoreInk(Transform leaf)
    {
        bool found = false;
        foreach (Transform child in leaf)
        {
            if (child.name != "Gold inscription progress" ||
                !child.TryGetComponent<LineRenderer>(out var ink) || ink.positionCount != 2) continue;
            found = true;
            if (ink.enabled) continue;
            Vector2 a = door.InverseTransformPoint(child.TransformPoint(ink.GetPosition(0)));
            Vector2 b = door.InverseTransformPoint(child.TransformPoint(ink.GetPosition(1)));
            remaining.Add(new Segment { Midpoint = (a+b)*.5f, Direction = (b-a).normalized, Ink = ink });
        }
        return found;
    }

    public void Release() => previous = null;

    public bool Draw(Ray ray, out Vector3 hitPoint)
    {
        var plane = new Plane(-door.forward, WorldPoint(Vector2.zero));
        if (!plane.Raycast(ray, out float distance) || distance > Reach ||
            Vector3.Dot(ray.direction, door.forward) <= 0f)
        {
            hitPoint = default;
            Release();
            return false;
        }

        hitPoint = ray.GetPoint(distance);
        Vector3 local = door.InverseTransformPoint(hitPoint);
        if (Mathf.Abs(local.x) > .78f || local.y < 1.4f || local.y > 2.74f ||
            (Physics.Raycast(ray, out var obstruction, distance, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore) &&
             !obstruction.transform.IsChildOf(leftLeaf) && !obstruction.transform.IsChildOf(rightLeaf)))
        {
            Release();
            return false;
        }

        Vector2 point = new(local.x, local.y);
        if (previous is Vector2 start)
        {
            Vector2 delta = point - start;
            if (delta.sqrMagnitude < .000004f) return true;
            // Ignore jumps across the door. A crosswise flick cannot fill an entire stroke.
            if (delta.sqrMagnitude <= .14f * .14f)
            {
                Vector2 direction = delta.normalized;
                for (int i = remaining.Count - 1; i >= 0; --i)
                {
                    var segment = remaining[i];
                    if (Mathf.Abs(Vector2.Dot(direction, segment.Direction)) < .42f) continue;
                    float t = Mathf.Clamp01(Vector2.Dot(segment.Midpoint - start, delta) / delta.sqrMagnitude);
                    if ((segment.Midpoint - start - t * delta).sqrMagnitude > Tolerance * Tolerance) continue;
                    segment.Ink.enabled = true;
                    remaining.RemoveAt(i);
                }
            }
        }
        previous = point;
        return true;
    }

    void AddCurve(Vector2[] points, Transform leaf)
    {
        var guide = MakeLine(leaf, "Eye outline", .016f, new Color(.52f,.30f,.12f));
        guide.positionCount = points.Length;
        for (int i = 0; i < points.Length; i++)
        {
            guide.SetPosition(i, leaf.InverseTransformPoint(WorldPoint(points[i])));
            if (i == 0) continue;
            Vector2 a = points[i-1], b = points[i];
            int steps = Mathf.CeilToInt(Vector2.Distance(a, b) / SampleSpacing);
            for (int j = 0; j < steps; j++)
            {
                var ink = MakeLine(leaf, "Gold inscription progress", .034f, new Color(1f,.69f,.24f));
                ink.positionCount = 2;
                ink.enabled = false;
                for (int k = 0; k < 2; k++)
                {
                    var p = Vector2.Lerp(a,b,(j+k)/(float)steps);
                    ink.SetPosition(k,leaf.InverseTransformPoint(WorldPoint(p) - door.forward * .001f));
                }
                remaining.Add(new Segment { Midpoint = Vector2.Lerp(a,b,(j+.5f)/steps),
                    Direction = (b-a).normalized, Ink = ink });
            }
        }
    }

    Vector3 WorldPoint(Vector2 point) => door.TransformPoint(new Vector3(point.x, point.y, depth));

    static LineRenderer MakeLine(Transform leaf, string name, float width, Color color)
    {
        var line = new GameObject(name).AddComponent<LineRenderer>();
        line.transform.SetParent(leaf, false);
        line.useWorldSpace = false;
        line.alignment = LineAlignment.TransformZ;
        line.numCornerVertices = 4;
        line.sharedMaterial = RuntimeMaterialAssets.BeamGold;
        line.widthMultiplier = width;
        line.numCapVertices = 3;
        line.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        line.receiveShadows = false;
        var properties = new MaterialPropertyBlock();
        properties.SetColor("_BaseColor", color);
        line.SetPropertyBlock(properties);
        return line;
    }
}
