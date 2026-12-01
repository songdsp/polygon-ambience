using System;
using UnityEngine;

namespace PolygonAmbience
{
    /// <summary>
    /// One emitter position on the polygon boundary.
    /// </summary>
    public struct SourceCandidate
    {
        /// <summary>Point on the boundary, in the same 2D space as the polygon.</summary>
        public Vector2 Point;

        /// <summary>Distance from the query point to <see cref="Point"/>.</summary>
        public float Distance;

        /// <summary>Index i of the edge (poly[i] → poly[i+1]) the point lies on.</summary>
        public int EdgeIndex;
    }

    /// <summary>
    /// Allocation-free 2D polygon geometry used by the polygon ambience emitter.
    /// Polygons are closed implicitly (last vertex connects to the first) and must not repeat the first vertex.
    /// Any winding order is accepted.
    /// </summary>
    public static class PolygonMath
    {
        const float k_DegenerateEdgeSqr = 1e-12f;
        const float k_VertexParamEpsilon = 1e-5f;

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
        /// Marks the notch vertices: reflex corners where the two adjacent edges form a concave notch.
        /// <c>isNotch[i]</c> true means edges i−1 and i (the edges ending / starting at vertex i) form a notch.
        /// Zero-length edges are skipped and collinear vertices are not notches. Any winding is accepted.
        /// The shape does not change at runtime, so this is computed once per shape / transform change.
        /// </summary>
        /// <returns>Number of notch vertices.</returns>
        public static int FindNotchVertices(ReadOnlySpan<Vector2> poly, Span<bool> isNotch)
        {
            int n = poly.Length;
            if (isNotch.Length < n)
                throw new ArgumentException($"isNotch must hold at least {n} flags", nameof(isNotch));
            for (int i = 0; i < n; i++)
                isNotch[i] = false;
            if (n < 3)
                return 0;

            float orientation = Mathf.Sign(SignedArea(poly));
            if (orientation == 0f)
                return 0;

            int count = 0;
            for (int i = 0; i < n; i++)
            {
                Vector2 v = poly[i];
                Vector2 prev = poly[PreviousDistinctVertex(poly, i)];
                Vector2 next = poly[NextDistinctVertex(poly, i)];
                float turn = Cross(v - prev, next - v) * orientation;
                // Relative tolerance so near-collinear vertices are not notches.
                float scale = (v - prev).magnitude * (next - v).magnitude;
                if (turn < -1e-4f * scale)
                {
                    isNotch[i] = true;
                    count++;
                }
            }
            return count;
        }

        /// <summary>
        /// Groups the edges into notches. The boundary is cut at every convex (non-notch) vertex; the edges of one
        /// piece are joined only by notch vertices, i.e. they are the walls of the same concave pocket (a star notch,
        /// or the arms and back wall of a C opening). <c>edgeChain[i]</c> is the piece id of edge i.
        /// Two different edges with the same id form a notch.
        /// </summary>
        public static void BuildNotchChains(ReadOnlySpan<Vector2> poly, ReadOnlySpan<bool> isNotch, Span<int> edgeChain)
        {
            int n = poly.Length;
            if (isNotch.Length < n || edgeChain.Length < n)
                throw new ArgumentException($"isNotch and edgeChain must hold at least {n} entries");
            if (n == 0)
                return;

            // Start right after a convex vertex so no chain wraps around index 0.
            int start = -1;
            for (int i = 0; i < n; i++)
            {
                if (!isNotch[i])
                {
                    start = i;
                    break;
                }
            }
            if (start < 0)
            {
                for (int i = 0; i < n; i++)
                    edgeChain[i] = 0;
                return;
            }

            int chain = -1;
            for (int k = 0; k < n; k++)
            {
                int edge = (start + k) % n; // edge starts at vertex 'edge'
                if (!isNotch[edge])
                    chain++;
                edgeChain[edge] = chain;
            }
        }

