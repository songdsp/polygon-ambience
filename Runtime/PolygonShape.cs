using System;
using UnityEngine;

namespace PolygonAmbience
{
    /// <summary>
    /// A reusable closed polygon outline, stored normalized: centered on its bounding box, largest half-extent 1,
    /// counter-clockwise, first vertex not repeated. A <see cref="PolygonAmbienceArea"/> scales it to meters.
    /// </summary>
    [CreateAssetMenu(fileName = "PolygonShape", menuName = "Audio/Polygon Ambience/Polygon Shape", order = 0)]
    public sealed class PolygonShape : ScriptableObject
    {
        public const int MinVertices = 3;

        [SerializeField] Vector2[] m_Points = Array.Empty<Vector2>();

        [NonSerialized] int m_Version;

        /// <summary>Normalized vertices.</summary>
        public ReadOnlySpan<Vector2> Points => m_Points;

        public int VertexCount => m_Points.Length;

        /// <summary>Incremented whenever the points change, so users can detect edits cheaply.</summary>
        public int Version => m_Version;

        public bool IsValid => m_Points.Length >= MinVertices && Mathf.Abs(PolygonMath.SignedArea(m_Points)) > 1e-6f;

        /// <summary>
        /// Replaces the outline. The points are normalized (see class summary) before being stored.
        /// </summary>
        /// <exception cref="ArgumentException">Fewer than 3 vertices or zero area.</exception>
        public void SetPoints(ReadOnlySpan<Vector2> points)
        {
            m_Points = Normalize(points);
            m_Version++;
        }

        /// <summary>
        /// Returns a normalized copy: bounding-box center at the origin, largest half-extent 1, CCW winding.
        /// </summary>
        /// <exception cref="ArgumentException">Fewer than 3 vertices or zero area.</exception>
        public static Vector2[] Normalize(ReadOnlySpan<Vector2> points)
        {
            if (points.Length < MinVertices)
                throw new ArgumentException($"A polygon needs at least {MinVertices} vertices.", nameof(points));

            Vector2 min = points[0], max = points[0];
            for (int i = 1; i < points.Length; i++)
            {
                min = Vector2.Min(min, points[i]);
                max = Vector2.Max(max, points[i]);
            }

            Vector2 center = (min + max) * 0.5f;
            float halfExtent = Mathf.Max(max.x - min.x, max.y - min.y) * 0.5f;
            if (halfExtent < 1e-6f)
                throw new ArgumentException("Polygon has zero size.", nameof(points));

            var result = new Vector2[points.Length];
            for (int i = 0; i < points.Length; i++)
                result[i] = (points[i] - center) / halfExtent;

            float area = PolygonMath.SignedArea(result);
            if (Mathf.Abs(area) < 1e-6f)
                throw new ArgumentException("Polygon has zero area.", nameof(points));
            if (area < 0f)
                Array.Reverse(result);

            return result;
        }

        void OnValidate() => m_Version++;
    }
}
