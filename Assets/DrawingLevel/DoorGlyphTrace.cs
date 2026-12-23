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
        new(0.000f, 2.429f), new(-0.091f, 2.418f), new(-0.176f, 2.390f), new(-0.253f, 2.338f),
        new(-0.329f, 2.259f), new(-0.372f, 2.179f), new(-0.385f, 2.104f), new(-0.375f, 1.988f),
        new(-0.361f, 1.888f), new(-0.326f, 1.796f), new(-0.264f, 1.733f), new(-0.192f, 1.693f),
        new(-0.106f, 1.667f), new(0.000f, 1.663f)
    };

    static readonly Vector2[] Right =
    {
        new(0.000f, 2.429f), new(0.100f, 2.427f), new(0.178f, 2.412f), new(0.249f, 2.353f),
        new(0.315f, 2.286f), new(0.369f, 2.214f), new(0.397f, 2.137f), new(0.387f, 2.046f),
        new(0.357f, 1.936f), new(0.310f, 1.822f), new(0.258f, 1.735f), new(0.190f, 1.697f),
        new(0.101f, 1.670f), new(0.000f, 1.663f)
    };

    static readonly Vector2[] UpperLeft =
    {
        new(-0.044f, 2.187f), new(-0.092f, 2.231f), new(-0.138f, 2.271f), new(-0.195f, 2.299f),
        new(-0.233f, 2.306f), new(-0.283f, 2.280f), new(-0.315f, 2.229f), new(-0.323f, 2.153f),
        new(-0.313f, 2.044f), new(-0.233f, 2.040f), new(-0.127f, 2.044f), new(-0.060f, 2.065f),
        new(-0.041f, 2.106f), new(-0.044f, 2.187f)
    };

    static readonly Vector2[] LowerLeft =
    {
        new(-0.123f, 2.036f), new(-0.229f, 2.038f), new(-0.313f, 2.028f), new(-0.314f, 1.950f),
        new(-0.300f, 1.867f), new(-0.254f, 1.793f), new(-0.193f, 1.739f), new(-0.119f, 1.697f),
        new(-0.012f, 1.674f), new(-0.008f, 1.777f), new(-0.004f, 1.853f), new(-0.002f, 1.910f),
        new(-0.006f, 1.958f), new(-0.059f, 2.004f), new(-0.123f, 2.036f)
    };

    static readonly Vector2[] UpperRight =
    {
        new(0.122f, 2.179f), new(0.163f, 2.218f), new(0.207f, 2.263f), new(0.256f, 2.282f),
        new(0.312f, 2.265f), new(0.357f, 2.223f), new(0.383f, 2.158f), new(0.378f, 2.083f),
        new(0.363f, 2.010f), new(0.276f, 2.018f), new(0.196f, 2.030f), new(0.152f, 2.067f),
        new(0.120f, 2.112f), new(0.122f, 2.179f)
    };

    static readonly Vector2[] LowerRight =
    {
        new(0.087f, 1.954f), new(0.118f, 2.006f), new(0.170f, 2.028f), new(0.247f, 2.014f),
        new(0.353f, 2.004f), new(0.327f, 1.906f), new(0.286f, 1.806f), new(0.236f, 1.731f),
        new(0.152f, 1.693f), new(0.065f, 1.684f), new(0.077f, 1.727f), new(0.070f, 1.808f),
        new(0.056f, 1.890f), new(0.087f, 1.954f)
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
            active.Ink.SetPosition(index, active.Ink.transform.InverseTransformPoint(WorldPoint(active.At(index)) - door.forward * .001f));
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

        var guide = MakeLine(leaf, "Incised outline guide", .013f, new Color(.38f, .19f, .06f));
        guide.positionCount = samples.Count;
        for (int i = 0; i < samples.Count; i++)
            guide.SetPosition(i, guide.transform.InverseTransformPoint(WorldPoint(samples[i])));

        var ink = MakeLine(leaf, "Gold inscription progress", .018f, new Color(1f, .65f, .19f));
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