        /// <summary>
        /// Finds emitter positions on the boundary for query point p.
        /// <para>
        /// The nearest edge gives the primary source. The second-nearest edge is searched only among edges whose
        /// outer side faces p (back-facing edges are hidden by the shape). If the two form a notch (same id in
        /// <paramref name="edgeChain"/>, see <see cref="BuildNotchChains"/>), both yield a source: the nearest point
        /// on each edge. Otherwise there is a single source, the nearest point on the nearest edge.
        /// </para>
        /// </summary>
        /// <param name="poly">Polygon vertices.</param>
        /// <param name="edgeChain">Per-edge notch ids from <see cref="BuildNotchChains"/>.</param>
        /// <param name="p">Query point (the listener), in polygon space.</param>
        /// <param name="results">Output buffer, nearest first. Length 1 disables the second source.</param>
        /// <param name="mergeDistance">Two sources closer than this (e.g. both at the notch vertex) count as one.</param>
        /// <returns>Number of sources written (0, 1 or 2).</returns>
        public static int FindSources(ReadOnlySpan<Vector2> poly, ReadOnlySpan<int> edgeChain, Vector2 p,
            Span<SourceCandidate> results, float mergeDistance = 0.05f) =>
            FindSources(poly, edgeChain, p, results, out _, out _, mergeDistance);

        /// <summary>
        /// <see cref="FindSources(ReadOnlySpan{Vector2}, ReadOnlySpan{int}, Vector2, Span{SourceCandidate}, float)"/>
        /// that also reports the decision, for debug display.
        /// </summary>
        /// <param name="secondEdge">The second-nearest front-facing edge that was considered, or -1.</param>
        /// <param name="primaryPartnerEdge">When the nearest point is a vertex, the other edge meeting there, or -1.</param>
        public static int FindSources(ReadOnlySpan<Vector2> poly, ReadOnlySpan<int> edgeChain, Vector2 p,
            Span<SourceCandidate> results, out int secondEdge, out int primaryPartnerEdge, float mergeDistance = 0.05f)
        {
            secondEdge = -1;
            primaryPartnerEdge = -1;
            int n = poly.Length;
            if (n < 3 || results.Length == 0)
                return 0;
            if (edgeChain.Length < n)
                throw new ArgumentException($"edgeChain must hold at least {n} entries", nameof(edgeChain));

            // Nearest non-degenerate edge: the primary source.
            var best = new SourceCandidate { EdgeIndex = -1, Distance = float.PositiveInfinity };
            float bestT = 0.5f;
            for (int i = 0; i < n; i++)
            {
                Vector2 a = poly[i];
                Vector2 b = poly[(i + 1) % n];
                if ((b - a).sqrMagnitude < k_DegenerateEdgeSqr)
                    continue;

                float t = ClosestPointOnSegment(a, b, p, out Vector2 q);
                float d = (q - p).magnitude;
                if (d < best.Distance)
                {
                    best = new SourceCandidate { Point = q, Distance = d, EdgeIndex = i };
                    bestT = t;
                }
            }

            if (best.EdgeIndex < 0)
                return 0;
            results[0] = best;
            if (results.Length < 2)
                return 1;

            // When the nearest point is a vertex (e.g. a tip seen from the front), both edges meeting there are
            // equally near; which one the loop kept depends on vertex order. Treat the other one as primary too.
            int partner = -1;
            if (bestT <= k_VertexParamEpsilon)
                partner = PreviousNonDegenerateEdge(poly, best.EdgeIndex);
            else if (bestT >= 1f - k_VertexParamEpsilon)
                partner = NextNonDegenerateEdge(poly, best.EdgeIndex);

            // Second-nearest edge among those whose outer side faces p and whose nearest point p can see. A hidden
            // edge (e.g. the far side of a thin star tip next to the listener) must not hide the other notch wall.
            float orientation = Mathf.Sign(SignedArea(poly));
            var second = new SourceCandidate { EdgeIndex = -1, Distance = float.PositiveInfinity };
            for (int i = 0; i < n; i++)
            {
                if (i == best.EdgeIndex || i == partner)
                    continue;
                Vector2 a = poly[i];
                Vector2 b = poly[(i + 1) % n];
                if ((b - a).sqrMagnitude < k_DegenerateEdgeSqr || !FacesPoint(a, b, p, orientation))
                    continue;

                ClosestPointOnSegment(a, b, p, out Vector2 q);
                float d = (q - p).magnitude;
                // Facing is not enough: the point may still be hidden behind another part of the shape
                // (e.g. a notch wall seen from beyond the tip in front of it).
                if (d < second.Distance && IsVisible(poly, p, q, i))
                    second = new SourceCandidate { Point = q, Distance = d, EdgeIndex = i };
            }

            primaryPartnerEdge = partner;
            secondEdge = second.EdgeIndex;
            if (second.EdgeIndex < 0)
                return 1;

            bool notch = edgeChain[best.EdgeIndex] == edgeChain[second.EdgeIndex] ||
                         (partner >= 0 && edgeChain[partner] == edgeChain[second.EdgeIndex]);
            if (!notch)
                return 1;
            if ((second.Point - best.Point).sqrMagnitude <= mergeDistance * mergeDistance)
                return 1;

            results[1] = second;
            return 2;
        }

