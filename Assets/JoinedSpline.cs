using System.Collections.Generic;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Splines;

/// <summary>
/// Flera splines ihopsatta till en. Ordningen i listan är ordningen längs banan, den översta är där den börjar.
/// Resultatet ligger i SplineContainer på samma objekt, så allt som följer en vanlig spline kan följa den här.
/// </summary>
[RequireComponent(typeof(SplineContainer))]
public class JoinedSpline : MonoBehaviour
{
    [System.Serializable]
    public class Part
    {
        public SplineContainer Spline;
        [Tooltip("Åk den här delen åt andra hållet")] public bool Reverse;
    }

    [Tooltip("Dra delarna i den ordning du vill. Den översta är där banan börjar")]
    public List<Part> Parts = new List<Part>();

    [Tooltip("Ligger två ändar närmare varandra än så här blir de en enda punkt, i meter")]
    public float MergeDistance = 0.5f;

    /// <summary>Bygger banan av delarna. Punkter du har flyttat på den ihopsatta banan görs om.</summary>
    public void Rebuild()
    {
        var joined = new Spline();
        foreach (Part part in Parts)
        {
            if (part == null || part.Spline == null || part.Spline.gameObject == gameObject) continue;
            Spline source = part.Spline.Spline;
            if (source == null || source.Count == 0) continue;

            float4x4 here = math.mul((float4x4)transform.worldToLocalMatrix, (float4x4)part.Spline.transform.localToWorldMatrix);
            int count = source.Closed ? source.Count + 1 : source.Count; // en sluten bana åks hela varvet runt
            for (int i = 0; i < count; i++)
            {
                int at = (part.Reverse ? count - 1 - i : i) % source.Count;
                BezierKnot knot = source[at].Transform(here);
                TangentMode mode = source.GetTangentMode(at);
                if (mode == TangentMode.AutoSmooth) mode = TangentMode.Broken; // behåller formen när grannen byts
                if (part.Reverse) knot = Turned(knot);

                int last = joined.Count - 1;
                if (i == 0 && last >= 0 && math.distance(World(joined[last].Position), World(knot.Position)) <= MergeDistance)
                {
                    // Två ändar på samma ställe: in som förra delen, ut som den här
                    BezierKnot end = joined[last];
                    end.TangentOut = math.rotate(math.inverse(end.Rotation), math.rotate(knot.Rotation, knot.TangentOut));
                    TangentMode both = mode == TangentMode.Linear && joined.GetTangentMode(last) == TangentMode.Linear ? TangentMode.Linear : TangentMode.Broken;
                    joined.SetTangentMode(last, both);
                    joined[last] = end;
                }
                else joined.Add(knot, mode);
            }
        }

        GetComponent<SplineContainer>().Spline = joined;
    }

    /// <summary>Hela banan åt andra hållet: sista delen först, och varje del vänd.</summary>
    public void ReverseAll()
    {
        Parts.Reverse();
        foreach (Part part in Parts) part.Reverse = !part.Reverse;
    }

    float3 World(float3 point) => transform.TransformPoint(point);

    static BezierKnot Turned(BezierKnot knot)
    {
        quaternion turn = quaternion.RotateY(math.PI);
        return new BezierKnot(knot.Position, math.rotate(turn, knot.TangentOut), math.rotate(turn, knot.TangentIn), math.mul(knot.Rotation, turn));
    }
}
