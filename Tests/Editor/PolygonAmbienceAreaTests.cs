using System;
using NUnit.Framework;
using UnityEngine;
using Object = UnityEngine.Object;

namespace PolygonAmbience.Tests
{
    public class PolygonAmbienceAreaTests
    {
        const float k_Tol = 1e-3f;

        GameObject m_Go;
        PolygonAmbienceArea m_Area;
        PolygonShape m_Shape;
        readonly Vector3[] m_Sources = new Vector3[PolygonAmbienceArea.MaxSupportedSources];

        [SetUp]
        public void SetUp()
        {
            m_Go = new GameObject("Area");
            m_Area = m_Go.AddComponent<PolygonAmbienceArea>();
            m_Area.Source = PolygonAmbienceArea.ShapeSource.BuiltIn;
            m_Area.StarInnerRatio = DefaultShapeGenerator.RegularPentagramInnerRatio;
            m_Area.Size = new Vector2(8f, 8f);
            m_Area.BlendDistance = 2f;
        }

        [TearDown]
        public void TearDown()
        {
            Object.DestroyImmediate(m_Go);
            if (m_Shape != null)
                Object.DestroyImmediate(m_Shape);
        }

        PolygonShape SquareAsset()
        {
            m_Shape = ScriptableObject.CreateInstance<PolygonShape>();
            m_Shape.SetPoints(new[] { new Vector2(-1, -1), new Vector2(1, -1), new Vector2(1, 1), new Vector2(-1, 1) });
            return m_Shape;
        }

        static void AssertClose(Vector3 expected, Vector3 actual, string message = null) =>
            Assert.That((expected - actual).magnitude, Is.LessThan(k_Tol), $"{message} expected {expected:F4} but was {actual:F4}");

        // ---------- PolygonShape ----------

        [Test]
        public void Normalize_CentersScalesAndMakesCcw()
        {
            // Clockwise 4 × 2 rectangle centered at (10, 5).
            var cw = new[] { new Vector2(8, 4), new Vector2(8, 6), new Vector2(12, 6), new Vector2(12, 4) };

            Vector2[] n = PolygonShape.Normalize(cw);

            Assert.Greater(PolygonMath.SignedArea(n), 0f, "CCW");
            Vector2 min = n[0], max = n[0];
            foreach (var p in n) { min = Vector2.Min(min, p); max = Vector2.Max(max, p); }
            Assert.AreEqual(-1f, min.x, 1e-5f);
            Assert.AreEqual(1f, max.x, 1e-5f);
            Assert.AreEqual(-0.5f, min.y, 1e-5f, "aspect ratio preserved");
            Assert.AreEqual(0.5f, max.y, 1e-5f);
        }

        [Test]
        public void Normalize_RejectsDegenerateInput()
        {
            Assert.Throws<ArgumentException>(() => PolygonShape.Normalize(new[] { Vector2.zero, Vector2.one }));
            Assert.Throws<ArgumentException>(() =>
                PolygonShape.Normalize(new[] { Vector2.zero, Vector2.one, new Vector2(2, 2) }), "collinear");
        }

        // ---------- Area query ----------

        [Test]
        public void Query_AtCenter_InsideFully2D_OneSource()
        {
            PolygonAmbienceQuery q = m_Area.Query(Vector3.zero, m_Sources);

            Assert.IsTrue(q.IsInside);
            Assert.AreEqual(0f, q.SpatialBlend);
            Assert.AreEqual(1, q.SourceCount, "inside: nearest boundary point only");
        }

        [Test]
        public void Query_InStarNotch_TwoSources_AtListenerHeight()
        {
            Vector2 notch = DefaultShapeGenerator.Generate(DefaultShapeGenerator.RegularPentagramInnerRatio)[1] * 8f * 1.6f;
            var listener = new Vector3(notch.x, 1.7f, notch.y);

            PolygonAmbienceQuery q = m_Area.Query(listener, m_Sources);

            Assert.IsFalse(q.IsInside);
            Assert.AreEqual(2, q.SourceCount);
            Assert.AreEqual(1.7f, m_Sources[0].y, 1e-5f, "infinite height: source at listener height");
            Assert.AreEqual(1.7f, m_Sources[1].y, 1e-5f);
        }

