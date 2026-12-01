using System;
using NUnit.Framework;
using UnityEngine;

namespace PolygonAmbience.Tests
{
    public class PolygonMathTests
    {
        const float k_Tol = 1e-4f;
        const float k_Radius = 8f;

        /// <summary>Default shape scaled to 8 m: upper half hexagon (v0–v3), lower half star (notch vertices 4, 6, 8; tips 5, 7).</summary>
        static Vector2[] DefaultShape(float radius = k_Radius, float innerRatio = -1f)
        {
            if (innerRatio < 0f)
                innerRatio = DefaultShapeGenerator.RegularPentagramInnerRatio;
            var pts = DefaultShapeGenerator.Generate(innerRatio);
            for (int i = 0; i < pts.Length; i++)
                pts[i] *= radius;
            return pts;
        }

        static Vector2[] Square(float half = 1f) => new[]
        {
            new Vector2(-half, -half), new Vector2(half, -half), new Vector2(half, half), new Vector2(-half, half),
        };

        // C shape opening towards +X: outer square [0,10]², opening x∈[3,10], y∈[4,6].
        static Vector2[] CShape() => new[]
        {
            new Vector2(0, 0), new Vector2(10, 0), new Vector2(10, 4), new Vector2(3, 4),
            new Vector2(3, 6), new Vector2(10, 6), new Vector2(10, 10), new Vector2(0, 10),
        };

        static bool[] Notches(Vector2[] poly)
        {
            var flags = new bool[poly.Length];
            PolygonMath.FindNotchVertices(poly, flags);
            return flags;
        }

        static Notch[] NotchList(Vector2[] poly)
        {
            var buffer = new Notch[poly.Length / 2 + 1];
            int count = PolygonMath.FindNotches(poly, Notches(poly), buffer);
            Array.Resize(ref buffer, count);
            return buffer;
        }

        static SourceCandidate[] Find(Vector2[] poly, Vector2 p, int maxResults = 2)
        {
            var results = new SourceCandidate[maxResults];
            int count = PolygonMath.FindSources(poly, NotchList(poly), p, results);
            Array.Resize(ref results, count);
            return results;
        }

        static void AssertClose(Vector2 expected, Vector2 actual, string message = null)
        {
            Assert.That((expected - actual).magnitude, Is.LessThan(k_Tol),
                $"{message} expected {expected:F5} but was {actual:F5}");
        }

        // ---------- Default shape ----------

        [Test]
        public void DefaultShape_NineVertices_Ccw_HexagonTopStarBottom()
        {
            var shape = DefaultShapeGenerator.Generate(DefaultShapeGenerator.RegularPentagramInnerRatio);

            Assert.AreEqual(9, shape.Length);
            Assert.Greater(PolygonMath.SignedArea(shape), 0f, "counter-clockwise");
            AssertClose(new Vector2(1f, 0f), shape[0], "hexagon right vertex");
            AssertClose(new Vector2(-1f, 0f), shape[3], "hexagon left vertex");
            Assert.AreEqual(Mathf.Sqrt(3f) * 0.5f, shape[1].y, 1e-5f, "hexagon top edge height");
            Assert.AreEqual(1f, shape[5].magnitude, 1e-5f, "star tip radius");
            AssertClose(new Vector2(0f, -0.382f), shape[6], "notch between the two tips");
        }

        [Test]
        public void DefaultShape_NotchesBetweenTipsAndBesideTips()
        {
            bool[] notch = Notches(DefaultShape());

            CollectionAssert.AreEqual(new[] { false, false, false, false, true, false, true, false, true }, notch);
        }

        [Test]
        public void DefaultShape_FullInnerRatio_HasNoNotches()
        {
            bool[] notch = Notches(DefaultShape(innerRatio: 1f));

            CollectionAssert.DoesNotContain(notch, true);
        }

        [Test]
        public void FindNotches_StarNotchWalls_CArmsAsWalls()
        {
            Notch[] star = NotchList(DefaultShape());
            Assert.AreEqual(3, star.Length);
            Assert.AreEqual((3, 4), (star[0].FirstWall, star[0].LastWall), "side notch v4");
            Assert.AreEqual((5, 6), (star[1].FirstWall, star[1].LastWall), "notch between the tips v6");
            Assert.AreEqual((7, 8), (star[2].FirstWall, star[2].LastWall), "side notch v8");

            Notch[] c = NotchList(CShape());
            Assert.AreEqual(1, c.Length, "the C opening is one notch");
            Assert.AreEqual((2, 4), (c[0].FirstWall, c[0].LastWall), "side walls are the arms, the back wall is between");
        }

