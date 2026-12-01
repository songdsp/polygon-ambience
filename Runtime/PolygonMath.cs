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
    /// A concave notch of a polygon, precomputed with <see cref="PolygonMath.FindNotches"/>.
    /// Its side walls are edges (edge i = vertex i → i+1); for a simple notch they meet at the notch vertex,
    /// for a deeper pocket (e.g. a C opening) more edges lie between them.
    /// </summary>
    public struct Notch
    {
        public int FirstWall;
        public int LastWall;
    }

    /// <summary>
    /// Allocation-free 2D polygon geometry used by the polygon ambience emitter.
    /// Polygons are closed implicitly (last vertex connects to the first) and must not repeat the first vertex.
    /// Any winding order is accepted.
    /// </summary>
    public static class PolygonMath
    {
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
        /// Finds the notches of the polygon. The boundary is cut at every convex (non-notch) vertex; a piece with two
        /// or more edges is a notch (a concave pocket: a star notch, or the arms and back wall of a C opening).
        /// Its two side walls are the first and the last edge of the piece.
        /// The shape does not change at runtime, so this is computed once per shape / transform change.
        /// </summary>
        /// <param name="isNotch">Per-vertex flags from <see cref="FindNotchVertices"/>.</param>
        /// <param name="notches">Output buffer; n / 2 entries are always enough.</param>
        /// <returns>Number of notches written.</returns>
        public static int FindNotches(ReadOnlySpan<Vector2> poly, ReadOnlySpan<bool> isNotch, Span<Notch> notches)
        {
            int n = poly.Length;
            if (isNotch.Length < n)
                throw new ArgumentException($"isNotch must hold at least {n} flags", nameof(isNotch));
            if (n < 3)
                return 0;

            // Start right after a convex vertex so no piece wraps around index 0.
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
                return 0;

            int count = 0;
            int pieceStart = -1;
            for (int k = 0; k < n; k++)
            {
                int edge = (start + k) % n; // edge i starts at vertex i
                if (!isNotch[edge])
                    pieceStart = edge;
                bool pieceEnds = !isNotch[(edge + 1) % n];
                if (!pieceEnds || pieceStart == edge)
                    continue;

                // Piece pieceStart … edge has at least two edges. Trim zero-length edges at both ends.
                int first = pieceStart, last = edge;
                while (first != last && IsDegenerate(poly, first))
                    first = (first + 1) % n;
                while (last != first && IsDegenerate(poly, last))
                    last = (last - 1 + n) % n;
                if (first == last)
                    continue;
                if (count >= notches.Length)
                    throw new ArgumentException("notches buffer too small", nameof(notches));
                notches[count++] = new Notch { FirstWall = first, LastWall = last };
            }
            return count;
        }

        /// <summary>
        /// True if p is in the notch's mouth: on the outer side of both side walls, i.e. it can face into the notch.
        /// (Visibility of the walls is checked separately, see <see cref="IsVisible"/>.)
        /// </summary>
        /// <param name="orientation">Sign of <see cref="SignedArea"/> (+1 counter-clockwise).</param>
        public static bool InMouth(ReadOnlySpan<Vector2> poly, in Notch notch, Vector2 p, float orientation)
        {
            int n = poly.Length;
            return FacesPoint(poly[notch.FirstWall], poly[(notch.FirstWall + 1) % n], p, orientation) &&
                   FacesPoint(poly[notch.LastWall], poly[(notch.LastWall + 1) % n], p, orientation);
        }

        /// <summary>
        /// Finds emitter positions on the boundary for query point p.
        /// <para>
        /// If p is outside the polygon and in the mouth of a notch (see <see cref="InMouth"/>) and can see the
        /// nearest point of both side walls, the two sources are those points (nearest first). When p is in several
        /// mouths, the notch with the smallest summed distance wins. Otherwise there is a single source: the nearest
        /// boundary point.
        /// </para>
        /// </summary>
        /// <param name="poly">Polygon vertices.</param>
        /// <param name="notches">Notches from <see cref="FindNotches"/>.</param>
        /// <param name="p">Query point (the listener), in polygon space.</param>
        /// <param name="results">Output buffer, nearest first. Length 1 disables the second source.</param>
        /// <param name="mergeDistance">Two sources closer than this (e.g. both at the notch vertex) count as one.</param>
        /// <returns>Number of sources written (0, 1 or 2).</returns>
        public static int FindSources(ReadOnlySpan<Vector2> poly, ReadOnlySpan<Notch> notches, Vector2 p,
            Span<SourceCandidate> results, float mergeDistance = 0.05f) =>
            FindSources(poly, notches, p, results, out _, mergeDistance);

        /// <inheritdoc cref="FindSources(ReadOnlySpan{Vector2}, ReadOnlySpan{Notch}, Vector2, Span{SourceCandidate}, float)"/>
        /// <param name="notchIndex">Index of the notch that produced two sources, or -1.</param>
        public static int FindSources(ReadOnlySpan<Vector2> poly, ReadOnlySpan<Notch> notches, Vector2 p,
            Span<SourceCandidate> results, out int notchIndex, float mergeDistance = 0.05f)
        {
            notchIndex = -1;
            int n = poly.Length;
            if (n < 3 || results.Length == 0)
                return 0;

            // Single source: the nearest boundary point.
            var best = new SourceCandidate { EdgeIndex = -1, Distance = float.PositiveInfinity };
            for (int i = 0; i < n; i++)
            {
                if (IsDegenerate(poly, i))
                    continue;
                ClosestPointOnSegment(poly[i], poly[(i + 1) % n], p, out Vector2 q);
                float d = (q - p).magnitude;
                if (d < best.Distance)
                    best = new SourceCandidate { Point = q, Distance = d, EdgeIndex = i };
            }
            if (best.EdgeIndex < 0)
                return 0;
            results[0] = best;

            if (results.Length < 2 || notches.Length == 0 || ContainsPoint(poly, p))
                return 1;

            // Two sources: the best notch whose mouth p stands in and whose walls p can see.
            float orientation = Mathf.Sign(SignedArea(poly));
            float bestScore = float.PositiveInfinity;
            SourceCandidate wallA = default, wallB = default;
            for (int k = 0; k < notches.Length; k++)
            {
                Notch notch = notches[k];
                if (!InMouth(poly, notch, p, orientation))
                    continue;

                SourceCandidate a = NearestOnEdge(poly, notch.FirstWall, p);
                SourceCandidate b = NearestOnEdge(poly, notch.LastWall, p);
                if ((a.Point - b.Point).sqrMagnitude <= mergeDistance * mergeDistance)
                    continue;
                float score = a.Distance + b.Distance;
                if (score >= bestScore)
                    continue;
                if (!IsVisible(poly, p, a.Point, a.EdgeIndex) || !IsVisible(poly, p, b.Point, b.EdgeIndex))
                    continue;

                bestScore = score;
                wallA = a;
                wallB = b;
                notchIndex = k;
            }

            if (notchIndex < 0)
                return 1;
            if (wallA.Distance <= wallB.Distance)
            {
                results[0] = wallA;
                results[1] = wallB;
            }
            else
            {
                results[0] = wallB;
                results[1] = wallA;
            }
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
                float along = Cross(w, d) / denom; // along p→q
                float u = Cross(w, r) / denom;     // along a→b
                if (along >= 0f && along < stop && u >= 0f && u <= 1f)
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

        /// <summary>
        /// True if edges a and b are the same edge or share a vertex (zero-length edges in between are skipped).
        /// A source moving between such edges moves continuously; between other edges it jumps.
        /// </summary>
        public static bool EdgesTouch(ReadOnlySpan<Vector2> poly, int a, int b)
        {
            int n = poly.Length;
            if (a == b)
                return true;
            if (a < 0 || b < 0 || a >= n || b >= n)
                return false;
            return NextNonDegenerateEdge(poly, a) == b || NextNonDegenerateEdge(poly, b) == a;
        }

        static int NextNonDegenerateEdge(ReadOnlySpan<Vector2> poly, int edge)
        {
            int n = poly.Length;
            for (int step = 1; step < n; step++)
            {
                int e = (edge + step) % n;
                if (!IsDegenerate(poly, e))
                    return e;
            }
            return (edge + 1) % n;
        }

        static SourceCandidate NearestOnEdge(ReadOnlySpan<Vector2> poly, int edge, Vector2 p)
        {
            ClosestPointOnSegment(poly[edge], poly[(edge + 1) % poly.Length], p, out Vector2 q);
            return new SourceCandidate { Point = q, Distance = (q - p).magnitude, EdgeIndex = edge };
        }

        static bool IsDegenerate(ReadOnlySpan<Vector2> poly, int edge) =>
            (poly[(edge + 1) % poly.Length] - poly[edge]).sqrMagnitude < k_DegenerateEdgeSqr;

        static float Cross(Vector2 a, Vector2 b) => a.x * b.y - a.y * b.x;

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
