using System;
using UnityEngine;

namespace PolygonAmbience
{
    /// <summary>
    /// The built-in shape: the left half of a five-pointed star joined to the right half of a regular hexagon,
    /// both with outer radius 1 and centered at the origin (+Y maps to world +Z).
    /// <para>
    /// The star half keeps three tips (top, left, lower left) and the two notches between them; the hexagon half is
    /// convex. Standing in a notch gives two sources, standing beside the hexagon side gives one.
    /// </para>
    /// Counter-clockwise, 8 vertices: top tip (shared with the hexagon), notch, left tip, notch, lower-left tip,
    /// hexagon bottom vertex, hexagon lower-right vertex, hexagon upper-right vertex.
    /// </summary>
    public static class DefaultShapeGenerator
    {
        public const int VertexCount = 8;

        /// <summary>Inner/outer radius ratio of a regular pentagram: cos 72° / cos 36° ≈ 0.382.</summary>
        public static readonly float RegularPentagramInnerRatio =
            Mathf.Cos(72f * Mathf.Deg2Rad) / Mathf.Cos(36f * Mathf.Deg2Rad);

        /// <summary>Above this inner ratio the star corners stop being notches (cos 36° ≈ 0.809).</summary>
        public static readonly float MaxNotchInnerRatio = Mathf.Cos(36f * Mathf.Deg2Rad);

        /// <summary>Writes the shape into <paramref name="destination"/> and returns <see cref="VertexCount"/>.</summary>
        /// <param name="innerRatio">Star inner/outer radius ratio: smaller = deeper notches.</param>
        public static int Generate(float innerRatio, Span<Vector2> destination)
        {
            if (destination.Length < VertexCount)
                throw new ArgumentException($"destination must hold at least {VertexCount} vertices", nameof(destination));
            innerRatio = Mathf.Clamp(innerRatio, 0.01f, 1f);

            // Left half of the star: angles 90° … 234° in 36° steps, tips on even steps.
            for (int k = 0; k < 5; k++)
            {
                float angle = (90f + 36f * k) * Mathf.Deg2Rad;
                float radius = (k & 1) == 0 ? 1f : innerRatio;
                destination[k] = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * radius;
            }

            // Right half of a pointy-top regular hexagon: 270°, 330°, 30° (90° is the shared top tip).
            float c30 = Mathf.Cos(30f * Mathf.Deg2Rad);
            destination[5] = new Vector2(0f, -1f);
            destination[6] = new Vector2(c30, -0.5f);
            destination[7] = new Vector2(c30, 0.5f);
            return VertexCount;
        }

        public static Vector2[] Generate(float innerRatio)
        {
            var result = new Vector2[VertexCount];
            Generate(innerRatio, result);
            return result;
        }
    }
}