        [Test]
        public void InMouth_BetweenTheWallLines()
        {
            var shape = DefaultShape();
            Notch middle = NotchList(shape)[1];

            Assert.IsTrue(PolygonMath.InMouth(shape, middle, new Vector2(0f, -6f), 1f), "below the notch, between the tips");
            Assert.IsFalse(PolygonMath.InMouth(shape, middle, new Vector2(0f, 9f), 1f), "above the hexagon");
            Assert.IsFalse(PolygonMath.InMouth(shape, middle, new Vector2(12f, -2f), 1f), "far right, beside the side notch");
        }

        // ---------- Inside / outside ----------

        [Test]
        public void ContainsPoint_SquareAndDefaultShape()
        {
            Assert.IsTrue(PolygonMath.ContainsPoint(Square(), Vector2.zero));
            Assert.IsFalse(PolygonMath.ContainsPoint(Square(), new Vector2(2f, 0f)));

            var shape = DefaultShape();
            Assert.IsTrue(PolygonMath.ContainsPoint(shape, Vector2.zero), "center");
            Assert.IsFalse(PolygonMath.ContainsPoint(shape, shape[6] * 1.6f), "in the notch between the tips");
            Assert.IsFalse(PolygonMath.ContainsPoint(shape, new Vector2(0f, 9f)), "above the hexagon");
        }

        [Test]
        public void SignedDistance_NegativeInside_PositiveOutside_ZeroOnBoundary()
        {
            var sq = Square();
            Assert.AreEqual(-1f, PolygonMath.SignedDistance(sq, Vector2.zero), k_Tol);
            Assert.AreEqual(2f, PolygonMath.SignedDistance(sq, new Vector2(3f, 0f)), k_Tol);
            Assert.AreEqual(0f, Mathf.Abs(PolygonMath.SignedDistance(sq, new Vector2(1f, 0.3f))), k_Tol, "on edge");
            Assert.AreEqual(0f, Mathf.Abs(PolygonMath.SignedDistance(sq, new Vector2(1f, 1f))), k_Tol, "on vertex");
        }

        // ---------- Source selection ----------

        [Test]
        public void InStarNotch_TwoSymmetricSources()
        {
            var shape = DefaultShape();
            Vector2 notchVertex = shape[6];
            Vector2 p = notchVertex * 1.6f; // between the two tips, on the notch bisector

            var sources = Find(shape, p);

            Assert.AreEqual(2, sources.Length, "one source per side of the notch");
            Assert.AreEqual(sources[0].Distance, sources[1].Distance, k_Tol, "equidistant");
            Assert.AreEqual(1.48f, sources[0].Distance, 0.01f);

            Vector2 axis = notchVertex.normalized;
            Vector2 a = sources[0].Point;
            Vector2 mirrored = 2f * Vector2.Dot(a, axis) * axis - a;
            AssertClose(sources[1].Point, mirrored, "symmetric about the bisector");
        }

        [Test]
        public void AboveHexagon_OneSource()
        {
            var shape = DefaultShape();

            var sources = Find(shape, new Vector2(0f, shape[1].y + 3f));

            Assert.AreEqual(1, sources.Length);
            AssertClose(new Vector2(0f, shape[1].y), sources[0].Point);
            Assert.AreEqual(3f, sources[0].Distance, k_Tol);
        }

        [Test]
        public void BesideHexagonEdge_OneSource()
        {
            var shape = DefaultShape();
            Vector2 mid = (shape[0] + shape[1]) * 0.5f;
            Vector2 normal = mid.normalized;

            var sources = Find(shape, mid + normal * 3f);

            Assert.AreEqual(1, sources.Length);
            AssertClose(mid, sources[0].Point);
        }

        [Test]
        public void BeyondTip_InSideNotchMouth_TipPlusVisibleWall()
        {
            // Beyond the lower-left tip p looks into a notch mouth: one wall's nearest point is the tip itself, the
            // other is the far wall of that notch.
            var shape = DefaultShape();
            Vector2 tip = shape[5];

            var sources = Find(shape, tip + tip.normalized * 2f);

            Assert.AreEqual(2, sources.Length);
            AssertClose(tip, sources[0].Point, "nearest source at the tip");
        }

