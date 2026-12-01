using System;
using NUnit.Framework;
using UnityEngine;

namespace PolygonAmbience.Tests
{
    public class PolygonMathTests
    {
        const float k_Tol = 1e-4f;
        const float k_StarRadius = 8f;

        static Vector2[] Star(float radius = k_StarRadius)
        {
            var pts = StarShapeGenerator.Generate(5, StarShapeGenerator.RegularPentagramInnerRatio);
            for (int i = 0; i < pts.Length; i++)
                pts[i] *= radius;
            return pts;
        }

        static Vector2[] Square(float half = 1f) => new[]
        {
            new Vector2(-half, -half), new Vector2(half, -half), new Vector2(half, half), new Vector2(-half, half),
        };

        // C shape opening towards +X: outer square [0,10]², notch x∈[3,10], y∈[4,6].
        static Vector2[] CShape() => new[]
        {
            new Vector2(0, 0), new Vector2(10, 0), new Vector2(10, 4), new Vector2(3, 4),
            new Vector2(3, 6), new Vector2(10, 6), new Vector2(10, 10), new Vector2(0, 10),
        };

        static SourceCandidate[] Find(Vector2[] poly, Vector2 p, SourceSelectionSettings settings)
        {
            var scratch = new SourceCandidate[poly.Length];
            var results = new SourceCandidate[Math.Max(1, settings.MaxSources)];
            int count = PolygonMath.FindSources(poly, p, settings, scratch, results);
            Array.Resize(ref results, count);
            return results;
        }

        static SourceCandidate[] Find(Vector2[] poly, Vector2 p) => Find(poly, p, SourceSelectionSettings.Default);

        static void AssertClose(Vector2 expected, Vector2 actual, string message = null)
        {
            Assert.That((expected - actual).magnitude, Is.LessThan(k_Tol),
                $"{message} expected {expected:F5} but was {actual:F5}");
        }

        // ---------- Star generator ----------

        [Test]
        public void Star_HasTenVertices_CcwWinding_TipOnPlusY()
        {
            var star = StarShapeGenerator.Generate(5, StarShapeGenerator.RegularPentagramInnerRatio);

            Assert.AreEqual(10, star.Length);
            Assert.Greater(PolygonMath.SignedArea(star), 0f, "star must be counter-clockwise");
            AssertClose(new Vector2(0f, 1f), star[0], "first tip");
            Assert.AreEqual(0.382f, star[1].magnitude, 1e-3f, "inner radius");
        }

        // ---------- Inside / outside ----------

        [Test]
        public void ContainsPoint_Square()
        {
            var sq = Square();
            Assert.IsTrue(PolygonMath.ContainsPoint(sq, Vector2.zero));
            Assert.IsFalse(PolygonMath.ContainsPoint(sq, new Vector2(2f, 0f)));
        }

