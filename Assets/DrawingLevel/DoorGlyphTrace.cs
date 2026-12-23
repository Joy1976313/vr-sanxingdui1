using System.Collections.Generic;
using UnityEngine;

/// <summary>Tracks the outer ring and inner rays of the original incised sun wheel on the drawing-room door.</summary>
internal sealed class DoorGlyphTrace
{
    const float Tolerance = .065f;
    const float SampleSpacing = .065f;
    const float Reach = 4f;

    // Door-group coordinates measured from the existing incised door meshes.
    static readonly Vector2[] Left =
    {
        new(0f, 2.506f), new(-.101f, 2.496f), new(-.201f, 2.471f), new(-.276f, 2.411f),
        new(-.337f, 2.325f), new(-.382f, 2.230f), new(-.407f, 2.119f), new(-.402f, 1.978f),
        new(-.377f, 1.868f), new(-.322f, 1.742f), new(-.221f, 1.667f), new(-.106f, 1.642f), new(0f, 1.642f)
    };

    static readonly Vector2[] Right =
    {
        new(0f, 2.506f), new(.106f, 2.506f), new(.216f, 2.476f), new(.291f, 2.406f),
        new(.352f, 2.315f), new(.392f, 2.205f), new(.407f, 2.084f), new(.392f, 1.973f),
        new(.362f, 1.858f), new(.307f, 1.742f), new(.211f, 1.677f), new(.106f, 1.642f), new(0f, 1.642f)
    };

    static readonly Vector2[] UpperLeft =
    {
        new(-0.106f, 2.169f), new(-0.126f, 2.225f), new(-0.166f, 2.250f), new(-0.231f, 2.250f),
        new(-0.281f, 2.235f), new(-0.322f, 2.194f), new(-0.347f, 2.139f), new(-0.347f, 2.079f),
        new(-0.302f, 2.069f), new(-0.241f, 2.084f), new(-0.171f, 2.099f), new(-0.121f, 2.124f),
        new(-0.106f, 2.169f),
    };

    static readonly Vector2[] LowerLeft =
    {
        new(-0.005f, 1.727f), new(-0.090f, 1.727f), new(-0.151f, 1.737f), new(-0.211f, 1.767f),
        new(-0.266f, 1.813f), new(-0.307f, 1.878f), new(-0.332f, 1.948f), new(-0.347f, 2.019f),
        new(-0.276f, 2.024f), new(-0.206f, 2.004f), new(-0.136f, 1.968f), new(-0.075f, 1.918f),
        new(-0.030f, 1.873f), new(-0.005f, 1.813f), new(0.000f, 1.757f), new(-0.005f, 1.727f),
    };

    static readonly Vector2[] UpperRight =
    {
        new(0.176f, 2.174f), new(0.186f, 2.220f), new(0.231f, 2.245f), new(0.286f, 2.240f),
        new(0.337f, 2.205f), new(0.357f, 2.144f), new(0.362f, 2.079f), new(0.347f, 2.049f),
        new(0.291f, 2.054f), new(0.246f, 2.074f), new(0.201f, 2.109f), new(0.176f, 2.174f),
    };

    static readonly Vector2[] LowerRight =
    {
        new(0.101f, 1.727f), new(0.116f, 1.818f), new(0.131f, 1.888f), new(0.146f, 1.943f),
        new(0.186f, 1.988f), new(0.241f, 1.993f), new(0.296f, 1.988f), new(0.352f, 1.993f),
        new(0.342f, 1.923f), new(0.307f, 1.853f), new(0.266f, 1.787f), new(0.221f, 1.742f),
        new(0.161f, 1.727f), new(0.101f, 1.727f),
    };

    sealed class Stroke
    {
        public Vector2[] Points;
        public LineRenderer Ink;
        public int Count;
        public bool Reverse;
        public bool Complete => Count == Points.Length;
        public Vector2 At(int index) => Points[Reverse ? Points.Length - 1 - index : index];
    }