        [TestCase(-1.5f, -6f)]
        [TestCase(-2.5f, -8f)]
        [TestCase(1.5f, -6f)]
        [TestCase(0f, -10f)]
        public void InMiddleNotchMouth_OffAxis_TwoSourcesOnItsWalls(float x, float y)
        {
            var shape = DefaultShape();

            var sources = Find(shape, new Vector2(x, y));

            Assert.AreEqual(2, sources.Length);
            CollectionAssert.AreEquivalent(new[] { 5, 6 }, new[] { sources[0].EdgeIndex, sources[1].EdgeIndex });
        }

        [Test]
        public void BesideHexagon_NoSecondSource()
        {
            // The case that broke the "neighbouring edges" idea: next to the hexagon's left corner.
            var shape = DefaultShape();
            for (float y = 1.5f; y <= 8f; y += 0.5f) // above the extension of the side notch wall E3
            for (float x = -14f; x <= -8.5f; x += 0.5f)
                Assert.AreEqual(1, Find(shape, new Vector2(x, y)).Length, $"at ({x}, {y})");
        }

        [Test]
        public void HiddenWall_NeverUsed()
        {
            // Every two-source answer around the shape must use walls the listener can see.
            var shape = DefaultShape();
            for (float x = -14f; x <= 14f; x += 0.5f)
            for (float y = -14f; y <= 12f; y += 0.5f)
            {
                var p = new Vector2(x, y);
                foreach (var s in Find(shape, p))
                    Assert.IsTrue(PolygonMath.IsVisible(shape, p, s.Point, s.EdgeIndex), $"hidden source at {p}");
            }
        }

        [Test]
        public void DefaultShape_MirroredListener_SameSourceCount()
        {
            var shape = DefaultShape();
            for (float x = 0.25f; x <= 12f; x += 0.5f)
            for (float y = -12f; y <= 10f; y += 0.5f)
                Assert.AreEqual(Find(shape, new Vector2(x, y)).Length, Find(shape, new Vector2(-x, y)).Length, $"at ±{x}, {y}");
        }

        [Test]
        public void COpening_ArmsAreOneNotch_TwoSources()
        {
            var sources = Find(CShape(), new Vector2(8f, 5f));

            Assert.AreEqual(2, sources.Length);
            Assert.AreEqual(1f, sources[0].Distance, k_Tol);
            Assert.AreEqual(1f, sources[1].Distance, k_Tol);
            Assert.AreEqual(10f, sources[0].Point.y + sources[1].Point.y, k_Tol, "one source on y=4, the other on y=6");
        }

        [Test]
        public void OutsideCBack_OneSource()
        {
            // Left of the C: nearest edges are the outer back wall and a convex corner's neighbour.
            var sources = Find(CShape(), new Vector2(-1f, 5f));

            Assert.AreEqual(1, sources.Length);
            AssertClose(new Vector2(0f, 5f), sources[0].Point);
        }

        [Test]
        public void ResultsLengthOne_DisablesSecondSource()
        {
            var shape = DefaultShape();

            var sources = Find(shape, shape[6] * 1.6f, maxResults: 1);

            Assert.AreEqual(1, sources.Length);
        }

        [Test]
        public void OutsideSquare_OneSource_NonUniformScale()
        {
            var rect = Square();
            for (int i = 0; i < rect.Length; i++)
                rect[i] = Vector2.Scale(rect[i], new Vector2(2f, 1f)); // [-2,2]×[-1,1]

            var above = Find(rect, new Vector2(0f, 3f));
            Assert.AreEqual(1, above.Length);
            AssertClose(new Vector2(0f, 1f), above[0].Point);

            var right = Find(rect, new Vector2(3f, 0f));
            Assert.AreEqual(1, right.Length);
            AssertClose(new Vector2(2f, 0f), right[0].Point);
        }

        // ---------- Degenerate input ----------

        [Test]
        public void FewerThanThreeVertices_NoSourcesNoThrow()
        {
            var line = new[] { Vector2.zero, Vector2.one };

            Assert.DoesNotThrow(() =>
            {
                Assert.AreEqual(0, Find(line, new Vector2(5f, 5f)).Length);
                Assert.IsFalse(PolygonMath.ContainsPoint(line, Vector2.zero));
                Assert.AreEqual(float.PositiveInfinity, PolygonMath.SignedDistance(line, Vector2.zero));
            });
        }