        [Test]
        public void ContainsPoint_Star_CenterInside_NotchAndTipOutside()
        {
            var star = Star();
            Vector2 notchVertex = star[1];

            Assert.IsTrue(PolygonMath.ContainsPoint(star, Vector2.zero), "center");
            Assert.IsTrue(PolygonMath.ContainsPoint(star, new Vector2(0f, 6f)), "inside top arm");
            Assert.IsFalse(PolygonMath.ContainsPoint(star, notchVertex * 1.6f), "in notch between arms");
            Assert.IsFalse(PolygonMath.ContainsPoint(star, new Vector2(0f, 12f)), "beyond tip");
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
        public void BeyondStarTip_SingleSourceAtTipVertex()
        {
            var star = Star();
            var sources = Find(star, new Vector2(0f, 12f));

            Assert.AreEqual(1, sources.Length);
            AssertClose(star[0], sources[0].Point);
            Assert.IsTrue(sources[0].IsVertex);
            Assert.AreEqual(4f, sources[0].Distance, k_Tol);
        }

        [Test]
        public void InStarNotch_TwoSymmetricSources()
        {
            var star = Star();
            Vector2 notchVertex = star[1];
            Vector2 p = notchVertex * 1.6f; // on the notch bisector

            var sources = Find(star, p);

            Assert.AreEqual(2, sources.Length, "one source per arm");
            Assert.AreEqual(sources[0].Distance, sources[1].Distance, k_Tol, "equidistant");
            Assert.AreEqual(1.48f, sources[0].Distance, 0.01f, "matches the spec prototype");

            // Mirror one source across the bisector line; it must land on the other one.
            Vector2 axis = notchVertex.normalized;
            Vector2 a = sources[0].Point;
            Vector2 mirrored = 2f * Vector2.Dot(a, axis) * axis - a;
            AssertClose(sources[1].Point, mirrored, "symmetry");
        }

        [Test]
        public void OutsideSquare_SingleSource()
        {
            var sources = Find(Square(), new Vector2(5f, 0.25f));

            Assert.AreEqual(1, sources.Length);
            AssertClose(new Vector2(1f, 0.25f), sources[0].Point);
        }

        [Test]
        public void NonUniformScale_ClosestPointOnScaledEdges()
        {
            // Unit square scaled by size (2, 1) → rectangle [-2,2]×[-1,1].
            var rect = Square();
            for (int i = 0; i < rect.Length; i++)
                rect[i] = Vector2.Scale(rect[i], new Vector2(2f, 1f));

            var above = Find(rect, new Vector2(0f, 3f));
            Assert.AreEqual(1, above.Length);
            AssertClose(new Vector2(0f, 1f), above[0].Point);
            Assert.AreEqual(2f, above[0].Distance, k_Tol);

            var right = Find(rect, new Vector2(3f, 0f));
            Assert.AreEqual(1, right.Length);
            AssertClose(new Vector2(2f, 0f), right[0].Point);
            Assert.AreEqual(1f, right[0].Distance, k_Tol);
        }

        [Test]
        public void LineOfSight_DropsSourceHiddenBehindOtherEdge()
        {
            var c = CShape();
            Vector2 p = new Vector2(-1f, 5f); // left of the C, opposite the opening
            var settings = SourceSelectionSettings.Default;
            settings.SecondaryDistanceRatio = 10f;

            settings.RequireLineOfSight = false;
            var noLos = Find(c, p, settings);
            Assert.AreEqual(2, noLos.Length, "without LOS the notch back wall is a candidate");
            AssertClose(new Vector2(0f, 5f), noLos[0].Point);
            AssertClose(new Vector2(3f, 5f), noLos[1].Point);

            settings.RequireLineOfSight = true;
            var withLos = Find(c, p, settings);
            Assert.AreEqual(1, withLos.Length, "notch back wall is hidden by the outer wall");
            AssertClose(new Vector2(0f, 5f), withLos[0].Point);
        }

        [Test]
        public void InCShapeOpening_TwoSourcesOnUpperAndLowerArms()
        {
            var sources = Find(CShape(), new Vector2(8f, 5f));

            Assert.AreEqual(2, sources.Length);
            Assert.AreEqual(1f, sources[0].Distance, k_Tol);
            Assert.AreEqual(1f, sources[1].Distance, k_Tol);
            float y0 = sources[0].Point.y, y1 = sources[1].Point.y;
            Assert.AreEqual(10f, y0 + y1, k_Tol, "one source on y=4, the other on y=6");
        }

        [Test]
        public void SecondaryDistanceRatio_FiltersFartherSource()
        {
            var c = CShape();
            var settings = SourceSelectionSettings.Default;
            settings.SecondaryDistanceRatio = 1.5f;

            // Off-center in the opening: 0.5 m to the lower arm, 1.5 m to the upper arm (ratio 3).
            var sources = Find(c, new Vector2(8f, 4.5f), settings);

            Assert.AreEqual(1, sources.Length);
            AssertClose(new Vector2(8f, 4f), sources[0].Point);
        }

        [Test]
        public void MaxSources_CapsResultCount()
        {
            var settings = SourceSelectionSettings.Default;
            settings.MaxSources = 1;

            var sources = Find(Star(), Star()[1] * 1.6f, settings);

            Assert.AreEqual(1, sources.Length);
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

            var tip = Find(withDuplicate, new Vector2(3f, -3f)); // diagonal from the duplicated corner
            Assert.AreEqual(1, tip.Length);
            AssertClose(sq[1], tip[0].Point);

            var side = Find(withDuplicate, new Vector2(3f, 0f));
            Assert.AreEqual(1, side.Length);
            AssertClose(new Vector2(1f, 0f), side[0].Point);
        }
    }
}