        [Test]
        public void Query_BesideHexagonHalf_OneSource()
        {
            PolygonAmbienceQuery q = m_Area.Query(new Vector3(12f, 0f, 0f), m_Sources);

            Assert.IsFalse(q.IsInside);
            Assert.AreEqual(1, q.SourceCount);
        }

        [Test]
        public void DefaultShape_HasTwoNotches()
        {
            Assert.AreEqual(2, m_Area.NotchCount);

            m_Area.StarInnerRatio = 0.9f;
            Assert.AreEqual(0, m_Area.NotchCount, "shallow star: convex, no notches");
        }

        [Test]
        public void Query_SpatialBlend_RampsOverBlendDistance()
        {
            m_Area.Source = PolygonAmbienceArea.ShapeSource.Asset;
            m_Area.ShapeAsset = SquareAsset();
            m_Area.Size = new Vector2(5f, 5f); // square [-5, 5]²

            Assert.AreEqual(0f, m_Area.Query(new Vector3(4f, 0, 0), m_Sources).SpatialBlend, 1e-5f, "inside");
            Assert.AreEqual(0.5f, m_Area.Query(new Vector3(6f, 0, 0), m_Sources).SpatialBlend, 1e-4f, "1 m out of 2");
            Assert.AreEqual(1f, m_Area.Query(new Vector3(9f, 0, 0), m_Sources).SpatialBlend, 1e-5f, "beyond band");
        }

        [Test]
        public void Query_RespectsTransformPositionRotationAndScale()
        {
            m_Area.Source = PolygonAmbienceArea.ShapeSource.Asset;
            m_Area.ShapeAsset = SquareAsset();
            m_Area.Size = new Vector2(2f, 1f);               // local rectangle [-2,2] × [-1,1]
            m_Go.transform.position = new Vector3(100f, 3f, 50f);
            m_Go.transform.rotation = Quaternion.Euler(0f, 90f, 0f); // local +X → world −Z, local +Z → world +X
            m_Go.transform.localScale = new Vector3(2f, 1f, 2f);     // world rectangle: ±2 along X, ±4 along Z

            // 3 m beyond the world +X edge (local +Z face, at x = 100 + 2).
            PolygonAmbienceQuery q = m_Area.Query(new Vector3(105f, 0f, 50f), m_Sources);

            Assert.AreEqual(3f, q.SignedDistance, k_Tol, "distances are world meters");
            Assert.AreEqual(1, q.SourceCount);
            AssertClose(new Vector3(102f, 0f, 50f), m_Sources[0]);
        }

        [Test]
        public void Query_UpdatesWhenAssetPointsChange()
        {
            m_Area.Source = PolygonAmbienceArea.ShapeSource.Asset;
            m_Area.ShapeAsset = SquareAsset();
            m_Area.Size = new Vector2(1f, 1f);
            Assert.AreEqual(1f, m_Area.Query(new Vector3(2f, 0, 0), m_Sources).SignedDistance, k_Tol);

            // Replace with a 2:1 rectangle → normalized x extent 1, y extent 0.5.
            m_Shape.SetPoints(new[] { new Vector2(-2, -1), new Vector2(2, -1), new Vector2(2, 1), new Vector2(-2, 1) });

            Assert.AreEqual(1.5f, m_Area.Query(new Vector3(0f, 0, 2f), m_Sources).SignedDistance, k_Tol,
                "cache rebuilt from the new asset version");
        }

        [Test]
        public void Query_MissingAsset_ReturnsNoSources()
        {
            m_Area.Source = PolygonAmbienceArea.ShapeSource.Asset;
            m_Area.ShapeAsset = null;

            PolygonAmbienceQuery q = m_Area.Query(Vector3.zero, m_Sources);

            Assert.AreEqual(0, q.SourceCount);
            Assert.IsFalse(q.IsInside);
        }
    }
}