        [Test]
        public void ZeroLengthEdge_IsIgnored()
        {
            var sq = Square();
            var withDuplicate = new[] { sq[0], sq[1], sq[1], sq[2], sq[3] };

            CollectionAssert.DoesNotContain(Notches(withDuplicate), true, "duplicate vertex is not a notch");

            var corner = Find(withDuplicate, new Vector2(3f, -3f));
            Assert.AreEqual(1, corner.Length);
            AssertClose(sq[1], corner[0].Point);

            var side = Find(withDuplicate, new Vector2(3f, 0f));
            Assert.AreEqual(1, side.Length);
            AssertClose(new Vector2(1f, 0f), side[0].Point);
        }

        // ---------- Source transitions ----------

        // Regular octagon: edges 0..7, edge i touches i-1 and i+1.
        static readonly Vector2[] k_Octagon = MakeOctagon();

        static Vector2[] MakeOctagon()
        {
            var pts = new Vector2[8];
            for (int i = 0; i < 8; i++)
                pts[i] = new Vector2(Mathf.Cos(i * Mathf.PI / 4f), Mathf.Sin(i * Mathf.PI / 4f)) * 10f;
            return pts;
        }

        static PolygonAmbienceQuery Q(int count, int edge0, int edge1 = -1) =>
            new PolygonAmbienceQuery { SourceCount = count, PrimaryEdge = edge0, SecondaryEdge = edge1 };

        static Vector3 OnCircle(float degrees, float radius = 2f) =>
            new Vector3(Mathf.Cos(degrees * Mathf.Deg2Rad), 0f, Mathf.Sin(degrees * Mathf.Deg2Rad)) * radius;

        static void AssertNear(Vector3 expected, Vector3 actual, string message = null) =>
            Assert.That((expected - actual).magnitude, Is.LessThan(1e-3f), $"{message} expected {expected:F3} but was {actual:F3}");

        [Test]
        public void EdgesTouch_SameOrSharedVertex_SkipsZeroLengthEdges()
        {
            Assert.IsTrue(PolygonMath.EdgesTouch(k_Octagon, 3, 3));
            Assert.IsTrue(PolygonMath.EdgesTouch(k_Octagon, 3, 4));
            Assert.IsTrue(PolygonMath.EdgesTouch(k_Octagon, 0, 7), "wraps around");
            Assert.IsFalse(PolygonMath.EdgesTouch(k_Octagon, 3, 5));
            Assert.IsFalse(PolygonMath.EdgesTouch(k_Octagon, 3, -1));

            var sq = Square();
            var withDuplicate = new[] { sq[0], sq[1], sq[1], sq[2], sq[3] }; // edge 1 has zero length
            Assert.IsTrue(PolygonMath.EdgesTouch(withDuplicate, 0, 2), "edges 0 and 2 meet across the zero-length edge");
        }

        [Test]
        public void Transition_SecondFadesInAndGlidesFromPrimary_ThenOut()
        {
            var tr = new SourceTransition();
            var buf = new Vector3[2];

            buf[0] = OnCircle(90f);
            Assert.AreEqual(1, tr.Apply(Vector3.zero, buf, Q(1, 2), k_Octagon, 0.1f, 1f), "first call snaps");
            Assert.AreEqual(0f, tr.SecondaryWeight);

            for (int i = 0; i < 5; i++)
            {
                buf[0] = OnCircle(90f);
                buf[1] = OnCircle(0f);
                Assert.AreEqual(2, tr.Apply(Vector3.zero, buf, Q(2, 2, 0), k_Octagon, 0.1f, 1f));
            }
            Assert.AreEqual(0.5f, tr.SecondaryWeight, 1e-4f);
            AssertNear(OnCircle(45f), buf[1], "half way from the primary's direction");

            buf[0] = OnCircle(90f);
            Assert.AreEqual(2, tr.Apply(Vector3.zero, buf, Q(1, 2), k_Octagon, 0.25f, 1f), "still fading out");
            Assert.AreEqual(0.25f, tr.SecondaryWeight, 1e-4f);
            buf[0] = OnCircle(90f);
            Assert.AreEqual(1, tr.Apply(Vector3.zero, buf, Q(1, 2), k_Octagon, 0.5f, 1f));
            Assert.AreEqual(0f, tr.SecondaryWeight);
        }