    readonly Transform door;
    readonly Transform leftLeaf;
    readonly Transform rightLeaf;
    readonly float depth;
    readonly Stroke[] strokes;
    Stroke active;

    public bool Complete => System.Array.TrueForAll(strokes, stroke => stroke.Complete);

    public DoorGlyphTrace(Transform door, Transform leftLeaf, Transform rightLeaf, float depth)
    {
        this.door = door;
        this.leftLeaf = leftLeaf;
        this.rightLeaf = rightLeaf;
        this.depth = depth;
        strokes = new[]
        {
            CreateStroke(Left, leftLeaf), CreateStroke(Right, rightLeaf),
            CreateStroke(UpperLeft, leftLeaf), CreateStroke(LowerLeft, leftLeaf),
            CreateStroke(UpperRight, rightLeaf), CreateStroke(LowerRight, rightLeaf)
        };
    }

    public void Release() => active = null;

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
        if (active == null)
        {
            active = FindStroke(point);
            if (active == null) return true;
        }

        if ((point - active.At(active.Count)).sqrMagnitude <= Tolerance * Tolerance)
        {
            int index = active.Count++;
            active.Ink.positionCount = active.Count;
            active.Ink.SetPosition(index, active.Ink.transform.InverseTransformPoint(WorldPoint(active.At(index)) - door.forward * .004f));
            active.Ink.enabled = active.Count > 1;
            if (active.Complete) Release();
        }
        else if (active.Count > 0 && (point - active.At(active.Count - 1)).sqrMagnitude > .14f * .14f)
        {
            Release();
        }
        return true;
    }

    Stroke FindStroke(Vector2 point)
    {
        Stroke best = null;
        float bestDistance = Tolerance * Tolerance;
        for (int i = 0; i < strokes.Length; i++)
        {
            Stroke stroke = strokes[i];
            if (stroke.Complete) continue;
            // The outer ring halves share their end points on the door seam.
            if (i < 2 && (i == 0 ? point.x >= -.035f : point.x <= .035f)) continue;
            bool reverse = stroke.Reverse;
            float distance = (point - stroke.At(stroke.Count)).sqrMagnitude;
            if (stroke.Count == 0)
            {
                float start = (point - stroke.Points[0]).sqrMagnitude;
                float end = (point - stroke.Points[^1]).sqrMagnitude;
                reverse = end < start;
                distance = Mathf.Min(start, end);
            }
            if (distance >= bestDistance) continue;
            best = stroke;
            bestDistance = distance;
            best.Reverse = reverse;
        }
        return best;
    }

    Stroke CreateStroke(Vector2[] outline, Transform leaf)
    {
        var samples = new List<Vector2> { outline[0] };
        for (int i = 1; i < outline.Length; i++)
        {
            int steps = Mathf.CeilToInt(Vector2.Distance(outline[i - 1], outline[i]) / SampleSpacing);
            for (int j = 1; j <= steps; j++)
                samples.Add(Vector2.Lerp(outline[i - 1], outline[i], j / (float)steps));
        }

        var guide = MakeLine(leaf, "Incised outline guide", .015f, new Color(.77f, .49f, .24f, .70f));
        guide.positionCount = samples.Count;
        for (int i = 0; i < samples.Count; i++)
            guide.SetPosition(i, guide.transform.InverseTransformPoint(WorldPoint(samples[i])));

        var ink = MakeLine(leaf, "Gold inscription progress", .030f, new Color(1f, .73f, .26f));
        ink.positionCount = 0;
        ink.enabled = false;
        return new Stroke { Points = samples.ToArray(), Ink = ink };
    }

    Vector3 WorldPoint(Vector2 point) => door.TransformPoint(new Vector3(point.x, point.y, depth));

    static LineRenderer MakeLine(Transform leaf, string name, float width, Color color)
    {
        var line = new GameObject(name).AddComponent<LineRenderer>();
        line.transform.SetParent(leaf, false);
        line.useWorldSpace = false;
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
