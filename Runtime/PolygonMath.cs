using System;
using UnityEngine;

namespace PolygonAmbience
{
    /// <summary>
    /// One candidate emitter position on the polygon boundary.
    /// </summary>
    public struct SourceCandidate
    {
        /// <summary>Point on the boundary, in the same 2D space as the polygon.</summary>
        public Vector2 Point;

        /// <summary>Distance from the query point to <see cref="Point"/>.</summary>
        public float Distance;

        /// <summary>Index i of the edge (poly[i] → poly[i+1]) the point lies on. For a vertex candidate, the edge that starts at that vertex.</summary>
        public int EdgeIndex;

        /// <summary>True when the point is a polygon vertex (a convex corner seen from the query point).</summary>
        public bool IsVertex;
    }

    /// <summary>
    /// Settings for <see cref="PolygonMath.FindSources"/>.
    /// </summary>
    public struct SourceSelectionSettings
    {
        /// <summary>Maximum number of sources returned (≥ 1).</summary>
        public int MaxSources;

        /// <summary>A secondary source is kept only if its distance ≤ nearest distance × this ratio.</summary>
        public float SecondaryDistanceRatio;

        /// <summary>Drop candidates whose segment from the query point crosses another polygon edge.</summary>
        public bool RequireLineOfSight;

        /// <summary>Candidates closer than this to an already selected one are merged into it.</summary>
        public float MergeDistance;

        public static SourceSelectionSettings Default => new SourceSelectionSettings
        {
            MaxSources = 2,
            SecondaryDistanceRatio = 2f,
            RequireLineOfSight = true,
            MergeDistance = 0.05f,
        };
    }

    /// <summary>
    /// Allocation-free 2D polygon geometry used by the polygon ambience emitter.
    /// Polygons are closed implicitly (last vertex connects to the first) and must not repeat the first vertex.
    /// Any winding order is accepted.
    /// </summary>
    public static class PolygonMath
    {
        const float k_ParamEpsilon = 1e-5f;
        const float k_DegenerateEdgeSqr = 1e-12f;

        /// <summary>
        /// Even-odd point-in-polygon test. Points exactly on the boundary may return either value; use
        /// <see cref="SignedDistance"/> when the boundary case matters.
        /// </summary>
        public static bool ContainsPoint(ReadOnlySpan<Vector2> poly, Vector2 p)
        {
            int n = poly.Length;
            if (n < 3)
                return false;

            bool inside = false;
            for (int i = 0, j = n - 1; i < n; j = i++)
            {
                Vector2 a = poly[i];
                Vector2 b = poly[j];
                if ((a.y > p.y) != (b.y > p.y))
                {
                    float xCross = (b.x - a.x) * (p.y - a.y) / (b.y - a.y) + a.x;
                    if (p.x < xCross)
                        inside = !inside;
                }
            }
            return inside;
        }

        /// <summary>
        /// Closest point on segment a→b to p. Returns the segment parameter t in [0, 1].
        /// </summary>
        public static float ClosestPointOnSegment(Vector2 a, Vector2 b, Vector2 p, out Vector2 closest)
        {
            Vector2 ab = b - a;
            float lenSqr = ab.sqrMagnitude;
            if (lenSqr < k_DegenerateEdgeSqr)
            {
                closest = a;
                return 0f;
            }
            float t = Mathf.Clamp01(Vector2.Dot(p - a, ab) / lenSqr);
            closest = a + ab * t;
            return t;
        }

