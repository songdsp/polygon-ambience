using System;
using UnityEngine;

namespace PolygonAmbience
{
    /// <summary>
    /// The built-in shape: the upper half of a regular hexagon joined to the lower half of a five-pointed star
    /// (its two lower tips), both with outer radius 1 and centered at the origin (+Y maps to world +Z).
    /// <para>
    /// The star half has three notches: one between the two tips, and one on each side between a tip and the
    /// hexagon. The hexagon half is convex.
    /// </para>
    /// Counter-clockwise, 9 vertices: hexagon right (0°), upper right (60°), upper left (120°), left (180°),
    /// then the star: notch (198°), tip (234°), notch (270°), tip (306°), notch (342°).
    /// </summary>
    public static class DefaultShapeGenerator
    {
        public const int VertexCount = 9;

        /// <summary>Inner/outer radius ratio of a regular pentagram: cos 72° / cos 36° ≈ 0.382.</summary>
        public static readonly float RegularPentagramInnerRatio =
            Mathf.Cos(72f * Mathf.Deg2Rad) / Mathf.Cos(36f * Mathf.Deg2Rad);

        /// <summary>Writes the shape into <paramref name="destination"/> and returns <see cref="VertexCount"/>.</summary>
        /// <param name="innerRatio">Star inner/outer radius ratio: smaller = deeper notches, 1 = no notches.</param>
        public static int Generate(float innerRatio, Span<Vector2> destination)
        {
            if (destination.Length < VertexCount)
                throw new ArgumentException($"destination must hold at least {VertexCount} vertices", nameof(destination));
            innerRatio = Mathf.Clamp(innerRatio, 0.01f, 1f);

            // Upper half of a flat-sided regular hexagon: 0°, 60°, 120°, 180°.
            for (int k = 0; k < 4; k++)
            {
                float angle = 60f * k * Mathf.Deg2Rad;
                destination[k] = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle));
            }

            // Lower half of the star (first tip on +Y): 198° … 342° in 36° steps, tips at 234° and 306°.
            for (int k = 0; k < 5; k++)
            {
                float angle = (198f + 36f * k) * Mathf.Deg2Rad;
                float radius = (k & 1) == 0 ? innerRatio : 1f;
                destination[4 + k] = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * radius;
            }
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