        /// <summary>
        /// True if the segment from p to point q on edge <paramref name="edge"/> does not cross any other edge of
        /// the polygon (touching at q itself is allowed).
        /// </summary>
        public static bool IsVisible(ReadOnlySpan<Vector2> poly, Vector2 p, Vector2 q, int edge)
        {
            int n = poly.Length;
            Vector2 r = q - p;
            float len = r.magnitude;
            if (len < 1e-6f)
                return true;
            // Stop just short of q so the edges meeting at q's end vertex do not count as blockers.
            float stop = 1f - Mathf.Min(1e-3f, 1e-3f / len);
            for (int i = 0; i < n; i++)
            {
                if (i == edge)
                    continue;
                Vector2 a = poly[i], b = poly[(i + 1) % n];
                Vector2 d = b - a;
                float denom = Cross(r, d);
                if (Mathf.Abs(denom) < 1e-12f)
                    continue; // parallel: no proper crossing
                Vector2 w = a - p;
                float sAlong = Cross(w, d) / denom; // along p→q
                float u = Cross(w, r) / denom;      // along a→b
                if (sAlong >= 0f && sAlong < stop && u >= 0f && u <= 1f)
                    return false;
            }
            return true;
        }

        /// <summary>
        /// True if p lies strictly on the outer side of edge a→b of a polygon with the given winding
        /// (<paramref name="orientation"/> = sign of <see cref="SignedArea"/>: +1 counter-clockwise).
        /// </summary>
        public static bool FacesPoint(Vector2 a, Vector2 b, Vector2 p, float orientation) =>
            Cross(b - a, p - a) * orientation < 0f;

        static float Cross(Vector2 a, Vector2 b) => a.x * b.y - a.y * b.x;

        static int NextNonDegenerateEdge(ReadOnlySpan<Vector2> poly, int edge)
        {
            int n = poly.Length;
            for (int step = 1; step < n; step++)
            {
                int e = (edge + step) % n;
                if ((poly[(e + 1) % n] - poly[e]).sqrMagnitude >= k_DegenerateEdgeSqr)
                    return e;
            }
            return (edge + 1) % n;
        }

        static int PreviousNonDegenerateEdge(ReadOnlySpan<Vector2> poly, int edge)
        {
            int n = poly.Length;
            for (int step = 1; step < n; step++)
            {
                int e = (edge - step + n) % n;
                if ((poly[(e + 1) % n] - poly[e]).sqrMagnitude >= k_DegenerateEdgeSqr)
                    return e;
            }
            return (edge - 1 + n) % n;
        }

        static int PreviousDistinctVertex(ReadOnlySpan<Vector2> poly, int i)
        {
            int n = poly.Length;
            for (int step = 1; step < n; step++)
            {
                int j = (i - step + n) % n;
                if ((poly[j] - poly[i]).sqrMagnitude >= k_DegenerateEdgeSqr)
                    return j;
            }
            return (i - 1 + n) % n;
        }

        static int NextDistinctVertex(ReadOnlySpan<Vector2> poly, int i)
        {
            int n = poly.Length;
            for (int step = 1; step < n; step++)
            {
                int j = (i + step) % n;
                if ((poly[j] - poly[i]).sqrMagnitude >= k_DegenerateEdgeSqr)
                    return j;
            }
            return (i + 1) % n;
        }
    }
}