        /// <summary>
        /// Shortest distance from p to the polygon boundary. Returns +Infinity for fewer than 2 vertices.
        /// </summary>
        public static float DistanceToBoundary(ReadOnlySpan<Vector2> poly, Vector2 p, out Vector2 closest, out int edgeIndex)
        {
            int n = poly.Length;
            closest = p;
            edgeIndex = -1;
            if (n < 2)
                return float.PositiveInfinity;

            float bestSqr = float.PositiveInfinity;
            for (int i = 0; i < n; i++)
            {
                ClosestPointOnSegment(poly[i], poly[(i + 1) % n], p, out Vector2 q);
                float dSqr = (q - p).sqrMagnitude;
                if (dSqr < bestSqr)
                {
                    bestSqr = dSqr;
                    closest = q;
                    edgeIndex = i;
                }
            }
            return Mathf.Sqrt(bestSqr);
        }

        /// <summary>
        /// Signed distance to the boundary: negative inside, positive outside, ~0 on the boundary.
        /// Returns +Infinity for degenerate polygons (fewer than 3 vertices).
        /// </summary>
        public static float SignedDistance(ReadOnlySpan<Vector2> poly, Vector2 p)
        {
            if (poly.Length < 3)
                return float.PositiveInfinity;
            float d = DistanceToBoundary(poly, p, out _, out _);
            return ContainsPoint(poly, p) ? -d : d;
        }

        /// <summary>
        /// Shoelace signed area: positive for counter-clockwise winding.
        /// </summary>
        public static float SignedArea(ReadOnlySpan<Vector2> poly)
        {
            int n = poly.Length;
            if (n < 3)
                return 0f;
            float sum = 0f;
            for (int i = 0, j = n - 1; i < n; j = i++)
                sum += poly[j].x * poly[i].y - poly[i].x * poly[j].y;
            return sum * 0.5f;
        }

        /// <summary>
        /// Finds emitter positions on the boundary for query point p.
        /// <para>
        /// Candidates are the local minima of the distance from p along the perimeter: the foot of the
        /// perpendicular on an edge interior, or a vertex that is the closest point of both adjacent edges
        /// (a convex corner seen from p). This is what makes "the nearest point on each of the two nearest
        /// edges" well defined: outside a star tip both tip edges share the vertex and yield one source,
        /// while in a notch between two arms each arm yields its own source.
        /// </para>
        /// </summary>
        /// <param name="poly">Polygon vertices.</param>
        /// <param name="p">Query point (the listener), in polygon space.</param>
        /// <param name="settings">Selection rules.</param>
        /// <param name="scratch">Working buffer, length ≥ poly.Length.</param>
        /// <param name="results">Output buffer, sorted nearest first.</param>
        /// <returns>Number of sources written to <paramref name="results"/>.</returns>
        public static int FindSources(ReadOnlySpan<Vector2> poly, Vector2 p, in SourceSelectionSettings settings,
            Span<SourceCandidate> scratch, Span<SourceCandidate> results)
        {
            int n = poly.Length;
            if (n < 3 || results.Length == 0)
                return 0;
            if (scratch.Length < n)
                throw new ArgumentException($"scratch must hold at least {n} candidates", nameof(scratch));

            // 1. Collect local minima of the perimeter distance function.
            int candidateCount = 0;
            for (int i = 0; i < n; i++)
            {
                Vector2 a = poly[i];
                Vector2 b = poly[(i + 1) % n];
                if ((b - a).sqrMagnitude < k_DegenerateEdgeSqr)
                    continue;

                float t = ClosestPointOnSegment(a, b, p, out Vector2 q);
                bool isCandidate;
                bool isVertex = false;
                if (t > k_ParamEpsilon && t < 1f - k_ParamEpsilon)
                {
                    isCandidate = true;
                }
                else if (t <= k_ParamEpsilon)
                {
                    // Vertex a is a local minimum if the previous non-degenerate edge also ends there.
                    int prev = PreviousNonDegenerateEdge(poly, i);
                    float prevT = ClosestPointOnSegment(poly[prev], poly[(prev + 1) % n], p, out _);
                    isCandidate = prevT >= 1f - k_ParamEpsilon;
                    isVertex = true;
                }
                else
                {
                    isCandidate = false; // t == 1: handled by the next edge's t == 0 case.
                }

                if (!isCandidate)
                    continue;

                scratch[candidateCount++] = new SourceCandidate
                {
                    Point = q,
                    Distance = (q - p).magnitude,
                    EdgeIndex = i,
                    IsVertex = isVertex,
                };
            }

            if (candidateCount == 0)
                return 0;

            // 2. Sort nearest first (insertion sort: candidate counts are tiny).
            for (int i = 1; i < candidateCount; i++)
            {
                SourceCandidate key = scratch[i];
                int j = i - 1;
                while (j >= 0 && scratch[j].Distance > key.Distance)
                {
                    scratch[j + 1] = scratch[j];
                    j--;
                }
                scratch[j + 1] = key;
            }

            // 3. Filter: merge, ratio, line of sight, cap.
            int maxSources = Mathf.Min(Mathf.Max(1, settings.MaxSources), results.Length);
            float maxDistance = scratch[0].Distance * Mathf.Max(1f, settings.SecondaryDistanceRatio);
            float mergeSqr = settings.MergeDistance * settings.MergeDistance;
            int count = 0;

            for (int i = 0; i < candidateCount && count < maxSources; i++)
            {
                SourceCandidate c = scratch[i];
                if (count > 0 && c.Distance > maxDistance)
                    break; // sorted: everything after is farther

                bool merged = false;
                for (int k = 0; k < count; k++)
                {
                    if ((results[k].Point - c.Point).sqrMagnitude <= mergeSqr)
                    {
                        merged = true;
                        break;
                    }
                }
                if (merged)
                    continue;

                if (settings.RequireLineOfSight && !HasLineOfSight(poly, p, c))
                    continue;

                results[count++] = c;
            }
            return count;
        }

