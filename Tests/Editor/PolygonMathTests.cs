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

        static SourceCandidate[] Find(Vector2[] poly, Vector2 p, int maxResults = 2)
        {
            var chains = new int[poly.Length];
            PolygonMath.BuildNotchChains(poly, Notches(poly), chains);
            var results = new SourceCandidate[maxResults];
            int count = PolygonMath.FindSources(poly, chains, p, results);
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
        public void NotchChains_StarNotchesAreSeparate_CWallsShareOne()
        {
            var shape = DefaultShape();
            var chains = new int[shape.Length];
            PolygonMath.BuildNotchChains(shape, Notches(shape), chains);
            Assert.AreEqual(chains[3], chains[4], "notch at v4 joins E3 and E4");
            Assert.AreEqual(chains[5], chains[6], "notch at v6 joins E5 and E6");
            Assert.AreEqual(chains[7], chains[8], "notch at v8 joins E7 and E8");
            Assert.AreNotEqual(chains[4], chains[5], "tip v5 is convex and separates them");
            Assert.AreNotEqual(chains[0], chains[1], "hexagon edges are separate");

            var c = CShape();
            var cChains = new int[c.Length];
            PolygonMath.BuildNotchChains(c, Notches(c), cChains);
            Assert.AreEqual(cChains[2], cChains[3], "lower arm inner wall + back wall");
            Assert.AreEqual(cChains[3], cChains[4], "back wall + upper arm inner wall");
            Assert.AreNotEqual(cChains[1], cChains[2], "outer corner (10,4) is convex");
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
        public void BeyondTip_SeesIntoSideNotch_TipPlusVisibleWall()
        {
            // Beyond the lower-left tip the nearest point is the tip vertex (E4/E5 tie). The nearest other
            // front-facing, visible edge is E3, the far wall of the side notch v4 that E4 belongs to: two sources.
            var shape = DefaultShape();
            Vector2 tip = shape[5];

            var sources = Find(shape, tip + tip.normalized * 2f);

            Assert.AreEqual(2, sources.Length);
            AssertClose(tip, sources[0].Point, "primary at the tip");
            Assert.AreEqual(3, sources[1].EdgeIndex, "secondary on the side notch wall E3");
        }

        [Test]
        public void NotchWallHiddenBehindTip_NotUsed()
        {
            // Right of the lower-right tip v7, low: E6 (wall of the middle notch) faces this point but the tip hides
            // it; the only other visible notch wall is E8. The hidden wall must never be chosen.
            var shape = DefaultShape();
            Vector2 p = shape[7] + new Vector2(3f, -0.5f);

            var sources = Find(shape, p);

            AssertClose(shape[7], sources[0].Point, "primary at the tip (E6/E7 tie)");
            if (sources.Length == 2)
                Assert.AreNotEqual(6, sources[1].EdgeIndex, "the secondary is never the hidden E6");
            Assert.IsFalse(PolygonMath.IsVisible(shape, p, (shape[6] + shape[7]) * 0.5f, 6), "E6 midpoint hidden");
        }

        [TestCase(-1.5f, -6f, TestName = "OffAxisInNotch_BackOfTipIgnored_TwoSources(-1.5,-6)")]
        [TestCase(-2.5f, -8f, TestName = "OffAxisInNotch_BackOfTipIgnored_TwoSources(-2.5,-8)")]
        [TestCase(1.5f, -6f, TestName = "OffAxisInNotch_BackOfTipIgnored_TwoSources(1.5,-6)")]
        public void OffAxisInNotch_BackOfTipIgnored_TwoSources(float x, float y)
        {
            // Between the two lower tips but nearer one of them: the far side of that thin tip (E4 / E7) is closer
            // than the opposite notch wall, but it faces away from the listener, so the notch wall wins.
            var shape = DefaultShape();

            var sources = Find(shape, new Vector2(x, y));

            Assert.AreEqual(2, sources.Length);
            CollectionAssert.AreEquivalent(new[] { 5, 6 }, new[] { sources[0].EdgeIndex, sources[1].EdgeIndex },
                "both walls of the notch between the tips (E5, E6)");
        }

        [Test]
        public void DefaultShape_MirroredListener_SameSourceCount()
        {
            // The shape is symmetric about x = 0; the decision must not depend on vertex order (vertex ties).
            var shape = DefaultShape();
            for (float x = 0.25f; x <= 12f; x += 0.5f)
            for (float y = -12f; y <= 10f; y += 0.5f)
            {
                var right = new Vector2(x, y);
                var left = new Vector2(-x, y);
                Assert.AreEqual(Find(shape, right).Length, Find(shape, left).Length, $"at {right} vs {left}");
            }
        }

        [Test]
        public void FacesPoint_OuterSideOnly()
        {
            // CCW square: bottom edge (-1,-1)→(1,-1) faces -Y.
            Assert.IsTrue(PolygonMath.FacesPoint(new Vector2(-1, -1), new Vector2(1, -1), new Vector2(0, -3), 1f));
            Assert.IsFalse(PolygonMath.FacesPoint(new Vector2(-1, -1), new Vector2(1, -1), new Vector2(0, 0), 1f));
            Assert.IsTrue(PolygonMath.FacesPoint(new Vector2(-1, -1), new Vector2(1, -1), new Vector2(0, 0), -1f), "clockwise flips");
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

        // ---------- Secondary blend ----------

        [Test]
        public void SecondaryBlend_FadesInAndGlidesFromPrimary()
        {
            var blend = new SecondarySourceBlend();
            Vector3 listener = Vector3.zero;
            var buf = new Vector3[2];

            // Start with one source: snaps, no fade.
            buf[0] = new Vector3(0f, 0f, 2f);
            Assert.AreEqual(1, blend.Apply(listener, buf, 1, 0.1f, 1f));
            Assert.AreEqual(0f, blend.Weight);

            // Second source appears at +X: after 0.5 s of a 1 s fade it is half way, 45° from each.
            buf[0] = new Vector3(0f, 0f, 2f);
            buf[1] = new Vector3(2f, 0f, 0f);
            for (int i = 0; i < 5; i++)
            {
                buf[0] = new Vector3(0f, 0f, 2f);
                buf[1] = new Vector3(2f, 0f, 0f);
                Assert.AreEqual(2, blend.Apply(listener, buf, 2, 0.1f, 1f));
            }
            Assert.AreEqual(0.5f, blend.Weight, 1e-4f);
            Vector3 expected = new Vector3(Mathf.Cos(45f * Mathf.Deg2Rad), 0f, Mathf.Sin(45f * Mathf.Deg2Rad)) * 2f;
            Assert.That((buf[1] - expected).magnitude, Is.LessThan(1e-3f), $"glided to {buf[1]:F3}");

            // Second source gone: keeps fading out from its last position, then drops to one.
            buf[0] = new Vector3(0f, 0f, 2f);
            Assert.AreEqual(2, blend.Apply(listener, buf, 1, 0.25f, 1f));
            Assert.AreEqual(0.25f, blend.Weight, 1e-4f);
            Assert.AreEqual(1, blend.Apply(listener, buf, 1, 0.5f, 1f));
            Assert.AreEqual(0f, blend.Weight);
        }

        [Test]
        public void SecondaryBlend_KeepsRolesWhenQueryOrderFlips()
        {
            var blend = new SecondarySourceBlend();
            Vector3 left = new Vector3(-2f, 0f, 0f), right = new Vector3(2f, 0f, 0f);
            var buf = new Vector3[2];

            buf[0] = left;
            blend.Apply(Vector3.zero, buf, 1, 0.1f, 1f);             // one source on the left
            buf[0] = left; buf[1] = right;
            blend.Apply(Vector3.zero, buf, 2, 0.1f, 1f);             // right fades in
            Vector3 gliding = buf[1];

            buf[0] = right; buf[1] = left;                           // equidistant: order flips
            blend.Apply(Vector3.zero, buf, 2, 0.1f, 1f);

            Assert.That((buf[0] - left).magnitude, Is.LessThan(1e-4f), "primary stays on the left");
            Assert.Less(Vector3.Angle(buf[1], gliding), 30f, "secondary keeps gliding from where it was");
        }
    }
}
