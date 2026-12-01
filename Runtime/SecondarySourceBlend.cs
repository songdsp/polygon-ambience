using System;
using UnityEngine;

namespace PolygonAmbience
{
    /// <summary>
    /// Smooths the second source in and out over time, so that a single voice (one game object with multiple
    /// positions) never jumps when the listener enters or leaves a notch.
    /// <para>
    /// <see cref="Weight"/> moves linearly from 0 to 1 (second source present) or back over the transition time.
    /// While it is between 0 and 1, the second position glides around the listener from the primary source's
    /// direction to its own (or back), so at weight 0 both positions coincide and sound exactly like one source.
    /// Audio backends send <see cref="Weight"/> to the middleware (e.g. a Wwise RTPC driving volume).
    /// </para>
    /// </summary>
    public sealed class SecondarySourceBlend
    {
        float m_Weight;
        Vector3 m_LastSecondary;
        Vector3 m_LastPrimary;
        bool m_HasSecondary;
        bool m_HasPrimary;
        bool m_Initialized;
        bool m_Switching;

        /// <summary>
        /// A second-source move larger than this in one frame is treated as a switch to another wall: the old
        /// position fades out before the new one fades in.
        /// </summary>
        public const float JumpDistance = 1f;

        /// <summary>0 = one source, 1 = second source fully in place.</summary>
        public float Weight => m_Weight;

        /// <summary>True while the second source fades out to move to another wall.</summary>
        public bool IsSwitching => m_Switching;

        public void Reset()
        {
            m_Weight = 0f;
            m_HasSecondary = false;
            m_HasPrimary = false;
            m_Initialized = false;
            m_Switching = false;
        }

        /// <summary>
        /// Applies the blend to the sources returned by <see cref="PolygonAmbienceArea.Query"/>.
        /// The first call snaps to the current state (no fade when the emitter starts).
        /// </summary>
        /// <param name="listener">Listener world position.</param>
        /// <param name="sources">Source buffer (length ≥ 2). Element 1 is replaced by the blended position.</param>
        /// <param name="count">Source count from the query.</param>
        /// <param name="deltaTime">Frame time in seconds.</param>
        /// <param name="transitionTime">Seconds for a full fade; ≤ 0 switches instantly.</param>
        /// <returns>Number of positions to use (0, 1 or 2).</returns>
        public int Apply(Vector3 listener, Span<Vector3> sources, int count, float deltaTime, float transitionTime)
        {
            if (count <= 0)
                return 0;

            bool present = count >= 2 && sources.Length >= 2;
            if (present)
            {
                // Keep the roles stable: on a notch bisector both sources are equidistant and the query's order can
                // flip from frame to frame, which would make the gliding position jump to the other side.
                if (m_HasSecondary && m_HasPrimary &&
                    (sources[0] - m_LastSecondary).sqrMagnitude + (sources[1] - m_LastPrimary).sqrMagnitude <
                    (sources[0] - m_LastPrimary).sqrMagnitude + (sources[1] - m_LastSecondary).sqrMagnitude)
                {
                    (sources[0], sources[1]) = (sources[1], sources[0]);
                }

                // The second source moved to a different wall (e.g. the listener now looks into another notch): do not
                // jump. Fade out at the old place first, then fade in at the new one.
                if (m_HasSecondary && m_Weight > 0f && m_Initialized && transitionTime > 0f &&
                    (sources[1] - m_LastSecondary).sqrMagnitude > JumpDistance * JumpDistance)
                {
                    present = false;
                    m_Switching = true;
                }
                else
                {
                    m_LastSecondary = sources[1];
                    m_HasSecondary = true;
                    m_Switching = false;
                }
            }
            else
            {
                m_Switching = false;
            }
            m_LastPrimary = sources[0];
            m_HasPrimary = true;

            float target = present ? 1f : 0f;
            if (!m_Initialized || transitionTime <= 0f)
                m_Weight = target;
            else
                m_Weight = Mathf.MoveTowards(m_Weight, target, deltaTime / transitionTime);
            m_Initialized = true;

            // Faded out completely while switching walls: adopt the new position and fade in from there next frame.
            if (m_Switching && m_Weight <= 0f)
            {
                m_LastSecondary = sources[1];
                m_Switching = false;
            }

            if (m_Weight <= 0f || !m_HasSecondary || sources.Length < 2)
                return 1;

            sources[1] = Glide(listener, sources[0], m_LastSecondary, m_Weight);
            return 2;
        }

        /// <summary>
        /// Point at the listener's height whose horizontal direction and distance from the listener are
        /// interpolated from <paramref name="from"/> (t = 0) to <paramref name="to"/> (t = 1).
        /// </summary>
        public static Vector3 Glide(Vector3 listener, Vector3 from, Vector3 to, float t)
        {
            var a = new Vector2(from.x - listener.x, from.z - listener.z);
            var b = new Vector2(to.x - listener.x, to.z - listener.z);
            float angleA = Mathf.Atan2(a.y, a.x) * Mathf.Rad2Deg;
            float angleB = Mathf.Atan2(b.y, b.x) * Mathf.Rad2Deg;
            float angle = (angleA + Mathf.DeltaAngle(angleA, angleB) * t) * Mathf.Deg2Rad;
            float distance = Mathf.Lerp(a.magnitude, b.magnitude, t);
            return new Vector3(listener.x + Mathf.Cos(angle) * distance, to.y,
                listener.z + Mathf.Sin(angle) * distance);
        }
    }
}