        /// <summary>
        /// True if the segment from p to the candidate does not cross any polygon edge other than the
        /// edge(s) the candidate lies on.
        /// </summary>
        public static bool HasLineOfSight(ReadOnlySpan<Vector2> poly, Vector2 p, in SourceCandidate candidate)
        {
            int n = poly.Length;
            if (candidate.Distance <= k_ParamEpsilon)
                return true;

            int ownEdge = candidate.EdgeIndex;
            int otherOwnEdge = candidate.IsVertex ? PreviousNonDegenerateEdge(poly, ownEdge) : -1;

            for (int i = 0; i < n; i++)
            {
                if (i == ownEdge || i == otherOwnEdge)
                    continue;
                if (SegmentsIntersect(p, candidate.Point, poly[i], poly[(i + 1) % n], out float s) &&
                    s < 1f - k_ParamEpsilon)
                    return false;
            }
            return true;
        }

        /// <summary>
        /// Segment–segment intersection. s is the parameter along p0→p1 at the intersection.
        /// Collinear overlaps are reported as non-intersecting.
        /// </summary>
        public static bool SegmentsIntersect(Vector2 p0, Vector2 p1, Vector2 q0, Vector2 q1, out float s)
        {
            s = 0f;
            Vector2 r = p1 - p0;
            Vector2 d = q1 - q0;
            float denom = Cross(r, d);
            if (Mathf.Abs(denom) < 1e-12f)
                return false;

            Vector2 w = q0 - p0;
            s = Cross(w, d) / denom;
            float u = Cross(w, r) / denom;
            return s >= 0f && s <= 1f && u >= 0f && u <= 1f;
        }

        static float Cross(Vector2 a, Vector2 b) => a.x * b.y - a.y * b.x;

        static int PreviousNonDegenerateEdge(ReadOnlySpan<Vector2> poly, int edge)
        {
            int n = poly.Length;
            for (int step = 1; step < n; step++)
            {
                int prev = (edge - step + n) % n;
                if ((poly[(prev + 1) % n] - poly[prev]).sqrMagnitude >= k_DegenerateEdgeSqr)
                    return prev;
            }
            return (edge - 1 + n) % n;
        }
    }
}