        [Test]
        public void Transition_NonAdjacentEdge_Glides()
        {
            var tr = new SourceTransition();
            var buf = new Vector3[2];

            buf[0] = OnCircle(90f);
            tr.Apply(Vector3.zero, buf, Q(1, 2), k_Octagon, 0.1f, 1f);

            buf[0] = OnCircle(0f);                                    // edge 2 → edge 0: not adjacent
            Assert.AreEqual(1, tr.Apply(Vector3.zero, buf, Q(1, 0), k_Octagon, 0.5f, 1f));
            Assert.IsTrue(tr.IsGliding);
            AssertNear(OnCircle(45f), buf[0], "half way, not jumped");

            buf[0] = OnCircle(0f);
            tr.Apply(Vector3.zero, buf, Q(1, 0), k_Octagon, 0.5f, 1f);
            Assert.IsFalse(tr.IsGliding);
            AssertNear(OnCircle(0f), buf[0], "arrived");
        }

        [TestCase(2, 2, TestName = "Transition_SameEdge_FollowedDirectly")]
        [TestCase(2, 3, TestName = "Transition_AdjacentEdge_FollowedDirectly")]
        [TestCase(0, 7, TestName = "Transition_AdjacentEdgeAcrossIndexZero_FollowedDirectly")]
        public void Transition_SameOrAdjacentEdge_FollowedDirectly(int fromEdge, int toEdge)
        {
            // Decided by the edges only: even a large move (e.g. a fast step) is followed directly.
            var tr = new SourceTransition();
            var buf = new Vector3[2];
            buf[0] = OnCircle(90f);
            tr.Apply(Vector3.zero, buf, Q(1, fromEdge), k_Octagon, 0.02f, 1f);

            buf[0] = OnCircle(30f);
            tr.Apply(Vector3.zero, buf, Q(1, toEdge), k_Octagon, 0.02f, 1f);

            Assert.IsFalse(tr.IsGliding);
            AssertNear(OnCircle(30f), buf[0]);
        }

        [Test]
        public void Transition_SecondMovesToNonAdjacentWall_GlidesWithoutFading()
        {
            var tr = new SourceTransition();
            var buf = new Vector3[2];

            buf[0] = OnCircle(90f); buf[1] = OnCircle(0f);
            tr.Apply(Vector3.zero, buf, Q(2, 2, 0), k_Octagon, 0.1f, 1f); // snaps: both in place
            Assert.AreEqual(1f, tr.SecondaryWeight);

            buf[0] = OnCircle(90f); buf[1] = OnCircle(-90f);          // second source: edge 0 → edge 6
            Assert.AreEqual(2, tr.Apply(Vector3.zero, buf, Q(2, 2, 6), k_Octagon, 0.5f, 1f));
            Assert.AreEqual(1f, tr.SecondaryWeight, "no volume dip");
            Assert.IsTrue(tr.IsGliding);
            AssertNear(OnCircle(-45f), buf[1], "half way between the walls");
        }

        [Test]
        public void Transition_RemainingSourceWasTheSecond_SwapsInsteadOfJumping()
        {
            var tr = new SourceTransition();
            var buf = new Vector3[2];

            buf[0] = OnCircle(90f); buf[1] = OnCircle(0f);
            tr.Apply(Vector3.zero, buf, Q(2, 2, 0), k_Octagon, 0.1f, 1f);

            buf[0] = OnCircle(0f);                                    // only the one on edge 0 remains
            Assert.AreEqual(2, tr.Apply(Vector3.zero, buf, Q(1, 0), k_Octagon, 0.25f, 1f));
            Assert.IsFalse(tr.IsGliding, "the remaining source does not move");
            AssertNear(OnCircle(0f), buf[0], "primary stays where the second source was");
            Assert.AreEqual(0.75f, tr.SecondaryWeight, 1e-4f, "the other one fades out");
        }

        [Test]
        public void Transition_KeepsRolesWhenQueryOrderFlips()
        {
            var tr = new SourceTransition();
            Vector3 left = new Vector3(-2f, 0f, 0f), right = new Vector3(2f, 0f, 0f);
            var buf = new Vector3[2];

            buf[0] = left;
            tr.Apply(Vector3.zero, buf, Q(1, 4), k_Octagon, 0.1f, 1f);
            buf[0] = left; buf[1] = right;
            tr.Apply(Vector3.zero, buf, Q(2, 4, 0), k_Octagon, 0.1f, 1f);
            Vector3 gliding = buf[1];

            buf[0] = right; buf[1] = left;                            // equidistant: order flips
            tr.Apply(Vector3.zero, buf, Q(2, 0, 4), k_Octagon, 0.1f, 1f);

            AssertNear(left, buf[0], "primary stays on the left");
            Assert.Less(Vector3.Angle(buf[1], gliding), 30f, "second keeps fading in from where it was");
            Assert.IsFalse(tr.IsGliding, "a role flip is not an edge jump");
        }
    }
}
