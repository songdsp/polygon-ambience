using System;
using UnityEngine;

namespace PolygonAmbience
{
    /// <summary>
    /// Generates normalized n-pointed star outlines (outer radius 1, centered at the origin, CCW,
    /// first tip pointing along +Y, which maps to world +Z).
    /// </summary>
    public static class StarShapeGenerator
    {
        public const int MinPoints = 3;
        public const int MaxPoints = 12;

        /// <summary>Inner/outer radius ratio of a regular pentagram: cos 72° / cos 36° ≈ 0.382.</summary>
        public static readonly float RegularPentagramInnerRatio =
            Mathf.Cos(72f * Mathf.Deg2Rad) / Mathf.Cos(36f * Mathf.Deg2Rad);

        public static int VertexCount(int points) => 2 * Mathf.Clamp(points, MinPoints, MaxPoints);

        /// <summary>
        /// Writes the star into <paramref name="destination"/> and returns the vertex count (2 × points).
        /// </summary>
        public static int Generate(int points, float innerRatio, Span<Vector2> destination)
        {
            points = Mathf.Clamp(points, MinPoints, MaxPoints);
            innerRatio = Mathf.Clamp(innerRatio, 0.01f, 1f);
            int count = 2 * points;
            if (destination.Length < count)
                throw new ArgumentException($"destination must hold at least {count} vertices", nameof(destination));

            float step = Mathf.PI / points;
            for (int k = 0; k < count; k++)
            {
                float angle = Mathf.PI * 0.5f + k * step;
                float radius = (k & 1) == 0 ? 1f : innerRatio;
                destination[k] = new Vector2(Mathf.Cos(angle) * radius, Mathf.Sin(angle) * radius);
            }
            return count;
        }

        public static Vector2[] Generate(int points, float innerRatio)
        {
            var result = new Vector2[VertexCount(points)];
            Generate(points, innerRatio, result);
            return result;
        }
    }
}
